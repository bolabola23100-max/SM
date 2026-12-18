using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// Builds the 2D End Day button and daily financial report at runtime.
/// It is added automatically by DayNightCycle, so no scene wiring is required.
/// </summary>
public class EndDayReportUI : MonoBehaviour
{
    [Header("End Day Button Layout")]
    [SerializeField] private Vector2 endDayButtonPosition = new Vector2(-165f, 105f);
    [SerializeField] private Vector2 endDayButtonSize = new Vector2(270f, 76f);

    private DayNightCycle dayCycle;
    private Canvas canvas;
    private Button endDayButton;
    private GameObject reportPanel;
    private TMP_Text reportText;
    private Button nextDayButton;

    private void Start()
    {
        dayCycle = GetComponent<DayNightCycle>();
        if (dayCycle == null)
            dayCycle = FindObjectOfType<DayNightCycle>();

        if (dayCycle == null)
        {
            Debug.LogError("[EndDayReportUI] DayNightCycle was not found.");
            enabled = false;
            return;
        }

        EnsureEventSystem();
        BuildUI();
        dayCycle.DayTimeOver += HandleDayTimeOver;
        dayCycle.DayEnded += HandleDayEnded;
        dayCycle.DayStarted += HandleDayStarted;

        if (dayCycle.IsDayOver)
            ShowEndDayButton();
    }

    private void BuildUI()
    {
        GameObject canvasObject = new GameObject("End Of Day UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        endDayButton = CreateButton("End Day Button", canvasObject.transform, "END DAY", new Vector2(1f, 0f), new Vector2(1f, 0f), endDayButtonPosition, endDayButtonSize);
        endDayButton.onClick.AddListener(OnEndDayPressed);
        endDayButton.gameObject.SetActive(false);

        reportPanel = new GameObject("Daily Report Panel", typeof(RectTransform), typeof(Image));
        reportPanel.transform.SetParent(canvasObject.transform, false);
        RectTransform panelRect = reportPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.sizeDelta = new Vector2(720f, 680f);
        panelRect.anchoredPosition = Vector2.zero;

        Image panelImage = reportPanel.GetComponent<Image>();
        panelImage.color = new Color(0.035f, 0.055f, 0.075f, 0.97f);

        TMP_Text title = CreateText("Report Title", reportPanel.transform, "DAILY BUSINESS REPORT", 34, FontStyles.Bold,
            new Vector2(0.08f, 0.84f), new Vector2(0.92f, 0.96f), TextAlignmentOptions.Center);
        title.color = new Color(1f, 0.78f, 0.28f);

        reportText = CreateText("Report Details", reportPanel.transform, "", 25, FontStyles.Normal,
            new Vector2(0.12f, 0.25f), new Vector2(0.88f, 0.81f), TextAlignmentOptions.TopLeft);
        reportText.color = Color.white;

        nextDayButton = CreateButton("Next Day Button", reportPanel.transform, "NEXT DAY", new Vector2(0.5f, 0.06f), new Vector2(0.5f, 0.06f), Vector2.zero, new Vector2(300f, 78f));
        nextDayButton.onClick.AddListener(OnNextDayPressed);
        reportPanel.SetActive(false);
    }

    private TMP_Text CreateText(string objectName, Transform parent, string value, float size, FontStyles style,
        Vector2 anchorMin, Vector2 anchorMax, TextAlignmentOptions alignment)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        TMP_Text text = go.GetComponent<TMP_Text>();
        text.text = value;
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = size;
        text.fontStyle = style;
        text.alignment = alignment;
        text.textWrappingMode = TMPro.TextWrappingModes.Normal;
        return text;
    }

    private Button CreateButton(string objectName, Transform parent, string label,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;

        Image image = go.GetComponent<Image>();
        image.color = new Color(0.12f, 0.48f, 0.24f, 1f);

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(0.12f, 0.48f, 0.24f, 1f);
        colors.highlightedColor = new Color(0.18f, 0.62f, 0.32f, 1f);
        colors.pressedColor = new Color(0.07f, 0.32f, 0.16f, 1f);
        button.colors = colors;

        TMP_Text labelText = CreateText("Label", go.transform, label, 25, FontStyles.Bold,
            Vector2.zero, Vector2.one, TextAlignmentOptions.Center);
        labelText.color = Color.white;
        return button;
    }

    private void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null)
            return;

        GameObject eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        DontDestroyOnLoad(eventSystem);
    }

    private void HandleDayTimeOver(int day)
    {
        ShowEndDayButton();
    }

    private void ShowEndDayButton()
    {
        if (endDayButton != null)
            endDayButton.gameObject.SetActive(true);
    }

    private void OnEndDayPressed()
    {
        if (dayCycle == null || !dayCycle.IsDayOver)
            return;

        endDayButton.gameObject.SetActive(false);
        dayCycle.EndDay();
    }

    private void HandleDayEnded(int day)
    {
        MoneyManager money = MoneyManager.Instance;
        float revenue = money != null ? money.DailyRevenue : 0f;
        float expenses = money != null ? money.DailyExpenses : 0f;
        float discounts = money != null ? money.DailyDiscounts : 0f;
        float profit = revenue - expenses;
        float balance = money != null ? money.Balance : 0f;
        int sales = money != null ? money.DailySalesCount : 0;

        string resultLabel = profit >= 0f ? "NET PROFIT" : "NET LOSS";
        reportText.text =
            "DAY: " + day + "\n\n" +
            "COMPLETED SALES: " + sales + "\n\n" +
            "TOTAL REVENUE: " + revenue.ToString("N2") + "\n\n" +
            "TOTAL EXPENSES: " + expenses.ToString("N2") + "\n\n" +
            "CUSTOMER DISCOUNTS: " + discounts.ToString("N2") + "\n\n" +
            resultLabel + ": " + Mathf.Abs(profit).ToString("N2") + "\n\n" +
            "CURRENT BALANCE: " + balance.ToString("N2");

        reportPanel.SetActive(true);
    }

    private void OnNextDayPressed()
    {
        if (dayCycle == null)
            return;

        reportPanel.SetActive(false);
        dayCycle.StartNextDay();
    }

    private void HandleDayStarted(int day)
    {
        if (endDayButton != null)
            endDayButton.gameObject.SetActive(false);
        if (reportPanel != null)
            reportPanel.SetActive(false);
    }

    private void OnDestroy()
    {
        if (dayCycle != null)
        {
            dayCycle.DayTimeOver -= HandleDayTimeOver;
            dayCycle.DayEnded -= HandleDayEnded;
            dayCycle.DayStarted -= HandleDayStarted;
        }
    }
}
