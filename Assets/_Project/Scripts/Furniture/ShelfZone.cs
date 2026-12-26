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

    // All ProductZones under one shelf unit read the same stocking point
    // from the ShelfStockingPoint component on their common shelf root.
    public Vector3 EmployeeStockingPosition
    {
        get
        {
            ShelfStockingPoint sharedPoint = GetComponentInParent<ShelfStockingPoint>();
            return sharedPoint != null && sharedPoint.StandingPoint != null
                ? sharedPoint.StandingPoint.position
                : CustomerStandPosition;
        }
    }

    public Quaternion EmployeeStockingRotation
    {
        get
        {
            ShelfStockingPoint sharedPoint = GetComponentInParent<ShelfStockingPoint>();
            if (sharedPoint != null && sharedPoint.StandingPoint != null)
                return sharedPoint.StandingPoint.rotation;

            Vector3 direction = transform.position - CustomerStandPosition;
            direction.y = 0f;
            return direction.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(direction.normalized)
                : transform.rotation;
        }
    }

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

    public Transform GetLastRegisteredProductForId(string productId)
    {
        if (string.IsNullOrWhiteSpace(productId)) return null;
        for (int i = productOrder.Count - 1; i >= 0; i--)
        {
            Transform product = productOrder[i];
            if (product == null) { productOrder.RemoveAt(i); continue; }
            if (!products.Contains(product)) continue;
            ProductItem item = product.GetComponent<ProductItem>();
            if (item != null && string.Equals(item.ProductId, productId, StringComparison.OrdinalIgnoreCase))
                return product;
        }
        return null;
    }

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
    public event Action<ShelfZone> ContentsChanged;
    private int lastNotifiedProductCount = -1;

    private void Awake()
    {
        ShelfPriceCard card = GetComponent<ShelfPriceCard>();
        if (card == null) card = gameObject.AddComponent<ShelfPriceCard>();
        NotifyContentsChanged();
    }

    private void NotifyContentsChanged()
    {
        lastNotifiedProductCount = products.Count;
        ContentsChanged?.Invoke(this);
    }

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
            NotifyContentsChanged();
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
            NotifyContentsChanged();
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
        int previousCount = products.Count;
        products.RemoveWhere(product => product == null);
        productOrder.RemoveAll(product => product == null || !products.Contains(product));
        if (products.Count != previousCount || products.Count != lastNotifiedProductCount)
            NotifyContentsChanged();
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
            NotifyContentsChanged();
        }

        return true;
    }

    public void UnregisterProduct(Transform product)
    {
        if (product != null && products.Remove(product))
        {
            productOrder.Remove(product);
            ProductExited?.Invoke(this, product);
            NotifyContentsChanged();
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
    public bool TryGetNextProductPlacement(ProductData data, Transform product, float surfaceOffset, out Vector3 position, out Quaternion rotation)
{
 position=Vector3.zero;rotation=Quaternion.identity;if(product==null||data==null||!CanAcceptData(data)||IsFull||data.productPrefab==null||ProductCount>=data.ShelfLimit)return false;
 BoxCollider area=GetComponent<BoxCollider>();if(area==null)return false;rotation=transform.rotation*Quaternion.Euler(data.rotation);product.rotation=rotation;
 Bounds bounds=new Bounds(product.position,Vector3.one*.1f);bool found=false;
 foreach(Renderer r in product.GetComponentsInChildren<Renderer>(true)){if(r==null)continue;if(!found){bounds=r.bounds;found=true;}else bounds.Encapsulate(r.bounds);}
 if(!found)foreach(Collider c in product.GetComponentsInChildren<Collider>(true)){if(c==null||c.isTrigger)continue;if(!found){bounds=c.bounds;found=true;}else bounds.Encapsulate(c.bounds);}
 Vector3 visualOffset=bounds.center-product.position;int index=ProductCount,columns=Mathf.Max(1,data.columns),rows=Mathf.Max(1,data.rows);if(index>=columns*rows*Mathf.Max(1,data.layers))return false;
 int col=index%columns,row=(index/columns)%rows,layer=index/(columns*rows);Vector3 size=area.size,center=area.center;
 float x=center.x-size.x*.5f+size.x/columns*(col+.5f),z=center.z-size.z*.5f+size.z/rows*(row+.5f);
 float clearance=transform.InverseTransformVector(Vector3.up*(bounds.extents.y+surfaceOffset)).y;
 float step=transform.InverseTransformVector(Vector3.up*Mathf.Max(.01f,data.productHeight)).y;
 float y=center.y-size.y*.5f+clearance+layer*step;
 position=transform.TransformPoint(new Vector3(x,y,z))+transform.TransformVector(data.offset)-visualOffset;return true;
}

    public void SetMaxProducts(int amount)
    {
        maxProducts = Mathf.Max(0, amount);
    }
}
