using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody), typeof(BoxCollider))]
public class FurnitureShippingBox : MonoBehaviour
{
    [Header("Furniture")]
    [SerializeField] private GameObject furniturePrefab;
    [SerializeField] private string furnitureName = "Furniture";

    [Header("Furniture Spawn Settings")]
    [Tooltip("Fixed rotation applied to the furniture when its carton is opened. It does not inherit the carton rotation.")]
    [SerializeField] private Vector3 furnitureSpawnRotation = Vector3.zero;

    [Header("Floor Detection")]
    [Tooltip("Tag of the supermarket floor. Furniture always uses this floor's height, wherever the carton is opened.")]
    [SerializeField] private string shelfFloorTag = "ShelfFloor";

    [Header("Box size (meters)")]
    [SerializeField] private Vector3 boxSize = new Vector3(1f, 1f, 1f);
    [SerializeField] private float wallThickness = 0.018f;
    [SerializeField] private float openDuration = 0.25f;
    [SerializeField] private float openAngle = 115f;

    private Transform visuals;
    private Transform leftFlap;
    private Transform rightFlap;
    private bool isOpen;
    private bool isReleased;

    public bool IsOpen => isOpen;

    public void Initialize(GameObject prefab, string itemName)
    {
        furniturePrefab = prefab;
        furnitureName = string.IsNullOrWhiteSpace(itemName) ? "Furniture" : itemName;
        BuildBox();
    }

    private void Awake()
    {
        if (visuals == null) BuildBox();
    }

    private void BuildBox()
    {
        if (visuals != null)
        {
            if (Application.isPlaying) Destroy(visuals.gameObject);
            else DestroyImmediate(visuals.gameObject);
        }

        boxSize = new Vector3(Mathf.Max(.1f, boxSize.x), Mathf.Max(.1f, boxSize.y), Mathf.Max(.1f, boxSize.z));
        wallThickness = Mathf.Clamp(wallThickness, .005f, .05f);
        BoxCollider boxCollider = GetComponent<BoxCollider>();
        boxCollider.center = Vector3.zero;
        boxCollider.size = boxSize;

        Rigidbody body = GetComponent<Rigidbody>();
        body.mass = 2f;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        if (!CompareTag("Box")) gameObject.tag = "Box";

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return;
        Material cardboard = new Material(shader);
        cardboard.color = new Color(.57f, .35f, .18f);
        Material dark = new Material(shader);
        dark.color = new Color(.27f, .14f, .07f);
        Material tape = new Material(shader);
        tape.color = new Color(.92f, .90f, .82f);

        visuals = new GameObject("FurnitureCartonVisuals").transform;
        visuals.SetParent(transform, false);
        Vector3 s = boxSize;
        float t = wallThickness;
        MakeCube("Bottom", visuals, cardboard, new Vector3(s.x, t, s.z), new Vector3(0, -s.y * .5f + t * .5f, 0));
        MakeCube("Front", visuals, cardboard, new Vector3(s.x, s.y, t), new Vector3(0, 0, s.z * .5f - t * .5f));
        MakeCube("Back", visuals, cardboard, new Vector3(s.x, s.y, t), new Vector3(0, 0, -s.z * .5f + t * .5f));
        MakeCube("Left", visuals, cardboard, new Vector3(t, s.y, s.z), new Vector3(-s.x * .5f + t * .5f, 0, 0));
        MakeCube("Right", visuals, cardboard, new Vector3(t, s.y, s.z), new Vector3(s.x * .5f - t * .5f, 0, 0));

        float flapWidth = (s.x - t) * .5f;
        leftFlap = MakeFlap("LeftFlap", new Vector3(-s.x * .5f + t * .5f, s.y * .5f - t * .5f, 0), flapWidth, s.z - t, 1, cardboard);
        rightFlap = MakeFlap("RightFlap", new Vector3(s.x * .5f - t * .5f, s.y * .5f - t * .5f, 0), flapWidth, s.z - t, -1, cardboard);
        MakeCube("WhiteCenterTape", visuals, tape, new Vector3(.055f, .004f, s.z * .92f), new Vector3(0, s.y * .5f + .002f, 0));
        MakeCube("FrontLabel", visuals, tape, new Vector3(s.x * .34f, s.y * .20f, .003f), new Vector3(0, .04f, s.z * .5f + .002f));
    }

