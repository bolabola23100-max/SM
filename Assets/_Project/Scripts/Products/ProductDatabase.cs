using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "ProductDatabase", menuName = "Supermarket/Product Database")]
public class ProductDatabase : ScriptableObject
{
    [Serializable]
    public class SellPriceEntry
    {
        public string productId;
        [Min(0f)] public float price;
    }

    [Serializable]
    public class DiscountEntry
    {
        public string productId;
        [Range(0f, 100f)] public float percent;
    }
    [Header("All Products")]
    [SerializeField] private List<ProductData> products = new List<ProductData>();

    [Header("Runtime Sell Price Overrides")]
    [SerializeField] private List<SellPriceEntry> sellPriceOverrides = new List<SellPriceEntry>();

    private Dictionary<string, ProductData> productsById;
    private Dictionary<string, float> sellPricesById;
    private Dictionary<string, float> discountsById;
    private bool balancedPricesApplied;
    public event Action<string> PricingChanged;

    public static ProductDatabase Instance { get; private set; }
    public IReadOnlyList<ProductData> Products => products;

    private void OnEnable()
    {
        Instance = this;
        if (Application.isPlaying) EnsureBalancedPrices();
        RebuildLookups();
    }

    // Generate varied, repeatable supplier prices for each product instead of one flat price per category.
    // The stable ID-based variation keeps prices consistent between play sessions and devices.
    private void EnsureBalancedPrices()
    {
        if (balancedPricesApplied || !Application.isPlaying) return;
        ApplyBalancedDefaultPrices();
        balancedPricesApplied = true;
    }

    private void ApplyBalancedDefaultPrices()
    {
        foreach (ProductData product in products)
        {
            if (product == null) continue;

            float minCost;
            float maxCost;
            switch (product.category)
            {
                case ProductCategory.Vegetables: minCost = 1.10f; maxCost = 4.50f; break;
                case ProductCategory.Fridge: minCost = 1.50f; maxCost = 9.00f; break;
                case ProductCategory.Freezer: minCost = 2.50f; maxCost = 15.00f; break;
                case ProductCategory.Bakery: minCost = 1.25f; maxCost = 7.50f; break;
                case ProductCategory.Cakes: minCost = 3.00f; maxCost = 15.50f; break;
                default: minCost = 1.25f; maxCost = 12.00f; break;
            }

            string id = (product.productId ?? product.name).ToLowerInvariant();
            float variation = GetStablePriceVariation(id);
            float supplierCost = Mathf.Lerp(minCost, maxCost, variation);

            // Premium products can reach luxury grocery prices, including $20+ retail.
            if (id.Contains("beef") || id.Contains("salmon") || id.Contains("shrimp") ||
                id.Contains("pistachio") || id.Contains("coffee") || id.Contains("steak") ||
                id.Contains("lobster") || id.Contains("premium"))
                supplierCost *= 1.45f;
            else if (id.Contains("cheese") || id.Contains("chicken") || id.Contains("detergent") ||
                     id.Contains("softener") || id.Contains("shampoo") || id.Contains("conditioner") ||
                     id.Contains("olive") || id.Contains("imported"))
                supplierCost *= 1.20f;

            product.buyPrice = Mathf.Max(1.10f, Mathf.Round(supplierCost * 20f) / 20f);
            product.marketPrice = Mathf.Max(1.50f, Mathf.Round(product.buyPrice * 1.30f * 20f) / 20f);
        }
    }

    private float GetStablePriceVariation(string productId)
    {
        unchecked
        {
            uint hash = 2166136261;
            for (int i = 0; i < productId.Length; i++)
            {
                hash ^= productId[i];
                hash *= 16777619;
            }

            // Keep products away from identical category-wide prices while remaining deterministic.
            return (hash % 1000) / 999f;
        }
    }

    private void OnDisable()
    {
        if (Instance == this)
            Instance = null;
    }

    private void OnValidate()
    {
        RebuildLookups();
    }

