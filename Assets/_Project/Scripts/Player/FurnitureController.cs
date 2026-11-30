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

    /// <summary>Called when a carton is opened. Furniture stays on the floor until the player holds Interact while aiming at it.</summary>
    public void BeginHolding(ShelfPlacement shelf)
    {
        if (shelf == null || heldShelf != null)
            return;

        availableShelf = shelf;
        shelf.playerCamera = playerCamera;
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