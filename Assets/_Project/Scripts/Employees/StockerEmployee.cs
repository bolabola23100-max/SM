using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(EmployeeAgent))]
public class StockerEmployee : MonoBehaviour
{
    [Header("Work")]
    [SerializeField, Min(0.1f)] private float secondsPerProduct = 0.35f;
    [SerializeField, Min(0.1f)] private float idleRetryDelay = 2f;
    [SerializeField] private bool useWarehouseWhenStoreIsFull = true;

    private EmployeeAgent employee;
    private bool working;
    private ProductBox assignedBox;
    private readonly Dictionary<ProductBox, float> retryAfter = new Dictionary<ProductBox, float>();

    private void Awake() { employee = GetComponent<EmployeeAgent>(); }

    private void Update()
    {
        if (working || (employee != null && employee.IsMovingToWorkPoint)) return;
        StartCoroutine(FindAndStock());
    }

    private IEnumerator FindAndStock()
    {
        working = true;
        if (employee == null || !employee.IsNavigationReady)
        {
            yield return new WaitForSeconds(idleRetryDelay);
            working = false;
            yield break;
        }
        assignedBox = FindGroundCarton();
        if (assignedBox == null)
        {
            yield return new WaitForSeconds(idleRetryDelay);
            working = false;
            yield break;
        }

        yield return employee.MoveTo(assignedBox.transform.position);
        if (assignedBox == null || !IsAvailableGroundCarton(assignedBox) ||
            !employee.IsPositionAllowed(assignedBox.transform.position) ||
            Vector3.Distance(transform.position, assignedBox.transform.position) > 2f)
        {
            assignedBox = null;
            working = false;
            yield break;
        }

        Rigidbody boxBody = assignedBox.GetComponent<Rigidbody>();
        if (boxBody != null) { boxBody.isKinematic = true; boxBody.useGravity = false; }
        GameObject cartonObject = assignedBox.gameObject;
        employee.SetCarrying(cartonObject);

        if (!assignedBox.IsOpen && !assignedBox.Open())
        {
            employee.ReleaseCarried(cartonObject);
            MarkCartonForRetry(assignedBox);
            RestoreCartonToGround(cartonObject);
            assignedBox = null;
            working = false;
            yield break;
        }

        ShelfZone currentShelf = null;

        while (assignedBox != null && !assignedBox.IsEmpty)
        {
            ShelfZone destination = FindAvailableProductShelf(assignedBox.Data);
            if (destination == null)
            {
                employee.ReleaseCarried(cartonObject);
                if (TryStoreInWarehouse(assignedBox)) assignedBox = null;
                else { MarkCartonForRetry(assignedBox); RestoreCartonToGround(cartonObject); }
                break;
            }

            // Always approach the shelf from its configured front standing point.
            if (currentShelf != destination)
            {
                Vector3 frontPosition = destination.CustomerStandPosition;
                Vector3 faceDirection = destination.transform.position - frontPosition;
                faceDirection.y = 0f;
                Quaternion faceRotation = faceDirection.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(faceDirection.normalized)
                    : destination.transform.rotation;

                if (!employee.IsPositionAllowed(frontPosition))
                {
                    MarkCartonForRetry(assignedBox);
                    employee.ReleaseCarried(cartonObject);
                    RestoreCartonToGround(cartonObject);
                    assignedBox = null;
                    break;
                }

                yield return employee.MoveToWorkPoint(frontPosition, faceRotation);

                if (Vector3.Distance(transform.position, frontPosition) > 1.25f)
                {
                    MarkCartonForRetry(assignedBox);
                    employee.ReleaseCarried(cartonObject);
                    RestoreCartonToGround(cartonObject);
                    assignedBox = null;
                    break;
                }

                currentShelf = destination;
            }

            GameObject productObject = assignedBox.TakeOne(employee.HandPoint.position, assignedBox.Data.productPrefab.transform.rotation);
            if (productObject == null) break;

            Vector3 placePosition;
            Quaternion placeRotation;
            if (!destination.TryGetNextProductPlacement(assignedBox.Data, productObject.transform, 0f,
                    out placePosition, out placeRotation) ||
                !employee.IsPositionAllowed(placePosition))
            {
                assignedBox.GiveBack(productObject);
                employee.ReleaseCarried(cartonObject);
                if (TryStoreInWarehouse(assignedBox)) assignedBox = null;
                else { MarkCartonForRetry(assignedBox); RestoreCartonToGround(cartonObject); }
                break;
            }

            employee.ReleaseCarried(productObject);
            productObject.transform.SetPositionAndRotation(placePosition, placeRotation);

            Rigidbody[] bodies = productObject.GetComponentsInChildren<Rigidbody>(true);
            foreach (Rigidbody body in bodies)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.isKinematic = true;
                body.useGravity = false;
            }

            if (!destination.RegisterProduct(productObject.transform))
            {
                assignedBox.GiveBack(productObject);
                yield return new WaitForSeconds(0.2f);
                continue;
            }
            yield return new WaitForSeconds(secondsPerProduct);
        }

