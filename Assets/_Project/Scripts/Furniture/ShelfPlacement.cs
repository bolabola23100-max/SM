using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public class ShelfPlacement : MonoBehaviour
{
    [Header("Settings")]
    public float moveDistance = 2.5f;
    public float moveSmoothness = 15f;
    public float rotationStep = 90f;

    [Header("References")]
    public Camera playerCamera;
    public Collider placementCollider;

    [Header("Automatic Ground Placement")]
    [Tooltip("Adjusts furniture height relative to the detected floor. Negative = lower, positive = higher.")]
    [SerializeField] private float groundOffset = -0.02f;
    [Tooltip("The exact floor height is supplied by the shipping carton when furniture is unpacked.")]
    private float targetGroundY;
    private bool hasTargetGroundY;

    [Header("Placement Preview")]
    [SerializeField] private Color validColor = new Color(0f, 1f, 0f, 1f);
    [SerializeField] private Color invalidColor = new Color(1f, 0f, 0f, 1f);

    private bool isHeld;
    private bool canPlace;
    private Vector3 originalPosition;
    private Quaternion originalRotation;
    private float currentRotation;
    private Rigidbody rb;
    private NavMeshObstacle navMeshObstacle;
    private readonly RaycastHit[] movementHits = new RaycastHit[32];
    [SerializeField, Min(0f)] private float wallClearance = 0.03f;
    [Header("Placement Collision Tags")]
    [SerializeField] private string wallTag = "ShelfWall";
    [SerializeField] private string furnitureTag = "Furniture";
    [SerializeField] private string checkoutTag = "Checkout";

    private sealed class ProductPose { public Transform product; public Vector3 localPosition; public Quaternion localRotation; public Rigidbody body; public bool wasKinematic; public bool usedGravity; public bool isStoredCarton; }
    private readonly List<ProductPose> heldProducts = new List<ProductPose>();

    [SerializeField, Min(0.001f)] private float outlineWidth = 0.025f;
    private Renderer[] shelfRenderers;
    private readonly List<LineRenderer> outlineLines = new List<LineRenderer>(12);
    private Material outlineMaterial;

    private void Awake()
    {
        // Storage shelves must collide only with the storage room boundaries
        // and other storage shelves, never with supermarket furniture.
        if (CompareTag("StorageShelf"))
        {
            wallTag = "StorageWall";
            furnitureTag = "StorageShelf";
            checkoutTag = string.Empty;
        }

        rb = GetComponent<Rigidbody>();

        // Carve navigation only while furniture is stationary.
        navMeshObstacle = GetComponent<NavMeshObstacle>();
        if (navMeshObstacle == null)
            navMeshObstacle = gameObject.AddComponent<NavMeshObstacle>();
        navMeshObstacle.enabled = ConfigureNavMeshObstacle();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        // Keep the original materials untouched. A separate outline indicates placement validity.
        shelfRenderers = GetComponentsInChildren<Renderer>(true);
    }

    private void Update()
    {
        if (isHeld) { MoveShelf(); UpdateHeldProducts(); }
    }

    private void MoveShelf()
    {
        if (playerCamera == null) return;

        Vector3 flatForward = Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
        if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;

        Vector3 targetPosition = playerCamera.transform.position + flatForward * moveDistance;
        targetPosition.y = transform.position.y;

        // Sweep the furniture's placement collider toward the desired point.
        // Stop before walls/other furniture instead of allowing the preview to pass through.
        targetPosition = GetCollisionSlidingTarget(targetPosition);

        // Exponential smoothing is frame-rate independent and avoids abrupt starts/stops.
        float smooth = 1f - Mathf.Exp(-Mathf.Max(0.01f, moveSmoothness) * Time.deltaTime);
        Vector3 smoothedPosition = Vector3.Lerp(transform.position, targetPosition, smooth);
        smoothedPosition.y = transform.position.y;
        transform.position = smoothedPosition;
        transform.rotation = Quaternion.Slerp(
            transform.rotation,
            Quaternion.Euler(0f, currentRotation, 0f),
            smooth
        );

        // Keep the furniture's lowest visible point exactly on the floor while it follows the camera.
        SnapFurnitureToGround();
    }


    [Header("Collision Sliding")]
    [SerializeField, Range(1, 5)] private int maxSlideIterations = 3;

    private Vector3 GetCollisionSlidingTarget(Vector3 desiredPosition)
    {
        Bounds bounds = placementCollider.bounds;
        Vector3 castHalfExtents = bounds.extents;
        Quaternion castOrientation = Quaternion.identity;

        if (placementCollider is BoxCollider box)
        {
            Vector3 scale = box.transform.lossyScale;
            castHalfExtents = Vector3.Scale(
                box.size * 0.5f,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))
            );
            castOrientation = box.transform.rotation;
        }

        Vector3 currentPosition = transform.position;
        Vector3 remaining = desiredPosition - currentPosition;

        // Use a small safety margin so the furniture does not visibly scrape walls.
        float skin = Mathf.Max(0.005f, wallClearance);

        for (int iteration = 0; iteration < maxSlideIterations; iteration++)
        {
            float distance = remaining.magnitude;
            if (distance <= 0.001f)
                break;

            Vector3 direction = remaining / distance;
            int hitCount = Physics.BoxCastNonAlloc(
                bounds.center,
                castHalfExtents,
                direction,
                movementHits,
                castOrientation,
                distance + skin,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore
            );

            float nearestDistance = distance + skin;
            Vector3 nearestNormal = Vector3.zero;
            bool foundBlocker = false;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hitInfo = movementHits[i];
                Collider hit = hitInfo.collider;
                movementHits[i] = default;

                if (hit == null ||
                    hit == placementCollider ||
                    hit.transform == transform ||
                    hit.transform.IsChildOf(transform) ||
                    HasFloorTagInParents(hit.transform) ||
                    hitInfo.normal.y > 0.65f)
                    continue;

                // Movement collision only reacts to explicitly tagged walls and furniture.
                bool isWall = HasTagInParents(hit.transform, wallTag);
                bool isFurniture = HasTagInParents(hit.transform, furnitureTag);
                bool isCheckout = HasTagInParents(hit.transform, checkoutTag);
                if (!isWall && !isFurniture && !isCheckout)
                    continue;

                if (hitInfo.distance < nearestDistance)
                {
                    nearestDistance = hitInfo.distance;
                    nearestNormal = hitInfo.normal;
                    foundBlocker = true;
                }
            }

            if (!foundBlocker)
            {
                currentPosition += remaining;
                remaining = Vector3.zero;
                break;
            }

            float travel = Mathf.Max(0f, nearestDistance - skin);
            Vector3 moved = direction * Mathf.Min(travel, distance);
            currentPosition += moved;

            Vector3 leftover = remaining - moved;
            // Remove only the component pushing into the obstacle.
            Vector3 slide = Vector3.ProjectOnPlane(leftover, nearestNormal);

            // Avoid repeatedly trying to push into the same surface.
            if (slide.sqrMagnitude <= 0.000001f ||
                Vector3.Dot(slide, remaining) <= 0.0001f)
            {
                remaining = Vector3.zero;
                break;
            }

            remaining = slide;
            bounds.center += moved;
        }

        return currentPosition;
    }

    private bool HasFloorTagInParents(Transform target)
    {
        string requiredFloorTag = CompareTag("StorageShelf") ? "StorageFloor" : "ShelfFloor";
        return HasTagInParents(target, requiredFloorTag);
    }

    private bool HasTagInParents(Transform target, string tag)
    {
        if (string.IsNullOrEmpty(tag)) return false;
        Transform current = target;
        while (current != null)
        {
            if (current.CompareTag(tag))
                return true;
            current = current.parent;
        }
        return false;
    }

    public void SetGroundHeight(float floorY)
    {
        targetGroundY = floorY + groundOffset;
        hasTargetGroundY = true;
        SnapFurnitureToGround();
    }

    private void SnapFurnitureToGround()
    {
        // If no explicit carton floor height was supplied, leave vertical position alone.
        // PlacementChecker performs the actual floor/overlap validation; changing validity
        // from this per-frame movement method caused the green/red preview to flicker.
        if (!hasTargetGroundY)
            return;

        Bounds bounds = GetFurnitureWorldBounds();
        Vector3 position = transform.position;
        position.y += targetGroundY - bounds.min.y;
        transform.position = position;

        // Ground snapping only controls height. PlacementChecker is the sole
        // authority for deciding whether the current position is valid.
    }

    private Bounds GetFurnitureWorldBounds()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        Bounds bounds = new Bounds(transform.position, Vector3.zero);
        bool found = false;

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled)
                continue;

            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        if (!found)
        {
            Collider[] colliders = GetComponentsInChildren<Collider>(true);
            foreach (Collider item in colliders)
            {
                if (item == null || item.isTrigger)
                    continue;

                if (!found)
                {
                    bounds = item.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(item.bounds);
                }
            }
        }

        if (!found)
            bounds = new Bounds(transform.position, Vector3.one);

        return bounds;
    }

    public void PickUp()
    {
        if (isHeld) return;

        originalPosition = transform.position;
        originalRotation = transform.rotation;
        currentRotation = transform.eulerAngles.y;
        isHeld = true;
        canPlace = false;
        if (navMeshObstacle != null) navMeshObstacle.enabled = false;
        CaptureShelfProducts();

        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        CreateOutlineIfNeeded();
        ApplyPlacementPreview(false);
    }

    public void RotateShelf()
    {
        if (isHeld) currentRotation += rotationStep;
    }

    public void ConfirmPlacement()
    {
        if (!isHeld || !canPlace) return;

        UpdateHeldProducts();
        RestoreProductPhysics();
        heldProducts.Clear();
        isHeld = false;
        SetOutlineVisible(false);
        EnableNavMeshObstacle();

        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }
    }

    public void CancelPlacement()
    {
        if (!isHeld) return;

        transform.SetPositionAndRotation(originalPosition, originalRotation);
        UpdateHeldProducts();
        RestoreProductPhysics();
        heldProducts.Clear();
        isHeld = false;
        canPlace = false;
        SetOutlineVisible(false);
        EnableNavMeshObstacle();
    }

    public void SetPlacementValidity(bool valid)
    {
        if (canPlace == valid && isHeld) return;
        canPlace = valid;
        if (isHeld) ApplyPlacementPreview(valid);
    }

    private void CreateOutlineIfNeeded()
    {
        if (outlineLines.Count > 0) return;
        Bounds bounds = GetCombinedLocalBounds();
        Vector3 min = bounds.min, max = bounds.max;
        Vector3[] p =
        {
            new Vector3(min.x,min.y,min.z), new Vector3(max.x,min.y,min.z),
            new Vector3(max.x,min.y,max.z), new Vector3(min.x,min.y,max.z),
            new Vector3(min.x,max.y,min.z), new Vector3(max.x,max.y,min.z),
            new Vector3(max.x,max.y,max.z), new Vector3(min.x,max.y,max.z)
        };
        int[,] e = { {0,1},{1,2},{2,3},{3,0},{4,5},{5,6},{6,7},{7,4},{0,4},{1,5},{2,6},{3,7} };
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
        if (shader == null) return;
        outlineMaterial = new Material(shader) { name = "Furniture Placement Outline" };
        outlineMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
        for (int i=0;i<12;i++)
        {
            GameObject edge = new GameObject("Placement Outline Edge");
            edge.transform.SetParent(transform,false);
            LineRenderer line = edge.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.positionCount = 2;
            line.SetPosition(0,p[e[i,0]]);
            line.SetPosition(1,p[e[i,1]]);
            line.startWidth = outlineWidth;
            line.endWidth = outlineWidth;
            line.sharedMaterial = outlineMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            outlineLines.Add(line);
        }
    }

    private Bounds GetCombinedLocalBounds()
    {
        Bounds result = new Bounds(Vector3.zero,Vector3.one);
        bool found = false;
        foreach (Renderer renderer in shelfRenderers)
        {
            if (renderer == null || !renderer.enabled) continue;
            Bounds b = renderer.bounds;
            for (int i=0;i<8;i++)
            {
                Vector3 world = new Vector3((i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z);
                Vector3 local = transform.InverseTransformPoint(world);
                if (!found) { result = new Bounds(local,Vector3.zero); found = true; }
                else result.Encapsulate(local);
            }
        }
        if (!found) result = new Bounds(Vector3.zero,Vector3.one);
        result.Expand(outlineWidth*2f);
        return result;
    }

    private void ApplyPlacementPreview(bool valid)
    {
        if (outlineLines.Count == 0) CreateOutlineIfNeeded();
        Color color = valid ? validColor : invalidColor;
        color.a = 1f;
        if (outlineMaterial != null)
        {
            if (outlineMaterial.HasProperty("_BaseColor")) outlineMaterial.SetColor("_BaseColor",color);
            if (outlineMaterial.HasProperty("_Color")) outlineMaterial.SetColor("_Color",color);
        }
        foreach (LineRenderer line in outlineLines)
        {
            if (line == null) continue;
            line.startColor = color;
            line.endColor = color;
            line.enabled = true;
        }
    }

    private void SetOutlineVisible(bool visible)
    {
        foreach (LineRenderer line in outlineLines)
            if (line != null) line.enabled = visible;
    }

    private void OnDestroy()
    {
        if (outlineMaterial != null) Destroy(outlineMaterial);
    }

    private void CaptureShelfProducts()
    {
        heldProducts.Clear();
        HashSet<Transform> unique = new HashSet<Transform>();
        foreach (ShelfZone zone in GetComponentsInChildren<ShelfZone>(true))
        {
            if (zone == null) continue;
            foreach (Transform product in zone.Products)
            {
                if (product == null || !unique.Add(product)) continue;
                ProductPose pose = new ProductPose
                {
                    product = product,
                    localPosition = transform.InverseTransformPoint(product.position),
                    localRotation = Quaternion.Inverse(transform.rotation) * product.rotation,
                    body = product.GetComponent<Rigidbody>()
                };
                if (pose.body != null)
                {
                    pose.wasKinematic = pose.body.isKinematic;
                    pose.usedGravity = pose.body.useGravity;
                    pose.body.isKinematic = true;
                    pose.body.useGravity = false;
                }
                heldProducts.Add(pose);
            }
        }

        // Storage cartons are not registered in ShelfZone.Products. Capture them
        // separately so the warehouse rack carries every stored carton while moving.
        foreach (StorageCartonZone storageZone in GetComponentsInChildren<StorageCartonZone>(true))
        {
            if (storageZone == null) continue;
            ProductBox[] cartons = storageZone.GetComponentsInChildren<ProductBox>(true);
            foreach (ProductBox carton in cartons)
            {
                if (carton == null || !unique.Add(carton.transform)) continue;

                ProductPose pose = new ProductPose
                {
                    product = carton.transform,
                    localPosition = transform.InverseTransformPoint(carton.transform.position),
                    localRotation = Quaternion.Inverse(transform.rotation) * carton.transform.rotation,
                    body = carton.GetComponent<Rigidbody>(),
                    isStoredCarton = true
                };

                // Stored cartons never need dynamic physics. Keep their Rigidbody
                // kinematic with gravity disabled permanently, including after the
                // rack is placed, so they follow the rack without physics simulation.
                if (pose.body != null)
                {
                    pose.body.linearVelocity = Vector3.zero;
                    pose.body.angularVelocity = Vector3.zero;
                    pose.body.isKinematic = true;
                    pose.body.useGravity = false;
                }

                heldProducts.Add(pose);
            }
        }
    }

    private void UpdateHeldProducts()
    {
        foreach (ProductPose pose in heldProducts)
            if (pose != null && pose.product != null)
                pose.product.SetPositionAndRotation(transform.TransformPoint(pose.localPosition), transform.rotation * pose.localRotation);
    }

    private void RestoreProductPhysics()
    {
        foreach (ProductPose pose in heldProducts)
            if (pose != null && pose.product != null && pose.body != null)
            {
                if (pose.isStoredCarton)
                {
                    pose.body.linearVelocity = Vector3.zero;
                    pose.body.angularVelocity = Vector3.zero;
                    pose.body.isKinematic = true;
                    pose.body.useGravity = false;
                }
                else
                {
                    pose.body.isKinematic = pose.wasKinematic;
                    pose.body.useGravity = pose.usedGravity;
                }
            }
    }


    private bool ConfigureNavMeshObstacle()
    {
        if (navMeshObstacle == null) return false;

        Bounds localBounds;
        if (!TryGetLocalSolidColliderBounds(out localBounds))
        {
            return false;
        }

        navMeshObstacle.shape = NavMeshObstacleShape.Box;
        navMeshObstacle.center = localBounds.center;
        navMeshObstacle.size = Vector3.Max(localBounds.size, Vector3.one * 0.05f);
        navMeshObstacle.carving = true;
        navMeshObstacle.carveOnlyStationary = true;
        navMeshObstacle.carvingMoveThreshold = 0.1f;
        navMeshObstacle.carvingTimeToStationary = 0.25f;
        return true;
    }

    private bool TryGetLocalSolidColliderBounds(out Bounds localBounds)
    {
        localBounds = new Bounds();
        bool found = false;

        if (placementCollider != null && !placementCollider.isTrigger)
        {
            EncapsulateColliderBounds(placementCollider, ref localBounds, ref found);
            return found;
        }

        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        foreach (Collider item in colliders)
        {
            if (item == null || item.isTrigger) continue;
            EncapsulateColliderBounds(item, ref localBounds, ref found);
        }
        return found;
    }

    private void EncapsulateColliderBounds(Collider item, ref Bounds localBounds, ref bool found)
    {
        Bounds world = item.bounds;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? world.min.x : world.max.x,
                (i & 2) == 0 ? world.min.y : world.max.y,
                (i & 4) == 0 ? world.min.z : world.max.z
            );
            Vector3 local = transform.InverseTransformPoint(corner);
            if (!found)
            {
                localBounds = new Bounds(local, Vector3.zero);
                found = true;
            }
            else localBounds.Encapsulate(local);
        }
    }

    private void EnableNavMeshObstacle()
    {
        if (navMeshObstacle == null) return;
        navMeshObstacle.enabled = ConfigureNavMeshObstacle();
    }

    public bool IsHeld() => isHeld;
    public bool CanPlace() => canPlace;
}