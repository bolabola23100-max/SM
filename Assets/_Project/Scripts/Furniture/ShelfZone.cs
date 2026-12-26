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
        if (!CanAcceptData(data) || IsFull || data.productPrefab == null) return false;

        BoxCollider area = GetComponent<BoxCollider>();
        if (area == null) return false;

        // Measure the prefab in the exact rotation configured in ProductData.
        Quaternion configuredRotation = Quaternion.Euler(data.rotation);
        Bounds prefabBounds = new Bounds(Vector3.zero, Vector3.one * 0.18f);
        bool hasBounds = false;
        Renderer[] renderers = data.productPrefab.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer item in renderers)
        {
            if (item == null) continue;
            Bounds b = item.bounds;
            Vector3 center = data.productPrefab.transform.InverseTransformPoint(b.center);
            Vector3 ext = b.extents;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = b.center + Vector3.Scale(ext, new Vector3(
                    (c & 1) == 0 ? -1f : 1f,
                    (c & 2) == 0 ? -1f : 1f,
                    (c & 4) == 0 ? -1f : 1f));
                Vector3 local = data.productPrefab.transform.InverseTransformPoint(corner);
                Vector3 rotated = configuredRotation * (local - center);
                if (!hasBounds) { prefabBounds = new Bounds(rotated, Vector3.zero); hasBounds = true; }
                else prefabBounds.Encapsulate(rotated);
            }
        }

        Vector3 localExtents = Vector3.Max(prefabBounds.extents, Vector3.one * 0.035f);
        Vector3 worldExtents = Vector3.Scale(localExtents, transform.lossyScale);
        Bounds zone = area.bounds;
        int columns = Mathf.Max(1, data.columns);
        int rows = Mathf.Max(1, data.rows);
        int layers = Mathf.Max(1, data.layers);
        int configuredCapacity = columns * rows * layers;
        int startIndex = Mathf.Max(0, ProductCount);
        if (startIndex >= configuredCapacity) return false;

        // Spread the configured grid evenly through the usable shelf volume.
        float minX = zone.min.x + worldExtents.x;
        float maxX = zone.max.x - worldExtents.x;
        float minZ = zone.min.z + worldExtents.z;
        float maxZ = zone.max.z - worldExtents.z;
        float minY = zone.min.y + worldExtents.y;
        float maxY = zone.max.y - worldExtents.y;
        if (minX > maxX || minZ > maxZ || minY > maxY) return false;

        for (int index = startIndex; index < configuredCapacity; index++)
        {
            int col = index % columns;
            int row = (index / columns) % rows;
            int layer = index / (columns * rows);
            Vector3 candidate = new Vector3(
                columns == 1 ? (minX + maxX) * 0.5f : Mathf.Lerp(minX, maxX, (float)col / (columns - 1)),
                layers == 1 ? (minY + maxY) * 0.5f : Mathf.Lerp(minY, maxY, (float)layer / (layers - 1)),
                rows == 1 ? (minZ + maxZ) * 0.5f : Mathf.Lerp(minZ, maxZ, (float)row / (rows - 1)));

            Collider[] overlaps = Physics.OverlapBox(candidate, worldExtents * 0.88f,
                transform.rotation, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (overlap == null || overlap == area) continue;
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
                position = candidate - transform.TransformVector(localCenterOffset) +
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
