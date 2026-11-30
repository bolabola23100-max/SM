using System;
using System.Collections.Generic;
using UnityEngine;

public class ExpansionManager : MonoBehaviour
{
    public enum ExpansionType { Supermarket, Storage }

    [Serializable]
    public class Expansion
    {
        [Header("Expansion Details")]
        public string id = "Expansion_01";
        public string displayName = "Expansion";
        public ExpansionType type;
        [Min(0)] public float price = 1000;

        [Header("Objects Controlled By This Expansion")]
        [Tooltip("Objects activated after purchase. Deactivated before purchase.")]
        public GameObject[] objectsToEnable;

        [Tooltip("Objects deactivated after purchase. Activated before purchase.")]
        public GameObject[] objectsToDisable;

        [Header("Collision Objects")]
        [Tooltip("Assign wall/obstacle colliders here if their collider is on a separate object from the visible wall. They are disabled after purchase and restored before purchase.")]
        public Collider[] collidersToDisable;
    }

    [SerializeField] private List<Expansion> expansions = new List<Expansion>();
    private const string SaveKey = "SM_PurchasedExpansions_v1";
    private readonly HashSet<string> purchased = new HashSet<string>();

    public IReadOnlyList<Expansion> Expansions => expansions;

    private void Awake()
    {
        LoadPurchased();
        ApplyState();
    }

    public bool IsPurchased(Expansion e) =>
        e != null && !string.IsNullOrWhiteSpace(e.id) && purchased.Contains(e.id);

    public bool Purchase(Expansion e, out string message)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.id))
        {
            message = "Expansion setup is invalid.";
            return false;
        }

        if (IsPurchased(e))
        {
            message = "Already purchased.";
            return false;
        }

        if (MoneyManager.Instance == null)
        {
            message = "Money Manager not found.";
            return false;
        }

        if (!MoneyManager.Instance.TrySpend(e.price, "Expansion: " + e.displayName, "Expansion"))
        {
            message = "Not enough money.";
            return false;
        }

        purchased.Add(e.id);
        SavePurchased();
        ApplyExpansionState(e, true);
        Physics.SyncTransforms();
        message = "Expansion purchased!";
        return true;
    }

    private void ApplyState()
    {
        foreach (Expansion e in expansions)
        {
            if (e != null)
                ApplyExpansionState(e, IsPurchased(e));
        }

        Physics.SyncTransforms();
    }

    private static void ApplyExpansionState(Expansion e, bool isPurchased)
    {
        if (e.objectsToEnable != null)
        {
            foreach (GameObject obj in e.objectsToEnable)
                if (obj != null)
                    obj.SetActive(isPurchased);
        }

        if (e.objectsToDisable != null)
        {
            foreach (GameObject obj in e.objectsToDisable)
            {
                if (obj == null)
                    continue;

                obj.SetActive(!isPurchased);

                // Explicitly switch off every collider under the selected wall/object.
                // This also covers setups where a visual child is disabled separately.
                Collider[] childColliders = obj.GetComponentsInChildren<Collider>(true);
                foreach (Collider childCollider in childColliders)
                {
                    if (childCollider != null)
                        childCollider.enabled = !isPurchased;
                }
            }
        }

        if (e.collidersToDisable != null)
        {
            foreach (Collider targetCollider in e.collidersToDisable)
            {
                if (targetCollider != null)
                    targetCollider.enabled = !isPurchased;
            }
        }
    }

    private void LoadPurchased()
    {
        purchased.Clear();
        if (!PlayerPrefs.HasKey(SaveKey))
            return;

        string raw = PlayerPrefs.GetString(SaveKey, "");
        foreach (string id in raw.Split('|'))
            if (!string.IsNullOrEmpty(id))
                purchased.Add(id);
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