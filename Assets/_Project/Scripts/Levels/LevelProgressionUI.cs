using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Connect this to the level button and the level panel in the Canvas.</summary>
public class LevelProgressionUI : MonoBehaviour
{
    [Header("Panel")]
    [SerializeField] GameObject levelPanel;
    [SerializeField] Button openLevelButton;
    [SerializeField] Button closeLevelButton;

    [Header("Level progress")]
    [SerializeField] TMP_Text levelText;
    [SerializeField] TMP_Text titleText;
    [SerializeField] TMP_Text xpText;
    [SerializeField] TMP_Text nextRewardText;
    [SerializeField] Slider progressSlider;

    [Header("Reward display")]
    [SerializeField] Image rewardImage;
    [SerializeField] TMP_Text rewardNameText;

    [Header("Level-up feedback")]
    [SerializeField] GameObject levelUpPanel;
    [SerializeField] TMP_Text levelUpMessage;
    [SerializeField] Image levelButtonGlow;
    [SerializeField, Min(0.1f)] float glowDuration = 2f;

    LevelProgressionManager manager;
    Coroutine glowRoutine;

    void Awake()
    {
        if (openLevelButton) openLevelButton.onClick.AddListener(OpenLevelPanel);
        if (closeLevelButton) closeLevelButton.onClick.AddListener(CloseLevelPanel);
        if (levelPanel) levelPanel.SetActive(false);
        if (levelUpPanel) levelUpPanel.SetActive(false);
        if (levelButtonGlow) levelButtonGlow.enabled = false;
    }

    void OnEnable()
    {
        manager = LevelProgressionManager.Instance;
        if (manager == null) return;
        manager.XPChanged += Refresh;
        manager.LevelUp += OnLevelUp;
        Refresh(manager.TotalXP, manager.CurrentLevel);
    }

    void OnDisable()
    {
        if (manager == null) return;
        manager.XPChanged -= Refresh;
        manager.LevelUp -= OnLevelUp;
    }

    public void OpenLevelPanel()
    {
        if (levelPanel) levelPanel.SetActive(true);
        if (manager == null) manager = LevelProgressionManager.Instance;
        if (manager != null) Refresh(manager.TotalXP, manager.CurrentLevel);
    }

    public void CloseLevelPanel()
    {
        if (levelPanel) levelPanel.SetActive(false);
    }

    public void Refresh(int total, int level)
    {
        if (manager == null) manager = LevelProgressionManager.Instance;
        if (manager == null) return;

        level = manager.CurrentLevel;
        if (levelText) levelText.text = "LEVEL " + level;
        if (titleText) titleText.text = manager.GetTitle(level);
        if (xpText)
            xpText.text = level >= 100 ? "MAX LEVEL" :
                total + " / " + manager.XPForNextLevel + " XP  (Need " + manager.XPNeeded + ")";
        if (progressSlider) progressSlider.SetValueWithoutNotify(manager.Progress);

        int rewardLevel = Mathf.Min(100, level + 1);
        if (nextRewardText)
            nextRewardText.text = level >= 100 ? "All rewards unlocked" :
                "NEXT: LEVEL " + rewardLevel + " - " + manager.GetRewardDescription(rewardLevel);

        var reward = manager.GetReward(rewardLevel);
        if (rewardImage)
        {
            rewardImage.sprite = reward != null ? reward.image : null;
            rewardImage.enabled = reward != null && reward.image != null;
        }
        if (rewardNameText)
            rewardNameText.text = reward == null ? "" : reward.rewardName;
    }

    void OnLevelUp(int oldLevel, int newLevel)
    {
        if (levelUpPanel) levelUpPanel.SetActive(true);
        if (levelUpMessage) levelUpMessage.text = "LEVEL UP!\nLEVEL " + newLevel;
        Refresh(manager.TotalXP, newLevel);
        if (glowRoutine != null) StopCoroutine(glowRoutine);
        glowRoutine = StartCoroutine(GlowLevelButton());
    }

    IEnumerator GlowLevelButton()
    {
        if (!levelButtonGlow) yield break;
        levelButtonGlow.enabled = true;
        float elapsed = 0f;
        while (elapsed < glowDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float alpha = Mathf.Lerp(0.25f, 1f, Mathf.PingPong(elapsed * 4f, 1f));
            Color c = levelButtonGlow.color;
            c.a = alpha;
            levelButtonGlow.color = c;
            yield return null;
        }
        levelButtonGlow.enabled = false;
        glowRoutine = null;
    }

    public void CloseLevelUpPanel()
    {
        if (levelUpPanel) levelUpPanel.SetActive(false);
    }
}
