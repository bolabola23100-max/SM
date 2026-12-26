using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Inspector-configurable, runtime-only 100-level progression. Progress is intentionally not saved yet.</summary>
public class LevelProgressionManager : MonoBehaviour
{
    public static LevelProgressionManager Instance { get; private set; }

    public enum RewardType { None, Money, Product, Expansion }
    public enum ProductCategory { Shelf, Fridge, Freezer, Vegetables, Other, Bakery, Cakes }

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
        [Tooltip("Legacy single expansion reference, retained for existing Inspector assignments.")]
        public GameObject expansionObject;
        [Tooltip("Multiple expansion sections unlocked together at this level.")]
        public List<GameObject> expansionObjects = new List<GameObject>();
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

    private System.Collections.IEnumerator Start()
    {
        // ExpansionManager builds its section list in Awake. Wait one frame so both managers are ready.
        yield return null;
        ConfigureProgression();
    }

    private void ConfigureProgression()
    {
        ProductDatabase database = ProductDatabase.Instance;
        ExpansionManager expansionManager = FindObjectOfType<ExpansionManager>();
        if (database == null || expansionManager == null)
        {
            Debug.LogError("[LevelProgressionManager] Progression setup aborted: ProductDatabase or ExpansionManager is missing.", this);
            return;
        }

        EnsureEntries();
        for (int i = 0; i < levels.Length; i++)
        {
            Reward reward = levels[i].reward;
            reward.type = RewardType.None;
            reward.rewardName = "";
            reward.amount = 0;
            reward.products.Clear();
            reward.expansionObject = null;
            if (reward.expansionObjects == null) reward.expansionObjects = new List<GameObject>();
            else reward.expansionObjects.Clear();
        }

        string[] starterIds = { "pasta_package", "rice_bag", "canned_beans", "carrot", "potato" };
        List<ProductData> starters = new List<ProductData>();
        foreach (string id in starterIds)
        {
            ProductData product = database.GetProduct(id);
            if (product == null || product.productPrefab == null)
                Debug.LogError("[LevelProgressionManager] Missing starter product in ProductDatabase: " + id, this);
            else
                starters.Add(product);
        }

        if (starters.Count != 5 ||
            starters.FindAll(p => p.category == global::ProductCategory.Shelf).Count != 3 ||
            starters.FindAll(p => p.category == global::ProductCategory.Vegetables).Count != 2)
            Debug.LogError("[LevelProgressionManager] Starter setup must be exactly 3 Shelf + 2 Vegetables products.", this);

        if (LevelRewardBridge.Instance != null)
            LevelRewardBridge.Instance.SetStartingProducts(starters);

        HashSet<string> starterSet = new HashSet<string>(starterIds, StringComparer.OrdinalIgnoreCase);
        List<ProductData> remaining = new List<ProductData>();
        foreach (ProductData product in database.Products)
        {
            if (product == null || product.productPrefab == null ||
                string.IsNullOrWhiteSpace(product.productId) || starterSet.Contains(product.productId))
                continue;
            remaining.Add(product);
        }

        // Interleave categories before assigning rewards so freezer/fridge/bakery/etc.
        // products are spread throughout progression instead of appearing in category blocks.
        remaining = BuildMixedProductOrder(remaining);

        const int productMilestoneCount = 33; // Levels 3, 6, 9 ... 99.
        int productIndex = 0;
        int normalUnlockCount = 0;
        for (int milestoneIndex = 0; milestoneIndex < productMilestoneCount; milestoneIndex++)
        {
            int levelNumber = 3 + milestoneIndex * 3;
            Reward reward = GetReward(levelNumber);

            // Distribute the complete catalog as evenly as possible over all product milestones.
            // The number per level is based on the actual catalog size, not a fixed three.
            int productsForThisLevel = remaining.Count / productMilestoneCount;
            if (milestoneIndex < remaining.Count % productMilestoneCount)
                productsForThisLevel++;

            for (int n = 0; n < productsForThisLevel && productIndex < remaining.Count; n++, productIndex++)
            {
                ProductData product = remaining[productIndex];
                reward.products.Add(CreateProductUnlock(product, productIndex));
                normalUnlockCount++;
            }

            if (reward.products.Count > 0)
            {
                if (reward.type == RewardType.None)
                    reward.type = RewardType.Product;

                reward.rewardName = reward.expansionObjects != null && reward.expansionObjects.Count > 0
                    ? "Mixed Products + Supermarket & Storage Expansion"
                    : "New Mixed Product Unlocks";
            }
        }

        // Safety catch-up only if the catalog changes while this setup is being built.
        Reward finalReward = GetReward(100);
        if (productIndex < remaining.Count)
        {
            finalReward.rewardName = "Final Product Unlocks + Supermarket & Storage Expansion";
            while (productIndex < remaining.Count)
                finalReward.products.Add(CreateProductUnlock(remaining[productIndex], productIndex++));
        }

        List<ExpansionManager.Expansion> marketSections = new List<ExpansionManager.Expansion>();
        List<ExpansionManager.Expansion> storageSections = new List<ExpansionManager.Expansion>();
        foreach (ExpansionManager.Expansion expansion in expansionManager.Expansions)
        {
            if (expansion == null || expansion.objectsToDisable == null || expansion.objectsToDisable.Length == 0)
                continue;
            if (expansion.type == ExpansionManager.ExpansionType.Supermarket) marketSections.Add(expansion);
            else if (expansion.type == ExpansionManager.ExpansionType.Storage) storageSections.Add(expansion);
        }

        // There are 20 expansion milestones (Levels 5, 10 ... 100).
        // Spread all 60 supermarket sections evenly: 3 sections per milestone.
        // Spread all 23 storage sections evenly: 2 at the first 3 milestones,
        // then 1 at each remaining milestone. Every section is level-gated.
        const int expansionMilestoneCount = 20;
        int marketIndex = 0;
        int storageIndex = 0;
        int pairedExpansionCount = 0;

        for (int milestoneIndex = 0; milestoneIndex < expansionMilestoneCount; milestoneIndex++)
        {
            int levelNumber = (milestoneIndex + 1) * 5;
            Reward reward = GetReward(levelNumber);
            reward.type = RewardType.Expansion;

            int marketSectionsForLevel = marketSections.Count / expansionMilestoneCount;
            if (milestoneIndex < marketSections.Count % expansionMilestoneCount)
                marketSectionsForLevel++;

            for (int n = 0; n < marketSectionsForLevel && marketIndex < marketSections.Count; n++, marketIndex++)
            {
                ExpansionManager.Expansion section = marketSections[marketIndex];
                if (section.objectsToDisable == null || section.objectsToDisable.Length == 0 ||
                    section.objectsToDisable[0] == null)
                {
                    Debug.LogError("[LevelProgressionManager] Invalid supermarket section at index " + marketIndex, this);
                    continue;
                }

                GameObject target = section.objectsToDisable[0];
                if (reward.expansionObject == null) reward.expansionObject = target;
                reward.expansionObjects.Add(target);
            }

            int storageSectionsForLevel = storageSections.Count / expansionMilestoneCount;
            if (milestoneIndex < storageSections.Count % expansionMilestoneCount)
                storageSectionsForLevel++;

            for (int n = 0; n < storageSectionsForLevel && storageIndex < storageSections.Count; n++, storageIndex++)
            {
                ExpansionManager.Expansion section = storageSections[storageIndex];
                if (section.objectsToDisable == null || section.objectsToDisable.Length == 0 ||
                    section.objectsToDisable[0] == null)
                {
                    Debug.LogError("[LevelProgressionManager] Invalid storage section at index " + storageIndex, this);
                    continue;
                }

                GameObject target = section.objectsToDisable[0];
                if (reward.expansionObject == null) reward.expansionObject = target;
                reward.expansionObjects.Add(target);
            }

            if (reward.expansionObjects.Count == 0)
            {
                Debug.LogError("[LevelProgressionManager] No valid expansion sections assigned to Level " + levelNumber, this);
                continue;
            }

            reward.rewardName = reward.products.Count == 0
                ? "Supermarket + Storage Expansion"
                : "Mixed Products + Supermarket & Storage Expansion";
            pairedExpansionCount++;
            Debug.Log("[LevelProgressionManager] Level " + levelNumber + " assigned " +
                marketSectionsForLevel + " supermarket and " + storageSectionsForLevel + " storage sections.", this);
        }

        if (marketIndex != marketSections.Count || storageIndex != storageSections.Count)
        {
            Debug.LogError("[LevelProgressionManager] Expansion assignment incomplete. Supermarket: " +
                marketIndex + "/" + marketSections.Count + ", Storage: " +
                storageIndex + "/" + storageSections.Count, this);
        }

        bool previousWasMoney = false;
        for (int levelNumber = 2; levelNumber <= 100; levelNumber++)
        {
            Reward reward = GetReward(levelNumber);
            bool isMilestone = reward.type != RewardType.None ||
                reward.products.Count > 0 || reward.expansionObjects.Count > 0;
            if (isMilestone || previousWasMoney)
            {
                previousWasMoney = false;
                continue;
            }

            reward.type = RewardType.Money;
            reward.amount = (levelNumber % 2 == 0) ? 5 : 10;
            reward.rewardName = "$" + reward.amount + " Cash Bonus";
            previousWasMoney = true;
        }

        Debug.Log("[LevelProgressionManager] Configured " + starters.Count +
            " starter products, " + normalUnlockCount + " regular product unlocks, " +
            (remaining.Count - normalUnlockCount) + " final-level product unlocks, and " +
            pairedExpansionCount + " paired expansion milestones.", this);
    }

