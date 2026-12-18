using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Inspector-configurable, runtime-only 100-level progression. Progress is intentionally not saved yet.</summary>
public class LevelProgressionManager : MonoBehaviour
{
    public static LevelProgressionManager Instance { get; private set; }

    public enum RewardType { None, Money, Product, Expansion }
    public enum ProductCategory { Shelf, Fridge, Freezer, Vegetables, Other }

    [Serializable]
    public class ProductUnlock
    {
        public ProductCategory category = ProductCategory.Shelf;
        [Tooltip("Prefab of the product that becomes available for purchase.")]
        public GameObject productPrefab;
        [Min(1)] public int productCount = 1;
        [Min(0)] public int purchasePrice;
    }

    [Serializable]
    public class Reward
    {
        public RewardType type = RewardType.None;
        [Tooltip("Name shown to the player.")] public string rewardName = "";
        [Tooltip("Reward artwork shown in the level/reward UI.")] public Sprite image;

        [Header("Money reward")]
        [Min(0)] public int amount;

        [Header("Product rewards")]
        public List<ProductUnlock> products = new List<ProductUnlock>();

        [Header("Expansion reward")]
        [Tooltip("Drag the expansion section GameObject from the Hierarchy (for example 1_1 or Storage_1_1). It will be unlocked for purchase; its price remains in ExpansionManager.")]
        public GameObject expansionObject;
    }

    [Serializable]
    public class Entry
    {
        [Range(1,100)] public int level = 1;
        [Min(0)] public int cumulativeXP;
        public string title = "Starter";
        public Reward reward = new Reward();
    }

    [SerializeField, Range(1,100)] int currentLevel = 1;
    [SerializeField, Min(0)] int totalXP;

    [Header("Activity XP Rewards")]
    [SerializeField, Min(0)] private int customerSaleXP = 5;
    [SerializeField, Min(0)] private int cartonPurchaseXP = 2;
    [SerializeField, Min(0)] private int productStockingXP = 2;

    public void AwardCustomerSaleXP() => AwardXP(customerSaleXP, "Customer purchase completed");
    public void AwardCartonPurchaseXP(int cartonCount) => AwardXP(cartonPurchaseXP * Mathf.Max(0, cartonCount), "Cartons purchased");
    public void AwardProductStockingXP() => AwardXP(productStockingXP, "Product stocked on shelf");

    /// <summary>Subtracts XP for a customer leaving without buying. XP cannot go below zero.</summary>
    public void LoseXP(int amount, string source = "")
    {
        if (amount <= 0) return;
        int oldXP = totalXP;
        int oldLevel = currentLevel;
        totalXP = Mathf.Max(0, totalXP - amount);
        Recalculate();
        if (totalXP != oldXP || currentLevel != oldLevel)
            XPChanged?.Invoke(totalXP, currentLevel);
        if (!string.IsNullOrEmpty(source))
            Debug.Log("XP -" + (oldXP - totalXP) + " (" + source + "). Total " + totalXP + ", Level " + currentLevel, this);
    }
    [Header("Level configuration - configure all 100 entries below")]
    [SerializeField] Entry[] levels = new Entry[100];

    private readonly HashSet<int> claimedRewards = new HashSet<int>();

    public int CurrentLevel => currentLevel;
    public int TotalXP => totalXP;
    public int XPForNextLevel => currentLevel >= 100 ? GetThreshold(100) : GetThreshold(currentLevel + 1);
    public int XPNeeded => currentLevel >= 100 ? 0 : Mathf.Max(0, GetThreshold(currentLevel + 1) - totalXP);
    public float Progress => currentLevel >= 100 ? 1f :
        Mathf.Clamp01((float)(totalXP - GetThreshold(currentLevel)) /
        Mathf.Max(1, GetThreshold(currentLevel + 1) - GetThreshold(currentLevel)));

    public event Action<int,int> LevelUp;
    public event Action<int,int> XPChanged;
    public event Action<int> RewardAvailable;
    public event Action<int> RewardClaimed;
    public event Action<int,int> MoneyRewardEarned;
    public event Action<int,Reward> ProductRewardUnlocked;
    public event Action<int,Reward> ExpansionRewardUnlocked;

    static readonly string[] Titles = {
        "Starter","Shop Owner","Retailer","Business Owner","Entrepreneur",
        "Market Manager","Supermarket Owner","Retail Tycoon","Market Empire","Supermarket Legend"
    };

