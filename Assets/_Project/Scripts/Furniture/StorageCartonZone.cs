using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stores complete ProductBox cartons on a warehouse shelf.
/// Add this component to the storage shelf and assign a BoxCollider trigger
/// covering the usable carton-storage surface.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class StorageCartonZone : MonoBehaviour
{
    [SerializeField] private BoxCollider storageArea;
    [SerializeField, Min(1)] private int maxCartons = 12;
    [SerializeField, Min(0f)] private float spacing = 0.04f;
    [SerializeField] private bool alignCartonsToShelf = true;

    private readonly List<ProductBox> storedCartons = new List<ProductBox>();

    public int CartonCount
    {
        get
        {
            Cleanup();
            return storedCartons.Count;
        }
    }

    private void Reset()
    {
        storageArea = GetComponent<BoxCollider>();
        if (storageArea != null)
            storageArea.isTrigger = true;
    }

    private void Awake()
    {
        if (storageArea == null)
            storageArea = GetComponent<BoxCollider>();
        if (storageArea != null)
            storageArea.isTrigger = true;
    }

    public bool CanStore(ProductBox carton)
    {
        if (carton == null || storageArea == null)
            return false;

        Cleanup();
        if (storedCartons.Count >= maxCartons)
            return false;

        Vector3 cartonSize = GetCartonLocalSize(carton);
        Vector3 areaSize = storageArea.size;
        int columns = Mathf.Max(1, Mathf.FloorToInt((areaSize.x + spacing) / (cartonSize.x + spacing)));
        int rows = Mathf.Max(1, Mathf.FloorToInt((areaSize.z + spacing) / (cartonSize.z + spacing)));
        return storedCartons.Count < columns * rows &&
               cartonSize.x <= areaSize.x && cartonSize.z <= areaSize.z;
    }

    public bool TryStore(ProductBox carton)
    {
        if (!CanStore(carton))
            return false;

        Vector3 cartonSize = GetCartonLocalSize(carton);
        Vector3 areaSize = storageArea.size;
        int columns = Mathf.Max(1, Mathf.FloorToInt((areaSize.x + spacing) / (cartonSize.x + spacing)));
        int index = storedCartons.Count;
        int column = index % columns;
        int row = index / columns;

        float localX = storageArea.center.x - areaSize.x * 0.5f
            + cartonSize.x * 0.5f + column * (cartonSize.x + spacing);
        float localZ = storageArea.center.z - areaSize.z * 0.5f
            + cartonSize.z * 0.5f + row * (cartonSize.z + spacing);
        float localY = storageArea.center.y + storageArea.size.y * 0.5f + cartonSize.y * 0.5f;

        carton.transform.SetParent(transform, false);
        carton.transform.localPosition = new Vector3(localX, localY, localZ);
        if (alignCartonsToShelf)
            carton.transform.localRotation = Quaternion.identity;

        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
        }

        storedCartons.Add(carton);
        return true;
    }

    private Vector3 GetCartonLocalSize(ProductBox carton)
    {
        BoxCollider box = carton.GetComponent<BoxCollider>();
        if (box == null)
            return Vector3.one * 0.25f;

        Vector3 scale = box.transform.lossyScale;
        Vector3 size = Vector3.Scale(box.size,
            new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));

        if (alignCartonsToShelf)
        {
            // The carton is aligned with the storage shelf, so its local X/Z footprint
            // is the same footprint used when calculating the storage grid.
            return size;
        }

        return size;
    }

    private void Cleanup()
    {
        storedCartons.RemoveAll(carton => carton == null);
    }
}
