using UnityEngine;

public class FurnitureController : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;

    [Header("Settings")]
    public float interactionDistance = 4f;

    [Header("UI")]
    [Tooltip("Shown while furniture picked up from the floor is being carried.")]
    public GameObject cancelButton;

    private ShelfPlacement heldShelf;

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

    /// <summary>Called when a furniture carton opens. The furniture immediately enters the player's hands.</summary>
    public void BeginHolding(ShelfPlacement shelf)
    {
        if (shelf == null || playerCamera == null || heldShelf != null)
            return;

        shelf.playerCamera = playerCamera;
        shelf.PickUp();
        heldShelf = shelf;

        // Furniture taken directly from a shipping carton cannot be cancelled back into that carton.
        SetCancelButtonVisible(false);
    }

    /// <summary>
    /// Called after a one-second hold while aiming at furniture on the floor.
    /// The furniture is picked up; it is not placed by this method.
    /// </summary>
    public void HoldButton()
    {
        if (heldShelf != null || playerCamera == null)
            return;

        TryPickupShelf();
    }

    /// <summary>A normal tap while carrying furniture places it only when the preview is valid.</summary>
    public bool TryPlaceHeldFurniture()
    {
        if (heldShelf == null || !heldShelf.CanPlace())
            return false;

        heldShelf.ConfirmPlacement();
        heldShelf = null;
        SetCancelButtonVisible(false);
        return true;
    }

    private void TryPickupShelf()
    {
        if (playerCamera == null || heldShelf != null)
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

        // Works for any furniture prefab that has ShelfPlacement, not just shelves.
        shelf.playerCamera = playerCamera;
        shelf.PickUp();
        heldShelf = shelf;

        // Furniture picked up again from the floor can be cancelled.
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
