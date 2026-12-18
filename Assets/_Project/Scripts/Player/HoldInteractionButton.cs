using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class HoldInteractionButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    [Header("References")]
    public Camera playerCamera;
    public ProductInteraction productInteraction;
    public FurnitureController furnitureController;
    public ComputerInteraction computerInteraction;
    public CheckoutStation checkoutStation;
    public Image holdProgressImage;

    [Header("Settings")]
    public float longPressDuration = 1f;
    public float interactionDistance = 4f;

    private bool isPressing;
    private bool holdTriggered;
    private bool startedWhileHoldingShelf;
    private float pressStartTime;
    private ShelfPlacement targetShelf;

    private void Awake()
    {
        SetProgress(0f);
        if (checkoutStation == null)
            checkoutStation = FindFirstObjectByType<CheckoutStation>();
    }

    private void Update()
    {
        if (CheckoutManager.Instance != null && CheckoutManager.Instance.IsActive)
        {
            targetShelf = null;
            SetProgress(0f);
            return;
        }

        if (!isPressing || holdTriggered
            || (productInteraction != null && productInteraction.IsHoldingProduct))
            return;

        // While carrying furniture:
        // - release before one second = attempt placement (handled in OnPointerUp)
        // - hold for one second = cancel the tap action; do not place accidentally.
        if (startedWhileHoldingShelf)
        {
            float carryProgress = longPressDuration <= 0f
                ? 1f
                : Mathf.Clamp01((Time.unscaledTime - pressStartTime) / longPressDuration);
            SetProgress(carryProgress);

            if (carryProgress >= 1f)
            {
                holdTriggered = true;
                SetProgress(0f);
            }
            return;
        }

        if (targetShelf == null)
            return;

        if (GetShelfUnderAim() != targetShelf)
        {
            targetShelf = null;
            SetProgress(0f);
            return;
        }

        float progress = longPressDuration <= 0f
            ? 1f
            : Mathf.Clamp01((Time.unscaledTime - pressStartTime) / longPressDuration);
        SetProgress(progress);

        if (progress >= 1f)
        {
            furnitureController.HoldButton();
            holdTriggered = true;
            targetShelf = null;
            SetProgress(0f);
        }
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        // In checkout mode the same button is a scanner.
        if (CheckoutManager.Instance != null && CheckoutManager.Instance.IsActive)
        {
            isPressing = true;
            holdTriggered = false;
            startedWhileHoldingShelf = false;
            targetShelf = null;
            SetProgress(0f);
            return;
        }

        if (playerCamera == null || productInteraction == null || furnitureController == null)
            return;

        isPressing = true;
        holdTriggered = false;
        pressStartTime = Time.unscaledTime;
        startedWhileHoldingShelf = furnitureController.IsHoldingShelf;
        targetShelf = null;
        SetProgress(0f);

        if (startedWhileHoldingShelf || productInteraction.IsHoldingProduct)
            return;

        targetShelf = GetShelfUnderAim();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (!isPressing)
            return;

        isPressing = false;
        SetProgress(0f);

        CheckoutManager checkout = CheckoutManager.Instance;
        if (checkout != null && checkout.IsActive)
        {
            checkout.TryScanAimedProduct();
            targetShelf = null;
            return;
        }

        if (holdTriggered)
        {
            targetShelf = null;
            return;
        }

        targetShelf = null;

        // A short tap while carrying furniture confirms placement only if the
        // PlacementChecker has marked the current position as valid.
        if (startedWhileHoldingShelf)
        {
            furnitureController.TryPlaceHeldFurniture();
            return;
        }

        if (productInteraction.IsHoldingProduct)
        {
            productInteraction.Interact();
            return;
        }

        if (checkoutStation != null && checkoutStation.TryInteract())
            return;

        if (computerInteraction != null && computerInteraction.TryInteract())
            return;

        // Use the existing Interact button to open/close the store sign.
        if (TryInteractWithStoreSign())
            return;

        if (IsBoxUnderAim())
            productInteraction.Interact();
    }


    private bool TryInteractWithStoreSign()
    {
        if (playerCamera == null)
            return false;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return false;

        StoreOpenCloseController storeController =
            hit.collider.GetComponentInParent<StoreOpenCloseController>();

        return storeController != null && storeController.TryToggleStore();
    }

    private ShelfPlacement GetShelfUnderAim()
    {
        if (playerCamera == null)
            return null;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return null;

        ShelfPlacement shelf = hit.collider.GetComponentInParent<ShelfPlacement>();
        return shelf == null || shelf.IsHeld() ? null : shelf;
    }

    private bool IsBoxUnderAim()
    {
        if (playerCamera == null)
            return false;

        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward,
                out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
            return false;

        Transform current = hit.collider.transform;
        while (current != null)
        {
            if (current.CompareTag("Box"))
                return true;
            current = current.parent;
        }

        return false;
    }

    private void SetProgress(float value)
    {
        if (holdProgressImage == null)
            return;

        holdProgressImage.fillAmount = value;
        holdProgressImage.enabled = value > 0f;
    }
}
