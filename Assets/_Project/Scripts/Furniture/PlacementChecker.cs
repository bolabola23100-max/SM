using System.Collections.Generic;
using UnityEngine;

public class PlacementChecker : MonoBehaviour
{
    [Header("References")]
    public ShelfPlacement shelf;

    [Header("Detection")]
    [Tooltip("Only colliders tagged ShelfWall or Furniture block placement. Other tags are ignored.")]
    public LayerMask blockingLayers = ~0;

    [Header("Surface Detection")]
    [Tooltip("Furniture must be supported by colliders with this exact tag.")]
    public string floorTag = "ShelfFloor";
    [Tooltip("Only this tag blocks furniture placement as a wall.")]
    public string wallTag = "ShelfWall";
    [Tooltip("Only this tag blocks furniture placement as other furniture.")]
    public string furnitureTag = "Furniture";
    [Tooltip("Cashier counters/checkout stations also block furniture placement.")]
    public string checkoutTag = "Checkout";
    [Range(0.5f, 0.99f)] public float floorSampleInset = 0.88f;
    [Range(0.5f, 1f)] public float minimumFloorNormalY = 0.65f;
    public float floorRayStartOffset = 0.35f;
    public float floorRayExtraDistance = 4f;

    [Header("Stability")]
    [Min(0.02f)] public float checkInterval = 0.08f;
    [Tooltip("Consecutive results required before changing the preview color. Prevents green/red flicker.")]
    [Range(1, 5)] public int stableChecksRequired = 2;
    [Min(0f)] public float collisionPadding = 0.015f;
    [Range(0.8f, 1f)] public float overlapInset = 0.98f;

    private float timer;
    private int validChecks;
    private int invalidChecks;
    private Collider shelfCollider;
    private Collider[] furnitureColliders;

    private readonly HashSet<Collider> floorColliders = new HashSet<Collider>();
    private static readonly Collider[] overlapBuffer = new Collider[256];
    private static readonly RaycastHit[] floorHitBuffer = new RaycastHit[32];

    private static readonly Vector3[] sampleOffsets =
    {
        new Vector3(-1f, 0f, -1f),
        new Vector3(-1f, 0f,  1f),
        new Vector3( 1f, 0f, -1f),
        new Vector3( 1f, 0f,  1f),
        Vector3.zero
    };

    private void Awake()
    {
        ResolveReferences();

        // Storage shelves use a completely separate placement area.
        // A storage shelf can only be supported by StorageFloor and is blocked
        // only by StorageWall / other StorageShelf objects.
        if (shelf != null && shelf.CompareTag("StorageShelf"))
        {
            floorTag = "StorageFloor";
            wallTag = "StorageWall";
            furnitureTag = "StorageShelf";
            checkoutTag = string.Empty;
        }
    }

    private void ResolveReferences()
    {
        if (shelf == null)
            shelf = GetComponent<ShelfPlacement>();

        if (shelf == null)
            return;

        if (shelfCollider != shelf.placementCollider)
            shelfCollider = shelf.placementCollider;

        if (furnitureColliders == null || furnitureColliders.Length == 0)
            furnitureColliders = shelf.GetComponentsInChildren<Collider>(true);
    }

    private void Update()
    {
        ResolveReferences();

        if (shelf == null || shelfCollider == null || !shelf.IsHeld())
        {
            timer = 0f;
            validChecks = 0;
            invalidChecks = 0;
            return;
        }

        timer += Time.deltaTime;
        if (timer < checkInterval)
            return;

        timer = 0f;
        bool valid = CheckPlacement();

        if (valid)
        {
            validChecks++;
            invalidChecks = 0;
            if (validChecks >= stableChecksRequired)
                shelf.SetPlacementValidity(true);
        }
        else
        {
            invalidChecks++;
            validChecks = 0;
            if (invalidChecks >= stableChecksRequired)
                shelf.SetPlacementValidity(false);
        }
    }

