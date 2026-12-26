using UnityEngine;

/// <summary>
/// Destroys discarded product cartons that enter this bin.
/// Attach this component to the trash bin object, which must have a trigger collider.
/// </summary>
[DisallowMultipleComponent]
public sealed class TrashBin : MonoBehaviour
{
    public Vector3 GetDropPoint()
    {
        Collider binCollider = GetComponentInChildren<Collider>();
        return binCollider != null ? binCollider.bounds.center : transform.position + Vector3.up * 0.5f;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other == null) return;
        ProductBox carton = other.GetComponentInParent<ProductBox>();
        if (carton != null) Discard(carton);
    }

    public void Discard(ProductBox carton)
    {
        if (carton == null) return;
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.detectCollisions = false;
            body.isKinematic = true;
        }

        carton.gameObject.SetActive(false);
        Destroy(carton.gameObject);
    }
}
