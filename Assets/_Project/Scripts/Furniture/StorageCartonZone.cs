using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Places complete ProductBox cartons on a storage shelf.
/// Auto mode derives the grid from each carton size. Manual mode uses the
/// Inspector column/row/layer counts. Cartons larger than the shelf are accepted
/// and centered on the shelf instead of being rejected.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class StorageCartonZone : MonoBehaviour
{
    [Header("Shelf Area")]
    [SerializeField] private BoxCollider storageArea;
    [SerializeField, Min(0f)] private float spacing = 0.04f;

    [Header("Arrangement")]
    [SerializeField] private bool autoArrange = true;
    [SerializeField, Min(1)] private int cartonsAlongLength = 3;
    [SerializeField, Min(1)] private int cartonsAlongWidth = 2;
    [SerializeField, Min(1)] private int cartonsStackedVertically = 2;
    [Tooltip("Moves the cartons up or down relative to the shelf surface. Negative values move them down.")]
    [SerializeField] private float heightOffset = 0f;
    [SerializeField, Min(0f)] private float verticalSpacing = 0.02f;
    [SerializeField] private bool alignCartonsToShelf = true;

    private readonly List<ProductBox> storedCartons = new List<ProductBox>();

    public int CartonCount { get { Cleanup(); return storedCartons.Count; } }

    private void Reset()
    {
        storageArea = GetComponent<BoxCollider>();
        if (storageArea != null) storageArea.isTrigger = true;
    }

    private void Awake()
    {
        if (storageArea == null) storageArea = GetComponent<BoxCollider>();
        if (storageArea != null) storageArea.isTrigger = true;

        ProductBox[] existing = GetComponentsInChildren<ProductBox>(true);
        foreach (ProductBox carton in existing)
            if (carton != null && carton.transform != transform && !storedCartons.Contains(carton))
                storedCartons.Add(carton);
    }

    public bool CanStore(ProductBox carton)
    {
        Vector3 position;
        return TryFindPosition(carton, out position);
    }

    public bool TryStore(ProductBox carton)
    {
        Vector3 targetColliderCenter;
        int layer;
        if (!TryFindPosition(carton, out targetColliderCenter, out layer))
            return false;

        BoxCollider box = carton.GetComponent<BoxCollider>();
        if (box == null) return false;

        Vector3 worldScale = carton.transform.lossyScale;
        carton.transform.SetParent(transform, true);
        Vector3 parentScale = transform.lossyScale;
        carton.transform.localScale = new Vector3(
            SafeDivide(worldScale.x, parentScale.x),
            SafeDivide(worldScale.y, parentScale.y),
            SafeDivide(worldScale.z, parentScale.z));

        if (alignCartonsToShelf)
            carton.transform.localRotation = Quaternion.identity;

        Vector3 colliderCenterOffset = Vector3.Scale(box.center, carton.transform.localScale);
        carton.transform.localPosition = targetColliderCenter - colliderCenterOffset;

        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.isKinematic = true;
            body.useGravity = false;
        }

        if (!storedCartons.Contains(carton))
            storedCartons.Add(carton);

        return true;
    }

    private bool TryFindPosition(ProductBox carton, out Vector3 colliderCenter)
    {
        int ignoredLayer;
        return TryFindPosition(carton, out colliderCenter, out ignoredLayer);
    }

    private bool TryFindPosition(ProductBox carton, out Vector3 colliderCenter, out int layer)
    {
        colliderCenter = Vector3.zero;
        layer = 0;
        if (carton == null || storageArea == null) return false;

        Cleanup();
        BoxCollider box = carton.GetComponent<BoxCollider>();
        if (box == null) return false;

        Vector3 cartonSize = Vector3.Scale(box.size, new Vector3(
            Mathf.Abs(carton.transform.lossyScale.x),
            Mathf.Abs(carton.transform.lossyScale.y),
            Mathf.Abs(carton.transform.lossyScale.z)));

        Vector3 areaSize = storageArea.size;
        Vector3 areaCenter = storageArea.center;
        int existingCount = storedCartons.Contains(carton) ? storedCartons.IndexOf(carton) : storedCartons.Count;

        int columns;
        int rows;
        int layers;
        if (autoArrange)
        {
            // Auto mode fits as many cartons as possible using this carton's dimensions.
            columns = Mathf.Max(1, Mathf.FloorToInt((areaSize.x + spacing) / Mathf.Max(0.01f, cartonSize.x + spacing)));
            rows = Mathf.Max(1, Mathf.FloorToInt((areaSize.z + spacing) / Mathf.Max(0.01f, cartonSize.z + spacing)));
            layers = cartonsStackedVertically;
        }
        else
        {
            columns = cartonsAlongLength;
            rows = cartonsAlongWidth;
            layers = cartonsStackedVertically;
        }

        int perLayer = Mathf.Max(1, columns * rows);
        int capacity = perLayer * Mathf.Max(1, layers);
        if (existingCount >= capacity) return false;

        int slotColumn = existingCount % columns;
        int slotRow = (existingCount / columns) % rows;
        layer = existingCount / perLayer;

        float cellWidth = areaSize.x / columns;
        float cellDepth = areaSize.z / rows;
        float x = areaCenter.x - areaSize.x * 0.5f + cellWidth * (slotColumn + 0.5f);
        float z = areaCenter.z - areaSize.z * 0.5f + cellDepth * (slotRow + 0.5f);

        // A carton that is wider/deeper than the available shelf is still accepted:
        // it is centered on the shelf instead of failing the placement check.
        if (cartonSize.x > areaSize.x || cartonSize.z > areaSize.z)
        {
            x = areaCenter.x;
            z = areaCenter.z;
        }

        float shelfTop = areaCenter.y + areaSize.y * 0.5f;
        float y = shelfTop + heightOffset + cartonSize.y * 0.5f
                  + layer * (cartonSize.y + verticalSpacing);

        colliderCenter = new Vector3(x, y, z);
        return true;
    }

    private static float SafeDivide(float value, float divisor)
    {
        return Mathf.Abs(divisor) < 0.0001f ? value : value / divisor;
    }

    private void Cleanup()
    {
        storedCartons.RemoveAll(carton => carton == null);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        cartonsAlongLength = Mathf.Max(1, cartonsAlongLength);
        cartonsAlongWidth = Mathf.Max(1, cartonsAlongWidth);
        cartonsStackedVertically = Mathf.Max(1, cartonsStackedVertically);
        spacing = Mathf.Max(0f, spacing);
        verticalSpacing = Mathf.Max(0f, verticalSpacing);
    }
#endif
}
