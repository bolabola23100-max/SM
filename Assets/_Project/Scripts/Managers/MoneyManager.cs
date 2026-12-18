using System;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

/// <summary>Central money ledger for the supermarket economy.</summary>
public class MoneyManager : MonoBehaviour
{
    public static MoneyManager Instance { get; private set; }
    [Serializable] public class Transaction { public string label; public float amount; public string category; public string timestamp; }
    [Serializable] private class SaveState { public float balance; public float totalRevenue; public float totalExpenses; public float discountsGiven; public float dailyRevenue; public float dailyExpenses; public float dailyDiscounts; public int dailySalesCount; public List<Transaction> transactions = new List<Transaction>(); }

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

    public float Balance { get; private set; }
    public float TotalRevenue { get; private set; }
    public float TotalExpenses { get; private set; }
    public float DiscountsGiven { get; private set; }
    public float DailyRevenue { get; private set; }
    public float DailyExpenses { get; private set; }
    public float DailyDiscounts { get; private set; }
    public int DailySalesCount { get; private set; }
    public float DailyProfit => DailyRevenue - DailyExpenses;
    public float NetProfit => TotalRevenue - TotalExpenses;
    public IReadOnlyList<Transaction> History => transactions;
    public event Action Changed;
    private List<Transaction> transactions = new List<Transaction>();
    private const string SaveKey = "SM_MoneyManager_Save_v1";

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Load();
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

    public bool TrySpend(float amount,string reason,string category="Expense")
    {
        amount=Mathf.Max(0,amount); if(Balance+0.0001f<amount)return false;
        Balance-=amount; TotalExpenses+=amount; DailyExpenses+=amount; Record(reason,-amount,category); Save(); return true;
    }
    public void AddRevenue(float amount,string reason,string category="Sale")
    {
        amount=Mathf.Max(0,amount); Balance+=amount; TotalRevenue+=amount; DailyRevenue+=amount; if(category == "Sale") DailySalesCount++; Record(reason,amount,category); Save();
    }
    public void AddExpense(float amount,string reason,string category="Expense")
    {
        amount=Mathf.Max(0,amount); Balance-=amount; TotalExpenses+=amount; DailyExpenses+=amount; Record(reason,-amount,category); Save();
    }
    public void GiveDiscount(float originalAmount,float finalAmount,string reason="Customer discount")
    {
        float discount=Mathf.Max(0,originalAmount-finalAmount); DiscountsGiven+=discount; DailyDiscounts+=discount; Record(reason,-discount,"Discount"); Save();
    }
    public bool TryPurchaseStock(float total,string reason,out float discountedTotal)
    {
        discountedTotal=ApplySupplierDiscount(total);
        if(!TrySpend(discountedTotal,reason,"Stock Purchase"))return false;
        if(total>discountedTotal) Record("Supplier discount saved",total-discountedTotal,"Discount Received");
        Save(); return true;
    }
    private void Record(string label,float amount,string category)
    {
        transactions.Insert(0,new Transaction{label=label,amount=amount,category=category,timestamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")});
        if(transactions.Count>maxHistory)transactions.RemoveRange(maxHistory,transactions.Count-maxHistory);
        Changed?.Invoke();
    }
    private void Save()
    {
        SaveState s=new SaveState{balance=Balance,totalRevenue=TotalRevenue,totalExpenses=TotalExpenses,discountsGiven=DiscountsGiven,dailyRevenue=DailyRevenue,dailyExpenses=DailyExpenses,dailyDiscounts=DailyDiscounts,dailySalesCount=DailySalesCount,transactions=transactions};
        PlayerPrefs.SetString(SaveKey,JsonUtility.ToJson(s)); PlayerPrefs.Save();
    }
    private void Load()
    {
        // Testing mode: always start with the configured balance (1000 by default).
        Balance=startingBalance;
        if(!PlayerPrefs.HasKey(SaveKey)){Save();return;}
        SaveState s=JsonUtility.FromJson<SaveState>(PlayerPrefs.GetString(SaveKey));
        if(s==null){Save();return;}
        // Keep history and stats, but never restore the previous balance.
        TotalRevenue=s.totalRevenue;TotalExpenses=s.totalExpenses;DiscountsGiven=s.discountsGiven;DailyRevenue=s.dailyRevenue;DailyExpenses=s.dailyExpenses;DailyDiscounts=s.dailyDiscounts;DailySalesCount=s.dailySalesCount;transactions=s.transactions??new List<Transaction>();
        Save();
        Changed?.Invoke();
    }
    public void BeginNewDay()
    {
        DailyRevenue = 0f;
        DailyExpenses = 0f;
        DailyDiscounts = 0f;
        DailySalesCount = 0;
        Save();
        Changed?.Invoke();
    }

    public void ResetEconomy()
    {
        Balance=startingBalance;TotalRevenue=0;TotalExpenses=0;DiscountsGiven=0;DailyRevenue=0;DailyExpenses=0;DailyDiscounts=0;DailySalesCount=0;transactions.Clear();
        Save();
        Changed?.Invoke();
    }
}