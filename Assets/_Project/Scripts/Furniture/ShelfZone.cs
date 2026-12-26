using System;
using System.Collections.Generic;
using UnityEngine;

public enum ShelfZoneCategory
{
    ProductShelf,
    StorageShelf
}

/// <summary>
/// Tracks which boxed products are inside one shelf's ProductZone trigger.
/// Attach this component to the same GameObject as the trigger BoxCollider.
/// </summary>
[RequireComponent(typeof(BoxCollider))]
public class ShelfZone : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private string productTag = "Product";

    [Header("Zone Category")]
    [Tooltip("Choose Storage Shelf for warehouse racks. Storage shelves do not accept individual stocked products.")]
    [SerializeField] private ShelfZoneCategory shelfZoneCategory = ShelfZoneCategory.ProductShelf;
    [SerializeField] private ProductCategory acceptedCategory = ProductCategory.Shelf;
    public ShelfZoneCategory ZoneCategory => shelfZoneCategory;
    public ProductCategory AcceptedCategory => acceptedCategory;

    [Header("Customer Shopping Access")]
    [Tooltip("Turn this off for warehouse/storage shelves. Customers will never choose products from this shelf.")]
    [SerializeField] private bool customerAccessible = true;
    [Tooltip("Empty transform placed on the floor in front of this shelf. If empty, a point is calculated in front of the ShelfZone.")]
    [SerializeField] private Transform customerStandPoint;
    [SerializeField, Min(0.2f)] private float automaticStandDistance = 0.85f;

    public bool CustomerAccessible => shelfZoneCategory == ShelfZoneCategory.ProductShelf && customerAccessible;
    public Vector3 CustomerStandPosition => customerStandPoint != null
        ? customerStandPoint.position
        : transform.position + transform.forward * automaticStandDistance;

    public bool IsCustomerAtStandPoint(Vector3 customerPosition, float tolerance = 0.75f)
    {
        Vector3 a = new Vector3(customerPosition.x, 0f, customerPosition.z);
        Vector3 b = new Vector3(CustomerStandPosition.x, 0f, CustomerStandPosition.z);
        return Vector3.Distance(a, b) <= tolerance;
    }

    [Header("Optional Limit")]
    [Min(0)]
    [SerializeField] private int maxProducts = 0; // 0 = unlimited

    // HashSet provides fast membership checks; this list preserves stocking order.
    private readonly HashSet<Transform> products = new HashSet<Transform>();
    private readonly List<Transform> productOrder = new List<Transform>();
    private float cleanupTimer;
    [SerializeField, Min(0.25f)] private float cleanupInterval = 1f;

    public int ProductCount => products.Count;
    public ProductData StoredProductData => GetStoredProductData();
    public int MaxProducts => maxProducts;
    public bool IsFull => maxProducts > 0 && products.Count >= maxProducts;
    public IReadOnlyCollection<Transform> Products => productOrder;

    /// <summary>Returns the most recently stocked product in this shelf zone.</summary>
    public Transform GetLastRegisteredProduct()
    {
        for (int i = productOrder.Count - 1; i >= 0; i--)
        {
            Transform product = productOrder[i];
            if (product == null)
            {
                productOrder.RemoveAt(i);
                continue;
            }

            if (products.Contains(product))
                return product;
        }

        return null;
    }

    public event Action<ShelfZone, Transform> ProductEntered;
    public event Action<ShelfZone, Transform> ProductExited;

    private void Reset()
    {
        BoxCollider trigger = GetComponent<BoxCollider>();
        trigger.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        Transform product = FindProductRoot(other.transform);
        if (product == null || !CanAccept(product))
            return;

        if (products.Add(product))
        {
            productOrder.Add(product);
            ProductEntered?.Invoke(this, product);
        }
    }

    private void OnTriggerExit(Collider other)
    {
        Transform product = FindProductRoot(other.transform);
        if (product == null)
            return;

        if (products.Remove(product))
        {
            productOrder.Remove(product);
            ProductExited?.Invoke(this, product);
        }
    }

    private Transform FindProductRoot(Transform target)
    {
        Transform current = target;

        while (current != null)
        {
            if (current.CompareTag(productTag))
                return current;

            current = current.parent;
        }

        return null;
    }

    /// <summary>Removes destroyed or disabled product references from the tracked list.</summary>
    private void LateUpdate()
    {
        cleanupTimer += Time.deltaTime;
        if (cleanupTimer < cleanupInterval) return;
        cleanupTimer = 0f;
        products.RemoveWhere(product => product == null);
        productOrder.RemoveAll(product => product == null || !products.Contains(product));
    }

    public bool ContainsProduct(Transform product)
    {
        return product != null && products.Contains(product);
    }

    /// <summary>Registers a product placed by the player's stocking interaction.</summary>
    public bool RegisterProduct(Transform product)
    {
        if (product == null || IsFull || !CanAccept(product))
            return false;

        if (products.Add(product))
        {
            productOrder.Add(product);
            ProductEntered?.Invoke(this, product);
        }

        return true;
    }

    public void UnregisterProduct(Transform product)
    {
        if (product != null && products.Remove(product))
        {
            productOrder.Remove(product);
            ProductExited?.Invoke(this, product);
        }
    }

    public bool CanAcceptData(ProductData data)
    {
        if (shelfZoneCategory == ShelfZoneCategory.StorageShelf || data == null || data.category != acceptedCategory)
            return false;

        ProductData storedData = GetStoredProductData();
        return storedData == null || storedData == data;
    }

    private ProductData GetStoredProductData()
    {
        foreach (Transform existing in products)
        {
            if (existing == null) continue;
            ProductItem item = existing.GetComponent<ProductItem>();
            if (item != null && item.Data != null)
                return item.Data;
        }
        return null;
    }

    private bool CanAccept(Transform product)
    {
        ProductItem item = product.GetComponent<ProductItem>();
        return item != null && CanAcceptData(item.Data);
    }

    /// <summary>
    /// Finds a free position inside this product shelf trigger for an employee-stocked item.
    /// Products are checked against existing colliders so staff do not stack them on top of each other.
    /// </summary>
    public bool TryGetEmployeeStockingPosition(ProductData data, out Vector3 position)
    {
        position = Vector3.zero;
        if (!CanAcceptData(data) || IsFull || data.productPrefab == null)
            return false;

        BoxCollider area = GetComponent<BoxCollider>();
        if (area == null)
            return false;

        // Build the product bounds in the prefab ROOT'S LOCAL SPACE.
        // Renderer.bounds is a world-space AABB and is unreliable for prefab assets;
        // using it here can produce oversized/incorrect bounds and reject every slot.
        Quaternion configuredRotation = Quaternion.Euler(data.rotation);
        Bounds prefabBounds = new Bounds(Vector3.zero, Vector3.one * 0.12f);
        bool hasBounds = false;
        Renderer[] renderers = data.productPrefab.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer item in renderers)
        {
            if (item == null)
                continue;

            Bounds localBounds = item.localBounds;
            Matrix4x4 rendererToRoot = data.productPrefab.transform.worldToLocalMatrix *
                                      item.transform.localToWorldMatrix;

            for (int cornerIndex = 0; cornerIndex < 8; cornerIndex++)
            {
                Vector3 corner = localBounds.center + Vector3.Scale(localBounds.extents,
                    new Vector3(
                        (cornerIndex & 1) == 0 ? -1f : 1f,
                        (cornerIndex & 2) == 0 ? -1f : 1f,
                        (cornerIndex & 4) == 0 ? -1f : 1f));

                Vector3 rootLocalCorner = rendererToRoot.MultiplyPoint3x4(corner);
                Vector3 rotatedCorner = configuredRotation * rootLocalCorner;

                if (!hasBounds)
                {
                    prefabBounds = new Bounds(rotatedCorner, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    prefabBounds.Encapsulate(rotatedCorner);
                }
            }
        }

        Vector3 productHalfSize = Vector3.Max(prefabBounds.extents, Vector3.one * 0.025f);
        Vector3 zoneSize = area.size;
        Vector3 zoneCenter = area.center;

        // Convert product dimensions to the shelf zone's local coordinate space.
        Vector3 scaledHalfSize = Vector3.Scale(productHalfSize,
            new Vector3(
                Mathf.Abs(data.productPrefab.transform.localScale.x),
                Mathf.Abs(data.productPrefab.transform.localScale.y),
                Mathf.Abs(data.productPrefab.transform.localScale.z)));

        if (scaledHalfSize.x * 2f > zoneSize.x ||
            scaledHalfSize.y * 2f > zoneSize.y ||
            scaledHalfSize.z * 2f > zoneSize.z)
            return false;

        int columns = Mathf.Max(1, data.columns);
        int rows = Mathf.Max(1, data.rows);
        int layers = Mathf.Max(1, data.layers);
        int capacity = columns * rows * layers;
        int startIndex = Mathf.Max(0, ProductCount);
        if (startIndex >= capacity)
            return false;

        float minX = zoneCenter.x - zoneSize.x * 0.5f + scaledHalfSize.x;
        float maxX = zoneCenter.x + zoneSize.x * 0.5f - scaledHalfSize.x;
        float minZ = zoneCenter.z - zoneSize.z * 0.5f + scaledHalfSize.z;
        float maxZ = zoneCenter.z + zoneSize.z * 0.5f - scaledHalfSize.z;
        float baseY = zoneCenter.y - zoneSize.y * 0.5f + scaledHalfSize.y;

        for (int index = startIndex; index < capacity; index++)
        {
            int col = index % columns;
            int row = (index / columns) % rows;
            int layer = index / (columns * rows);

            Vector3 localCandidate = new Vector3(
                columns == 1 ? (minX + maxX) * 0.5f : Mathf.Lerp(minX, maxX, (float)col / (columns - 1)),
                baseY + layer * (scaledHalfSize.y * 2f + 0.015f),
                rows == 1 ? (minZ + maxZ) * 0.5f : Mathf.Lerp(minZ, maxZ, (float)row / (rows - 1)));

            Vector3 worldCandidate = transform.TransformPoint(localCandidate);
            Vector3 worldHalfSize = Vector3.Scale(scaledHalfSize,
                new Vector3(Mathf.Abs(transform.lossyScale.x),
                            Mathf.Abs(transform.lossyScale.y),
                            Mathf.Abs(transform.lossyScale.z)));

            Collider[] overlaps = Physics.OverlapBox(worldCandidate, worldHalfSize * 0.88f,
                transform.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            bool blocked = false;
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (overlap == null || overlap == area)
                    continue;

                ProductItem existing = overlap.GetComponentInParent<ProductItem>();
                if (existing != null)
                {
                    blocked = true;
                    break;
                }
            }

            if (!blocked)
            {
                Vector3 localCenterOffset = configuredRotation * prefabBounds.center;
                position = worldCandidate - transform.TransformVector(localCenterOffset) +
                           transform.TransformVector(data.offset);
                return true;
            }
        }

        return false;
    }

    public void SetMaxProducts(int amount)
    {
        maxProducts = Mathf.Max(0, amount);
    }
}