    private List<ProductData> BuildMixedProductOrder(List<ProductData> source)
    {
        var buckets = new Dictionary<global::ProductCategory, List<ProductData>>();
        foreach (ProductData product in source)
        {
            if (product == null) continue;
            if (!buckets.TryGetValue(product.category, out List<ProductData> bucket))
            {
                bucket = new List<ProductData>();
                buckets.Add(product.category, bucket);
            }
            bucket.Add(product);
        }

        // Stable shuffle: the order is mixed but remains identical between play sessions.
        var rng = new System.Random(73129);
        var categories = new List<global::ProductCategory>(buckets.Keys);
        for (int i = categories.Count - 1; i > 0; i--)
        {
            int swapIndex = rng.Next(i + 1);
            global::ProductCategory temp = categories[i];
            categories[i] = categories[swapIndex];
            categories[swapIndex] = temp;
        }

        foreach (List<ProductData> bucket in buckets.Values)
        {
            bucket.Sort((a, b) => string.Compare(a.productName, b.productName, StringComparison.OrdinalIgnoreCase));
            for (int i = bucket.Count - 1; i > 0; i--)
            {
                int swapIndex = rng.Next(i + 1);
                ProductData temp = bucket[i];
                bucket[i] = bucket[swapIndex];
                bucket[swapIndex] = temp;
            }
        }

        var mixed = new List<ProductData>(source.Count);
        var positions = new Dictionary<global::ProductCategory, int>();
        bool added;
        do
        {
            added = false;
            foreach (global::ProductCategory category in categories)
            {
                List<ProductData> bucket = buckets[category];
                int position = positions.TryGetValue(category, out int current) ? current : 0;
                if (position >= bucket.Count) continue;
                mixed.Add(bucket[position]);
                positions[category] = position + 1;
                added = true;
            }
        } while (added);

        return mixed;
    }

