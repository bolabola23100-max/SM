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
        if (!CanAcceptData(data) || IsFull) return false;

        BoxCollider area = GetComponent<BoxCollider>();
        if (area == null || data.productPrefab == null) return false;

        Bounds localBounds = new Bounds(Vector3.zero, Vector3.one * 0.22f);
        bool foundBounds = false;
        Collider prefabCollider = data.productPrefab.GetComponentInChildren<Collider>();
        if (prefabCollider != null)
        {
            localBounds = new Bounds(data.productPrefab.transform.InverseTransformPoint(prefabCollider.bounds.center), prefabCollider.bounds.size);
            foundBounds = true;
        }
        if (!foundBounds)
        {
            Renderer prefabRenderer = data.productPrefab.GetComponentInChildren<Renderer>();
            if (prefabRenderer != null)
            {
                Vector3 localCenter = data.productPrefab.transform.InverseTransformPoint(
                    prefabRenderer.transform.TransformPoint(prefabRenderer.localBounds.center));
                localBounds = new Bounds(localCenter, prefabRenderer.bounds.size);
                foundBounds = true;
            }
        }

        Vector3 extents = Vector3.Max(localBounds.extents, Vector3.one * 0.04f);
        Bounds zoneBounds = area.bounds;
        float stepX = Mathf.Max(0.12f, extents.x * 2f + 0.025f);
        float stepZ = Mathf.Max(0.12f, extents.z * 2f + 0.025f);
        float minX = zoneBounds.min.x + extents.x;
        float maxX = zoneBounds.max.x - extents.x;
        float minZ = zoneBounds.min.z + extents.z;
        float maxZ = zoneBounds.max.z - extents.z;

        if (minX > maxX || minZ > maxZ) return false;

        int columns = Mathf.Max(1, Mathf.FloorToInt((maxX - minX) / stepX) + 1);
        int rows = Mathf.Max(1, Mathf.FloorToInt((maxZ - minZ) / stepZ) + 1);
        int startIndex = Mathf.Max(0, ProductCount);

        for (int offset = 0; offset < columns * rows; offset++)
        {
            int index = (startIndex + offset) % (columns * rows);
            int column = index % columns;
            int row = index / columns;
            Vector3 candidate = new Vector3(minX + column * stepX, zoneBounds.center.y, minZ + row * stepZ);
            Collider[] overlaps = Physics.OverlapBox(candidate, extents * 0.92f, transform.rotation,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            bool blocked = false;
            for (int i = 0; i < overlaps.Length; i++)
            {
                Collider overlap = overlaps[i];
                if (overlap == null || overlap == area) continue;
                if (overlap.GetComponentInParent<ProductItem>() == null) continue;
                blocked = true;
                break;
            }

            if (!blocked)
            {
                position = candidate - data.productPrefab.transform.TransformVector(localBounds.center);
                position.y += zoneBounds.min.y + extents.y - zoneBounds.center.y;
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
