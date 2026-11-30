using UnityEngine;

/// <summary>
/// Destroys discarded product cartons that enter this bin.
/// Attach this component to the trash bin object, which must have a trigger collider.
/// </summary>
[DisallowMultipleComponent]
public sealed class TrashBin : MonoBehaviour
{
    private void OnTriggerEnter(Collider other)
    {
        if (other == null)
            return;

        // Only cartons are accepted. Loose products and customers are ignored.
        ProductBox carton = other.GetComponentInParent<ProductBox>();
        if (carton == null)
            return;

        GameObject cartonObject = carton.gameObject;
        if (cartonObject == null)
            return;

        // Stop physics and hide it immediately; Destroy releases the GameObject
        // and its carton visuals/slot objects at the end of the frame.
        Rigidbody body = carton.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.detectCollisions = false;
            body.isKinematic = true;
        }

        cartonObject.SetActive(false);
        Destroy(cartonObject);
    }
}