        if (assignedBox != null && assignedBox.IsEmpty)
        {
            employee.ReleaseCarried(cartonObject);
            Destroy(cartonObject);
            assignedBox = null;
        }

        yield return new WaitForSeconds(0.4f);
        working = false;
    }

    private ProductBox FindGroundCarton()
    {
        ProductBox[] boxes = FindObjectsByType<ProductBox>(FindObjectsSortMode.None);
        ProductBox best = null;
        float bestDistance = float.MaxValue;
        foreach (ProductBox box in boxes)
        {
            if (box == null || !IsAvailableGroundCarton(box) || !employee.IsPositionAllowed(box.transform.position)) continue;
            if (retryAfter.TryGetValue(box, out float retryTime) && Time.time < retryTime) continue;
            retryAfter.Remove(box);
            float distance = Vector3.Distance(transform.position, box.transform.position);
            if (distance < bestDistance) { best = box; bestDistance = distance; }
        }
        return best;
    }

    private bool IsAvailableGroundCarton(ProductBox box)
    {
        if (box == null || box.IsEmpty || box.Data == null) return false;
        if (box.GetComponentInParent<StorageCartonZone>() != null) return false;
        if (employee != null && box.transform.IsChildOf(employee.HandPoint)) return false;
        Rigidbody body = box.GetComponent<Rigidbody>();
        return body == null || !body.isKinematic;
    }

    private ShelfZone FindAvailableProductShelf(ProductData data)
    {
        ShelfZone[] zones = FindObjectsByType<ShelfZone>(FindObjectsSortMode.None);
        ShelfZone best = null;
        float bestDistance = float.MaxValue;
        foreach (ShelfZone zone in zones)
        {
            if (zone == null || zone.ZoneCategory != ShelfZoneCategory.ProductShelf ||
                zone.IsFull || !zone.CanAcceptData(data) ||
                !employee.IsPositionAllowed(zone.CustomerStandPosition)) continue;
            float distance = Vector3.Distance(transform.position, zone.CustomerStandPosition);
            if (distance < bestDistance) { best = zone; bestDistance = distance; }
        }
        return best;
    }

    private bool TryStoreInWarehouse(ProductBox box)
    {
        if (!useWarehouseWhenStoreIsFull || box == null) return false;
        ExpansionManager expansion = FindFirstObjectByType<ExpansionManager>();
        if (expansion == null || !expansion.StorageUnlocked || !expansion.IsStorageDoorOpen) return false;

        StorageCartonZone[] zones = FindObjectsByType<StorageCartonZone>(FindObjectsSortMode.None);
        for (int i = 0; i < zones.Length; i++)
            if (zones[i] != null && employee.IsPositionAllowed(zones[i].transform.position) && zones[i].TryStore(box))
                return true;
        return false;
    }

    private void MarkCartonForRetry(ProductBox box)
    {
        if (box != null) retryAfter[box] = Time.time + 15f;
    }

    private void RestoreCartonToGround(GameObject carton)
    {
        if (carton == null) return;
        carton.transform.SetParent(null, true);
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null) { body.isKinematic = false; body.useGravity = true; }
    }
}