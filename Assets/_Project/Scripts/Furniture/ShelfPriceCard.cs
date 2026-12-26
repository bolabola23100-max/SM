using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>Small world-space price card attached to an individual ShelfZone.</summary>
[DisallowMultipleComponent]
[ExecuteAlways]
public class ShelfPriceCard : MonoBehaviour
{
    private ShelfZone zone;
    private GameObject cardRoot;
    private Image iconImage;
    private TMP_Text countText, priceText;
    private Button cardButton;
    private ProductData shownData;
    private Camera playerCamera;

    [Header("Price Card Layout (Inspector)")]
    [Tooltip("Small gap below the ShelfZone trigger, in world units.")]
    [SerializeField, Min(0f)] private float gapBelowShelfZone = 0.04f;
    [Tooltip("Extra distance toward the customer/front of the shelf, in world units.")]
    [SerializeField, Min(0f)] private float frontOffset = 0.04f;
    [Tooltip("Additional local rotation in degrees, applied after the automatic front-facing rotation.")]
    [SerializeField] private Vector3 cardLocalRotation = Vector3.zero;
    [Tooltip("Width and height of the world-space price card in canvas units.")]
    [SerializeField] private Vector2 cardSize = new Vector2(300f, 110f);
    [Tooltip("Overall world-space scale of the price card.")]
    [SerializeField, Min(0.0001f)] private float cardWorldScale = 0.0025f;
    [Tooltip("Show a placement preview in the Unity Editor even when the shelf is empty. The preview is not shown in Play Mode unless the runtime option below is enabled.")]
    [SerializeField] private bool showEditorPreviewWhenEmpty = true;
    [Tooltip("Keep the card visible during Play Mode even when no products are on this shelf.")]
    [SerializeField] private bool showInPlayModeWhenEmpty = false;

    private void Awake()
    {
        zone = GetComponent<ShelfZone>();
        if (zone == null) return;
        BuildCard();
    }

    private void OnValidate()
    {
        if (cardRoot != null)
            ApplyCardLayout();
        if (!Application.isPlaying && cardRoot != null)
            cardRoot.SetActive(showEditorPreviewWhenEmpty);
    }

    private void OnEnable()
    {
        if (zone == null) zone = GetComponent<ShelfZone>();
        // Build the card in Edit Mode so it is visible without entering Play Mode.
        if (zone != null && cardRoot == null) BuildCard();
        if (Application.isPlaying)
        {
            if (zone != null) zone.ContentsChanged += Refresh;
            if (ProductDatabase.Instance != null) ProductDatabase.Instance.PricingChanged += OnPricingChanged;
        }
        Refresh(zone);
    }

    private void OnDisable()
    {
        if (!Application.isPlaying) return;
        if (zone != null) zone.ContentsChanged -= Refresh;
        if (ProductDatabase.Instance != null) ProductDatabase.Instance.PricingChanged -= OnPricingChanged;
    }

    private void Start()
    {
        playerCamera = Camera.main;
        Refresh(zone);
    }

    private void Update()
    {
        if (!Application.isPlaying) return;
        if (cardRoot == null || !cardRoot.activeInHierarchy || shownData == null) return;
        if (ShelfPriceEditorUI.IsOpen) return;
        if (playerCamera == null) playerCamera = Camera.main;
        if (playerCamera == null) return;

        bool pressed = false;
        Vector2 screenPosition = Vector2.zero;
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
        {
            pressed = true;
            screenPosition = Mouse.current.position.ReadValue();
        }
        else if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
        {
            pressed = true;
            screenPosition = Touchscreen.current.primaryTouch.position.ReadValue();
        }

        if (!pressed) return;
        Ray ray = playerCamera.ScreenPointToRay(screenPosition);
        if (Physics.Raycast(ray, out RaycastHit hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide) &&
            hit.collider != null && (hit.collider.transform == cardRoot.transform || hit.collider.transform.IsChildOf(cardRoot.transform)))
        {
            ShelfPriceEditorUI.Show(zone, shownData);
        }
    }

