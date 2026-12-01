using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Connects level rewards to the money ledger and tracks level-earned purchase unlock IDs (session-only).</summary>
public class LevelRewardBridge : MonoBehaviour
{
    [SerializeField] private LevelProgressionManager progression;
    private readonly HashSet<string> purchaseUnlocks = new HashSet<string>();
    public static LevelRewardBridge Instance { get; private set; }
    public event Action<string> PurchaseUnlockAdded;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }
    private void Start()
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null) { Debug.LogWarning("[LevelRewardBridge] LevelProgressionManager missing."); return; }
        progression.MoneyRewardEarned += GiveMoney;
        progression.PurchaseUnlockAvailable += AddUnlock;
    }
    private void OnDestroy()
    {
        if (progression != null) { progression.MoneyRewardEarned -= GiveMoney; progression.PurchaseUnlockAvailable -= AddUnlock; }
        if (Instance == this) Instance = null;
    }
    private void GiveMoney(int level, int amount)
    {
        if (amount <= 0) return;
        if (MoneyManager.Instance == null) { Debug.LogWarning("[LevelRewardBridge] MoneyManager missing; reward skipped."); return; }
        MoneyManager.Instance.AddRevenue(amount, "Level " + level + " reward", "Level Reward");
    }
    private void AddUnlock(int level, LevelProgressionManager.Reward reward)
    {
        if (reward == null || string.IsNullOrWhiteSpace(reward.itemID)) { Debug.LogWarning("[LevelRewardBridge] Level " + level + " unlock has no item ID."); return; }
        purchaseUnlocks.Add(reward.itemID.Trim());
        PurchaseUnlockAdded?.Invoke(reward.itemID.Trim());
        Debug.Log("[LevelRewardBridge] Level " + level + " unlocked for purchase: " + reward.itemID);
    }
    public bool IsUnlocked(string id) => !string.IsNullOrWhiteSpace(id) && purchaseUnlocks.Contains(id.Trim());
    public bool IsUnlockConfigured(string id)
    {
        if (progression == null) progression = LevelProgressionManager.Instance;
        if (progression == null || string.IsNullOrWhiteSpace(id)) return false;
        for (int i=1;i<=100;i++)
        {
            var reward=progression.GetReward(i);
            if (reward!=null && reward.type!=LevelProgressionManager.RewardType.None &&
                (reward.type==LevelProgressionManager.RewardType.Product || reward.type==LevelProgressionManager.RewardType.Expansion ||
                 reward.type==LevelProgressionManager.RewardType.Furniture || reward.type==LevelProgressionManager.RewardType.StorePurchaseUnlock) &&
                string.Equals(reward.itemID,id.Trim(),StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
    public bool IsAvailableToBuy(string id) => !IsUnlockConfigured(id) || IsUnlocked(id);
}
