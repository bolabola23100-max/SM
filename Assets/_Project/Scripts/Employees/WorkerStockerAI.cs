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

    private NavMeshAgent agent;
    private WorkerController workerController;
    private bool working;
    private readonly Dictionary<ProductBox, float> retryAfter = new Dictionary<ProductBox, float>();
    private static readonly HashSet<ProductBox> reservedCartons = new HashSet<ProductBox>();

    public void Configure(WorkerController controller) { workerController = controller; }

    public void BeginWork()
    {
        if (working) return;
        working = true;
        agent = GetComponent<NavMeshAgent>();
        if (workerController == null) workerController = GetComponent<WorkerController>();
        StartCoroutine(WorkLoop());
    }

    private IEnumerator WorkLoop()
    {
        while (working)
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            ProductBox carton = FindGroundCarton();
            if (carton == null)
            {
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            reservedCartons.Add(carton);
            Vector3 originalPosition = carton.transform.position;
            if (!NavMesh.SamplePosition(originalPosition, out NavMeshHit cartonHit, 2f, agent.areaMask))
            {
                reservedCartons.Remove(carton);
                retryAfter[carton] = Time.time + 10f;
                yield return new WaitForSeconds(retryDelay);
                continue;
            }

            yield return MoveTo(cartonHit.position);
            if (!working || carton == null || Vector3.Distance(transform.position, carton.transform.position) > interactionDistance)
            {
                reservedCartons.Remove(carton);
                if (carton != null) retryAfter[carton] = Time.time + 10f;
                continue;
            }

            Transform hand = workerController != null ? workerController.HandPoint : transform;
            Rigidbody boxBody = carton.GetComponent<Rigidbody>();
            if (boxBody != null)
            {
                boxBody.linearVelocity = Vector3.zero;
                boxBody.angularVelocity = Vector3.zero;
                boxBody.isKinematic = true;
                boxBody.useGravity = false;
            }
            carton.transform.SetParent(hand, false);
            carton.transform.localPosition = Vector3.zero;
            carton.transform.localRotation = Quaternion.identity;

            if (!carton.IsOpen && !carton.Open())
            {
                RestoreCarton(carton, originalPosition);
                reservedCartons.Remove(carton);
                retryAfter[carton] = Time.time + 10f;
                continue;
            }

            bool storedInWarehouse = false;
            while (working && carton != null && !carton.IsEmpty)
            {
                ShelfZone shelf = FindAvailableShelf(carton.Data);
                if (shelf == null)
                {
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                if (!NavMesh.SamplePosition(shelf.transform.position, out NavMeshHit shelfHit, 2.5f, agent.areaMask))
                {
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                yield return MoveTo(shelfHit.position);
                if (!working || carton == null) break;
                if (Vector3.Distance(transform.position, shelfHit.position) > interactionDistance + 0.5f)
                {
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                if (!shelf.TryGetEmployeeStockingPosition(carton.Data, out Vector3 placePosition))
                {
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }

                GameObject productObject = carton.TakeOne(hand.position, carton.transform.rotation);
                if (productObject == null) break;
                productObject.transform.SetPositionAndRotation(placePosition, shelf.transform.rotation);
                productObject.transform.SetParent(null, true);

                Rigidbody[] bodies = productObject.GetComponentsInChildren<Rigidbody>(true);
                foreach (Rigidbody body in bodies)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.isKinematic = true;
                    body.useGravity = false;
                }

                if (!shelf.RegisterProduct(productObject.transform))
                {
                    carton.GiveBack(productObject);
                    storedInWarehouse = TryStoreInWarehouse(carton);
                    break;
                }
                yield return new WaitForSeconds(secondsPerProduct);
            }

            if (carton != null && carton.IsEmpty)
                Destroy(carton.gameObject);
            else if (carton != null && !storedInWarehouse)
            {
                RestoreCarton(carton, originalPosition);
                retryAfter[carton] = Time.time + 15f;
            }
            reservedCartons.Remove(carton);
            yield return new WaitForSeconds(0.35f);
        }
    }

    private IEnumerator MoveTo(Vector3 destination)
    {
        if (agent == null || !agent.enabled || !agent.isOnNavMesh) yield break;
        NavMeshPath path = new NavMeshPath();
        if (!agent.CalculatePath(destination, path) || path.status != NavMeshPathStatus.PathComplete) yield break;

        agent.isStopped = false;
        if (!agent.SetPath(path)) yield break;
        float timer = 0f;
        while (working && agent != null && agent.enabled && agent.isOnNavMesh &&
               (agent.pathPending || agent.remainingDistance > Mathf.Max(agent.stoppingDistance + 0.1f, 0.35f)))
        {
            if (!agent.pathPending && agent.pathStatus != NavMeshPathStatus.PathComplete) break;
            if (workerController != null) workerController.SetMoving(agent.velocity.sqrMagnitude > 0.01f);
            timer += Time.deltaTime;
            if (timer > 45f) break;
            yield return null;
        }
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
        if (workerController != null) workerController.SetMoving(false);
    }

    private ProductBox FindGroundCarton()
    {
        ProductBox[] boxes = FindObjectsByType<ProductBox>(FindObjectsSortMode.None);
        ProductBox best = null;
        float bestDistance = float.MaxValue;
        foreach (ProductBox box in boxes)
        {
            if (box == null || box.IsEmpty || box.Data == null || box.GetComponentInParent<StorageCartonZone>() != null ||
                reservedCartons.Contains(box))
                continue;
            if (workerController != null && box.transform.IsChildOf(workerController.HandPoint)) continue;
            Rigidbody body = box.GetComponent<Rigidbody>();
            if (body != null && body.isKinematic) continue;
            if (retryAfter.TryGetValue(box, out float retryTime) && Time.time < retryTime) continue;
            float distance = (box.transform.position - transform.position).sqrMagnitude;
            if (distance < bestDistance) { best = box; bestDistance = distance; }
        }
        return best;
    }

    private ShelfZone FindAvailableShelf(ProductData data)
    {
        ShelfZone[] shelves = FindObjectsByType<ShelfZone>(FindObjectsSortMode.None);
        ShelfZone best = null;
        float bestDistance = float.MaxValue;
        foreach (ShelfZone shelf in shelves)
        {
            if (shelf == null || shelf.ZoneCategory != ShelfZoneCategory.ProductShelf ||
                shelf.IsFull || !shelf.CanAcceptData(data)) continue;
            if (!shelf.TryGetEmployeeStockingPosition(data, out Vector3 ignored)) continue;
            float distance = (shelf.transform.position - transform.position).sqrMagnitude;
            if (distance < bestDistance) { best = shelf; bestDistance = distance; }
        }
        return best;
    }

    private bool TryStoreInWarehouse(ProductBox carton)
    {
        if (!useWarehouseWhenStoreIsFull || carton == null) return false;
        ExpansionManager expansion = FindFirstObjectByType<ExpansionManager>();
        if (expansion == null || !expansion.StorageUnlocked || !expansion.IsStorageDoorOpen) return false;
        StorageCartonZone[] zones = FindObjectsByType<StorageCartonZone>(FindObjectsSortMode.None);
        foreach (StorageCartonZone zone in zones)
        {
            if (zone == null || !zone.CanStore(carton)) continue;
            agent.isStopped = true;
            carton.transform.SetParent(null, true);
            return zone.TryStore(carton);
        }
        return false;
    }

    private void RestoreCarton(ProductBox carton, Vector3 originalPosition)
    {
        if (carton == null) return;
        carton.transform.SetParent(null, true);
        carton.transform.position = originalPosition;
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.isKinematic = false;
            body.useGravity = true;
        }
    }

    private void OnDisable()
    {
        working = false;
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.ResetPath();
        }
    }
}
