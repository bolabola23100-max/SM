using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class ProductInteraction : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;
    public Transform holdPoint;

    [Header("Settings")]
    public float interactionDistance = 3.5f;
    [Tooltip("Small gap above the shelf surface.")]
    public float placementSurfaceOffset = 0.015f;

    [Tooltip("Position of the held carton relative to the camera: X right, Y up, Z forward. Negative Y keeps it below the aiming point.")]
    public Vector3 heldBoxCameraOffset = new Vector3(0f, -0.42f, 1.9f);

    private Rigidbody heldProduct;
    private Collider[] productColliders;
    private bool[] originalColliderStates;
    private bool isHolding;

    [Header("Held Product Image UI")]
    [Tooltip("Optional. If empty, a small left-side screen UI is created automatically.")]
    [SerializeField] private Image heldProductImage;
    [SerializeField] private bool createHeldProductImageUI = true;

    private GameObject heldProductImagePanel;

    // Reusable component lists avoid repeated array allocations during product placement.
    private static readonly System.Collections.Generic.List<Rigidbody> bodyBuffer = new System.Collections.Generic.List<Rigidbody>(16);
    private static readonly System.Collections.Generic.List<Renderer> rendererBuffer = new System.Collections.Generic.List<Renderer>(32);
    private static readonly System.Collections.Generic.List<Collider> colliderBuffer = new System.Collections.Generic.List<Collider>(16);

    public bool IsHoldingProduct => isHolding && heldProduct != null;

    private void Awake()
    {
        if (heldProductImage == null && createHeldProductImageUI)
            CreateHeldProductImageUI();

        SetHeldProductImage(null);
    }

    private void CreateHeldProductImageUI()
    {
        GameObject canvasObject = new GameObject("HeldProductImageCanvas");
        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasObject.AddComponent<GraphicRaycaster>();

        heldProductImagePanel = new GameObject("HeldProductImagePanel", typeof(RectTransform), typeof(Image));
        RectTransform panelRect = heldProductImagePanel.GetComponent<RectTransform>();
        panelRect.SetParent(canvasObject.transform, false);
        panelRect.anchorMin = new Vector2(0f, 0.5f);
        panelRect.anchorMax = new Vector2(0f, 0.5f);
        panelRect.pivot = new Vector2(0f, 0.5f);
        panelRect.anchoredPosition = new Vector2(28f, 0f);
        panelRect.sizeDelta = new Vector2(190f, 190f);

        Image panelBackground = heldProductImagePanel.GetComponent<Image>();
        panelBackground.color = new Color(0.04f, 0.04f, 0.04f, 0.72f);
        panelBackground.raycastTarget = false;

        GameObject imageObject = new GameObject("ProductImage", typeof(RectTransform), typeof(Image));
        RectTransform imageRect = imageObject.GetComponent<RectTransform>();
        imageRect.SetParent(panelRect, false);
        imageRect.anchorMin = new Vector2(0.08f, 0.08f);
        imageRect.anchorMax = new Vector2(0.92f, 0.92f);
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;

        heldProductImage = imageObject.GetComponent<Image>();
        heldProductImage.preserveAspect = true;
        heldProductImage.raycastTarget = false;
        heldProductImagePanel.SetActive(false);
    }

    private void SetHeldProductImage(ProductData data)
    {
        Sprite icon = data != null ? data.productIcon : null;

        if (heldProductImage != null)
        {
            heldProductImage.sprite = icon;
            heldProductImage.enabled = icon != null;
        }

        if (heldProductImagePanel != null)
            heldProductImagePanel.SetActive(icon != null);
    }

    private void Update()
    {
        if (CheckoutManager.Instance != null && CheckoutManager.Instance.IsActive)
            return;

        if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
            Interact();
    }

    private void LateUpdate()
    {
        if (!isHolding)
            return;

        if (heldProduct == null)
        {
            ClearHeldState();
            return;
        }

        if (playerCamera != null)
        {
            Transform cam = playerCamera.transform;
            Vector3 heldPosition = cam.position
                + cam.right * heldBoxCameraOffset.x
                + cam.up * heldBoxCameraOffset.y
                + cam.forward * heldBoxCameraOffset.z;

            // Keep the carton top at a fixed point below screen center.
            // Larger cartons are shifted down automatically, rather than rising
            // into the aiming area.
            heldProduct.transform.SetPositionAndRotation(heldPosition, cam.rotation);
            BoxCollider boxCollider = heldProduct.GetComponent<BoxCollider>();
            if (boxCollider != null)
            {
                float halfHeight = boxCollider.bounds.extents.y;
                heldPosition -= cam.up * halfHeight;
                heldProduct.transform.position = heldPosition;
            }
        }
        else if (holdPoint != null)
        {
            heldProduct.transform.SetPositionAndRotation(holdPoint.position, holdPoint.rotation);
        }
    }

    public void Interact()
    {
        if (IsHoldingProduct)
        {
            // If the player is aiming at the trash bin, Interact discards the whole carton.
            // This takes priority over opening the carton or stocking products.
            if (IsAimingAtTrashBin())
            {
                DiscardHeldBox();
                return;
            }

            FurnitureShippingBox furnitureBox = heldProduct.GetComponent<FurnitureShippingBox>();
            if (furnitureBox != null)
            {
                // One tap removes the furniture carton and immediately starts placement preview.
                if (furnitureBox.OpenAndReleaseFurniture(playerCamera))
                    ClearHeldState();
                return;
            }

            ProductBox box = heldProduct.GetComponent<ProductBox>();
            if (box == null) return;

            // Storage shelves hold complete cartons, not individual products.
            // If the carton is open, close it before storing it.
            StorageCartonZone storageZone = FindAimedStorageCartonZone();
            if (storageZone != null)
            {
                if (!storageZone.CanStore(box))
                {
                    Debug.LogWarning($"Storage placement blocked: carton '{box.name}' does not fit or the shelf area is occupied. Check the StorageCartonZone Box Collider size and position.");
                    return;
                }

                if (box.IsOpen)
                    box.Close();

                RestoreProductColliders();
                if (storageZone.TryStore(box))
                {
                    Debug.Log($"Carton '{box.name}' stored successfully in '{storageZone.name}'.");
                    ClearHeldState();
                }
                else
                {
                    Debug.LogWarning($"Storage placement failed in '{storageZone.name}'. The carton could not be positioned.");
                }
                return;
            }

            // On ordinary supermarket shelves, the first tap opens the carton
            // and each later tap stocks one product.
            if (!box.IsOpen)
            {
                box.Open();
                return;
            }

            TryPlaceOneProductFromHeldBox(box);
            return;
        }

        TryPickupBox();
    }


    private StorageCartonZone FindAimedStorageCartonZone()
    {
        if (playerCamera == null)
            return null;

        // Include triggers so the ray can hit the StorageCartonZone's own
        // BoxCollider instead of depending on a separate solid shelf collider.
        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        RaycastHit[] hits = Physics.RaycastAll(ray, interactionDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);

        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        for (int i = 0; i < hits.Length; i++)
        {
            Collider hitCollider = hits[i].collider;
            if (hitCollider == null)
                continue;

            // Direct hit on the storage zone trigger.
            StorageCartonZone directZone = hitCollider.GetComponent<StorageCartonZone>();
            if (directZone == null)
                directZone = hitCollider.GetComponentInParent<StorageCartonZone>();
            if (directZone != null)
                return directZone;

            // The shelf frame can be hit before its trigger zones. Do NOT return
            // GetComponentInChildren's first zone (that is usually the top shelf).
            // Choose the level whose own storage collider is closest to the actual
            // ray hit point, so aiming at a lower level selects that lower level.
            ShelfPlacement shelf = hitCollider.GetComponentInParent<ShelfPlacement>();
            if (shelf != null)
            {
                StorageCartonZone[] childZones = shelf.GetComponentsInChildren<StorageCartonZone>(true);
                StorageCartonZone closestZone = null;
                float closestDistance = float.MaxValue;

                for (int z = 0; z < childZones.Length; z++)
                {
                    StorageCartonZone candidate = childZones[z];
                    if (candidate == null)
                        continue;

                    BoxCollider zoneCollider = candidate.GetComponent<BoxCollider>();
                    if (zoneCollider == null || !zoneCollider.enabled)
                        continue;

                    Vector3 closestPoint = zoneCollider.ClosestPoint(hits[i].point);
                    float distance = (closestPoint - hits[i].point).sqrMagnitude;
                    if (distance < closestDistance)
                    {
                        closestDistance = distance;
                        closestZone = candidate;
                    }
                }

                if (closestZone != null)
                    return closestZone;
            }
        }

        return null;
    }

    private bool IsAimingAtTrashBin()
    {
        if (playerCamera == null)
            return false;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return false;

        return HasTagInParents(hit.collider.transform, "TrashBin");
    }

    private void DiscardHeldBox()
    {
        if (!IsHoldingProduct || heldProduct == null)
            return;

        GameObject carton = heldProduct.gameObject;

        // Clear references first so no other interaction can use the carton while it is destroyed.
        ClearHeldState();
        Destroy(carton);

        Debug.Log("Carton discarded in trash bin.");
    }

    private bool TryPlaceOneProductFromHeldBox(ProductBox box)
    {
        if (box == null || box.IsEmpty || playerCamera == null)
            return false;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return false;

        ShelfPlacement shelf = hit.collider.GetComponentInParent<ShelfPlacement>();
        if (shelf == null || shelf.IsHeld())
            return false;

        ProductData data = box.Data;
        if (data == null || data.productPrefab == null)
            return false;

        ShelfZone zone = FindBestShelfZone(shelf, hit.point, data);
        if (zone == null || zone.IsFull || !zone.CanAcceptData(data))
            return false;

        // The shelf limit is defined by this product's columns x rows x layers.
        // Do not allow another item to spill into an extra layer.
        int shelfLimit = data.ShelfLimit;
        if (zone.ProductCount >= shelfLimit)
        {
            Debug.Log($"Shelf zone is full for {data.productName}. Capacity: {shelfLimit}.");
            return false;
        }

        GameObject product = box.TakeOne();
        if (product == null)
            return false;

        product.tag = "Product";

        // Freeze every Rigidbody immediately. Some product prefabs contain
        // child rigidbodies; leaving one dynamic can launch the item when it
        // overlaps the shelf or another collider during placement.
        bodyBuffer.Clear();
        product.GetComponentsInChildren(true, bodyBuffer);
        for (int i = 0; i < bodyBuffer.Count; i++)
        {
            Rigidbody body = bodyBuffer[i];
            if (body == null) continue;
            body.isKinematic = true;
            body.useGravity = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        bodyBuffer.Clear();

        // Product layout is defined in the ShelfZone's LOCAL X/Z axes.
        // Using world Bounds here swaps rows/columns whenever the shelf is rotated.
        BoxCollider zoneCollider = zone.GetComponent<BoxCollider>();
        if (zoneCollider == null)
        {
            Destroy(product);
            return false;
        }

        Transform zoneTransform = zone.transform;
        product.transform.rotation = zoneTransform.rotation * Quaternion.Euler(data.rotation);

        Bounds productBounds = GetWorldBounds(product);
        Vector3 visualCenterOffset = productBounds.center - product.transform.position;

        int index = zone.ProductCount;
        int columns = Mathf.Max(1, data.columns);
        int rows = Mathf.Max(1, data.rows);
        int col = index % columns;
        int row = (index / columns) % rows;
        int layer = index / (columns * rows);

        Vector3 zoneSize = zoneCollider.size;
        Vector3 zoneCenter = zoneCollider.center;
        float cellWidth = zoneSize.x / columns;
        float cellDepth = zoneSize.z / rows;
        float localX = zoneCenter.x - zoneSize.x * 0.5f + cellWidth * (col + 0.5f);
        float localZ = zoneCenter.z - zoneSize.z * 0.5f + cellDepth * (row + 0.5f);

        // Convert world vertical clearances into the zone's local space so
        // rotated/scaled shelf transforms keep the products sitting on the surface.
        float verticalClearance = productBounds.extents.y + placementSurfaceOffset;
        float localVerticalClearance = zoneTransform.InverseTransformVector(Vector3.up * verticalClearance).y;
        float localLayerStep = zoneTransform.InverseTransformVector(
            Vector3.up * Mathf.Max(0.01f, data.productHeight)).y;
        float localY = zoneCenter.y - zoneSize.y * 0.5f
            + localVerticalClearance + layer * localLayerStep;

        Vector3 targetVisualCenter = zoneTransform.TransformPoint(new Vector3(localX, localY, localZ))
            + zoneTransform.TransformVector(data.offset);
        product.transform.position = targetVisualCenter - visualCenterOffset;
        product.transform.SetParent(zoneTransform, true);

        // Apply the final transform to physics before registering the item.
        if (!zone.RegisterProduct(product.transform))
        {
            Destroy(product);
            return false;
        }

        // Award XP once, only when the final product has been removed from this carton.
        if (box.IsEmpty)
            LevelProgressionManager.Instance?.AwardProductStockingXP();
        Debug.Log($"Stocked {data.productName} on {zone.name}. Remaining in carton: {box.RemainingCount}");
        return true;
    }

    private static Bounds GetWorldBounds(GameObject target)
    {
        rendererBuffer.Clear();
        colliderBuffer.Clear();
        target.GetComponentsInChildren(true, rendererBuffer);
        target.GetComponentsInChildren(true, colliderBuffer);
        Bounds bounds = new Bounds(target.transform.position, Vector3.zero);
        bool hasBounds = false;

        for (int i = 0; i < rendererBuffer.Count; i++)
        {
            Renderer item = rendererBuffer[i];
            if (item == null) continue;
            if (!hasBounds) { bounds = item.bounds; hasBounds = true; }
            else bounds.Encapsulate(item.bounds);
        }

        if (!hasBounds)
        {
            for (int i = 0; i < colliderBuffer.Count; i++)
            {
                Collider item = colliderBuffer[i];
                if (item == null || item.isTrigger) continue;
                if (!hasBounds) { bounds = item.bounds; hasBounds = true; }
                else bounds.Encapsulate(item.bounds);
            }
        }
        rendererBuffer.Clear();
        colliderBuffer.Clear();
        return hasBounds ? bounds : new Bounds(target.transform.position, Vector3.one * 0.1f);
    }

    /// <summary>Places the held box in the ShelfZone closest to the aimed shelf level.</summary>
    public bool TryPlaceHeldProductOnShelf()
    {
        if (!IsHoldingProduct || playerCamera == null)
            return false;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return false;

        ShelfPlacement shelf = hit.collider.GetComponentInParent<ShelfPlacement>();
        if (shelf == null || shelf.IsHeld())
            return false;

        ProductBox box = heldProduct.GetComponent<ProductBox>();
        ShelfZone zone = FindBestShelfZone(shelf, hit.point, box != null ? box.Data : null);
        if (zone == null)
        {
            Debug.LogWarning("Shelf placement failed: no ShelfZone was found under this shelf.");
            return false;
        }

        if (zone.IsFull)
        {
            Debug.LogWarning("Shelf placement failed: the targeted ShelfZone is full.");
            return false;
        }

        PlaceProductOnShelf(hit.point, zone);
        return true;
    }

    // Reused hit buffer avoids RaycastAll allocations while targeting shelf zones.
    private static readonly RaycastHit[] shelfHitBuffer = new RaycastHit[32];

    private ShelfZone FindBestShelfZone(ShelfPlacement shelf, Vector3 aimPoint, ProductData requiredData)
    {
        if (playerCamera == null || requiredData == null)
            return null;

        // Only allow placement into the zone the camera ray actually intersects.
        // NonAlloc raycast avoids allocating a new array and sorting all hits every tap.
        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        int hitCount = Physics.RaycastNonAlloc(ray, shelfHitBuffer, interactionDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);

        int nearestShelfHit = -1;
        float nearestDistance = float.MaxValue;
        ShelfZone nearestZone = null;

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit rayHit = shelfHitBuffer[i];
            ShelfZone zone = rayHit.collider.GetComponent<ShelfZone>();
            if (zone == null)
                zone = rayHit.collider.GetComponentInParent<ShelfZone>();

            if (zone == null || zone.transform.GetComponentInParent<ShelfPlacement>() != shelf)
                continue;

            if (rayHit.distance < nearestDistance)
            {
                nearestDistance = rayHit.distance;
                nearestShelfHit = i;
                nearestZone = zone;
            }
        }

        // Clear reused buffer entries so stale hit references cannot be accidentally inspected.
        for (int i = 0; i < hitCount; i++)
            shelfHitBuffer[i] = default;

        if (nearestShelfHit < 0 || nearestZone == null)
            return null;

        // Preserve the original behavior: a mismatched zone blocks placement into
        // a different zone behind it on the same shelf.
        return nearestZone.CanAcceptData(requiredData) ? nearestZone : null;
    }

    private void TryPickupBox()
    {
        if (playerCamera == null || holdPoint == null)
            return;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return;

        if (!HasTagInParents(hit.collider.transform, "Box"))
            return;

        Rigidbody box = hit.collider.GetComponentInParent<Rigidbody>();
        if (box != null)
            PickupProduct(box);
    }

    private void PickupProduct(Rigidbody product)
    {
        if (product == null || holdPoint == null)
            return;

        heldProduct = product;
        isHolding = true;

        ProductBox productBox = product.GetComponent<ProductBox>();
        SetHeldProductImage(productBox != null ? productBox.Data : null);

        productColliders = product.GetComponentsInChildren<Collider>(true);
        originalColliderStates = new bool[productColliders.Length];

        for (int i = 0; i < productColliders.Length; i++)
        {
            Collider current = productColliders[i];
            if (current == null)
                continue;

            originalColliderStates[i] = current.enabled;
            current.enabled = false;
        }

        heldProduct.transform.SetParent(null, true);
        heldProduct.isKinematic = true;
        heldProduct.useGravity = false;
        heldProduct.linearVelocity = Vector3.zero;
        heldProduct.angularVelocity = Vector3.zero;
        heldProduct.transform.SetPositionAndRotation(holdPoint.position, holdPoint.rotation);
    }

    private void PlaceProductOnShelf(Vector3 aimPoint, ShelfZone zone)
    {
        if (heldProduct == null || zone == null)
            return;

        // Re-enable the box collider before measuring it and before the trigger detects it.
        RestoreProductColliders();

        heldProduct.isKinematic = true;
        heldProduct.useGravity = false;
        heldProduct.linearVelocity = Vector3.zero;
        heldProduct.angularVelocity = Vector3.zero;

        Bounds productBounds = GetProductBounds();
        Bounds zoneBounds = zone.GetComponent<BoxCollider>().bounds;

        float halfX = Mathf.Min(productBounds.extents.x, zoneBounds.extents.x * 0.45f);
        float halfZ = Mathf.Min(productBounds.extents.z, zoneBounds.extents.z * 0.45f);

        float x = Mathf.Clamp(aimPoint.x, zoneBounds.min.x + halfX, zoneBounds.max.x - halfX);
        float z = Mathf.Clamp(aimPoint.z, zoneBounds.min.z + halfZ, zoneBounds.max.z - halfZ);

        // The bottom of ProductZone should be aligned with the shelf platform.
        // This works even if the camera ray hits the shelf's vertical frame instead of its top.
        float y = zoneBounds.min.y + productBounds.extents.y + placementSurfaceOffset;
        Vector3 targetPosition = new Vector3(x, y, z);

        heldProduct.transform.SetParent(zone.transform, true);
        heldProduct.position = targetPosition;
        heldProduct.rotation = Quaternion.Euler(0f, heldProduct.rotation.eulerAngles.y, 0f);

        heldProduct.isKinematic = true;
        heldProduct.useGravity = false;
        heldProduct.linearVelocity = Vector3.zero;
        heldProduct.angularVelocity = Vector3.zero;

        Debug.Log("Product placed on shelf zone: " + zone.name);
        ClearHeldState();
    }

    private Bounds GetProductBounds()
    {
        Bounds bounds = new Bounds(heldProduct.position, Vector3.zero);
        bool hasBounds = false;

        if (productColliders != null)
        {
            foreach (Collider productCollider in productColliders)
            {
                if (productCollider == null || !productCollider.enabled || productCollider.isTrigger)
                    continue;

                if (!hasBounds)
                {
                    bounds = productCollider.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(productCollider.bounds);
                }
            }
        }

        if (!hasBounds)
            bounds = new Bounds(heldProduct.position, Vector3.one * 0.2f);

        return bounds;
    }

    [Header("Throw Settings")]
    [Min(0f)] public float throwForwardForce = 2.5f;
    [Min(0f)] public float throwUpwardForce = 1.0f;
    [Min(0.1f)] public float throwDistance = 1.2f;

    /// <summary>Called by the separate Drop/Throw UI button.</summary>
    public void ThrowHeldBox()
    {
        if (!IsHoldingProduct)
            return;

        Rigidbody box = heldProduct;
        Vector3 forward = playerCamera != null
            ? playerCamera.transform.forward
            : transform.forward;
        Vector3 origin = playerCamera != null
            ? playerCamera.transform.position
            : transform.position;

        box.transform.SetParent(null, true);
        box.position = origin + forward * throwDistance;

        RestoreProductColliders();

        box.isKinematic = false;
        box.useGravity = true;
        box.linearVelocity = forward * throwForwardForce + Vector3.up * throwUpwardForce;
        box.angularVelocity = Vector3.zero;

        ClearHeldState();
    }

    private void RestoreProductColliders()
    {
        if (productColliders == null)
            return;

        for (int i = 0; i < productColliders.Length; i++)
        {
            if (productColliders[i] != null)
                productColliders[i].enabled = originalColliderStates[i];
        }
    }

    private void ClearHeldState()
    {
        SetHeldProductImage(null);
        heldProduct = null;
        productColliders = null;
        originalColliderStates = null;
        isHolding = false;
    }

    private static bool HasTagInParents(Transform target, string tag)
    {
        Transform current = target;
        while (current != null)
        {
            if (current.CompareTag(tag))
                return true;
            current = current.parent;
        }
        return false;
    }
}
