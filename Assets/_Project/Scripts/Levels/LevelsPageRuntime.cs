using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>Runtime-only level screen. The screen is built here; the entry button can remain hand-made.</summary>
public class LevelsPageRuntime : MonoBehaviour
{
    [SerializeField] private bool createEntryButton = true;
    [SerializeField] private Vector2 buttonOffset = new Vector2(18, 18);

    private Canvas canvas;
    private GameObject panel;
    private LevelProgressionManager manager;
    private TMP_Text statusText;

    private readonly Dictionary<int, Image> cardImages = new Dictionary<int, Image>();
    private readonly Dictionary<int, TMP_Text> cardStateTexts = new Dictionary<int, TMP_Text>();
    private readonly Dictionary<int, Button> claimButtons = new Dictionary<int, Button>();
    private readonly Dictionary<int, TMP_Text> claimButtonTexts = new Dictionary<int, TMP_Text>();

    private readonly Color lockedCardColor = new Color(0.15f, 0.18f, 0.22f, 1f);
    private readonly Color unlockedCardColor = new Color(0.12f, 0.34f, 0.25f, 1f);
    private readonly Color currentCardColor = new Color(0.22f, 0.48f, 0.29f, 1f);
    private readonly Color claimColor = new Color(0.08f, 0.72f, 0.34f, 1f);
    private readonly Color disabledButtonColor = new Color(0.28f, 0.32f, 0.36f, 1f);

    private void Start()
    {
        manager = LevelProgressionManager.Instance;
        if (manager == null)
        {
            Debug.LogWarning("LevelsPageRuntime: LevelProgressionManager not found.");
            return;
        }

        CreateCanvas();
        if (createEntryButton)
            CreateEntryButton();

        manager.XPChanged += Refresh;
        manager.LevelUp += HandleLevelUp;
        manager.RewardClaimed += HandleRewardClaimed;
    }

    private void OnDestroy()
    {
        if (manager == null) return;
        manager.XPChanged -= Refresh;
        manager.LevelUp -= HandleLevelUp;
        manager.RewardClaimed -= HandleRewardClaimed;
    }

