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
        if (carton == null || storageArea == null) return false;

        Cleanup();
        BoxCollider cartonCollider = carton.GetComponent<BoxCollider>();
        if (cartonCollider == null) return false;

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
        float areaMinX = areaCenter.x - areaSize.x * 0.5f;
        float areaMaxX = areaCenter.x + areaSize.x * 0.5f;
        float areaMinZ = areaCenter.z - areaSize.z * 0.5f;
        float areaMaxZ = areaCenter.z + areaSize.z * 0.5f;

        // The storage trigger starts at the shelf board and extends upward.
// Its LOWER face is the actual shelf surface. Using the upper face
// lifts every carton by the full height of the trigger.
        // Every level owns its own StorageCartonZone and BoxCollider.
        // Use THIS level's collider lower face as the shelf board surface.
        // Never use a shared ShelfSurface transform: it would give all five
        // levels the same height and make cartons float above/below their board.
        float shelfTop = areaCenter.y - areaSize.y * 0.5f + surfaceOffset + heightOffset;
        List<Layer> layers = BuildLayers(shelfTop);

        // First pass: keep this product type beside cartons with the same ProductData.
        // Search every existing layer for its group before considering a mixed area.
        bool matchingProductAlreadyStored = false;
        for (int i = 0; i < layers.Count; i++)
        {
            for (int j = 0; j < layers[i].occupied.Count; j++)
            {
                if (layers[i].occupied[j].data == carton.Data)
                {
                    matchingProductAlreadyStored = true;
                    break;
                }
            }

            if (!matchingProductAlreadyStored)
                continue;

            float groupedX, groupedZ;
            if (FindFreeSpot(layers[i].occupied, cartonSize.x, cartonSize.z,
                areaMinX, areaMaxX, areaMinZ, areaMaxZ, carton.Data, true,
                out groupedX, out groupedZ))
            {
                colliderCenter = new Vector3(groupedX, layers[i].bottomY + cartonSize.y * 0.5f, groupedZ);
                return true;
            }
        }

        // Second pass: if this product has no group on this shelf level yet,
        // start a separate group in the first available space.
        if (!matchingProductAlreadyStored)
        {
            for (int i = 0; i < layers.Count; i++)
            {
                float x, z;
                if (FindFreeSpot(layers[i].occupied, cartonSize.x, cartonSize.z,
                    areaMinX, areaMaxX, areaMinZ, areaMaxZ, null, false, out x, out z))
                {
                    colliderCenter = new Vector3(x, layers[i].bottomY + cartonSize.y * 0.5f, z);
                    return true;
                }
            }
        }

        // No free footprint remains: create a new layer above the highest existing one.
        float nextBottom = shelfTop;
        for (int i = 0; i < layers.Count; i++)
            nextBottom = Mathf.Max(nextBottom, layers[i].topY + verticalSpacing);

        float newX, newZ;
        if (!FindFreeSpot(new List<Rect>(), cartonSize.x, cartonSize.z,
            areaMinX, areaMaxX, areaMinZ, areaMaxZ, null, false, out newX, out newZ))
            return false;

        colliderCenter = new Vector3(newX, nextBottom + cartonSize.y * 0.5f, newZ);
        return true;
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
        ProductData anchorData, bool onlyMatchingProduct, out float resultX, out float resultZ)
    {
        float halfW = width * 0.5f;
        float halfD = depth * 0.5f;

        // Oversized cartons are still accepted and centered on the shelf.
        // They may extend beyond the shelf edges, but are never rejected only for size.
        if (width > maxX - minX || depth > maxZ - minZ)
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

        List<float> candidatesX = new List<float>();
        List<float> candidatesZ = new List<float>();
        if (!onlyMatchingProduct)
        {
            candidatesX.Add(minX + halfW);
            candidatesZ.Add(minZ + halfD);
        }

        for (int i = 0; i < occupied.Count; i++)
        {
            Rect anchor = occupied[i];
            if (onlyMatchingProduct && anchor.data != anchorData)
                continue;
            if (!onlyMatchingProduct && anchorData != null && anchor.data != anchorData)
                continue;

            candidatesX.Add(anchor.maxX + spacing + halfW);
            candidatesZ.Add(anchor.maxZ + spacing + halfD);
            candidatesX.Add(anchor.minX - spacing - halfW);
            candidatesZ.Add(anchor.minZ - spacing - halfD);
        }

        candidatesX.Sort();
        candidatesZ.Sort();

        for (int zi = 0; zi < candidatesZ.Count; zi++)
        {
            float z = candidatesZ[zi];
            if (z - halfD < minZ - 0.0001f || z + halfD > maxZ + 0.0001f) continue;

            for (int xi = 0; xi < candidatesX.Count; xi++)
            {
                float x = candidatesX[xi];
                if (x - halfW < minX - 0.0001f || x + halfW > maxX + 0.0001f) continue;

                Rect candidate = new Rect
                {
                    minX = x - halfW, maxX = x + halfW,
                    minZ = z - halfD, maxZ = z + halfD
                };

                bool overlaps = false;
                for (int j = 0; j < occupied.Count; j++)
                {
                    Rect other = occupied[j];
                    bool separated = candidate.maxX + spacing <= other.minX ||
                                     candidate.minX - spacing >= other.maxX ||
                                     candidate.maxZ + spacing <= other.minZ ||
                                     candidate.minZ - spacing >= other.maxZ;
                    if (!separated) { overlaps = true; break; }
                }

                if (!overlaps)
                {
                    resultX = x;
                    resultZ = z;
                    return true;
                }
            }
        }

        resultX = 0f;
        resultZ = 0f;
        return false;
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