    private Transform MakeFlap(string label, Vector3 pivot, float width, float depth, float direction, Material material)
    {
        Transform flap = new GameObject(label).transform;
        flap.SetParent(visuals, false);
        flap.localPosition = pivot;
        MakeCube("CardboardPanel", flap, material, new Vector3(width, wallThickness, depth),
            new Vector3(direction * width * .5f, 0, 0));
        return flap;
    }

    private static GameObject MakeCube(string label, Transform parent, Material material, Vector3 size, Vector3 position)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = label;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        Collider col = go.GetComponent<Collider>();
        if (col != null) Destroy(col);
        return go;
    }

    /// <summary>
    /// Returns the top height of the object tagged with shelfFloorTag (the supermarket floor).
    /// If several objects share the tag, the highest one is used.
    /// </summary>
    private bool TryGetShelfFloorY(out float floorY)
    {
        floorY = 0f;

        if (string.IsNullOrEmpty(shelfFloorTag))
            return false;

        GameObject[] floors;
        try
        {
            floors = GameObject.FindGameObjectsWithTag(shelfFloorTag);
        }
        catch (UnityException)
        {
            // The tag is not defined in the Tag Manager.
            return false;
        }

        bool found = false;
        foreach (GameObject floor in floors)
        {
            if (floor == null) continue;

            float top;
            Collider col = floor.GetComponent<Collider>();
            if (col == null) col = floor.GetComponentInChildren<Collider>();

            if (col != null)
            {
                top = col.bounds.max.y;
            }
            else
            {
                Renderer rend = floor.GetComponentInChildren<Renderer>();
                if (rend == null) continue;
                top = rend.bounds.max.y;
            }

            if (!found || top > floorY)
            {
                floorY = top;
                found = true;
            }
        }

        return found;
    }

    /// <summary>Fallback: detects the surface beneath the carton with a raycast from above it.</summary>
    private float GetFloorYBelowCarton()
    {
        BoxCollider cartonCollider = GetComponent<BoxCollider>();
        Bounds cartonBounds = cartonCollider != null
            ? cartonCollider.bounds
            : new Bounds(transform.position, Vector3.one);

        float floorY = cartonBounds.min.y;
        Vector3 rayOrigin = new Vector3(
            cartonBounds.center.x,
            cartonBounds.max.y + 2f,
            cartonBounds.center.z
        );

        RaycastHit[] hits = Physics.RaycastAll(
            rayOrigin,
            Vector3.down,
            20f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore
        );

        float nearestDistance = float.MaxValue;
        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider == cartonCollider)
                continue;

            // Ignore other delivery cartons; they are not the ground.
            if (hit.collider.CompareTag("Box"))
                continue;

            if (hit.distance < nearestDistance)
            {
                nearestDistance = hit.distance;
                floorY = hit.point.y;
            }
        }

        return floorY;
    }

    /// <summary>
    /// Makes every furniture prefab released from a furniture carton movable.
    /// Existing prefab setup is preserved; missing placement components/colliders are supplied at runtime.
    /// </summary>
    private ShelfPlacement EnsureFurniturePlacement(GameObject furniture)
    {
        if (furniture == null) return null;

        ShelfPlacement placement = furniture.GetComponentInChildren<ShelfPlacement>(true);

        if (placement == null)
        {
            placement = furniture.AddComponent<ShelfPlacement>();
            BoxCollider generatedCollider = furniture.GetComponent<BoxCollider>();
            if (generatedCollider == null)
                generatedCollider = furniture.AddComponent<BoxCollider>();

            ConfigureColliderFromRenderers(generatedCollider, furniture.transform);
            placement.placementCollider = generatedCollider;
        }
        else if (placement.placementCollider == null)
        {
            Collider foundCollider = placement.GetComponent<Collider>();
            if (foundCollider == null)
            {
                Collider[] childColliders = placement.GetComponentsInChildren<Collider>(true);
                foreach (Collider candidate in childColliders)
                {
                    if (candidate != null && !candidate.isTrigger)
                    {
                        foundCollider = candidate;
                        break;
                    }
                }
            }

            if (foundCollider == null)
            {
                BoxCollider generatedCollider = placement.gameObject.AddComponent<BoxCollider>();
                ConfigureColliderFromRenderers(generatedCollider, placement.transform);
                foundCollider = generatedCollider;
            }

            placement.placementCollider = foundCollider;
        }

        PlacementChecker checker = placement.GetComponent<PlacementChecker>();
        if (checker == null)
        {
            checker = placement.gameObject.AddComponent<PlacementChecker>();
            checker.shelf = placement;
        }

        return placement;
    }

    private static void ConfigureColliderFromRenderers(BoxCollider box, Transform root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        bool found = false;
        Bounds localBounds = new Bounds(Vector3.zero, Vector3.one);

        foreach (Renderer renderer in renderers)
        {
            if (renderer == null) continue;
            Bounds world = renderer.bounds;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? world.min.x : world.max.x,
                    (i & 2) == 0 ? world.min.y : world.max.y,
                    (i & 4) == 0 ? world.min.z : world.max.z
                );
                Vector3 local = root.InverseTransformPoint(corner);

                if (!found)
                {
                    localBounds = new Bounds(local, Vector3.zero);
                    found = true;
                }
                else
                {
                    localBounds.Encapsulate(local);
                }
            }
        }

        if (!found)
            localBounds = new Bounds(Vector3.zero, Vector3.one);

        box.center = localBounds.center;
        box.size = Vector3.Max(localBounds.size, Vector3.one * 0.05f);
    }

    /// <summary>Removes the shipping carton immediately and starts furniture placement.</summary>
    public bool OpenAndReleaseFurniture(Camera playerCamera)
    {
        if (isReleased || furniturePrefab == null) return false;
        isReleased = true;

        Vector3 spawnPosition = transform.position;
        // Use a fixed Inspector-controlled rotation instead of inheriting the carton rotation.
        Quaternion spawnRotation = Quaternion.Euler(furnitureSpawnRotation);
        GameObject furniture = Instantiate(furniturePrefab, spawnPosition, spawnRotation);
        furniture.name = furnitureName;

        ShelfPlacement placement = EnsureFurniturePlacement(furniture);

        if (placement != null && playerCamera != null)
        {
            // Always prefer the supermarket floor (tag: ShelfFloor), wherever the carton is opened.
            // If no such floor exists, fall back to detecting the surface under the carton.
            float floorY;
            if (!TryGetShelfFloorY(out floorY))
                floorY = GetFloorYBelowCarton();

            // The small downward offset is applied inside ShelfPlacement (groundOffset).
            placement.SetGroundHeight(floorY);
            placement.playerCamera = playerCamera;

            FurnitureController controller = FindFirstObjectByType<FurnitureController>();
            if (controller != null)
                controller.BeginHolding(placement);
        }

        Destroy(gameObject);
        return true;
    }

    private IEnumerator OpenFlaps()
    {
        Quaternion leftStart = leftFlap.localRotation;
        Quaternion rightStart = rightFlap.localRotation;
        Quaternion leftEnd = Quaternion.Euler(0, 0, openAngle);
        Quaternion rightEnd = Quaternion.Euler(0, 0, -openAngle);
        float elapsed = 0;
        while (elapsed < openDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01(elapsed / Mathf.Max(.01f, openDuration)));
            leftFlap.localRotation = Quaternion.Slerp(leftStart, leftEnd, t);
            rightFlap.localRotation = Quaternion.Slerp(rightStart, rightEnd, t);
            yield return null;
        }
        leftFlap.localRotation = leftEnd;
        rightFlap.localRotation = rightEnd;
    }
}