    private void CreateCanvas()
    {
        GameObject go = new GameObject("LevelsRuntimeCanvas",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 80;

        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
    }

    private void CreateEntryButton()
    {
        Button button = MakeButton(canvas.transform, "LEVELS", new Vector2(220, 100),
            Vector2.zero, Vector2.zero, new Color(0.12f, 0.42f, 0.28f));
        button.GetComponent<RectTransform>().anchoredPosition = buttonOffset;
        button.onClick.AddListener(Open);
    }

    public void Open()
    {
        if (manager == null) manager = LevelProgressionManager.Instance;
        if (manager == null) return;

        if (panel != null)
        {
            panel.SetActive(true);
            Refresh(manager.TotalXP, manager.CurrentLevel);
            return;
        }

        panel = new GameObject("LevelsPanel", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.04f, 0.04f);
        panelRect.anchorMax = new Vector2(0.96f, 0.96f);
        panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = new Color(0.055f, 0.075f, 0.10f, 0.98f);

        AddText(panel.transform, "LEVEL PROGRESSION", 36, new Vector2(0, -38),
            new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
            new Vector2(900, 80), TextAlignmentOptions.Center);

        statusText = AddText(panel.transform, "", 24, new Vector2(0, -105),
            new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0.5f, 1),
            new Vector2(900, 55), TextAlignmentOptions.Center);

        Button close = MakeButton(panel.transform, "CLOSE", new Vector2(180, 68),
            new Vector2(1, 1), new Vector2(1, 1), new Color(0.45f, 0.18f, 0.18f));
        close.GetComponent<RectTransform>().anchoredPosition = new Vector2(-18, -18);
        close.onClick.AddListener(() => panel.SetActive(false));

        GameObject scrollObject = new GameObject("LevelScroll",
            typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollObject.transform.SetParent(panel.transform, false);
        RectTransform scrollRect = scrollObject.GetComponent<RectTransform>();
        scrollRect.anchorMin = new Vector2(0.035f, 0.055f);
        scrollRect.anchorMax = new Vector2(0.965f, 0.83f);
        scrollRect.offsetMin = scrollRect.offsetMax = Vector2.zero;
        scrollObject.GetComponent<Image>().color = new Color(0.10f, 0.13f, 0.17f, 1f);

        GameObject viewport = new GameObject("Viewport",
            typeof(RectTransform), typeof(Image), typeof(Mask));
        viewport.transform.SetParent(scrollObject.transform, false);
        RectTransform viewportRect = viewport.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = viewportRect.offsetMax = Vector2.zero;
        viewport.GetComponent<Image>().color = Color.white;
        viewport.GetComponent<Mask>().showMaskGraphic = false;

        GameObject content = new GameObject("Content",
            typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        content.transform.SetParent(viewport.transform, false);
        RectTransform contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0, 1);
        contentRect.anchorMax = new Vector2(1, 1);
        contentRect.pivot = new Vector2(0.5f, 1);
        contentRect.offsetMin = contentRect.offsetMax = Vector2.zero;

        VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 12;
        layout.padding = new RectOffset(14, 14, 14, 14);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        for (int level = 1; level <= 100; level++)
            CreateLevelCard(content.transform, level);

        Refresh(manager.TotalXP, manager.CurrentLevel);
    }

    private void CreateLevelCard(Transform parent, int level)
    {
        GameObject card = new GameObject("Level_" + level,
            typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        card.transform.SetParent(parent, false);
        Image background = card.GetComponent<Image>();
        background.raycastTarget = false;
        cardImages[level] = background;

        LayoutElement element = card.GetComponent<LayoutElement>();
        element.minHeight = 148;
        element.preferredHeight = 148;

        GameObject iconObject = new GameObject("RewardImage",
            typeof(RectTransform), typeof(Image));
        iconObject.transform.SetParent(card.transform, false);
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0.025f, 0.12f);
        iconRect.anchorMax = new Vector2(0.15f, 0.88f);
        iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
        Image icon = iconObject.GetComponent<Image>();
        LevelProgressionManager.Reward reward = manager.GetReward(level);
        icon.sprite = reward != null ? reward.image : null;
        icon.preserveAspect = true;
        icon.color = icon.sprite != null ? Color.white : new Color(0.25f, 0.30f, 0.34f, 1f);
        icon.raycastTarget = false;

        if (icon.sprite == null)
        {
            TMP_Text noImage = AddText(iconObject.transform, "NO\nIMAGE", 15,
                Vector2.zero, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, TextAlignmentOptions.Center);
            noImage.color = new Color(0.72f, 0.77f, 0.80f);
        }

        AddText(card.transform,
            "LEVEL " + level + "  •  " + manager.GetTitle(level) + "\n" + manager.GetRewardDescription(level),
            21, Vector2.zero, new Vector2(0.17f, 0.05f),
            new Vector2(0.70f, 0.95f), new Vector2(0.5f, 0.5f),
            new Vector2(-8, 0), TextAlignmentOptions.MidlineLeft);

        TMP_Text state = AddText(card.transform, "LOCKED", 17,
            new Vector2(-12, 35), new Vector2(0.72f, 0.65f),
            new Vector2(0.98f, 0.95f), new Vector2(1, 0.5f),
            new Vector2(-8, 0), TextAlignmentOptions.Right);
        state.fontStyle = FontStyles.Bold;
        cardStateTexts[level] = state;

        Button claim = MakeButton(card.transform, "LOCKED", new Vector2(190, 54),
            new Vector2(1, 0), new Vector2(1, 0), disabledButtonColor);
        claim.GetComponent<RectTransform>().anchoredPosition = new Vector2(-12, 12);
        claimButtons[level] = claim;
        claimButtonTexts[level] = claim.GetComponentInChildren<TMP_Text>();
        int capturedLevel = level;
        claim.onClick.AddListener(() => ClaimLevelReward(capturedLevel));
    }

    private void ClaimLevelReward(int level)
    {
        if (manager == null) return;

        if (manager.ClaimReward(level))
        {
            if (statusText != null)
            {
                LevelProgressionManager.Reward reward = manager.GetReward(level);
                statusText.text = reward != null && reward.products != null && reward.products.Count > 0
                    ? "PRODUCTS PURCHASED / REWARD UNLOCKED."
                    : "REWARD COLLECTED.";
            }
            Refresh(manager.TotalXP, manager.CurrentLevel);
            return;
        }

        LevelProgressionManager.Reward failedReward = manager.GetReward(level);
        if (statusText != null && failedReward != null &&
            failedReward.products != null && failedReward.products.Count > 0 &&
            manager.CanClaimReward(level))
        {
            int price = manager.GetRewardPurchasePrice(level);
            float balance = MoneyManager.Instance != null ? MoneyManager.Instance.Balance : 0f;
            statusText.text = "NOT ENOUGH MONEY. REQUIRED: " + price.ToString("0") +
                              " | AVAILABLE: " + balance.ToString("0.##");
        }
    }

    private void Refresh(int total, int level)
    {
        if (manager == null) return;

        if (statusText != null)
            statusText.text = "CURRENT LEVEL: " + manager.CurrentLevel + "     |     TOTAL XP: " + manager.TotalXP;

        for (int i = 1; i <= 100; i++)
        {
            if (!cardImages.TryGetValue(i, out Image card) || card == null)
                continue;

            bool reached = i <= manager.CurrentLevel;
            bool current = i == manager.CurrentLevel;
            LevelProgressionManager.Reward reward = manager.GetReward(i);
            bool hasReward = reward != null && (reward.type != LevelProgressionManager.RewardType.None ||
                (reward.products != null && reward.products.Count > 0) ||
                reward.expansionObject != null ||
                (reward.expansionObjects != null && reward.expansionObjects.Count > 0));
            bool claimed = manager.IsRewardClaimed(i);
            int nextRewardLevel = manager.GetNextRewardLevelToClaim();
            bool waitingForEarlierReward = reached && hasReward && !claimed &&
                                           nextRewardLevel > 0 && i > nextRewardLevel;
            bool canClaim = reached && hasReward && !claimed && manager.CanClaimReward(i);

            card.color = !reached ? lockedCardColor :
                (current ? currentCardColor : unlockedCardColor);

            if (cardStateTexts.TryGetValue(i, out TMP_Text state) && state != null)
            {
                state.text = !reached ? "LOCKED" : (current ? "CURRENT LEVEL" : "UNLOCKED");
                state.color = !reached ? new Color(0.70f, 0.73f, 0.76f) :
                    (current ? new Color(0.65f, 1f, 0.72f) : new Color(0.55f, 0.95f, 0.75f));
            }

            if (claimButtons.TryGetValue(i, out Button button) && button != null)
            {
                button.interactable = canClaim;
                Image buttonImage = button.GetComponent<Image>();
                if (buttonImage != null)
                    buttonImage.color = canClaim ? claimColor : disabledButtonColor;

                if (claimButtonTexts.TryGetValue(i, out TMP_Text buttonText) && buttonText != null)
                {
                    if (!hasReward)
                    {
                        buttonText.text = "NO REWARD";
                    }
                    else if (claimed)
                    {
                        buttonText.text = reward.products != null && reward.products.Count > 0
                            ? "PURCHASED / UNLOCKED"
                            : "CLAIMED";
                    }
                    else if (!reached)
                    {
                        buttonText.text = "LOCKED";
                    }
                    else if (waitingForEarlierReward)
                    {
                        buttonText.text = "COLLECT LEVEL " + nextRewardLevel + " FIRST";
                    }
                    else if (reward.products != null && reward.products.Count > 0)
                    {
                        int price = manager.GetRewardPurchasePrice(i);
                        buttonText.text = "BUY  $" + price.ToString("N0");
                    }
                    else
                    {
                        buttonText.text = "COLLECT";
                    }
                    buttonText.color = Color.white;
                }
            }
        }
    }

    private void HandleLevelUp(int oldLevel, int newLevel)
    {
        if (panel != null && panel.activeSelf)
            Refresh(manager.TotalXP, newLevel);
    }

    private void HandleRewardClaimed(int level)
    {
        if (panel != null && panel.activeSelf)
            Refresh(manager.TotalXP, manager.CurrentLevel);
    }

    private Button MakeButton(Transform parent, string label, Vector2 size,
        Vector2 anchor, Vector2 pivot, Color background)
    {
        GameObject go = new GameObject(label + "Button",
            typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = size;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;

        Image image = go.GetComponent<Image>();
        image.color = background;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        TMP_Text text = AddText(go.transform, label, 19, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero,
            TextAlignmentOptions.Center);
        text.fontStyle = FontStyles.Bold;
        text.raycastTarget = false;
        return button;
    }

    private TMP_Text AddText(Transform parent, string value, int fontSize,
        Vector2 pos, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
        Vector2 size, TextAlignmentOptions align)
    {
        GameObject go = new GameObject("Text",
            typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;

        TMP_Text text = go.GetComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = fontSize;
        text.alignment = align;
        text.color = Color.white;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.raycastTarget = false;
        text.margin = Vector4.zero;
        text.overflowMode = TextOverflowModes.Overflow;
        return text;
    }
}
