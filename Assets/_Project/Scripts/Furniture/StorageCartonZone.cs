using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Packs complete ProductBox cartons onto a storage shelf.
/// Each carton uses its own measured collider footprint; the next free
/// rectangle is calculated automatically, so carton sizes may differ.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class StorageCartonZone : MonoBehaviour
{
    [SerializeField] private BoxCollider storageArea;
    [SerializeField, Min(0f)] private float spacing = 0.04f;
    [SerializeField, Min(1)] private int maxCartons = 20;
    [SerializeField] private bool alignCartonsToShelf = true;

    private readonly List<ProductBox> storedCartons = new List<ProductBox>();

    private struct Footprint
    {
        public float minX, maxX, minZ, maxZ;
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

        // Rebuild the occupied list from cartons already parented to this shelf.
        ProductBox[] existing = GetComponentsInChildren<ProductBox>(true);
        foreach (ProductBox carton in existing)
            if (carton != null && carton.transform != transform && !storedCartons.Contains(carton))
                storedCartons.Add(carton);
    }

    public bool CanStore(ProductBox carton)
    {
        Vector3 position;
        return TryFindPosition(carton, out position);
    }

    public bool TryStore(ProductBox carton)
    {
        Vector3 localPosition;
        if (!TryFindPosition(carton, out localPosition))
            return false;

        BoxCollider cartonCollider = carton.GetComponent<BoxCollider>();

        // Preserve world scale while parenting to the shelf.
        Vector3 worldScale = carton.transform.lossyScale;
        carton.transform.SetParent(transform, true);
        Vector3 parentScale = transform.lossyScale;
        carton.transform.localScale = new Vector3(
            SafeDivide(worldScale.x, parentScale.x),
            SafeDivide(worldScale.y, parentScale.y),
            SafeDivide(worldScale.z, parentScale.z));

        if (alignCartonsToShelf)
            carton.transform.localRotation = Quaternion.identity;

        // localPosition is the target collider center; compensate for collider.center
        // so the carton bottom rests on the shelf surface.
        Vector3 scaledCenter = Vector3.Scale(cartonCollider.center, carton.transform.localScale);
        carton.transform.localPosition = localPosition - scaledCenter;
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

    private bool TryFindPosition(ProductBox carton, out Vector3 localPosition)
    {
        localPosition = Vector3.zero;
        if (carton == null || storageArea == null)
            return false;

        Cleanup();

        if (!storedCartons.Contains(carton) && storedCartons.Count >= maxCartons)
            return false;

        BoxCollider cartonCollider = carton.GetComponent<BoxCollider>();
        if (cartonCollider == null)
            return false;

        Vector3 size = Vector3.Scale(cartonCollider.size,
            new Vector3(Mathf.Abs(carton.transform.lossyScale.x),
                        Mathf.Abs(carton.transform.lossyScale.y),
                        Mathf.Abs(carton.transform.lossyScale.z)));

        // Cartons are aligned to the shelf, so their own X/Z dimensions define
        // the footprint. No fixed carton count is used.
        float halfX = size.x * 0.5f;
        float halfZ = size.z * 0.5f;
        Vector3 areaSize = storageArea.size;
        Vector3 areaCenter = storageArea.center;

        float areaMinX = areaCenter.x - areaSize.x * 0.5f;
        float areaMaxX = areaCenter.x + areaSize.x * 0.5f;
        float areaMinZ = areaCenter.z - areaSize.z * 0.5f;
        float areaMaxZ = areaCenter.z + areaSize.z * 0.5f;

        if (size.x > areaSize.x || size.z > areaSize.z)
            return false;

        List<float> candidateX = new List<float> { areaMinX + halfX };
        List<float> candidateZ = new List<float> { areaMinZ + halfZ };
        List<Footprint> occupied = new List<Footprint>();

        for (int i = 0; i < storedCartons.Count; i++)
        {
            ProductBox existing = storedCartons[i];
            if (existing == null || existing == carton) continue;

            Footprint rect;
            if (!GetFootprint(existing, out rect)) continue;
            occupied.Add(rect);

            candidateX.Add(rect.maxX + spacing + halfX);
            candidateX.Add(rect.minX - spacing - halfX);
            candidateZ.Add(rect.maxZ + spacing + halfZ);
            candidateZ.Add(rect.minZ - spacing - halfZ);
        }

        candidateX.Sort();
        candidateZ.Sort();

        // First-fit search across edges of already occupied cartons.
        // A candidate is accepted only when the entire footprint is inside
        // the shelf area and does not overlap any other carton.
        for (int zi = 0; zi < candidateZ.Count; zi++)
        {
            float z = candidateZ[zi];
            if (z - halfZ < areaMinZ - 0.0001f || z + halfZ > areaMaxZ + 0.0001f)
                continue;

            for (int xi = 0; xi < candidateX.Count; xi++)
            {
                float x = candidateX[xi];
                if (x - halfX < areaMinX - 0.0001f || x + halfX > areaMaxX + 0.0001f)
                    continue;

                bool overlaps = false;
                for (int oi = 0; oi < occupied.Count; oi++)
                {
                    Footprint other = occupied[oi];
                    bool separated = x + halfX + spacing <= other.minX ||
                                     x - halfX - spacing >= other.maxX ||
                                     z + halfZ + spacing <= other.minZ ||
                                     z - halfZ - spacing >= other.maxZ;
                    if (!separated)
                    {
                        overlaps = true;
                        break;
                    }
                }

                if (overlaps) continue;

                float topY = areaCenter.y + areaSize.y * 0.5f;
                localPosition = new Vector3(x, topY + size.y * 0.5f, z);
                return true;
            }
        }

        return false;
    }

    private bool GetFootprint(ProductBox carton, out Footprint footprint)
    {
        footprint = new Footprint();
        if (carton == null || storageArea == null) return false;

        BoxCollider box = carton.GetComponent<BoxCollider>();
        if (box == null) return false;

        // Convert the world collider bounds corners into storage-zone local space.
        Bounds world = box.bounds;
        Vector3 min = world.min;
        Vector3 max = world.max;
        bool first = true;

        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = new Vector3(
                (i & 1) == 0 ? min.x : max.x,
                (i & 2) == 0 ? min.y : max.y,
                (i & 4) == 0 ? min.z : max.z);
            Vector3 local = transform.InverseTransformPoint(corner);

            if (first)
            {
                footprint.minX = footprint.maxX = local.x;
                footprint.minZ = footprint.maxZ = local.z;
                first = false;
            }
            else
            {
                footprint.minX = Mathf.Min(footprint.minX, local.x);
                footprint.maxX = Mathf.Max(footprint.maxX, local.x);
                footprint.minZ = Mathf.Min(footprint.minZ, local.z);
                footprint.maxZ = Mathf.Max(footprint.maxZ, local.z);
            }
        }

        return !first;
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