    private bool CheckPlacement()
    {
        Bounds bounds = shelfCollider.bounds;
        Vector3 center;
        Vector3 halfExtents;
        Quaternion orientation;

        if (shelfCollider is BoxCollider box)
        {
            Vector3 scale = box.transform.lossyScale;
            Vector3 absScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            center = box.transform.TransformPoint(box.center);
            halfExtents = Vector3.Scale(box.size * 0.5f, absScale) * overlapInset;
            orientation = box.transform.rotation;
        }
        else
        {
            center = bounds.center;
            halfExtents = bounds.extents * overlapInset;
            orientation = Quaternion.identity;
        }

        floorColliders.Clear();
        if (!HasWalkableFloorUnderFurniture(center, halfExtents, orientation, bounds))
            return false;

        if (furnitureColliders == null || furnitureColliders.Length == 0)
            furnitureColliders = shelf.GetComponentsInChildren<Collider>(true);

        foreach (Collider ownCollider in furnitureColliders)
        {
            if (ownCollider == null || !ownCollider.enabled || ownCollider.isTrigger)
                continue;

            Bounds ownBounds = ownCollider.bounds;
            Vector3 checkExtents = ownBounds.extents + Vector3.one * collisionPadding;

            int hitCount = Physics.OverlapBoxNonAlloc(
                ownBounds.center,
                checkExtents,
                overlapBuffer,
                Quaternion.identity,
                blockingLayers,
                QueryTriggerInteraction.Ignore
            );

            // A full buffer means the result may be truncated. Fail safely rather than
            // accidentally allowing furniture to be placed inside an unseen obstacle.
            if (hitCount >= overlapBuffer.Length)
                return false;

            for (int i = 0; i < hitCount; i++)
            {
                Collider hit = overlapBuffer[i];
                overlapBuffer[i] = null;

                if (hit == null || IsPartOfFurniture(hit.transform) || floorColliders.Contains(hit))
                    continue;

                // Ignore all objects except explicitly tagged walls and furniture.
                bool isWall = !string.IsNullOrEmpty(wallTag) && HasTagInParents(hit.transform, wallTag);
                bool isFurniture = !string.IsNullOrEmpty(furnitureTag) && HasTagInParents(hit.transform, furnitureTag);
                bool isCheckout = !string.IsNullOrEmpty(checkoutTag) && HasTagInParents(hit.transform, checkoutTag);
                if (!isWall && !isFurniture && !isCheckout)
                    continue;

                if (IsActuallyOverlapping(ownCollider, hit))
                    return false;
            }
        }

        return true;
    }

    private bool HasWalkableFloorUnderFurniture(
        Vector3 center, Vector3 halfExtents, Quaternion orientation, Bounds bounds)
    {
        float rayDistance = bounds.size.y + floorRayStartOffset + floorRayExtraDistance;

        for (int i = 0; i < sampleOffsets.Length; i++)
        {
            Vector3 scaledOffset = Vector3.Scale(
                sampleOffsets[i],
                new Vector3(halfExtents.x * floorSampleInset, 0f, halfExtents.z * floorSampleInset));

            Vector3 point = center + orientation * scaledOffset;
            Vector3 origin = new Vector3(point.x, bounds.max.y + floorRayStartOffset, point.z);

            int hitCount = Physics.RaycastNonAlloc(
                origin, Vector3.down, floorHitBuffer, rayDistance, ~0,
                QueryTriggerInteraction.Ignore);

            Collider nearestFloor = null;
            float nearestDistance = float.MaxValue;

            for (int h = 0; h < hitCount; h++)
            {
                RaycastHit hit = floorHitBuffer[h];
                floorHitBuffer[h] = default;

                if (hit.collider == null || IsPartOfFurniture(hit.collider.transform))
                    continue;

                bool taggedFloor = !string.IsNullOrEmpty(floorTag) &&
                                   HasTagInParents(hit.collider.transform, floorTag);

                // Only explicitly tagged floor surfaces support furniture.
                if (!taggedFloor || hit.normal.y < minimumFloorNormalY)
                    continue;

                if (hit.distance < nearestDistance)
                {
                    nearestDistance = hit.distance;
                    nearestFloor = hit.collider;
                }
            }

            if (nearestFloor == null)
                return false;

            floorColliders.Add(nearestFloor);
        }

        return true;
    }

    private bool IsActuallyOverlapping(Collider ownCollider, Collider other)
    {
        if (ownCollider == null || other == null || !ownCollider.enabled || !other.enabled)
            return false;

        // ComputePenetration tests the real collider shapes, avoiding false positives
        // from the axis-aligned bounds used only to collect nearby candidates.
        return Physics.ComputePenetration(
            ownCollider, ownCollider.transform.position, ownCollider.transform.rotation,
            other, other.transform.position, other.transform.rotation,
            out _, out float distance
        ) && distance > 0.0005f;
    }

    private bool IsBelowFurnitureBase(Collider other, Bounds furnitureBounds)
    {
        // Handles floor slabs whose collider thickness slightly overlaps the furniture
        // bounds, without ignoring walls or objects beside the furniture.
        return other.bounds.max.y <= furnitureBounds.min.y + collisionPadding + 0.025f;
    }

    private bool IsPartOfFurniture(Transform target)
    {
        return target == shelf.transform || target.IsChildOf(shelf.transform);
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

    private void OnDrawGizmosSelected()
    {
        if (shelf == null || shelf.placementCollider == null)
            return;

        Gizmos.color = Color.cyan;
        if (shelf.placementCollider is BoxCollider box)
        {
            Matrix4x4 old = Gizmos.matrix;
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.DrawWireCube(box.center, box.size);
            Gizmos.matrix = old;
        }
        else
        {
            Bounds b = shelf.placementCollider.bounds;
            Gizmos.DrawWireCube(b.center, b.size);
        }
    }
}