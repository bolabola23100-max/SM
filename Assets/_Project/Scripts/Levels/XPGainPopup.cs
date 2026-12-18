using System.Collections;
using TMPro;
using UnityEngine;

[RequireComponent(typeof(TMP_Text))]
public class XPGainPopup : MonoBehaviour
{
    [Header("Display Settings")]
    [SerializeField, Min(0.1f)] private float visibleDuration = 1.6f;
    [SerializeField] private Color gainColor = new Color(0.2f, 1f, 0.35f, 1f);

    private TMP_Text label;
    private LevelProgressionManager manager;
    private int previousTotalXP;
    private Coroutine hideRoutine;

    private void Awake()
    {
        label = GetComponent<TMP_Text>();
        Hide();
    }

    private void Start()
    {
        manager = LevelProgressionManager.Instance;

        if (manager == null)
        {
            Debug.LogError("XPGainPopup: LevelProgressionManager was not found in the scene.", this);
            return;
        }

        previousTotalXP = manager.TotalXP;
        manager.XPChanged += HandleXPChanged;
    }

    private void OnDestroy()
    {
        if (manager != null)
            manager.XPChanged -= HandleXPChanged;
    }

    private void HandleXPChanged(int totalXP, int currentLevel)
    {
        int gainedXP = totalXP - previousTotalXP;
        previousTotalXP = totalXP;

        if (gainedXP <= 0)
            return;

        label.text = "+" + gainedXP;

        if (hideRoutine != null)
            StopCoroutine(hideRoutine);

        label.color = gainColor;
        hideRoutine = StartCoroutine(HideAfterDelay());
    }

    private IEnumerator HideAfterDelay()
    {
        yield return new WaitForSeconds(visibleDuration);
        Hide();
        hideRoutine = null;
    }

    private void Hide()
    {
        if (label == null)
            return;

        Color hiddenColor = gainColor;
        hiddenColor.a = 0f;
        label.color = hiddenColor;
    }
}