    public void RebuildLookups()
    {
        productsById = new Dictionary<string, ProductData>(StringComparer.OrdinalIgnoreCase);
        sellPricesById = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        discountsById = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        foreach (ProductData product in products)
        {
            if (product == null || string.IsNullOrWhiteSpace(product.productId))
                continue;

            productsById[product.productId.Trim()] = product;
        }

        foreach (SellPriceEntry entry in sellPriceOverrides)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.productId))
                continue;

            sellPricesById[entry.productId.Trim()] = Mathf.Max(0f, entry.price);
        }
    }

    public List<string> GetNames()
    {
        var result = new List<string>();
        foreach (ProductData product in products)
        {
            if (product != null)
                result.Add(product.productName);
        }
        return result;
    }

    public ProductData GetProduct(string productId)
    {
        EnsureLookups();
        if (string.IsNullOrWhiteSpace(productId))
            return null;

        productsById.TryGetValue(productId.Trim(), out ProductData product);
        return product;
    }

    public GameObject GetPrefab(string productId)
    {
        return GetProduct(productId)?.productPrefab;
    }

    public int GetPackSize(string productId)
    {
        return GetProduct(productId)?.packSize ?? 0;
    }

    public float GetBuyPrice(string productId)
    {
        return GetProduct(productId)?.buyPrice ?? 0f;
    }

    public float GetMarketPrice(string productId)
    {
        return GetProduct(productId)?.marketPrice ?? 0f;
    }

    public float GetPackCost(string productId)
    {
        ProductData product = GetProduct(productId);
        return product != null ? product.PackCost : 0f;
    }

    // Selling price is configured per individual unit.
    // Until the player chooses a price, start at the supplier's per-unit buy cost.
    public float GetBaseSellPrice(string productId)
    {
        EnsureLookups();
        ProductData product = GetProduct(productId);
        if (product == null) return 0f;
        return sellPricesById.TryGetValue(product.productId, out float customPrice)
            ? customPrice : product.buyPrice;
    }

    public bool HasCustomSellPrice(string productId)
    {
        EnsureLookups();
        ProductData product = GetProduct(productId);
        return product != null && sellPricesById.ContainsKey(product.productId);
    }

    public float GetDiscountPercent(string productId)
    {
        EnsureLookups();
        ProductData product = GetProduct(productId);
        if (product == null) return 0f;
        return discountsById.TryGetValue(product.productId, out float percent) ? percent : 0f;
    }

    public float GetSellPrice(string productId)
    {
        float basePrice = GetBaseSellPrice(productId);
        float discount = GetDiscountPercent(productId);
        return Mathf.Max(0f, basePrice * (1f - Mathf.Clamp(discount, 0f, 100f) / 100f));
    }

    public bool SetSellPrice(string productId, float price)
    {
        return SetPricing(productId, price, GetDiscountPercent(productId));
    }

    public bool SetPricing(string productId, float basePrice, float discountPercent)
    {
        ProductData product = GetProduct(productId);
        if (product == null) return false;
        EnsureLookups();
        basePrice = Mathf.Max(0f, basePrice);
        discountPercent = Mathf.Clamp(discountPercent, 0f, 100f);
        sellPricesById[product.productId] = basePrice;
        discountsById[product.productId] = discountPercent;

        SellPriceEntry priceEntry = sellPriceOverrides.Find(entry => entry != null &&
            string.Equals(entry.productId, product.productId, StringComparison.OrdinalIgnoreCase));
        if (priceEntry == null)
            sellPriceOverrides.Add(new SellPriceEntry { productId = product.productId, price = basePrice });
        else priceEntry.price = basePrice;

        PricingChanged?.Invoke(product.productId);
        return true;
    }

    public int GetShelfLimit(string productId)
    {
        return GetProduct(productId)?.ShelfLimit ?? 0;
    }

    public bool BuyChance(string productId, float chance)
    {
        if (GetProduct(productId) == null)
            return false;

        return UnityEngine.Random.value < Mathf.Clamp01(chance);
    }

    private void EnsureLookups()
    {
        EnsureBalancedPrices();
        if (productsById == null || sellPricesById == null || discountsById == null)
            RebuildLookups();
    }
}