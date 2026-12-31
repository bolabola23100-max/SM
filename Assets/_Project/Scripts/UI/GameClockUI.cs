using UnityEngine;
using TMPro;

/// <summary>
/// Updates the TextMeshProUGUI component placed in the MobileControls Canvas.
/// The displayed time is read directly from DayNightCycle.
/// </summary>
[DisallowMultipleComponent]
public class GameClockUI : MonoBehaviour
{
    [SerializeField] private DayNightCycle clock;
    [Header("Separate UI Texts")]
    [SerializeField] private TextMeshProUGUI clockText;
    [SerializeField] private TextMeshProUGUI dayText;

    private void Awake()
    {
        if (clock == null)
            clock = GetComponent<DayNightCycle>();

        if (clock == null)
            clock = FindObjectOfType<DayNightCycle>();

        if (clock == null || clockText == null || dayText == null)
        {
            Debug.LogError("GameClockUI: Assign DayNightCycle, Clock Text, and Day Text in the Inspector.");
            enabled = false;
            return;
        }

        RefreshDisplay();
    }

    private void OnEnable()
    {
        if (clock == null) return;
        clock.MinuteChanged += OnClockChanged;
        clock.DayStarted += OnDayChanged;
    }

    private void OnDisable()
    {
        if (clock == null) return;
        clock.MinuteChanged -= OnClockChanged;
        clock.DayStarted -= OnDayChanged;
    }

    private void OnClockChanged(int hour, int minute) => RefreshDisplay();
    private void OnDayChanged(int day) => RefreshDisplay();

    private void RefreshDisplay()
    {
        if (clock == null) return;

        if (clockText != null)
            clockText.text = clock.GetTimeText();

        if (dayText != null)
            dayText.text = "Day " + clock.Day.ToString("00");
    }
}
