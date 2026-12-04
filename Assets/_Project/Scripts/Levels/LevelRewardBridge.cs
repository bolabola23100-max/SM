using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Connects level rewards to the money system and tracks product/expansion unlocks for this play session.
/// Product IDs are taken from the assigned product prefab name; expansion unlocks use their stage number.
/// </summary>
public class LevelRewardBridge : MonoBehaviour
{
    [SerializeField] private LevelProgressionManager progression;

    private readonly HashSet<string> purchaseUnlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> unlockedExpansionStages = new HashSet<int>();

    public static LevelRewardBridge Instance { get; private set; }

    public event Action<string> PurchaseUnlockAdded;
    public event Action<int> ExpansionStageUnlocked;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        if (progression == null)
            progression = LevelProgressionManager.Instance;

        if (progression == null)
        {
            Debug.LogWarning("[LevelRewardBridge] LevelProgressionManager missing.");
            return;
        }

        progression.MoneyRewardEarned += GiveMoney;
        progression.ProductRewardUnlocked += AddProductUnlock;
        progression.ExpansionRewardUnlocked += UnlockExpansionStage;
    }

    private void OnDestroy()
    {
        if (progression != null)
        {
            progression.MoneyRewardEarned -= GiveMoney;
            progression.ProductRewardUnlocked -= AddProductUnlock;
            progression.ExpansionRewardUnlocked -= UnlockExpansionStage;
        }

        if (Instance == this)
            Instance = null;
    }

    private void GiveMoney(int level, int amount)
    {
        if (amount <= 0)
            return;

        if (MoneyManager.Instance == null)
        {
            Debug.LogWarning("[LevelRewardBridge] MoneyManager missing; reward skipped.");
            return;
        }

        MoneyManager.Instance.AddRevenue(amount, "Level " + level + " reward", "Level Reward");
    }

    private void AddProductUnlock(int level, LevelProgressionManager.Reward reward)
    {
        if (reward == null || reward.productPrefab == null)
        {
            Debug.LogWarning("[LevelRewardBridge] Level " + level + " product reward has no Product Prefab assigned.");
            return;
        }

        string productId = reward.productPrefab.name.Trim();
        if (string.IsNullOrEmpty(productId))
            return;

        if (purchaseUnlocks.Add(productId))
            PurchaseUnlockAdded?.Invoke(productId);

        Debug.Log("[LevelRewardBridge] Level " + level + " unlocked product for purchase: " + productId);
    }

    private void UnlockExpansionStage(int level, LevelProgressionManager.Reward reward)
    {
        if (reward == null || reward.expansionStage <= 0)
        {
            Debug.LogWarning("[LevelRewardBridge] Level " + level + " expansion reward has an invalid stage.");
            return;
        }

        if (unlockedExpansionStages.Add(reward.expansionStage))
            ExpansionStageUnlocked?.Invoke(reward.expansionStage);

        Debug.Log("[LevelRewardBridge] Level " + level + " unlocked expansion stage: " + reward.expansionStage);
    }

    public bool IsUnlocked(string productId)
    {
        return !string.IsNullOrWhiteSpace(productId) &&
               purchaseUnlocks.Contains(productId.Trim());
    }

    public bool IsExpansionUnlocked(int stage)
    {
        return stage > 0 && unlockedExpansionStages.Contains(stage);
    }

    public bool IsUnlockConfigured(string productId)
    {
        if (progression == null)
            progression = LevelProgressionManager.Instance;

        if (progression == null || string.IsNullOrWhiteSpace(productId))
            return false;

        string requestedId = productId.Trim();

        for (int level = 1; level <= 100; level++)
        {
            LevelProgressionManager.Reward reward = progression.GetReward(level);

            if (reward != null &&
                reward.type == LevelProgressionManager.RewardType.Product &&
                reward.productPrefab != null &&
                string.Equals(reward.productPrefab.name, requestedId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsAvailableToBuy(string productId)
    {
        return !IsUnlockConfigured(productId) || IsUnlocked(productId);
    }
}
