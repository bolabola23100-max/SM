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
    private ProductData shownData;
    private Camera playerCamera;

    [Header("Price Card Layout (Inspector)")]
    [Tooltip("Card width in world meters, independent of the shelf scale.")]
    [SerializeField, Min(0.01f)] private float cardWidthMeters = 0.22f;
    [Tooltip("Card height in world meters, independent of the shelf scale.")]
    [SerializeField, Min(0.01f)] private float cardHeightMeters = 0.08f;
    [Tooltip("How far below the bottom edge of the ShelfZone the card sits, in world meters.")]
    [SerializeField, Min(0f)] private float dropBelowShelf = 0.015f;
    [Tooltip("Small offset toward the front edge of the shelf, in world meters.")]
    [SerializeField] private float frontOffset = 0f;
    [Tooltip("Move the price card left or right along the shelf front, in world meters. Positive moves to the card right.")]
    [SerializeField] private float horizontalOffsetMeters = 0f;
    [Tooltip("Additional local rotation in degrees, applied after the automatic front-facing rotation.")]
    [SerializeField] private Vector3 cardLocalRotation = Vector3.zero;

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

        // In Edit Mode, keep the placement preview visible when the shelf is empty.
        // In Play Mode, visibility is controlled by Refresh and the runtime empty-shelf option.
        if (zone == null) zone = GetComponent<ShelfZone>();
        if (cardRoot != null)
            Refresh(zone);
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

        Canvas canvas = cardRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;
        cardRoot.AddComponent<GraphicRaycaster>();

        RectTransform rect = cardRoot.GetComponent<RectTransform>();
        // UI layout units are kept separate from the real-world dimensions.
        rect.sizeDelta = new Vector2(220f, 80f);

        GameObject panel = CreateUIObject("CardBackground", cardRoot.transform, typeof(Image));
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        Stretch(panelRect);
        panel.GetComponent<Image>().color = new Color(0.035f, 0.12f, 0.16f, 0.96f);

        GameObject iconObject = CreateUIObject("ProductIcon", panel.transform, typeof(Image));
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(7f, 0f);
        iconRect.sizeDelta = new Vector2(58f, 58f);
        iconImage = iconObject.GetComponent<Image>();
        iconImage.preserveAspect = true;
        iconImage.raycastTarget = false;

        countText = MakeText(panel.transform, "On shelf: 0", 26,
            new Vector2(72f, -8f), new Vector2(140f, 30f), TextAlignmentOptions.Left);
        priceText = MakeText(panel.transform, "Price: --", 26,
            new Vector2(72f, -42f), new Vector2(140f, 30f), TextAlignmentOptions.Left);

        ApplyCardLayout();
        cardRoot.SetActive(!Application.isPlaying && showEditorPreviewWhenEmpty);
    }

    private void ApplyCardLayout()
    {
        if (cardRoot == null) return;

        Vector3 frontDirection = zone != null ? zone.CustomerStandPosition - transform.position : transform.forward;
        frontDirection.y = 0f;
        if (frontDirection.sqrMagnitude < 0.001f) frontDirection = transform.forward;
        Vector3 flatFront = Vector3.ProjectOnPlane(frontDirection, Vector3.up).normalized;
        if (flatFront.sqrMagnitude < 0.001f)
            flatFront = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;

        BoxCollider zoneCollider = zone != null ? zone.GetComponent<BoxCollider>() : null;
        Bounds zoneBounds = zoneCollider != null
            ? zoneCollider.bounds
            : new Bounds(transform.position, Vector3.one * 0.5f);

        // Put the card just below the zone's lower edge and flush with its front edge.
        float frontReach = Mathf.Abs(flatFront.x) * zoneBounds.extents.x
                         + Mathf.Abs(flatFront.z) * zoneBounds.extents.z;
        float worldWidth = Mathf.Max(0.01f, cardWidthMeters);
        float worldHeight = Mathf.Max(0.01f, cardHeightMeters);
        cardRoot.transform.rotation =
            Quaternion.LookRotation(-flatFront, Vector3.up) * Quaternion.Euler(cardLocalRotation);

        Vector3 cardPosition = zoneBounds.center
            + flatFront * (frontReach + frontOffset)
            + Vector3.down * (zoneBounds.extents.y + dropBelowShelf + worldHeight * 0.5f)
            + cardRoot.transform.right * horizontalOffsetMeters;

        cardRoot.transform.position = cardPosition;

        // Convert desired world dimensions into local scale to cancel the shelf's lossy scale.
        Vector3 parentScale = transform.lossyScale;
        float sx = Mathf.Max(0.0001f, Mathf.Abs(parentScale.x));
        float sy = Mathf.Max(0.0001f, Mathf.Abs(parentScale.y));
        float sz = Mathf.Max(0.0001f, Mathf.Abs(parentScale.z));
        cardRoot.transform.localScale = new Vector3(
            worldWidth / 220f / sx,
            worldHeight / 80f / sy,
            0.001f / sz);

        RectTransform rect = cardRoot.GetComponent<RectTransform>();
        if (rect != null) rect.sizeDelta = new Vector2(220f, 80f);

        BoxCollider box = cardRoot.GetComponent<BoxCollider>();
        if (box != null) box.size = new Vector3(220f, 80f, 1f);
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
        text.enableAutoSizing = true; text.fontSizeMin = 12f; text.fontSizeMax = size;
        return text;
    }
}
