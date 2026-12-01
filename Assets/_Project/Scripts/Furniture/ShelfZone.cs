using System;
using System.Collections.Generic;
using UnityEngine;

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
    [SerializeField] private ProductCategory acceptedCategory = ProductCategory.Shelf;
    public ProductCategory AcceptedCategory => acceptedCategory;

    [Header("Customer Shopping Access")]
    [Tooltip("Turn this off for warehouse/storage shelves. Customers will never choose products from this shelf.")]
    [SerializeField] private bool customerAccessible = true;
    [Tooltip("Empty transform placed on the floor in front of this shelf. If empty, a point is calculated in front of the ShelfZone.")]
    [SerializeField] private Transform customerStandPoint;
    [SerializeField, Min(0.2f)] private float automaticStandDistance = 0.85f;

    public bool CustomerAccessible => customerAccessible;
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

    private readonly HashSet<Transform> products = new HashSet<Transform>();
    private float cleanupTimer;
    [SerializeField, Min(0.25f)] private float cleanupInterval = 1f;

    public int ProductCount => products.Count;
    public ProductData StoredProductData => GetStoredProductData();
    public int MaxProducts => maxProducts;
    public bool IsFull => maxProducts > 0 && products.Count >= maxProducts;
    public IReadOnlyCollection<Transform> Products => products;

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
            ProductEntered?.Invoke(this, product);
    }

    private void OnTriggerExit(Collider other)
    {
        Transform product = FindProductRoot(other.transform);
        if (product == null)
            return;

        if (products.Remove(product))
            ProductExited?.Invoke(this, product);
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
            ProductEntered?.Invoke(this, product);

        return true;
    }

    public void UnregisterProduct(Transform product)
    {
        if (product != null && products.Remove(product))
            ProductExited?.Invoke(this, product);
    }

    public bool CanAcceptData(ProductData data)
    {
        if (data == null || data.category != acceptedCategory)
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

    public void SetMaxProducts(int amount)
    {
        maxProducts = Mathf.Max(0, amount);
    }
}
