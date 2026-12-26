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
    [SerializeField] private Vector3 cartonHandOffset = Vector3.zero;
    [SerializeField] private Vector3 cartonHandRotation = Vector3.zero;
    [SerializeField, Min(0.05f)] private float productPlaceDuration = 0.22f;
    [SerializeField, Min(0.1f)] private float movementTimeout = 45f;

    private NavMeshAgent agent;
    private WorkerController workerController;
    private bool working;
    private float nextIdleDiagnosticTime;
    private readonly Dictionary<ProductBox, float> retryAfter = new Dictionary<ProductBox, float>();
    private static readonly HashSet<ProductBox> reservedCartons = new HashSet<ProductBox>();

    private ProductBox heldCarton;
    private ProductBox reservedCarton;
    private Transform originalParent;
    private Vector3 originalLocalPosition;
    private Quaternion originalLocalRotation;
    private Vector3 originalLocalScale;
    private bool originalWasKinematic;
    private bool originalUseGravity;
    private bool originalDetectCollisions;

    public void Configure(WorkerController controller) { workerController = controller; }

    public void BeginWork()
    {
        if (working) return;
        working = true;
        agent = GetComponent<NavMeshAgent>();
        if (workerController == null) workerController = GetComponent<WorkerController>();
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

            if (!carton.IsOpen && !carton.Open())
            {
                Debug.LogWarning(
                    "[WorkerStockerAI] Could not open carton. Check ProductData, product prefab, and ProductBox Build On Awake. " +
                    "Data=" + (carton.Data != null ? carton.Data.productName : "NULL") +
                    ", Empty=" + carton.IsEmpty + ", Open=" + carton.IsOpen,
                    carton);
                RestoreCarton();
                ReleaseReservation(carton);
                retryAfter[carton] = Time.time + 5f;
                yield return new WaitForSeconds(0.2f);
                continue;
            }

            bool storedInWarehouse = false;
            while (working && carton != null && !carton.IsEmpty)
            {
                ShelfZone shelf = FindAvailableShelf(carton.Data);
                if (shelf == null)
                {
                    Debug.LogWarning("[WorkerStockerAI] No compatible shelf has a free ProductData slot for: " +
                        (carton.Data != null ? carton.Data.productName : "NULL") +
                        ". Checking warehouse availability.", this);
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                if (!NavMesh.SamplePosition(shelf.transform.position, out NavMeshHit shelfHit, 2.5f, agent.areaMask))
                {
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                bool reachedShelf = false;
                yield return MoveTo(shelfHit.position, result => reachedShelf = result);
                if (!working || carton == null) break;
                if (!reachedShelf || Vector3.Distance(transform.position, shelfHit.position) > interactionDistance + 0.5f)
                {
                    Debug.LogWarning("[WorkerStockerAI] Could not reach shelf: " + shelf.name +
                        ". Check that the shelf is reachable from the NavMesh.", shelf);
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                // Re-check capacity after the worker arrives; another worker may have filled the shelf.
                if (shelf == null || shelf.IsFull || !shelf.CanAcceptData(carton.Data) ||
                    !shelf.TryGetEmployeeStockingPosition(carton.Data, out Vector3 placePosition))
                {
                    Debug.LogWarning("[WorkerStockerAI] Shelf rejected placement for " +
                        (carton.Data != null ? carton.Data.productName : "NULL") +
                        ". Check ShelfZone accepted category, ProductData category, and free shelf space.", shelf);
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                Transform hand = GetHandPoint();
                GameObject productObject = carton.TakeOne(hand.position, hand.rotation);
                if (productObject == null)
                {
                    Debug.LogWarning("[WorkerStockerAI] ProductBox.TakeOne returned null. Carton was kept by the worker.", carton);
                    break;
                }

                Quaternion productRotation = shelf.transform.rotation * Quaternion.Euler(carton.Data.rotation);
                productObject.transform.SetPositionAndRotation(hand.position, productRotation);
                ProductItem spawnedItem = productObject.GetComponent<ProductItem>();
                if (spawnedItem == null) spawnedItem = productObject.AddComponent<ProductItem>();
                spawnedItem.SetData(carton.Data);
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

                if (shelf == null || !shelf.RegisterProduct(productObject.transform))
                {
                    if (carton != null) carton.GiveBack(productObject);
                    storedInWarehouse = TryStoreInWarehouse(carton);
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
                            RestoreCarton();
                            retryAfter[carton] = Time.time + 15f;
                        }
                    }
                    else
                    {
                        RestoreCarton();
                        retryAfter[carton] = Time.time + 15f;
                    }
                }
                else
                {
                    Debug.LogWarning("[WorkerStockerAI] No TrashBin found. Empty carton was returned instead of being deleted.", this);
                    RestoreCarton();
                    retryAfter[carton] = Time.time + 15f;
                }
            }
            else if (carton != null && !storedInWarehouse)
            {
                RestoreCarton();
                retryAfter[carton] = Time.time + 15f;
            }

            ReleaseReservation(carton);
            yield return new WaitForSeconds(0.35f);
        }
    }

    private bool PickUpCarton(ProductBox carton)
    {
        if (carton == null || heldCarton != null || reservedCarton != carton) return false;

        Transform hand = GetHandPoint();
        Rigidbody body = carton.GetComponent<Rigidbody>();

        originalParent = carton.transform.parent;
        originalLocalPosition = carton.transform.localPosition;
        originalLocalRotation = carton.transform.localRotation;
        originalLocalScale = carton.transform.localScale;

        if (body != null)
        {
            originalWasKinematic = body.isKinematic;
            originalUseGravity = body.useGravity;
            originalDetectCollisions = body.detectCollisions;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = false;
        }

        // Keep the carton at its original world size. SetParent(hand, false) inherited
        // the worker/hand scale and made the carton shrink or grow.
        // SetParent(..., true) preserves the carton world scale. Do not calculate
        // localScale from lossyScale: that can distort the carton under scaled hands.
        carton.transform.SetParent(hand, true);
        // Use a stable local hand pose so the carton follows the animated hand bone
        // on every frame instead of being left at the one-time pickup world position.
        carton.transform.localPosition = cartonHandOffset;
        carton.transform.localRotation = Quaternion.Euler(cartonHandRotation);

        heldCarton = carton;
        return true;
    }

    private Transform GetHandPoint()
    {
        if (workerController != null && workerController.HandPoint != null)
            return workerController.HandPoint;
        return transform;
    }

    private IEnumerator ThrowCartonIntoBin(ProductBox carton, TrashBin bin)
    {
        if (carton == null || bin == null) yield break;

        Transform hand = GetHandPoint();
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
        }

        heldCarton = null;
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

        if (carton != null)
            bin.Discard(carton);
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
                    bool hasPosition = shelf.TryGetEmployeeStockingPosition(box.Data, out Vector3 testPosition);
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

            if (!shelf.TryGetEmployeeStockingPosition(data, out Vector3 ignored))
                continue;

            float distance = (shelf.transform.position - transform.position).sqrMagnitude;
            if (distance < bestDistance)
            {
                best = shelf;
                bestDistance = distance;
            }
        }

        return best;
    }

    private bool CanStoreInWarehouse(ProductBox carton)
    {
        if (!useWarehouseWhenStoreIsFull || carton == null) return false;

        ExpansionManager expansion = FindFirstObjectByType<ExpansionManager>();
        if (expansion == null || !expansion.StorageUnlocked || !expansion.IsStorageDoorOpen)
            return false;

        StorageCartonZone[] zones = FindObjectsByType<StorageCartonZone>(FindObjectsSortMode.None);
        foreach (StorageCartonZone zone in zones)
            if (zone != null && zone.CanStore(carton))
                return true;

        return false;
    }

    private bool TryStoreInWarehouse(ProductBox carton)
    {
        if (!CanStoreInWarehouse(carton)) return false;

        StorageCartonZone[] zones = FindObjectsByType<StorageCartonZone>(FindObjectsSortMode.None);
        foreach (StorageCartonZone zone in zones)
        {
            if (zone == null || !zone.CanStore(carton)) continue;

            // Detach without changing world scale before handing it to the warehouse zone.
            carton.transform.SetParent(null, true);
            Rigidbody body = carton.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
                body.useGravity = false;
                body.detectCollisions = true;
            }

            if (zone.TryStore(carton))
            {
                heldCarton = null;
                return true;
            }

            // TryStore failed; put it back in the worker's hand so the normal restore path can run.
            Transform hand = GetHandPoint();
            // Reattach with worldPositionStays so the carton keeps its exact size.
            carton.transform.SetParent(hand, true);
            carton.transform.localPosition = cartonHandOffset;
            carton.transform.localRotation = Quaternion.Euler(cartonHandRotation);
        }

        return false;
    }

    private void RestoreCarton()
    {
        ProductBox carton = heldCarton;
        if (carton == null) return;

        carton.transform.SetParent(originalParent, false);
        carton.transform.localPosition = originalLocalPosition;
        carton.transform.localRotation = originalLocalRotation;
        carton.transform.localScale = originalLocalScale;

        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.isKinematic = originalWasKinematic;
            body.useGravity = originalUseGravity;
            body.detectCollisions = originalDetectCollisions;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        heldCarton = null;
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
