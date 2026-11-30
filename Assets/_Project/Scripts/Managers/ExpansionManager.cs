using System;
using System.Collections.Generic;
using UnityEngine;

public class ExpansionManager : MonoBehaviour
{
    public enum ExpansionType { Supermarket, Storage }

    [Serializable]
    public class Expansion
    {
        public string id = "Expansion_01";
        public string displayName = "Expansion";
        public ExpansionType type;
        [Min(0)] public float price = 1000;
        [Tooltip("Objects or groups that become visible after purchase. Keep this component/manager outside these objects.")]
        public GameObject[] objectsToEnable;
    }

    [SerializeField] private List<Expansion> expansions = new List<Expansion>();
    private const string SaveKey = "SM_PurchasedExpansions_v1";
    private HashSet<string> purchased = new HashSet<string>();

    public IReadOnlyList<Expansion> Expansions => expansions;

    private void Awake()
    {
        LoadPurchased();
        ApplyState();
    }

    public bool IsPurchased(Expansion e) => e != null && !string.IsNullOrWhiteSpace(e.id) && purchased.Contains(e.id);

    public bool Purchase(Expansion e, out string message)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.id)) { message = "Expansion setup is invalid."; return false; }
        if (IsPurchased(e)) { message = "Already purchased."; return false; }
        if (MoneyManager.Instance == null) { message = "Money Manager not found."; return false; }
        if (!MoneyManager.Instance.TrySpend(e.price, "Expansion: " + e.displayName, "Expansion"))
        { message = "Not enough money."; return false; }

        purchased.Add(e.id);
        SavePurchased();
        SetExpansionObjects(e, true);
        message = "Expansion purchased!";
        return true;
    }

    private void ApplyState()
    {
        foreach (var e in expansions)
            if (e != null)
                SetExpansionObjects(e, IsPurchased(e));
    }

    private static void SetExpansionObjects(Expansion e, bool enabled)
    {
        if (e.objectsToEnable == null) return;
        foreach (GameObject obj in e.objectsToEnable)
            if (obj != null) obj.SetActive(enabled);
    }

    private void LoadPurchased()
    {
        purchased.Clear();
        if (!PlayerPrefs.HasKey(SaveKey)) return;
        string raw = PlayerPrefs.GetString(SaveKey, "");
        foreach (string id in raw.Split('|'))
            if (!string.IsNullOrEmpty(id)) purchased.Add(id);
    }

    private void SavePurchased()
    {
        PlayerPrefs.SetString(SaveKey, string.Join("|", purchased));
        PlayerPrefs.Save();
    }

    [ContextMenu("Reset Purchased Expansions (Save)")]
    public void ResetPurchased()
    {
        purchased.Clear();
        PlayerPrefs.DeleteKey(SaveKey);
        ApplyState();
    }
}