    private ProductUnlock CreateProductUnlock(ProductData product, int index)
    {
        int price = Mathf.Clamp(Mathf.CeilToInt(product.buyPrice * 4f), 5, 30);
        return new ProductUnlock
        {
            category = ToRewardCategory(product.category),
            productPrefab = product.productPrefab,
            productCount = 1,
            purchasePrice = price
        };
    }

    private static ProductCategory ToRewardCategory(global::ProductCategory category)
    {
        switch (category)
        {
            case global::ProductCategory.Shelf: return ProductCategory.Shelf;
            case global::ProductCategory.Fridge: return ProductCategory.Fridge;
            case global::ProductCategory.Freezer: return ProductCategory.Freezer;
            case global::ProductCategory.Vegetables: return ProductCategory.Vegetables;
            case global::ProductCategory.Bakery: return ProductCategory.Bakery;
            case global::ProductCategory.Cakes: return ProductCategory.Cakes;
            default: return ProductCategory.Other;
        }
    }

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
        if (reward == null || reward.products == null)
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
        if (reward.products != null && reward.products.Count > 0)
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
            case RewardType.Expansion:
                int expansionCount = r.expansionObjects != null && r.expansionObjects.Count > 0 ? r.expansionObjects.Count : (r.expansionObject != null ? 1 : 0);
                int productCount = r.products != null ? r.products.Count : 0;
                return r.rewardName + " (Unlock " + expansionCount + " expansions for purchase" + (productCount > 0 ? " + " + productCount + " products" : "") + ")";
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
            case RewardType.Product: break;
        }
        if (reward.products != null && reward.products.Count > 0)
            ProductRewardUnlocked?.Invoke(level, reward);
        if (reward.expansionObject != null || (reward.expansionObjects != null && reward.expansionObjects.Count > 0))
            ExpansionRewardUnlocked?.Invoke(level, reward);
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
