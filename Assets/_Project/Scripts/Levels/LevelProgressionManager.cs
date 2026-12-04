using System;
using UnityEngine;

/// <summary>Inspector-configurable, runtime-only 100-level progression. Progress is intentionally not saved yet.</summary>
public class LevelProgressionManager : MonoBehaviour
{
    public static LevelProgressionManager Instance { get; private set; }

    public enum RewardType { None, Money, Product, Expansion, Furniture, StorePurchaseUnlock, Custom }
    public enum ProductCategory { Shelf, Fridge, Freezer, Vegetables, Other }

    [Serializable] public class Reward
    {
        public RewardType type = RewardType.None;
        [Tooltip("Name shown to the player.")] public string rewardName = "";
        [TextArea] public string description = "";
        [Tooltip("Used only for Money rewards.")] [Min(0)] public int amount;
        [Tooltip("Purchase price for an unlocked product/furniture. Expansion rewards do not use this price.")] [Min(0)] public int purchasePrice;
        [Tooltip("Unique ID used by the related purchase/unlock system.")] public string itemID = "";
        [Tooltip("Reward artwork shown in the level/reward UI.")] public Sprite image;

        [Header("Product reward")]
        public ProductCategory productCategory = ProductCategory.Shelf;
        [Tooltip("Prefab to unlock in the product shop. This unlocks availability; it does not spawn products for free.")]
        public GameObject productPrefab;
        [Min(1)] public int productCount = 1;

        [Header("Expansion reward")]
        [Tooltip("Expansion stage/phase that becomes available. No price is charged here; it is purchased from the in-game computer.")]
        [Min(0)] public int expansionStage;
    }

    [Serializable] public class Entry
    {
        [Range(1,100)] public int level = 1;
        [Min(0)] public int cumulativeXP;
        public string title = "Starter";
        public Reward reward = new Reward();
    }

    [SerializeField, Range(1,100)] int currentLevel = 1;
    [SerializeField, Min(0)] int totalXP;
    [Header("Level configuration - configure all 100 entries below")]
    [SerializeField] Entry[] levels = new Entry[100];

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
    public event Action<int,int> MoneyRewardEarned;
    public event Action<int,Reward> PurchaseUnlockAvailable;
    public event Action<int,Reward> ProductRewardUnlocked;
    public event Action<int,Reward> ExpansionRewardUnlocked;
    public event Action<int,Reward> OtherRewardAvailable;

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
            if (levels[i].reward.productCount < 1) levels[i].reward.productCount = 1;
        }
    }

    int DefaultThreshold(int level) => level == 1 ? 0 :
        Mathf.RoundToInt(55000f * Mathf.Pow((level - 1) / 99f, 1.72f));

    public int GetThreshold(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].cumulativeXP; }
    public string GetTitle(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].title; }
    public Reward GetReward(int level) { level = Mathf.Clamp(level, 1, 100); return levels[level - 1].reward; }

    public string GetRewardDescription(int level)
    {
        Reward r = GetReward(level);
        if (r == null || r.type == RewardType.None) return "No reward configured";
        string result = string.IsNullOrWhiteSpace(r.description) ? r.rewardName : r.description;
        switch (r.type)
        {
            case RewardType.Money: result += " (+" + Mathf.Max(0, r.amount) + " money)"; break;
            case RewardType.Product:
                result += " (Unlock " + Mathf.Max(1, r.productCount) + " product(s) for purchase)";
                break;
            case RewardType.Expansion: result += " (Expansion phase " + r.expansionStage + " unlocked)"; break;
            case RewardType.Furniture:
            case RewardType.StorePurchaseUnlock: result += " (Available to purchase - " + r.purchasePrice + ")"; break;
        }
        return result;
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
                DispatchReward(level);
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
            case RewardType.Money:
                MoneyRewardEarned?.Invoke(level, Mathf.Max(0, reward.amount));
                break;
            case RewardType.Product:
                ProductRewardUnlocked?.Invoke(level, reward);
                break;
            case RewardType.Expansion:
                ExpansionRewardUnlocked?.Invoke(level, reward);
                break;
            case RewardType.Furniture:
            case RewardType.StorePurchaseUnlock:
                PurchaseUnlockAvailable?.Invoke(level, reward);
                break;
            default:
                OtherRewardAvailable?.Invoke(level, reward);
                break;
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
