using UnityEngine;

public class FurnitureController : MonoBehaviour
{
    [Header("References")]
    public Camera playerCamera;

    [Header("Settings")]
    public float interactionDistance = 4f;

    [Header("UI")]
    [Tooltip("Shown while furniture is being carried.")]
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

    /// <summary>When the carton opens, the furniture immediately enters the player's hands.</summary>
    public void BeginHolding(ShelfPlacement shelf)
    {
        if (shelf == null || playerCamera == null || heldShelf != null)
            return;

        availableShelf = null;
        shelf.playerCamera = playerCamera;
        shelf.PickUp();
        heldShelf = shelf;
        // First pickup directly from the shipping carton: Cancel stays hidden.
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
            availableShelf = null;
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
        if (shelf == null || shelf.IsHeld() || availableShelf == null || shelf != availableShelf)
            return;

        // The shelf can come from its own prefab/scene, so inject the active player camera when picked up.
        shelf.playerCamera = playerCamera;
        shelf.PickUp();
        heldShelf = shelf;
        // Second pickup from the floor: now allow the player to cancel carrying.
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
        availableShelf = null;
        SetCancelButtonVisible(false);
    }
}