using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Displays the current level and an animated XP progress bar.
/// No XP text is required.
/// </summary>
public class LevelHUD : MonoBehaviour
{
    [Header("UI References")]
    [SerializeField] private TMP_Text levelText;
    [SerializeField] private Image xpFill;

    [Header("Animation")]
    [SerializeField, Min(0.01f)] private float fillSpeed = 1.5f;

    private LevelProgressionManager manager;
    private float targetFill;
    private float currentFill;

    private void Start()
    {
        manager = LevelProgressionManager.Instance;

        if (manager == null)
        {
            Debug.LogError("LevelHUD: LevelProgressionManager was not found in the scene.", this);
            enabled = false;
            return;
        }

        manager.XPChanged += HandleXPChanged;
        manager.LevelUp += HandleLevelUp;

        RefreshUI();

        currentFill = manager.Progress;
        targetFill = currentFill;

        if (xpFill != null)
            xpFill.fillAmount = currentFill;
    }

    private void Update()
    {
        if (xpFill == null)
            return;

        currentFill = Mathf.MoveTowards(
            currentFill,
            targetFill,
            fillSpeed * Time.deltaTime
        );

        xpFill.fillAmount = currentFill;
    }

    private void HandleXPChanged(int totalXP, int level)
    {
        RefreshUI();
    }

    private void HandleLevelUp(int oldLevel, int newLevel)
    {
        RefreshUI();
    }

    private void RefreshUI()
    {
        if (manager == null)
            return;

        if (levelText != null)
            levelText.text = "LEVEL " + manager.CurrentLevel;

        targetFill = Mathf.Clamp01(manager.Progress);
    }

    private void OnDestroy()
    {
        if (manager == null)
            return;

        manager.XPChanged -= HandleXPChanged;
        manager.LevelUp -= HandleLevelUp;
    }
}
