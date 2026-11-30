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

    [Serializable]
    public class SaveData
    {
        public List<SellPriceEntry> sellPrices = new List<SellPriceEntry>();
        public List<DiscountEntry> discounts = new List<DiscountEntry>();
    }

    [Header("All Products")]
    [SerializeField] private List<ProductData> products = new List<ProductData>();

    [Header("Runtime Sell Price Overrides")]
    [SerializeField] private List<SellPriceEntry> sellPriceOverrides = new List<SellPriceEntry>();

    private Dictionary<string, ProductData> productsById;
    private Dictionary<string, float> sellPricesById;
    private Dictionary<string, float> discountsById;
    private const string SellPriceSaveKey = "SM_ProductDatabase_SellPrices_v2";

    public static ProductDatabase Instance { get; private set; }
    public IReadOnlyList<ProductData> Products => products;

    private void OnEnable()
    {
        Instance = this;
        RebuildLookups();
        LoadRuntimeSellPrices();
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

    // The editable price starts at the supplier purchase cost, not the market price.
    public float GetBaseSellPrice(string productId)
    {
        EnsureLookups();
        ProductData product = GetProduct(productId);
        if (product == null) return 0f;
        return sellPricesById.TryGetValue(product.productId, out float customPrice)
            ? customPrice : product.buyPrice;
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

        SaveRuntimeSellPrices();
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

    public SaveData GetSaveData()
    {
        EnsureLookups();
        var saveData = new SaveData();

        foreach (KeyValuePair<string, float> pair in sellPricesById)
            saveData.sellPrices.Add(new SellPriceEntry { productId = pair.Key, price = pair.Value });
        foreach (KeyValuePair<string, float> pair in discountsById)
            saveData.discounts.Add(new DiscountEntry { productId = pair.Key, percent = pair.Value });
        return saveData;
    }

    public void LoadSaveData(SaveData saveData)
    {
        sellPriceOverrides.Clear();
        if (saveData != null && saveData.sellPrices != null)
        {
            foreach (SellPriceEntry entry in saveData.sellPrices)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.productId))
                    continue;

                sellPriceOverrides.Add(new SellPriceEntry
                {
                    productId = entry.productId,
                    price = Mathf.Max(0f, entry.price)
                });
            }
        }

        RebuildLookups();
        if (saveData != null && saveData.discounts != null)
        {
            foreach (DiscountEntry entry in saveData.discounts)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.productId)) continue;
                if (GetProduct(entry.productId) != null)
                    discountsById[entry.productId.Trim()] = Mathf.Clamp(entry.percent, 0f, 100f);
            }
        }
    }

    private void LoadRuntimeSellPrices()
    {
        if (!PlayerPrefs.HasKey(SellPriceSaveKey)) return;
        string json = PlayerPrefs.GetString(SellPriceSaveKey, string.Empty);
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            SaveData saved = JsonUtility.FromJson<SaveData>(json);
            if (saved == null) return;
            if (saved.sellPrices != null)
            {
                foreach (SellPriceEntry entry in saved.sellPrices)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.productId)) continue;
                    ProductData product = GetProduct(entry.productId);
                    if (product != null) SetSellPriceWithoutSaving(product, entry.price);
                }
            }
            if (saved.discounts != null)
            {
                foreach (DiscountEntry entry in saved.discounts)
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.productId)) continue;
                    ProductData product = GetProduct(entry.productId);
                    if (product != null) discountsById[product.productId] = Mathf.Clamp(entry.percent, 0f, 100f);
                }
            }
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[ProductDatabase] Could not load saved selling prices: " + exception.Message);
        }
        RebuildLookups();
    }

    private void SetSellPriceWithoutSaving(ProductData product, float price)
    {
        if (product == null) return;
        price = Mathf.Max(0f, price);
        sellPricesById[product.productId] = price;
        SellPriceEntry existing = sellPriceOverrides.Find(entry => entry != null &&
            string.Equals(entry.productId, product.productId, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
            sellPriceOverrides.Add(new SellPriceEntry { productId = product.productId, price = price });
        else
            existing.price = price;
    }

    private void SaveRuntimeSellPrices()
    {
        PlayerPrefs.SetString(SellPriceSaveKey, JsonUtility.ToJson(GetSaveData()));
        PlayerPrefs.Save();
    }
    private void EnsureLookups()
    {
        if (productsById == null || sellPricesById == null || discountsById == null)
            RebuildLookups();
    }
}