    private void BuildCard()
    {
        cardRoot = new GameObject("ShelfPriceCard", typeof(RectTransform), typeof(BoxCollider));
        cardRoot.transform.SetParent(transform, false);
        Vector3 frontDirection = zone != null ? zone.CustomerStandPosition - transform.position : transform.forward;
        frontDirection.y = 0f;
        if (frontDirection.sqrMagnitude < 0.001f) frontDirection = transform.forward;
        Vector3 flatFront = Vector3.ProjectOnPlane(frontDirection, Vector3.up).normalized;
        if (flatFront.sqrMagnitude < 0.001f) flatFront = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        BoxCollider zoneCollider = zone != null ? zone.GetComponent<BoxCollider>() : null;
        Bounds zoneBounds = zoneCollider != null ? zoneCollider.bounds : new Bounds(transform.position, Vector3.one * 0.5f);
        float frontReach = Mathf.Abs(flatFront.x) * zoneBounds.extents.x + Mathf.Abs(flatFront.z) * zoneBounds.extents.z;
        float cardHeight = cardSize.y * cardWorldScale * Mathf.Abs(transform.lossyScale.y);
        Vector3 cardPosition = zoneBounds.center
            + flatFront * (frontReach + frontOffset)
            + Vector3.down * (zoneBounds.extents.y + cardHeight * 0.5f + gapBelowShelfZone);
        cardRoot.transform.position = cardPosition;
        cardRoot.transform.rotation = Quaternion.LookRotation(flatFront, Vector3.up) * Quaternion.Euler(cardLocalRotation);
        BoxCollider cardCollider = cardRoot.GetComponent<BoxCollider>();
        cardCollider.isTrigger = true;
        ApplyCardLayout();

        Canvas canvas = cardRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;
        cardRoot.AddComponent<GraphicRaycaster>();
        RectTransform rect = cardRoot.GetComponent<RectTransform>();
        rect.sizeDelta = cardSize;
        cardRoot.transform.localScale = Vector3.one * cardWorldScale;

        GameObject panel = CreateUIObject("CardBackground", cardRoot.transform, typeof(Image));
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        Stretch(panelRect);
        panel.GetComponent<Image>().color = new Color(0.035f, 0.12f, 0.16f, 0.96f);

        GameObject buttonObject = CreateUIObject("CardClickArea", panel.transform, typeof(Image), typeof(Button));
        RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
        Stretch(buttonRect);
        Image buttonImage = buttonObject.GetComponent<Image>();
        buttonImage.color = new Color(1f, 1f, 1f, 0.001f);
        cardButton = buttonObject.GetComponent<Button>();
        cardButton.targetGraphic = buttonImage;
        cardButton.onClick.AddListener(OpenEditor);

        GameObject iconObject = CreateUIObject("ProductIcon", panel.transform, typeof(Image));
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f); iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f); iconRect.anchoredPosition = new Vector2(10f, 0f);
        iconRect.sizeDelta = new Vector2(76f, 76f);
        iconImage = iconObject.GetComponent<Image>();
        iconImage.preserveAspect = true;
        iconImage.raycastTarget = false;

        countText = MakeText(panel.transform, "On shelf: 0", 20, new Vector2(96f, -24f), new Vector2(194f, 28f), TextAlignmentOptions.Left);
        priceText = MakeText(panel.transform, "Price: --", 22, new Vector2(96f, -62f), new Vector2(194f, 30f), TextAlignmentOptions.Left);
        cardRoot.SetActive(!Application.isPlaying && showEditorPreviewWhenEmpty);
    }

    private void ApplyCardLayout()
    {
        if (cardRoot == null) return;
        Vector3 frontDirection = zone != null ? zone.CustomerStandPosition - transform.position : transform.forward;
        frontDirection.y = 0f;
        if (frontDirection.sqrMagnitude < 0.001f) frontDirection = transform.forward;
        Vector3 flatFront = Vector3.ProjectOnPlane(frontDirection, Vector3.up).normalized;
        if (flatFront.sqrMagnitude < 0.001f) flatFront = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        BoxCollider zoneCollider = zone != null ? zone.GetComponent<BoxCollider>() : null;
        Bounds zoneBounds = zoneCollider != null ? zoneCollider.bounds : new Bounds(transform.position, Vector3.one * 0.5f);
        float frontReach = Mathf.Abs(flatFront.x) * zoneBounds.extents.x + Mathf.Abs(flatFront.z) * zoneBounds.extents.z;
        float cardHeight = cardSize.y * cardWorldScale * Mathf.Abs(transform.lossyScale.y);
        Vector3 cardPosition = zoneBounds.center
            + flatFront * (frontReach + frontOffset)
            + Vector3.down * (zoneBounds.extents.y + cardHeight * 0.5f + gapBelowShelfZone);
        cardRoot.transform.position = cardPosition;
        cardRoot.transform.rotation = Quaternion.LookRotation(flatFront, Vector3.up);
        cardRoot.transform.localScale = Vector3.one * cardWorldScale;
        RectTransform rect = cardRoot.GetComponent<RectTransform>();
        if (rect != null) rect.sizeDelta = cardSize;
        BoxCollider box = cardRoot.GetComponent<BoxCollider>();
        if (box != null) box.size = new Vector3(cardSize.x, cardSize.y, 2f);
    }

    private void Refresh(ShelfZone changedZone)
    {
        if (zone == null || cardRoot == null) return;
        ProductData data = zone.StoredProductData;
        int count = zone.ProductCount;
        shownData = count > 0 ? data : null;
        bool hasProduct = count > 0 && data != null;
        bool showEmptyPreview = Application.isPlaying ? showInPlayModeWhenEmpty : showEditorPreviewWhenEmpty;
        cardRoot.SetActive(hasProduct || showEmptyPreview);
        if (!hasProduct)
        {
            iconImage.enabled = false;
            countText.text = "On shelf: 0";
            priceText.text = "Price: --";
            return;
        }

        iconImage.sprite = data.productIcon;
        iconImage.enabled = data.productIcon != null;
        countText.text = "On shelf: " + count;
        float sell = ProductDatabase.Instance != null
            ? ProductDatabase.Instance.GetSellPrice(data.productId)
            : data.buyPrice;
        priceText.text = "Price: $" + sell.ToString("0.00");
    }

    private void OnPricingChanged(string productId)
    {
        if (shownData != null && string.Equals(shownData.productId, productId, StringComparison.OrdinalIgnoreCase))
            Refresh(zone);
    }

    private void OpenEditor()
    {
        if (zone != null && shownData != null) ShelfPriceEditorUI.Show(zone, shownData);
    }

    private static GameObject CreateUIObject(string name, Transform parent, params Type[] components)
    {
        GameObject go = new GameObject(name, components);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
    }

    private static TMP_Text MakeText(Transform parent, string value, int size, Vector2 pos, Vector2 dimensions, TextAlignmentOptions alignment)
    {
        GameObject go = CreateUIObject("Text_" + Guid.NewGuid().ToString("N"), parent, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f); rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f); rect.anchoredPosition = pos; rect.sizeDelta = dimensions;
        TMP_Text text = go.GetComponent<TMP_Text>();
        text.text = value; text.font = TMP_Settings.defaultFontAsset; text.fontSize = size;
        text.alignment = alignment; text.color = Color.white; text.raycastTarget = false;
        return text;
    }
}
