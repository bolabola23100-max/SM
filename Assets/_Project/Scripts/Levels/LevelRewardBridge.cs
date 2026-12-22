using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Connects level rewards to money and tracks unlocked products/expansions for this play session.</summary>
public class LevelRewardBridge : MonoBehaviour
{
    [SerializeField] private LevelProgressionManager progression;

    private readonly HashSet<string> purchaseUnlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> unlockedExpansionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static LevelRewardBridge Instance { get; private set; }
    public event Action<string> PurchaseUnlockAdded;
    public event Action<string> ExpansionUnlocked;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void Start()
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null)
        {
            Debug.LogWarning("[LevelRewardBridge] LevelProgressionManager missing.");
            return;
        }

        progression.MoneyRewardEarned += GiveMoney;
        progression.ProductRewardUnlocked += AddProductUnlocks;
        progression.ExpansionRewardUnlocked += UnlockExpansion;
    }

    private void OnDestroy()
    {
        if (progression != null)
        {
            progression.MoneyRewardEarned -= GiveMoney;
            progression.ProductRewardUnlocked -= AddProductUnlocks;
            progression.ExpansionRewardUnlocked -= UnlockExpansion;
        }

        if (Instance == this) Instance = null;
    }

    private void GiveMoney(int level, int amount)
    {
        if (amount <= 0) return;
        if (MoneyManager.Instance == null)
        {
            Debug.LogWarning("[LevelRewardBridge] MoneyManager missing; reward skipped.");
            return;
        }

        MoneyManager.Instance.AddRevenue(amount, "Level " + level + " reward", "Level Reward");
    }

    public void SetStartingProducts(IEnumerable<ProductData> products)
    {
        if (products == null) return;
        foreach (ProductData product in products)
        {
            if (product == null || product.productPrefab == null) continue;
            string id = product.productPrefab.name.Trim();
            if (purchaseUnlocks.Add(id)) PurchaseUnlockAdded?.Invoke(id);
        }
    }

    private void AddProductUnlocks(int level, LevelProgressionManager.Reward reward)
    {
        if (reward == null || reward.products == null || reward.products.Count == 0)
        {
            Debug.LogWarning("[LevelRewardBridge] Level " + level + " has no product rewards configured.");
            return;
        }

        foreach (LevelProgressionManager.ProductUnlock product in reward.products)
        {
            if (product == null || product.productPrefab == null)
            {
                Debug.LogWarning("[LevelRewardBridge] Level " + level + " contains a product entry without a prefab.");
                continue;
            }

            string productId = product.productPrefab.name.Trim();
            if (string.IsNullOrEmpty(productId)) continue;

            if (purchaseUnlocks.Add(productId))
                PurchaseUnlockAdded?.Invoke(productId);

            Debug.Log("[LevelRewardBridge] Level " + level + " unlocked product for purchase: " +
                      productId + " | Category: " + product.category + " | Count: " +
                      product.productCount + " | Price: " + product.purchasePrice);
        }
    }

    private void UnlockExpansion(int level, LevelProgressionManager.Reward reward)
    {
        if (reward == null) return;

        ExpansionManager expansionManager = FindObjectOfType<ExpansionManager>();
        if (expansionManager == null)
        {
            Debug.LogWarning("[LevelRewardBridge] ExpansionManager was not found.");
            return;
        }

        List<GameObject> targets = new List<GameObject>();
        if (reward.expansionObjects != null) targets.AddRange(reward.expansionObjects);
        if (targets.Count == 0 && reward.expansionObject != null) targets.Add(reward.expansionObject);

        foreach (GameObject target in targets)
        {
            if (target == null) continue;
            string expansionId = expansionManager.GetExpansionIdForObject(target);
            if (string.IsNullOrEmpty(expansionId))
            {
                Debug.LogWarning("[LevelRewardBridge] Unregistered expansion section: " + target.name);
                continue;
            }
            if (unlockedExpansionIds.Add(expansionId))
                ExpansionUnlocked?.Invoke(expansionId);
            Debug.Log("[LevelRewardBridge] Level " + level + " unlocked expansion for purchase: " + expansionId);
        }
    }

    public int GetRequiredLevelForProduct(string productId)
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null || string.IsNullOrWhiteSpace(productId)) return 0;

        string requestedId = productId.Trim();
        for (int level = 1; level <= 100; level++)
        {
            LevelProgressionManager.Reward reward = progression.GetReward(level);
            if (reward == null || reward.type != LevelProgressionManager.RewardType.Product ||
                reward.products == null) continue;

            foreach (LevelProgressionManager.ProductUnlock product in reward.products)
            {
                if (product == null || product.productPrefab == null) continue;
                if (string.Equals(product.productPrefab.name, requestedId, StringComparison.OrdinalIgnoreCase))
                    return level;
            }
        }
        return 0;
    }

    public int GetRequiredLevelForExpansion(string expansionId)
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null || string.IsNullOrWhiteSpace(expansionId)) return 0;

        ExpansionManager expansionManager = FindObjectOfType<ExpansionManager>();
        if (expansionManager == null) return 0;

        string requestedId = expansionId.Trim();
        for (int level = 1; level <= 100; level++)
        {
            LevelProgressionManager.Reward reward = progression.GetReward(level);
            if (reward == null || reward.type != LevelProgressionManager.RewardType.Expansion) continue;
            if (MatchesExpansionReward(reward, expansionManager, requestedId)) return level;
        }
        return 0;
    }

    private bool MatchesExpansionReward(LevelProgressionManager.Reward reward, ExpansionManager manager, string requestedId)
    {
        if (reward.expansionObject != null)
        {
            string id = manager.GetExpansionIdForObject(reward.expansionObject);
            if (string.Equals(id, requestedId, StringComparison.OrdinalIgnoreCase)) return true;
        }
        if (reward.expansionObjects != null)
        {
            foreach (GameObject target in reward.expansionObjects)
            {
                string id = manager.GetExpansionIdForObject(target);
                if (string.Equals(id, requestedId, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }

    public bool IsUnlocked(string productId) =>
        !string.IsNullOrWhiteSpace(productId) && purchaseUnlocks.Contains(productId.Trim());

    public bool IsExpansionUnlocked(string expansionId) =>
        !string.IsNullOrWhiteSpace(expansionId) && unlockedExpansionIds.Contains(expansionId.Trim());

    public bool IsUnlockConfigured(string productId)
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null || string.IsNullOrWhiteSpace(productId)) return false;

        string requestedId = productId.Trim();
        for (int level = 1; level <= 100; level++)
        {
            LevelProgressionManager.Reward reward = progression.GetReward(level);
            if (reward == null || reward.type != LevelProgressionManager.RewardType.Product ||
                reward.products == null) continue;

            foreach (LevelProgressionManager.ProductUnlock product in reward.products)
            {
                if (product != null && product.productPrefab != null &&
                    string.Equals(product.productPrefab.name, requestedId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        // Every catalog product is gated. Only the five starter items and purchased level unlocks are available.
        return ProductDatabase.Instance != null && ProductDatabase.Instance.GetProduct(requestedId) != null;
    }

    public bool IsExpansionUnlockConfigured(string expansionId)
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null || string.IsNullOrWhiteSpace(expansionId)) return false;

        ExpansionManager expansionManager = FindObjectOfType<ExpansionManager>();
        if (expansionManager == null) return false;

        string requestedId = expansionId.Trim();
        for (int level = 1; level <= 100; level++)
        {
            LevelProgressionManager.Reward reward = progression.GetReward(level);
            if (reward == null || reward.type != LevelProgressionManager.RewardType.Expansion) continue;
            if (MatchesExpansionReward(reward, expansionManager, requestedId)) return true;
        }

        return false;
    }

    public bool IsAvailableToBuy(string productId) =>
        !IsUnlockConfigured(productId) || IsUnlocked(productId);

    public bool IsExpansionAvailableToBuy(string expansionId) =>
        !IsExpansionUnlockConfigured(expansionId) || IsExpansionUnlocked(expansionId);
}
