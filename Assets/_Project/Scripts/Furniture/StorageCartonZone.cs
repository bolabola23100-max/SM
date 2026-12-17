using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Automatically packs complete ProductBox cartons on a storage shelf.
/// Cartons are measured individually, so mixed and larger carton sizes are supported.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class StorageCartonZone : MonoBehaviour
{
    [Header("Shelf Area")]
    [SerializeField] private BoxCollider storageArea;
    [Tooltip("Fine adjustment from the shelf surface. Use a small value such as 0.005.") ]
    [SerializeField] private float surfaceOffset = 0.005f;
    [SerializeField, Min(0f)] private float spacing = 0.025f;
    [SerializeField, Min(0f)] private float verticalSpacing = 0.015f;
    [Tooltip("Moves every carton up or down after it is placed. Negative values move it down.")]
    [SerializeField] private float heightOffset = 0f;
    [SerializeField] private bool alignCartonsToShelf = true;

    private readonly List<ProductBox> storedCartons = new List<ProductBox>();

    private struct Rect
    {
        public float minX, maxX, minZ, maxZ;
        public float bottomY, topY;
        public ProductData data;
    }

    private sealed class Layer
    {
        public float bottomY;
        public float topY;
        public readonly List<Rect> occupied = new List<Rect>();
    }

    public int CartonCount
    {
        get { Cleanup(); return storedCartons.Count; }
    }

    private void Reset()
    {
        storageArea = GetComponent<BoxCollider>();
        if (storageArea != null) storageArea.isTrigger = true;
    }

    private void Awake()
    {
        if (storageArea == null) storageArea = GetComponent<BoxCollider>();
        if (storageArea != null) storageArea.isTrigger = true;

        storedCartons.Clear();
        ProductBox[] existing = GetComponentsInChildren<ProductBox>(true);
        foreach (ProductBox carton in existing)
        {
            if (carton != null && carton.transform != transform && !storedCartons.Contains(carton))
                storedCartons.Add(carton);
        }
    }

    public bool CanStore(ProductBox carton)
    {
        Vector3 ignored;
        return TryFindPosition(carton, out ignored);
    }

    public bool TryStore(ProductBox carton)
    {
        Vector3 targetColliderCenter;
        if (!TryFindPosition(carton, out targetColliderCenter))
            return false;

        BoxCollider box = carton.GetComponent<BoxCollider>();
        if (box == null) return false;

        Vector3 originalWorldScale = carton.transform.lossyScale;
        carton.transform.SetParent(transform, true);

        Vector3 parentScale = transform.lossyScale;
        carton.transform.localScale = new Vector3(
            SafeDivide(originalWorldScale.x, parentScale.x),
            SafeDivide(originalWorldScale.y, parentScale.y),
            SafeDivide(originalWorldScale.z, parentScale.z));

        if (alignCartonsToShelf)
            carton.transform.localRotation = Quaternion.identity;

        Vector3 scaledColliderCenter = Vector3.Scale(box.center, carton.transform.localScale);
        carton.transform.localPosition = targetColliderCenter - scaledColliderCenter;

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
        colliderCenter = Vector3.zero;
        if (carton == null || storageArea == null || carton.Data == null)
            return false;

        Cleanup();
        BoxCollider cartonCollider = carton.GetComponent<BoxCollider>();
        if (cartonCollider == null)
            return false;

        Vector3 zoneScale = transform.lossyScale;
        Vector3 cartonWorldScale = carton.transform.lossyScale;
        Vector3 targetLocalScale = new Vector3(
            SafeDivide(cartonWorldScale.x, zoneScale.x),
            SafeDivide(cartonWorldScale.y, zoneScale.y),
            SafeDivide(cartonWorldScale.z, zoneScale.z));

        Vector3 cartonSize = Vector3.Scale(cartonCollider.size, Abs(targetLocalScale));
        cartonSize = new Vector3(
            Mathf.Max(0.001f, cartonSize.x),
            Mathf.Max(0.001f, cartonSize.y),
            Mathf.Max(0.001f, cartonSize.z));

        Vector3 areaSize = storageArea.size;
        Vector3 areaCenter = storageArea.center;
        float minX = areaCenter.x - areaSize.x * 0.5f;
        float maxX = areaCenter.x + areaSize.x * 0.5f;
        float minZ = areaCenter.z - areaSize.z * 0.5f;
        float maxZ = areaCenter.z + areaSize.z * 0.5f;

        // The lower face is the shelf board; the upper face is the maximum
        // permitted stacking height. Cartons must stay fully inside this volume.
        float shelfTop = areaCenter.y - areaSize.y * 0.5f + surfaceOffset + heightOffset;
        float storageCeiling = areaCenter.y + areaSize.y * 0.5f;
        // Horizontal oversize is handled by FindFreeSpot: a single oversized
        // carton may be centered on an otherwise empty shelf. Height must always fit.
        if (shelfTop + cartonSize.y > storageCeiling)
            return false;

        List<Layer> layers = BuildLayers(shelfTop);

        // 1) First try to extend this product's existing group on an occupied layer.
        for (int i = 0; i < layers.Count; i++)
        {
            bool hasSameProduct = false;
            for (int j = 0; j < layers[i].occupied.Count; j++)
            {
                if (layers[i].occupied[j].data == carton.Data)
                {
                    hasSameProduct = true;
                    break;
                }
            }

            if (!hasSameProduct)
                continue;

            float x, z;
            if (FindFreeSpot(layers[i].occupied, cartonSize.x, cartonSize.z,
                minX, maxX, minZ, maxZ, carton.Data, true, null, out x, out z))
            {
                float bottom = Mathf.Max(shelfTop, layers[i].bottomY);
                if (bottom + cartonSize.y <= storageCeiling)
                {
                    colliderCenter = new Vector3(x, bottom + cartonSize.y * 0.5f, z);
                    return true;
                }
            }
        }

        // 2) No horizontal room beside the same product: stack another layer
        // directly above that product group, not at a fixed carton count.
        float groupTop = shelfTop;
        bool groupExists = false;
        for (int i = 0; i < storedCartons.Count; i++)
        {
            ProductBox existing = storedCartons[i];
            if (existing == null || existing.Data != carton.Data)
                continue;

            BoxCollider existingCollider = existing.GetComponent<BoxCollider>();
            if (existingCollider == null)
                continue;

            Vector3 existingSize = Vector3.Scale(existingCollider.size, Abs(existing.transform.localScale));
            Vector3 existingCenter = existing.transform.localPosition +
                Vector3.Scale(existingCollider.center, existing.transform.localScale);
            groupTop = Mathf.Max(groupTop, existingCenter.y + existingSize.y * 0.5f);
            groupExists = true;
        }

        if (groupExists)
        {
            float nextBottom = groupTop + verticalSpacing;
            if (nextBottom + cartonSize.y > storageCeiling)
                return false;

            // Only cartons whose vertical volume intersects this new layer block
            // its footprint. This lets the algorithm use real free space above
            // other groups without ever intersecting them.
            List<Rect> blocking = new List<Rect>();
            List<Rect> groupAnchors = new List<Rect>();
            for (int i = 0; i < storedCartons.Count; i++)
            {
                ProductBox existing = storedCartons[i];
                if (existing == null)
                    continue;

                BoxCollider existingCollider = existing.GetComponent<BoxCollider>();
                if (existingCollider == null)
                    continue;

                Vector3 size = Vector3.Scale(existingCollider.size, Abs(existing.transform.localScale));
                Vector3 center = existing.transform.localPosition +
                    Vector3.Scale(existingCollider.center, existing.transform.localScale);
                float bottom = center.y - size.y * 0.5f;
                float top = center.y + size.y * 0.5f;

                Rect footprint = new Rect
                {
                    minX = center.x - size.x * 0.5f,
                    maxX = center.x + size.x * 0.5f,
                    minZ = center.z - size.z * 0.5f,
                    maxZ = center.z + size.z * 0.5f,
                    bottomY = bottom,
                    topY = top,
                    data = existing.Data
                };

                if (existing.Data == carton.Data)
                    groupAnchors.Add(footprint);

                if (nextBottom < top + verticalSpacing && nextBottom + cartonSize.y > bottom - verticalSpacing)
                    blocking.Add(footprint);
            }

            float x, z;
            if (FindFreeSpot(blocking, cartonSize.x, cartonSize.z,
                minX, maxX, minZ, maxZ, carton.Data, true, groupAnchors, out x, out z))
            {
                colliderCenter = new Vector3(x, nextBottom + cartonSize.y * 0.5f, z);
                return true;
            }

            return false;
        }

        // 3) First carton of a new product group: find a completely free footprint
        // on the base shelf. No product types are mixed into the same group.
        for (int i = 0; i < layers.Count; i++)
        {
            float x, z;
            if (FindFreeSpot(layers[i].occupied, cartonSize.x, cartonSize.z,
                minX, maxX, minZ, maxZ, null, false, null, out x, out z))
            {
                float bottom = Mathf.Max(shelfTop, layers[i].bottomY);
                if (bottom + cartonSize.y <= storageCeiling)
                {
                    colliderCenter = new Vector3(x, bottom + cartonSize.y * 0.5f, z);
                    return true;
                }
            }
        }

        return false;
    }

    private List<Layer> BuildLayers(float shelfTop)
    {
        List<Layer> layers = new List<Layer>();
        for (int i = 0; i < storedCartons.Count; i++)
        {
            ProductBox existing = storedCartons[i];
            if (existing == null || existing.transform == transform) continue;

            BoxCollider box = existing.GetComponent<BoxCollider>();
            if (box == null) continue;

            // Stored cartons are parented to this zone and aligned to its axes.
            // Read their local collider geometry directly to avoid world-AABB errors
            // when the entire storage shelf is rotated.
            Vector3 localScale = existing.transform.localScale;
            Vector3 size = Vector3.Scale(box.size, Abs(localScale));
            Vector3 center = existing.transform.localPosition + Vector3.Scale(box.center, localScale);
            float bottom = center.y - size.y * 0.5f;
            float top = center.y + size.y * 0.5f;

            Layer layer = null;
            for (int j = 0; j < layers.Count; j++)
            {
                if (Mathf.Abs(layers[j].bottomY - bottom) <= 0.06f)
                {
                    layer = layers[j];
                    break;
                }
            }

            if (layer == null)
            {
                layer = new Layer { bottomY = bottom, topY = top };
                layers.Add(layer);
            }

            layer.topY = Mathf.Max(layer.topY, top);
            layer.occupied.Add(new Rect
            {
                minX = center.x - size.x * 0.5f,
                maxX = center.x + size.x * 0.5f,
                minZ = center.z - size.z * 0.5f,
                maxZ = center.z + size.z * 0.5f,
                bottomY = bottom,
                topY = top,
                data = existing.Data
            });
        }

        layers.Sort((a, b) => a.bottomY.CompareTo(b.bottomY));
        if (layers.Count == 0)
            layers.Add(new Layer { bottomY = shelfTop, topY = shelfTop });
        return layers;
    }

    private bool FindFreeSpot(List<Rect> occupied, float width, float depth,
        float minX, float maxX, float minZ, float maxZ,
        ProductData anchorData, bool onlyMatchingProduct, List<Rect> placementAnchors,
        out float resultX, out float resultZ)
    {
        float halfW = width * 0.5f;
        float halfD = depth * 0.5f;

        // If a carton is wider/deeper than the shelf, allow it only as the
        // first carton on this level and center it. Do not reject it just
        // because the shelf is slightly smaller than its collider.
        bool oversized = width > maxX - minX || depth > maxZ - minZ;
        if (oversized)
        {
            if (occupied.Count > 0)
            {
                resultX = 0f;
                resultZ = 0f;
                return false;
            }

            resultX = (minX + maxX) * 0.5f;
            resultZ = (minZ + maxZ) * 0.5f;
            return true;
        }

        // Build candidate coordinates across the entire collider instead of
        // relying only on carton-edge guesses. The old cross-product of X/Z
        // anchor coordinates could miss valid gaps and report a free shelf as full.
        List<float> xs = new List<float>();
        List<float> zs = new List<float>();
        float stepX = Mathf.Max(0.025f, Mathf.Min(width * 0.5f, (maxX - minX) * 0.125f));
        float stepZ = Mathf.Max(0.025f, Mathf.Min(depth * 0.5f, (maxZ - minZ) * 0.125f));

        float firstX = minX + halfW;
        float lastX = maxX - halfW;
        float firstZ = minZ + halfD;
        float lastZ = maxZ - halfD;

        for (float x = firstX; x <= lastX + 0.0001f; x += stepX) xs.Add(x);
        if (xs.Count == 0 || Mathf.Abs(xs[xs.Count - 1] - lastX) > 0.0001f) xs.Add(lastX);
        for (float z = firstZ; z <= lastZ + 0.0001f; z += stepZ) zs.Add(z);
        if (zs.Count == 0 || Mathf.Abs(zs[zs.Count - 1] - lastZ) > 0.0001f) zs.Add(lastZ);

        // Prefer positions adjacent to the same product group, then scan all
        // remaining positions. This keeps product types grouped without wasting gaps.
        List<Vector2> candidates = new List<Vector2>();
        List<Rect> anchors = placementAnchors != null ? placementAnchors : occupied;
        for (int i = 0; i < anchors.Count; i++)
        {
            Rect a = anchors[i];
            if (onlyMatchingProduct && a.data != anchorData) continue;
            if (!onlyMatchingProduct && anchorData != null && a.data != anchorData) continue;

            AddCandidate(candidates, a.maxX + spacing + halfW, Mathf.Clamp((a.minZ + a.maxZ) * 0.5f, firstZ, lastZ), firstX, lastX, firstZ, lastZ);
            AddCandidate(candidates, a.minX - spacing - halfW, Mathf.Clamp((a.minZ + a.maxZ) * 0.5f, firstZ, lastZ), firstX, lastX, firstZ, lastZ);
            AddCandidate(candidates, Mathf.Clamp((a.minX + a.maxX) * 0.5f, firstX, lastX), a.maxZ + spacing + halfD, firstX, lastX, firstZ, lastZ);
            AddCandidate(candidates, Mathf.Clamp((a.minX + a.maxX) * 0.5f, firstX, lastX), a.minZ - spacing - halfD, firstX, lastX, firstZ, lastZ);
        }

        for (int zi = 0; zi < zs.Count; zi++)
            for (int xi = 0; xi < xs.Count; xi++)
                candidates.Add(new Vector2(xs[xi], zs[zi]));

        for (int c = 0; c < candidates.Count; c++)
        {
            float x = candidates[c].x;
            float z = candidates[c].y;
            if (x - halfW < minX - 0.0001f || x + halfW > maxX + 0.0001f ||
                z - halfD < minZ - 0.0001f || z + halfD > maxZ + 0.0001f)
                continue;

            bool invalidSpacing = false;
            const float spacingTolerance = 0.005f;

            for (int j = 0; j < occupied.Count; j++)
            {
                Rect other = occupied[j];

                float candidateMinX = x - halfW;
                float candidateMaxX = x + halfW;
                float candidateMinZ = z - halfD;
                float candidateMaxZ = z + halfD;

                bool overlapX = candidateMinX < other.maxX && candidateMaxX > other.minX;
                bool overlapZ = candidateMinZ < other.maxZ && candidateMaxZ > other.minZ;

                // Reject physical overlap and keep a single configured gap
                // whenever cartons share the same row or column.
                if (overlapX && overlapZ)
                {
                    invalidSpacing = true;
                    break;
                }

                if (overlapZ)
                {
                    float gapX = candidateMinX >= other.maxX
                        ? candidateMinX - other.maxX
                        : other.minX - candidateMaxX;

                    if (gapX < spacing - spacingTolerance ||
                        gapX > spacing + spacingTolerance)
                    {
                        invalidSpacing = true;
                        break;
                    }
                }

                if (overlapX)
                {
                    float gapZ = candidateMinZ >= other.maxZ
                        ? candidateMinZ - other.maxZ
                        : other.minZ - candidateMaxZ;

                    if (gapZ < spacing - spacingTolerance ||
                        gapZ > spacing + spacingTolerance)
                    {
                        invalidSpacing = true;
                        break;
                    }
                }

                // If neither projection overlaps, the cartons are diagonal.
                // Require at least the configured clearance on both axes.
                if (!overlapX && !overlapZ)
                {
                    float gapX = candidateMinX >= other.maxX
                        ? candidateMinX - other.maxX
                        : other.minX - candidateMaxX;
                    float gapZ = candidateMinZ >= other.maxZ
                        ? candidateMinZ - other.maxZ
                        : other.minZ - candidateMaxZ;

                    if (gapX < spacing - spacingTolerance ||
                        gapZ < spacing - spacingTolerance)
                    {
                        invalidSpacing = true;
                        break;
                    }
                }
            }

            if (!invalidSpacing)
            {
                resultX = x;
                resultZ = z;
                return true;
            }
        }

        resultX = 0f;
        resultZ = 0f;
        return false;
    }

    private static void AddCandidate(List<Vector2> candidates, float x, float z,
        float minX, float maxX, float minZ, float maxZ)
    {
        if (x < minX - 0.0001f || x > maxX + 0.0001f ||
            z < minZ - 0.0001f || z > maxZ + 0.0001f)
            return;

        Vector2 candidate = new Vector2(x, z);
        if (!candidates.Contains(candidate))
            candidates.Add(candidate);
    }

    private static Vector3 Abs(Vector3 value)
    {
        return new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    }

    private static float SafeDivide(float value, float divisor)
    {
        return Mathf.Abs(divisor) < 0.0001f ? value : value / divisor;
    }

    private void Cleanup()
    {
        storedCartons.RemoveAll(carton => carton == null);
    }
}