    void Awake()
    {
        if (Instance && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        EnsureEntries();
        currentLevel = 1;
        totalXP = 0;
        claimedRewards.Clear();
    }

    void OnValidate() => EnsureEntries();

    void EnsureEntries()
    {
        if (levels == null || levels.Length != 100) Array.Resize(ref levels, 100);
        for (int i = 0; i < 100; i++)
        {
            if (levels[i] == null) levels[i] = new Entry();
            levels[i].level = i + 1;
            if (i == 0) levels[i].cumulativeXP = 0;
            else if (levels[i].cumulativeXP == 0) levels[i].cumulativeXP = DefaultThreshold(i + 1);
            if (string.IsNullOrWhiteSpace(levels[i].title)) levels[i].title = Titles[i / 10];
            if (levels[i].reward == null) levels[i].reward = new Reward();
            if (levels[i].reward.products == null) levels[i].reward.products = new List<ProductUnlock>();
        }
    }

    int DefaultThreshold(int level) => level == 1 ? 0 :
        Mathf.RoundToInt(55000f * Mathf.Pow((level - 1) / 99f, 1.72f));

    public int GetThreshold(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].cumulativeXP; }
    public string GetTitle(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].title; }
    public Reward GetReward(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].reward; }

    public bool IsRewardClaimed(int level) => claimedRewards.Contains(level);

    /// <summary>
    /// Returns the lowest reached level that still has an unclaimed reward.
    /// Rewards must be collected in ascending level order; levels without rewards are skipped.
    /// </summary>
    public int GetNextRewardLevelToClaim()
    {
        for (int level = 1; level <= currentLevel && level <= 100; level++)
        {
            Reward reward = GetReward(level);
            if (reward != null && reward.type != RewardType.None && !claimedRewards.Contains(level))
                return level;
        }
        return 0;
    }

    public bool CanClaimReward(int level)
    {
        if (level < 1 || level > currentLevel || level > 100 || claimedRewards.Contains(level))
            return false;

        Reward reward = GetReward(level);
        if (reward == null || reward.type == RewardType.None)
            return false;

        // A later level cannot be collected until every earlier configured reward is collected.
        return level == GetNextRewardLevelToClaim();
    }

    public int GetRewardPurchasePrice(int level)
    {
        Reward reward = GetReward(level);
        if (reward == null || reward.type != RewardType.Product || reward.products == null)
            return 0;

        int totalPrice = 0;
        foreach (ProductUnlock product in reward.products)
        {
            if (product == null || product.productPrefab == null) continue;
            totalPrice += Mathf.Max(0, product.purchasePrice) * Mathf.Max(1, product.productCount);
        }
        return totalPrice;
    }

    public bool ClaimReward(int level)
    {
        if (!CanClaimReward(level)) return false;

        Reward reward = GetReward(level);

        // Product rewards are paid unlocks. Money and expansion rewards remain free to collect.
        if (reward.type == RewardType.Product)
        {
            int price = GetRewardPurchasePrice(level);
            if (MoneyManager.Instance == null)
            {
                Debug.LogWarning("[LevelProgressionManager] MoneyManager is missing; product reward cannot be purchased.", this);
                return false;
            }

            if (!MoneyManager.Instance.TrySpend(price, "Level " + level + " product unlock", "Product Unlock"))
                return false;
        }

        claimedRewards.Add(level);
        DispatchReward(level);
        RewardClaimed?.Invoke(level);
        Debug.Log("[LevelProgressionManager] Reward collected/purchased for Level " + level, this);
        return true;
    }

    public string GetRewardDescription(int level)
    {
        Reward r = GetReward(level);
        if (r == null || r.type == RewardType.None) return "No reward configured";
        switch (r.type)
        {
            case RewardType.Money: return r.rewardName + " (+" + Mathf.Max(0, r.amount) + " money)";
            case RewardType.Product:
                int count = 0;
                if (r.products != null)
                    foreach (ProductUnlock product in r.products)
                        if (product != null) count += Mathf.Max(1, product.productCount);
                return r.rewardName + " (Unlock " + count + " product(s) for purchase)";
            case RewardType.Expansion: return r.rewardName + " (Unlock " + (r.expansionObject != null ? r.expansionObject.name : "unassigned expansion") + " for purchase)";
            default: return "No reward configured";
        }
    }

    public void AwardXP(int amount, string source = "")
    {
        if (amount <= 0 || currentLevel >= 100) return;
        int oldLevel = currentLevel;
        totalXP = Mathf.Max(0, totalXP + amount);
        Recalculate();
        XPChanged?.Invoke(totalXP, currentLevel);

        if (currentLevel > oldLevel)
        {
            for (int level = oldLevel + 1; level <= currentLevel; level++)
            {
                RewardAvailable?.Invoke(level);
            }
            LevelUp?.Invoke(oldLevel, currentLevel);
        }
        if (!string.IsNullOrEmpty(source))
            Debug.Log("XP +" + amount + " (" + source + "). Total " + totalXP + ", Level " + currentLevel, this);
    }

    void DispatchReward(int level)
    {
        Reward reward = GetReward(level);
        if (reward == null || reward.type == RewardType.None) return;
        switch (reward.type)
        {
            case RewardType.Money: MoneyRewardEarned?.Invoke(level, Mathf.Max(0, reward.amount)); break;
            case RewardType.Product:
                if (reward.products != null && reward.products.Count > 0)
                    ProductRewardUnlocked?.Invoke(level, reward);
                break;
            case RewardType.Expansion: ExpansionRewardUnlocked?.Invoke(level, reward); break;
        }
    }

    void Recalculate()
    {
        currentLevel = 1;
        for (int i = 2; i <= 100; i++)
        {
            if (totalXP < GetThreshold(i)) break;
            currentLevel = i;
        }
    }
}
