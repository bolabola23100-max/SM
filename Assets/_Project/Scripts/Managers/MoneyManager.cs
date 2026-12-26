using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

/// <summary>Central money ledger for the supermarket economy.</summary>
public class MoneyManager : MonoBehaviour
{
    public static MoneyManager Instance { get; private set; }
    [Serializable] public class Transaction { public string label; public float amount; public string category; public string timestamp; }
    [Header("Money UI")]
    [Tooltip("Drag your own TextMeshPro UI text here to display the current supermarket balance.")]
    [SerializeField] private TMP_Text balanceText;
    [SerializeField] private string currencyPrefix = "$";

    [Header("Starting Money")]
    [Min(0)] public float startingBalance = 1000f;
    [Header("Discounts")]
    [Range(0,100)] public float supplierDiscountPercent;
    [Range(0,100)] public float customerDiscountPercent;
    [Header("History")]
    [Min(10)] public int maxHistory = 100;

    private decimal balanceExact, totalRevenueExact, totalExpensesExact, discountsGivenExact;
    private decimal dailyRevenueExact, dailyExpensesExact, dailyDiscountsExact;
    public float Balance => (float)balanceExact;
    public float TotalRevenue => (float)totalRevenueExact;
    public float TotalExpenses => (float)totalExpensesExact;
    public float DiscountsGiven => (float)discountsGivenExact;
    public float DailyRevenue => (float)dailyRevenueExact;
    public float DailyExpenses => (float)dailyExpensesExact;
    public float DailyDiscounts => (float)dailyDiscountsExact;
    public int DailySalesCount { get; private set; }
    public float DailyProfit => (float)(dailyRevenueExact - dailyExpensesExact);
    public float NetProfit => (float)(totalRevenueExact - totalExpensesExact);

    private static decimal ToMoney(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return 0m;
        return decimal.Round((decimal)value, 2, MidpointRounding.AwayFromZero);
    }
    public IReadOnlyList<Transaction> History => transactions;
    public event Action Changed;
    private List<Transaction> transactions = new List<Transaction>();
    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        balanceExact = ToMoney(startingBalance);
        totalRevenueExact = 0m;
        totalExpensesExact = 0m;
        discountsGivenExact = 0m;
        dailyRevenueExact = 0m;
        dailyExpensesExact = 0m;
        dailyDiscountsExact = 0m;
        DailySalesCount = 0;
        transactions.Clear();
        RefreshBalanceText();
    }

    private void OnEnable() { Changed += RefreshBalanceText; }
    private void OnDisable() { Changed -= RefreshBalanceText; }

    /// <summary>Assign your own TextMeshPro UI object in the Inspector.</summary>
    public void SetBalanceText(TMP_Text text)
    {
        balanceText = text;
        RefreshBalanceText();
    }

    private void RefreshBalanceText()
    {
        if (balanceText == null) return;
        balanceText.text = currencyPrefix + FormatCompactMoney(Balance);
    }
    private static string FormatCompactMoney(float amount)
    {
        if (amount >= 1_000_000_000f) return (amount / 1_000_000_000f).ToString("0.##") + "B";
        if (amount >= 1_000_000f) return (amount / 1_000_000f).ToString("0.##") + "M";
        if (amount >= 1_000f) return (amount / 1_000f).ToString("0.##") + "K";
        return amount.ToString("0.##");
    }

    public float ApplySupplierDiscount(float total) => Mathf.Max(0,total)*(1f-supplierDiscountPercent/100f);
    public float ApplyCustomerDiscount(float total) => Mathf.Max(0,total)*(1f-customerDiscountPercent/100f);

    public long ApplyCustomerDiscountCents(long totalCents)
    {
        decimal multiplier = 1m - (decimal)Mathf.Clamp(customerDiscountPercent, 0f, 100f) / 100m;
        return (long)decimal.Round(Math.Max(0L, totalCents) * multiplier, 0, MidpointRounding.AwayFromZero);
    }

    public void AddRevenueCents(long cents, string reason, string category = "Sale")
    {
        decimal amount = Math.Max(0L, cents) / 100m;
        balanceExact += amount;
        totalRevenueExact += amount;
        dailyRevenueExact += amount;
        if (category == "Sale") DailySalesCount++;
        Record(reason, (float)amount, category);
    }

    public void GiveDiscountCents(long originalCents, long finalCents, string reason = "Customer discount")
    {
        decimal discount = Math.Max(0L, originalCents - finalCents) / 100m;
        discountsGivenExact += discount;
        dailyDiscountsExact += discount;
        Record(reason, (float)-discount, "Discount");
    }

    public bool TrySpend(float amount,string reason,string category="Expense")
    {
        decimal value = Math.Max(0m, ToMoney(amount));
        if (balanceExact < value) return false;
        balanceExact -= value;
        totalExpensesExact += value;
        dailyExpensesExact += value;
        Record(reason, (float)-value, category);
        return true;
    }
    public void AddRevenue(float amount,string reason,string category="Sale")
    {
        decimal value = Math.Max(0m, ToMoney(amount));
        balanceExact += value;
        totalRevenueExact += value;
        dailyRevenueExact += value;
        if(category == "Sale") DailySalesCount++;
        Record(reason, (float)value, category);
    }
    public void AddExpense(float amount,string reason,string category="Expense")
    {
        decimal value = Math.Max(0m, ToMoney(amount));
        balanceExact -= value;
        totalExpensesExact += value;
        dailyExpensesExact += value;
        Record(reason, (float)-value, category);
    }
    public void GiveDiscount(float originalAmount,float finalAmount,string reason="Customer discount")
    {
        decimal discount = Math.Max(0m, ToMoney(originalAmount) - ToMoney(finalAmount));
        discountsGivenExact += discount;
        dailyDiscountsExact += discount;
        Record(reason, (float)-discount, "Discount");
    }
    public bool TryPurchaseStock(float total,string reason,out float discountedTotal)
    {
        discountedTotal=ApplySupplierDiscount(total);
        if(!TrySpend(discountedTotal,reason,"Stock Purchase"))return false;
        if(total>discountedTotal) Record("Supplier discount saved",total-discountedTotal,"Discount Received");
        return true;
    }
    private void Record(string label,float amount,string category)
    {
        transactions.Insert(0,new Transaction{label=label,amount=amount,category=category,timestamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")});
        if(transactions.Count>maxHistory)transactions.RemoveRange(maxHistory,transactions.Count-maxHistory);
        Changed?.Invoke();
    }
    public void BeginNewDay()
    {
        dailyRevenueExact = 0m;
        dailyExpensesExact = 0m;
        dailyDiscountsExact = 0m;
        DailySalesCount = 0;
        Changed?.Invoke();
    }

    public void ResetEconomy()
    {
        balanceExact=ToMoney(startingBalance);totalRevenueExact=0m;totalExpensesExact=0m;discountsGivenExact=0m;
        dailyRevenueExact=0m;dailyExpensesExact=0m;dailyDiscountsExact=0m;DailySalesCount=0;transactions.Clear();
        Changed?.Invoke();
    }
}