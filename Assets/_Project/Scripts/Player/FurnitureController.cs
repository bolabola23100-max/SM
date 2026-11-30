using UnityEngine;

public class FurnitureController : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;

    [Header("Settings")]
    public float interactionDistance = 4f;

    [Header("UI")]
    [Tooltip("Cancel button stays hidden until furniture is actually picked up with Hold.")]
    public GameObject cancelButton;

    private ShelfPlacement heldShelf;
    private ShelfPlacement availableShelf;

    public bool IsHoldingShelf => heldShelf != null;

    private void Awake()
    {
        if (cancelButton == null)
        {
            GameObject found = GameObject.Find("CancelButton");
            if (found != null) cancelButton = found;
        }

        SetCancelButtonVisible(false);
    }

    private void SetCancelButtonVisible(bool visible)
    {
        if (cancelButton != null && cancelButton.activeSelf != visible)
            cancelButton.SetActive(visible);
    }

    /// <summary>Registers newly unpacked furniture as the active placement preview.</summary>
    public void BeginHolding(ShelfPlacement shelf)
    {
        if (shelf == null)
            return;

        // Unpacking a carton only makes the furniture available to pick up.
        // It must remain on the ground until the player holds the Interact button.
        availableShelf = shelf;
        if (playerCamera != null)
            availableShelf.playerCamera = playerCamera;

        SetCancelButtonVisible(false);
    }

    public void HoldButton()
    {
        if (playerCamera == null)
            return;

        if (heldShelf == null)
        {
            TryPickupShelf();
            return;
        }

        if (heldShelf.CanPlace())
        {
            heldShelf.ConfirmPlacement();
            heldShelf = null;
            SetCancelButtonVisible(false);
        }
    }

    private void TryPickupShelf()
    {
        if (playerCamera == null)
            return;

        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);

        if (!Physics.Raycast(
                ray,
                out RaycastHit hit,
                interactionDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return;

        ShelfPlacement shelf = hit.collider.GetComponentInParent<ShelfPlacement>();
        if (shelf == null || shelf.IsHeld())
            return;

        // The shelf can come from its own prefab/scene, so inject the active player camera when picked up.
        shelf.playerCamera = playerCamera;
        shelf.PickUp();
        heldShelf = shelf;
        if (availableShelf == shelf)
            availableShelf = null;
        SetCancelButtonVisible(true);
    }

    public void RotateButton()
    {
        if (heldShelf != null)
            heldShelf.RotateShelf();
    }

    public void CancelButton()
    {
        if (heldShelf == null)
            return;

        heldShelf.CancelPlacement();
        heldShelf = null;
        SetCancelButtonVisible(false);
    }
}