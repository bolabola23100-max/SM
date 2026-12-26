using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public class WorkerStockerAI : MonoBehaviour
{
    [Header("Work")]
    [SerializeField, Min(0.1f)] private float secondsPerProduct = 0.45f;
    [SerializeField, Min(0.2f)] private float retryDelay = 2f;
    [SerializeField, Min(0.5f)] private float interactionDistance = 1.6f;
    [SerializeField] private bool useWarehouseWhenStoreIsFull = true;

    [Header("Carrying")]
    [SerializeField] private Transform carryAnchor;
    [SerializeField, Min(0f)] private float carryHeight = 1.15f;
    [SerializeField, Min(0f)] private float carryForwardOffset = 0.25f;
    [SerializeField] private Vector3 carryRotation = Vector3.zero;
    [SerializeField, Min(0.05f)] private float productPlaceDuration = 0.22f;
    [SerializeField, Min(0.1f)] private float movementTimeout = 45f;

    private NavMeshAgent agent;
    private WorkerController workerController;
    private bool working;
    private float nextIdleDiagnosticTime;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private bool hasHomePosition;
    private readonly Dictionary<ProductBox, float> retryAfter = new Dictionary<ProductBox, float>();
    private static readonly HashSet<ProductBox> reservedCartons = new HashSet<ProductBox>();

    private ProductBox heldCarton;
    private ProductBox reservedCarton;
    private Transform originalParent;
    private Vector3 originalLocalPosition;
    private Quaternion originalLocalRotation;
    private Vector3 originalWorldPosition;
    private Quaternion originalWorldRotation;
    private Vector3 originalLocalScale;
    private bool originalWasKinematic;
    private bool originalUseGravity;
    private bool originalDetectCollisions;
    private RigidbodyInterpolation originalInterpolation;
    private Collider[] originalCartonColliders;
    private bool[] originalColliderEnabled;

    public void Configure(WorkerController controller) { workerController = controller; }

    public void BeginWork()
    {
        if (working) return;
        working = true;
        agent = GetComponent<NavMeshAgent>();
        if (workerController == null) workerController = GetComponent<WorkerController>();
        if (agent != null)
        {
            homePosition = transform.position;
            homeRotation = transform.rotation;
            hasHomePosition = true;
        }
        Debug.Log("[WorkerStockerAI] Work started on " + name + ". NavMeshAgent=" +
            (agent != null && agent.enabled ? "enabled" : "missing/disabled") +
            ", onNavMesh=" + (agent != null && agent.enabled && agent.isOnNavMesh), this);
        StartCoroutine(WorkLoop());
    }

    private IEnumerator WorkLoop()
    {
        while (working)
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
            {
                if (Time.time >= nextIdleDiagnosticTime)
                {
                    Debug.LogWarning("[WorkerStockerAI] Waiting: NavMeshAgent is missing, disabled, or not on a baked NavMesh.", this);
                    nextIdleDiagnosticTime = Time.time + 10f;
                }
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            ProductBox carton = FindGroundCarton();
            if (carton == null)
            {
                if (Time.time >= nextIdleDiagnosticTime)
                {
                    DiagnoseNoAvailableCarton();
                    nextIdleDiagnosticTime = Time.time + 10f;
                }
                yield return ReturnToHome();
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            reservedCartons.Add(carton);
            reservedCarton = carton;
            Vector3 cartonPosition = carton.transform.position;
            if (!NavMesh.SamplePosition(cartonPosition, out NavMeshHit cartonHit, 2f, agent.areaMask))
            {
                ReleaseReservation(carton);
                retryAfter[carton] = Time.time + 10f;
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            bool reachedCarton = false;
            yield return MoveTo(cartonHit.position, result => reachedCarton = result);
            if (!working || carton == null || !reachedCarton ||
                Vector3.Distance(transform.position, carton.transform.position) > interactionDistance)
            {
                ReleaseReservation(carton);
                if (carton != null) retryAfter[carton] = Time.time + 10f;
                yield return new WaitForSeconds(0.2f);
                continue;
            }

            if (!PickUpCarton(carton))
            {
                ReleaseReservation(carton);
                retryAfter[carton] = Time.time + 10f;
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            bool storedInWarehouse = false;

            // If no store shelf is available from the start, keep the carton closed
            // and take it directly to a reachable warehouse storage zone.
            if (FindAvailableShelf(carton.Data) == null)
            {
                yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                if (!storedInWarehouse && carton != null)
                {
                    yield return ReturnHeldCartonToOriginal(carton);
                    retryAfter[carton] = Time.time + retryDelay;
                }
                ReleaseReservation(carton);
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            if (!carton.IsOpen && !carton.Open())
            {
                Debug.LogWarning(
                    "[WorkerStockerAI] Could not open carton. Check ProductData, product prefab, and ProductBox Build On Awake. " +
                    "Data=" + (carton.Data != null ? carton.Data.productName : "NULL") +
                    ", Empty=" + carton.IsEmpty + ", Open=" + carton.IsOpen,
                    carton);
                yield return ReturnHeldCartonToOriginal(carton);
                ReleaseReservation(carton);
                retryAfter[carton] = Time.time + 5f;
                yield return new WaitForSeconds(0.2f);
                continue;
            }
            while (working && carton != null && !carton.IsEmpty)
            {
                ShelfZone shelf = FindAvailableShelf(carton.Data);
                if (shelf == null)
                {
                    Debug.LogWarning("[WorkerStockerAI] No compatible shelf has a free ProductData slot for: " +
                        (carton.Data != null ? carton.Data.productName : "NULL") +
                        ". Checking warehouse availability.", this);
                    yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                    break;
                }

                // Use the ONE shared standing point assigned to the whole shelf unit.
                // Do not navigate to shelf.transform.position: that is usually inside/alongside the shelf.
                Vector3 standingPosition = shelf.EmployeeStockingPosition;
                if (!NavMesh.SamplePosition(standingPosition, out NavMeshHit shelfHit, 1.5f, agent.areaMask))
                {
                    Debug.LogWarning("[WorkerStockerAI] Shared stocking point is not reachable on the NavMesh for shelf: " +
                        shelf.name + ". Move the unit's StockingPoint onto the walkable floor in front of the shelf.", shelf);
                    yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                    break;
                }

                bool reachedShelf = false;
                yield return MoveTo(shelfHit.position, result => reachedShelf = result);
                if (!working || carton == null) break;
                if (!reachedShelf || Vector3.Distance(transform.position, shelfHit.position) > 0.75f)
                {
                    Debug.LogWarning("[WorkerStockerAI] Could not reach the shared front stocking point for shelf: " + shelf.name +
                        ". Check that the point is on the NavMesh and not blocked.", shelf);
                    yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                    break;
                }

                // Face the shelf from the shared standing point, regardless of the point's rotation.
                agent.updateRotation = false;
                Vector3 flatForward = shelf.transform.position - standingPosition;
                flatForward.y = 0f;
                if (flatForward.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);

                // Re-check capacity after the worker arrives; another worker may have filled the shelf.
                if (shelf == null || shelf.IsFull || !shelf.CanAcceptData(carton.Data) ||
                    carton.Data == null || shelf.ProductCount >= carton.Data.ShelfLimit)
                {
                    Debug.LogWarning("[WorkerStockerAI] Shelf rejected placement for " +
                        (carton.Data != null ? carton.Data.productName : "NULL") +
                        ". Check ShelfZone accepted category, ProductData category, and free shelf space.", shelf);
                    yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                    break;
                }

                Transform hand = GetCarryAnchor(carton);
                GameObject productObject = carton.TakeOne(hand.position, hand.rotation);
                if (productObject == null)
                {
                    Debug.LogWarning("[WorkerStockerAI] ProductBox.TakeOne returned null. Carton was kept by the worker.", carton);
                    break;
                }

                productObject.transform.SetPositionAndRotation(hand.position, hand.rotation);
                ProductItem spawnedItem = productObject.GetComponent<ProductItem>();
                if (spawnedItem == null) spawnedItem = productObject.AddComponent<ProductItem>();
                spawnedItem.SetData(carton.Data);
                productObject.tag = "Product";
                if (!shelf.TryGetNextProductPlacement(carton.Data, productObject.transform, 0.015f, out Vector3 placePosition, out Quaternion productRotation)) { carton.GiveBack(productObject); yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result); break; }
                yield return MoveProductToShelf(productObject.transform, placePosition, productRotation);

                if (!working)
                {
                    if (carton != null && productObject != null) carton.GiveBack(productObject);
                    break;
                }
                if (productObject == null)
                {
                    Debug.LogWarning("[WorkerStockerAI] Product disappeared before it could be placed.", this);
                    break;
                }
                Rigidbody[] bodies = productObject.GetComponentsInChildren<Rigidbody>(true);
                foreach (Rigidbody body in bodies)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.isKinematic = true;
                    body.useGravity = false;
                }

                productObject.transform.SetParent(shelf.transform, true);
                if (shelf == null || !shelf.RegisterProduct(productObject.transform))
                {
                    if (carton != null) carton.GiveBack(productObject);
                    yield return TryStoreInWarehouse(carton, result => storedInWarehouse = result);
                    break;
                }

                yield return new WaitForSeconds(secondsPerProduct);
            }

            if (carton != null && carton.IsEmpty)
            {
                // Keep the empty carton attached to the worker until it reaches the bin.
                TrashBin bin = FindFirstObjectByType<TrashBin>();
                if (bin != null)
                {
                    Vector3 binPoint = bin.GetDropPoint();
                    if (NavMesh.SamplePosition(binPoint, out NavMeshHit binHit, 3f, agent.areaMask))
                    {
                        bool reachedBin = false;
                        yield return MoveTo(binHit.position, result => reachedBin = result);
                        if (working && carton != null && reachedBin)
                        {
                            yield return ThrowCartonIntoBin(carton, bin);
                        }
                        else if (carton != null)
                        {
                            yield return ReturnHeldCartonToOriginal(carton);
                            retryAfter[carton] = Time.time + 15f;
                        }
                    }
                    else
                    {
                        yield return ReturnHeldCartonToOriginal(carton);
                        retryAfter[carton] = Time.time + 15f;
                    }
                }
                else
                {
                    Debug.LogWarning("[WorkerStockerAI] No TrashBin found. Empty carton was returned instead of being deleted.", this);
                    yield return ReturnHeldCartonToOriginal(carton);
                    retryAfter[carton] = Time.time + 15f;
                }
            }
            else if (carton != null && !storedInWarehouse)
            {
                yield return ReturnHeldCartonToOriginal(carton);
                retryAfter[carton] = Time.time + 15f;
            }

            ReleaseReservation(carton);
            yield return new WaitForSeconds(0.35f);
        }
    }

    private bool PickUpCarton(ProductBox carton)
    {
        if (carton == null || heldCarton != null || reservedCarton != carton) return false;

        // Cache the carton half-depth once, using its BoxCollider local size and world scale.
        BoxCollider boxCollider = carton.GetComponent<BoxCollider>();
        if (boxCollider == null)
            boxCollider = carton.GetComponentInChildren<BoxCollider>(true);

        heldCartonHalfDepth = boxCollider != null
            ? Mathf.Max(0.05f, boxCollider.size.z * Mathf.Abs(boxCollider.transform.lossyScale.z) * 0.5f)
            : 0.25f;
        hasHeldCartonHalfDepth = true;

        Transform hand = GetCarryAnchor(carton);
        Rigidbody body = carton.GetComponent<Rigidbody>();

        originalWorldPosition = carton.transform.position;
        originalWorldRotation = carton.transform.rotation;
        originalParent = carton.transform.parent;
        originalLocalPosition = carton.transform.localPosition;
        originalLocalRotation = carton.transform.localRotation;
        originalLocalScale = carton.transform.localScale;

        if (body != null)
        {
            originalWasKinematic = body.isKinematic;
            originalUseGravity = body.useGravity;
            originalDetectCollisions = body.detectCollisions;
            originalInterpolation = body.interpolation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = false;
            body.interpolation = RigidbodyInterpolation.None;
        }
        originalCartonColliders = carton.GetComponentsInChildren<Collider>(true);
        originalColliderEnabled = new bool[originalCartonColliders.Length];
        for (int i=0;i<originalCartonColliders.Length;i++){originalColliderEnabled[i]=originalCartonColliders[i]!=null&&originalCartonColliders[i].enabled;if(originalCartonColliders[i]!=null)originalCartonColliders[i].enabled=false;}

        // Keep the carton at its original world size. SetParent(hand, false) inherited
        // the worker/hand scale and made the carton shrink or grow.
        // SetParent(..., true) preserves the carton world scale. Do not calculate
        // localScale from lossyScale: that can distort the carton under scaled hands.
        carton.transform.SetParent(hand, true);
        carton.transform.SetPositionAndRotation(hand.position, hand.rotation);

        heldCarton = carton;
        return true;
    }

    private float heldCartonHalfDepth = 0.25f;
    private bool hasHeldCartonHalfDepth;

    private Transform GetCarryAnchor(ProductBox carton)
    {
        if (carryAnchor == null)
        {
            GameObject go = new GameObject("CarryAnchor");
            carryAnchor = go.transform;
            carryAnchor.SetParent(transform, false);
        }

        float halfDepth = hasHeldCartonHalfDepth ? heldCartonHalfDepth : 0.25f;
        carryAnchor.SetPositionAndRotation(
            transform.position + Vector3.up * carryHeight + transform.forward * (halfDepth + carryForwardOffset),
            transform.rotation * Quaternion.Euler(carryRotation));
        return carryAnchor;
    }
private void SetCartonHeldPhysics(ProductBox carton)
{
 if(carton==null)return;Rigidbody b=carton.GetComponent<Rigidbody>();if(b!=null){b.linearVelocity=Vector3.zero;b.angularVelocity=Vector3.zero;b.isKinematic=true;b.useGravity=false;b.detectCollisions=false;b.interpolation=RigidbodyInterpolation.None;}
 foreach(Collider c in carton.GetComponentsInChildren<Collider>(true))if(c!=null)c.enabled=false;
}
private void RestoreCartonPhysics(ProductBox carton, bool clearSavedState = true)
{
 if(carton==null)return;
 Rigidbody b=carton.GetComponent<Rigidbody>();
 if(b!=null){b.isKinematic=originalWasKinematic;b.useGravity=originalUseGravity;b.detectCollisions=originalDetectCollisions;b.interpolation=originalInterpolation;if(!b.isKinematic){b.linearVelocity=Vector3.zero;b.angularVelocity=Vector3.zero;}}
 if(originalCartonColliders!=null)for(int i=0;i<originalCartonColliders.Length;i++)if(originalCartonColliders[i]!=null)originalCartonColliders[i].enabled=originalColliderEnabled!=null&&i<originalColliderEnabled.Length&&originalColliderEnabled[i];
 if(clearSavedState){originalCartonColliders=null;originalColliderEnabled=null;}
}

    private IEnumerator ThrowCartonIntoBin(ProductBox carton, TrashBin bin)
    {
        if (carton == null || bin == null) yield break;

        Transform hand = GetCarryAnchor(carton);
        Vector3 start = carton.transform.position;
        Vector3 end = bin.GetDropPoint();
        Quaternion startRotation = carton.transform.rotation;
        Quaternion endRotation = Quaternion.LookRotation(
            (end - start).sqrMagnitude > 0.001f ? (end - start).normalized : transform.forward,
            Vector3.up);

        carton.transform.SetParent(null, true);
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = false;
            body.interpolation = RigidbodyInterpolation.None;
        }

        heldCarton = null;
        hasHeldCartonHalfDepth = false;
        heldCartonHalfDepth = 0.25f;
        float duration = 0.55f;
        float elapsed = 0f;
        while (working && carton != null && elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            Vector3 position = Vector3.Lerp(start, end, t);
            position.y += Mathf.Sin(t * Mathf.PI) * 0.45f;
            carton.transform.SetPositionAndRotation(position, Quaternion.Slerp(startRotation, endRotation, t));
            yield return null;
        }

        if (carton != null) { RestoreCartonPhysics(carton); bin.Discard(carton); }
    }

    private IEnumerator MoveProductToShelf(Transform product, Vector3 targetPosition, Quaternion targetRotation)
    {
        if (product == null) yield break;

        Vector3 startPosition = product.position;
        Quaternion startRotation = product.rotation;
        float duration = Mathf.Max(0.05f, productPlaceDuration);
        float elapsed = 0f;

        while (working && product != null && elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            product.SetPositionAndRotation(
                Vector3.Lerp(startPosition, targetPosition, t),
                Quaternion.Slerp(startRotation, targetRotation, t));
            yield return null;
        }

        if (product != null)
            product.SetPositionAndRotation(targetPosition, targetRotation);
    }

    private IEnumerator MoveTo(Vector3 destination, Action<bool> completed)
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh)
        {
            completed?.Invoke(false);
            yield break;
        }

        NavMeshPath path = new NavMeshPath();
        if (!agent.CalculatePath(destination, path) || path.status != NavMeshPathStatus.PathComplete)
        {
            completed?.Invoke(false);
            yield break;
        }

        agent.updateRotation = true;
        agent.isStopped = false;
        if (!agent.SetPath(path))
        {
            agent.isStopped = true;
            completed?.Invoke(false);
            yield break;
        }

        float timer = 0f;
        while (working && agent != null && agent.enabled && agent.isOnNavMesh)
        {
            if (!agent.pathPending)
            {
                if (agent.pathStatus != NavMeshPathStatus.PathComplete) break;
                if (agent.remainingDistance <= Mathf.Max(agent.stoppingDistance + 0.1f, 0.35f))
                    break;
            }

            if (workerController != null)
                workerController.SetMoving(agent.velocity.sqrMagnitude > 0.01f);

            timer += Time.deltaTime;
            if (timer >= movementTimeout) break;
            yield return null;
        }

        bool arrived = working && agent != null && agent.enabled && agent.isOnNavMesh &&
                       !agent.pathPending && agent.pathStatus == NavMeshPathStatus.PathComplete &&
                       Vector3.Distance(transform.position, destination) <= Mathf.Max(interactionDistance, agent.stoppingDistance + 0.5f);

        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
        if (workerController != null) workerController.SetMoving(false);
        completed?.Invoke(arrived);
    }

    private void DiagnoseNoAvailableCarton()
    {
        ProductBox[] boxes = FindObjectsByType<ProductBox>(FindObjectsSortMode.None);
        ShelfZone[] shelves = FindObjectsByType<ShelfZone>(FindObjectsSortMode.None);
        int valid = 0, emptyOrMissingData = 0, inStorage = 0, reserved = 0, retrying = 0, noDestination = 0;
        foreach (ProductBox box in boxes)
        {
            if (box == null) continue;
            if (box.IsEmpty || box.Data == null) { emptyOrMissingData++; continue; }
            if (box.GetComponentInParent<StorageCartonZone>() != null) { inStorage++; continue; }
            if (reservedCartons.Contains(box)) { reserved++; continue; }
            if (retryAfter.TryGetValue(box, out float retryTime) && Time.time < retryTime) { retrying++; continue; }

            bool foundDestination = FindAvailableShelf(box.Data) != null || CanStoreInWarehouse(box);
            if (!foundDestination)
            {
                noDestination++;
                System.Text.StringBuilder details = new System.Text.StringBuilder();
                details.Append("[WorkerStockerAI] Carton '").Append(box.Data.productName)
                    .Append("' category=").Append(box.Data.category)
                    .Append(" has no destination. Shelf checks: ");
                foreach (ShelfZone shelf in shelves)
                {
                    if (shelf == null) continue;
                    BoxCollider zone = shelf.GetComponent<BoxCollider>();
                    bool categoryMatch = shelf.AcceptedCategory == box.Data.category;
                    bool accepts = shelf.CanAcceptData(box.Data);
                    bool hasPosition = shelf.CanAcceptData(box.Data) && !shelf.IsFull && shelf.ProductCount < box.Data.ShelfLimit;
                    Vector3 testPosition = shelf.transform.position;
                    details.Append("{").Append(shelf.name)
                        .Append(", type=").Append(shelf.ZoneCategory)
                        .Append(", accepts=").Append(shelf.AcceptedCategory)
                        .Append(", categoryMatch=").Append(categoryMatch)
                        .Append(", CanAcceptData=").Append(accepts)
                        .Append(", hasPosition=").Append(hasPosition)
                        .Append(", count=").Append(shelf.ProductCount)
                        .Append(", full=").Append(shelf.IsFull);
                    if (zone != null) details.Append(", bounds=").Append(zone.bounds.size);
                    if (hasPosition) details.Append(", pos=").Append(testPosition);
                    details.Append("} ");
                }
                Debug.LogWarning(details.ToString(), box);
                continue;
            }
            valid++;
        }

        Debug.LogWarning("[WorkerStockerAI] No carton selected. Found=" + boxes.Length +
            ", usable=" + valid + ", empty/missing ProductData=" + emptyOrMissingData +
            ", in storage=" + inStorage + ", reserved=" + reserved +
            ", retry cooldown=" + retrying + ", no compatible shelf/warehouse destination=" + noDestination +
            ". The per-carton lines above show whether each shelf is rejecting the product category or has no usable placement position.", this);
    }

    private ProductBox FindGroundCarton()
    {
        ProductBox[] boxes = FindObjectsByType<ProductBox>(FindObjectsSortMode.None);
        ProductBox best = null;
        float bestDistance = float.MaxValue;

        foreach (ProductBox box in boxes)
        {
            if (box == null || box.IsEmpty || box.Data == null ||
                box.GetComponentInParent<StorageCartonZone>() != null ||
                reservedCartons.Contains(box))
                continue;

            if (workerController != null && box.transform.IsChildOf(workerController.HandPoint))
                continue;

            // A carton can legitimately be kinematic while resting on the floor
            // (for example after being placed by the player or restored by another
            // system). Reservation prevents two workers from taking it, so kinematic
            // state alone must not make a valid carton invisible to stockers.
            if (retryAfter.TryGetValue(box, out float retryTime) && Time.time < retryTime) continue;

            // Never pick up or open a carton unless its contents have somewhere to go.
            // This prevents the worker from visiting every carton and merely opening it
            // when no compatible/free shelf or warehouse slot exists.
            if (FindAvailableShelf(box.Data) == null && !CanStoreInWarehouse(box))
                continue;

            float distance = (box.transform.position - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = box;
                bestDistance = distance;
            }
        }

        return best;
    }

    private ShelfZone FindAvailableShelf(ProductData data)
    {
        if (data == null) return null;

        ShelfZone[] shelves = FindObjectsByType<ShelfZone>(FindObjectsSortMode.None);
        ShelfZone best = null;
        float bestDistance = float.MaxValue;

        foreach (ShelfZone shelf in shelves)
        {
            if (shelf == null || shelf.ZoneCategory != ShelfZoneCategory.ProductShelf ||
                shelf.IsFull || !shelf.CanAcceptData(data))
                continue;

            if (shelf.ProductCount >= data.ShelfLimit)
                continue;

            // A shelf is only considered available if its shared standing point
            // can actually be reached. This keeps cartons closed when every shelf
            // is full or inaccessible, allowing direct warehouse storage instead.
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                continue;

            if (!NavMesh.SamplePosition(shelf.EmployeeStockingPosition, out NavMeshHit shelfHit, 1.5f, agent.areaMask))
                continue;

            NavMeshPath shelfPath = new NavMeshPath();
            if (!agent.CalculatePath(shelfHit.position, shelfPath) || shelfPath.status != NavMeshPathStatus.PathComplete)
                continue;

            float distance = (shelfHit.position - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = shelf;
                bestDistance = distance;
            }
        }

        return best;
    }

    private bool IsWarehouseAvailable()
    {
        if (!useWarehouseWhenStoreIsFull) return false;
        ExpansionManager expansion = FindFirstObjectByType<ExpansionManager>();
        return expansion != null && expansion.StorageUnlocked && expansion.IsStorageDoorOpen;
    }

    private bool TryGetNearestWarehouseZone(ProductBox carton, out StorageCartonZone bestZone,
        out ShelfStockingPoint bestPoint, out NavMeshHit bestHit)
    {
        bestZone = null;
        bestPoint = null;
        bestHit = default;

        if (carton == null || !IsWarehouseAvailable() || agent == null || !agent.enabled)
            return false;

        StorageCartonZone[] zones = FindObjectsByType<StorageCartonZone>(FindObjectsSortMode.None);
        float bestDistance = float.MaxValue;

        foreach (StorageCartonZone zone in zones)
        {
            if (zone == null || !zone.CanStore(carton)) continue;

            ShelfStockingPoint point = zone.GetComponentInParent<ShelfStockingPoint>();
            if (point == null || point.StandingPoint == null) continue;

            if (!NavMesh.SamplePosition(point.StandingPoint.position, out NavMeshHit hit, 1.5f, agent.areaMask))
                continue;

            NavMeshPath path = new NavMeshPath();
            if (!agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete)
                continue;

            float distance = (hit.position - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestZone = zone;
                bestPoint = point;
                bestHit = hit;
            }
        }

        return bestZone != null;
    }

    private bool CanStoreInWarehouse(ProductBox carton)
    {
        StorageCartonZone zone;
        ShelfStockingPoint point;
        NavMeshHit hit;
        return TryGetNearestWarehouseZone(carton, out zone, out point, out hit);
    }

    private IEnumerator TryStoreInWarehouse(ProductBox carton, Action<bool> completed)
    {
        if (carton == null || !TryGetNearestWarehouseZone(carton,
            out StorageCartonZone zone, out ShelfStockingPoint point, out NavMeshHit hit))
        {
            completed?.Invoke(false);
            yield break;
        }

        // A partial carton must be closed before it is put away.
        if (carton.IsOpen && !carton.Close())
        {
            completed?.Invoke(false);
            yield break;
        }

        bool reachedStorage = false;
        yield return MoveTo(hit.position, result => reachedStorage = result);
        if (!working || carton == null || zone == null || !reachedStorage)
        {
            completed?.Invoke(false);
            yield break;
        }

        agent.updateRotation = false;
        Vector3 faceDirection = point.transform.position - point.StandingPoint.position;
        faceDirection.y = 0f;
        if (faceDirection.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(faceDirection.normalized, Vector3.up);

        // Capacity and door state may have changed while the worker was walking.
        if (!IsWarehouseAvailable() || !zone.CanStore(carton))
        {
            completed?.Invoke(false);
            yield break;
        }

        carton.transform.SetParent(null, true);
        if (!zone.TryStore(carton))
        {
            Transform anchor = GetCarryAnchor(carton);
            carton.transform.SetParent(anchor, true);
            carton.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            SetCartonHeldPhysics(carton);
            completed?.Invoke(false);
            yield break;
        }

        // Storage owns the placement. Keep the stored carton safely static,
        // restore its original collider enabled states, and re-enable collision detection.
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = true;
        }

        if (originalCartonColliders != null)
        {
            for (int i = 0; i < originalCartonColliders.Length; i++)
                if (originalCartonColliders[i] != null)
                    originalCartonColliders[i].enabled =
                        originalColliderEnabled != null && i < originalColliderEnabled.Length && originalColliderEnabled[i];
        }

        originalCartonColliders = null;
        originalColliderEnabled = null;
        heldCarton = null;
        hasHeldCartonHalfDepth = false;
        heldCartonHalfDepth = 0.25f;
        completed?.Invoke(true);
    }

    private IEnumerator ReturnToHome()
    {
        if (!working || !hasHomePosition || agent == null || !agent.enabled || !agent.isOnNavMesh)
            yield break;

        if (Vector3.Distance(transform.position, homePosition) > 0.2f)
        {
            bool reachedHome = false;
            yield return MoveTo(homePosition, result => reachedHome = result);
            if (!reachedHome || Vector3.Distance(transform.position, homePosition) > 0.45f)
                yield break;
        }

        agent.isStopped = true;
        agent.ResetPath();
        agent.updateRotation = false;
        transform.rotation = homeRotation;
        if (workerController != null) workerController.SetMoving(false);
    }

    private IEnumerator ReturnHeldCartonToOriginal(ProductBox carton)
    {
        if (carton == null || heldCarton != carton)
            yield break;

        if (carton.IsOpen)
            carton.Close();

        bool reachedOriginal = false;
        Vector3 dropPosition = transform.position;
        Quaternion dropRotation = transform.rotation;

        if (agent != null && agent.enabled && agent.isOnNavMesh &&
            NavMesh.SamplePosition(originalWorldPosition, out NavMeshHit originalHit, 2f, agent.areaMask))
        {
            NavMeshPath path = new NavMeshPath();
            if (agent.CalculatePath(originalHit.position, path) &&
                path.status == NavMeshPathStatus.PathComplete)
            {
                yield return MoveTo(originalHit.position, result => reachedOriginal = result);
                if (reachedOriginal &&
                    Vector3.Distance(transform.position, originalWorldPosition) <= 0.65f)
                {
                    dropPosition = originalWorldPosition;
                    dropRotation = originalWorldRotation;
                }
                else
                {
                    reachedOriginal = false;
                }
            }
        }

        if (!reachedOriginal)
        {
            Vector3 ahead = transform.position + transform.forward * 1.1f;
            if (agent != null && agent.enabled && agent.isOnNavMesh &&
                NavMesh.SamplePosition(ahead, out NavMeshHit aheadHit, 2f, agent.areaMask))
            {
                dropPosition = aheadHit.position;
                dropRotation = transform.rotation;
            }
            else
            {
                dropPosition = transform.position;
                dropRotation = transform.rotation;
            }
        }

        carton.transform.SetParent(null, true);
        carton.transform.SetPositionAndRotation(dropPosition, dropRotation);

        // The worker's NavMesh position is at floor level, while a carton pivot
        // may be centred. Lift the carton so the bottom of its collider rests on
        // the actual floor instead of allowing half of it to sink below it.
        BoxCollider cartonBox = carton.GetComponent<BoxCollider>();
        if (cartonBox != null)
        {
            float pivotToBottom = carton.transform.position.y - cartonBox.bounds.min.y;
            Vector3 rayOrigin = dropPosition + Vector3.up * 2f;
            if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit floorHit, 5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                Vector3 groundedPosition = carton.transform.position;
                groundedPosition.y = floorHit.point.y + pivotToBottom + 0.01f;
                carton.transform.position = groundedPosition;
            }
        }

        RestoreCartonPhysics(carton);
        heldCarton = null;
        hasHeldCartonHalfDepth = false;
        heldCartonHalfDepth = 0.25f;

        yield return ReturnToHome();
    }

    private void RestoreCarton()
    {
        ProductBox carton = heldCarton;
        if (carton == null) return;

        // Emergency disable/dismissal: release at the worker's current position.
        // Never teleport a carried carton back to its old location.
        carton.transform.SetParent(null, true);
        RestoreCartonPhysics(carton);
        heldCarton = null;
        hasHeldCartonHalfDepth = false;
        heldCartonHalfDepth = 0.25f;
    }

    private void ReleaseReservation(ProductBox carton)
    {
        if (carton != null) reservedCartons.Remove(carton);
        if (reservedCarton == carton) reservedCarton = null;
    }

    private void OnDisable()
    {
        working = false;
        if (heldCarton != null)
            RestoreCarton();

        // A disabled worker must never leave its current carton locked for other workers.
        if (reservedCarton != null)
        {
            reservedCartons.Remove(reservedCarton);
            reservedCarton = null;
        }
        ProductBox[] staleReservations = new ProductBox[reservedCartons.Count];
        reservedCartons.CopyTo(staleReservations);
        foreach (ProductBox carton in staleReservations)
        {
            if (carton == null || carton.transform.IsChildOf(transform))
                reservedCartons.Remove(carton);
        }

        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
    }
}
