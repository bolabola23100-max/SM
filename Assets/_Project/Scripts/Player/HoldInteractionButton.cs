using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public class HoldInteractionButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    [Header("References")]
    public Camera playerCamera;
    public ProductInteraction productInteraction;
    public FurnitureController furnitureController;
    public ComputerInteraction computerInteraction;
    public Image holdProgressImage;
    [Header("Interaction Feedback")]
    [SerializeField] private TMP_Text interactionMessageText;

    [Header("Settings")]
    public float longPressDuration = 1f;
    public float interactionDistance = 4f;

    private bool isPressing;
    private bool holdTriggered;
    private bool startedWhileHoldingShelf;
    private float pressStartTime;
    private ShelfPlacement targetShelf;

    private static Sprite generatedRingSprite;

    private void ConfigureProgressRing()
    {
        if (holdProgressImage == null)
            return;

        if (generatedRingSprite == null)
        {
            const int resolution = 128;
            const float outerRadius = 0.48f;
            const float innerRadius = 0.34f;
            Texture2D texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
            texture.name = "Generated Hollow Progress Ring";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;

            Color[] pixels = new Color[resolution * resolution];
            for (int y = 0; y < resolution; y++)
            {
                for (int x = 0; x < resolution; x++)
                {
                    float dx = (x + 0.5f) / resolution - 0.5f;
                    float dy = (y + 0.5f) / resolution - 0.5f;
                    float radius = Mathf.Sqrt(dx * dx + dy * dy);
                    float outer = Mathf.Clamp01((outerRadius - radius) * resolution + 0.5f);
                    float inner = Mathf.Clamp01((radius - innerRadius) * resolution + 0.5f);
                    pixels[y * resolution + x] = new Color(1f, 1f, 1f, outer * inner);
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            generatedRingSprite = Sprite.Create(texture, new Rect(0, 0, resolution, resolution),
                new Vector2(0.5f, 0.5f), resolution);
            generatedRingSprite.name = "Generated Hollow Progress Ring";
        }

        holdProgressImage.sprite = generatedRingSprite;
        holdProgressImage.type = Image.Type.Filled;
        holdProgressImage.fillMethod = Image.FillMethod.Radial360;
        holdProgressImage.fillOrigin = (int)Image.Origin360.Top;
        holdProgressImage.fillClockwise = true;
        holdProgressImage.preserveAspect = true;
        holdProgressImage.fillAmount = 0f;
        holdProgressImage.enabled = false;
    }

    private void Awake()
    {
        ConfigureProgressRing();
        SetProgress(0f);
    }

    private void Update()
    {
        if (CheckoutManager.ActiveCheckout != null && CheckoutManager.ActiveCheckout.IsActive)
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
        if (CheckoutManager.ActiveCheckout != null && CheckoutManager.ActiveCheckout.IsActive)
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

        CheckoutManager checkout = CheckoutManager.ActiveCheckout;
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

        CheckoutStation aimedStation = GetStationUnderAim();
        if (aimedStation != null)
        {
            if (aimedStation.IsReservedByWorker)
            {
                ShowInteractionMessage("A worker is using this register");
                return;
            }
            aimedStation.TryInteract();
            return;
        }

        if (computerInteraction != null && computerInteraction.TryInteract())
            return;

        // Use the existing Interact button to open/close the store sign.
        if (TryInteractWithStoreSign())
            return;

        if (IsBoxUnderAim())
            productInteraction.Interact();
    }




    private void ShowInteractionMessage(string message)
    {
        Debug.LogWarning(message);
        if (interactionMessageText == null) return;
        interactionMessageText.text = message;
        interactionMessageText.gameObject.SetActive(true);
        CancelInvoke(nameof(ClearInteractionMessage));
        Invoke(nameof(ClearInteractionMessage), 2.5f);
    }

    private void ClearInteractionMessage()
    {
        if (interactionMessageText != null) interactionMessageText.text = string.Empty;
    }

    private CheckoutStation GetStationUnderAim()
    {
        if (playerCamera == null) return null;
        if (!Physics.Raycast(playerCamera.transform.position, playerCamera.transform.forward, out RaycastHit hit, interactionDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return null;
        return hit.collider.GetComponentInParent<CheckoutStation>();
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
