using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;

public class ExpansionManager : MonoBehaviour
{
    [Header("Navigation")]
    [Tooltip("Optional. If empty, the NavMeshSurface named NavMeshSurface in the scene is used.")]
    [SerializeField] private NavMeshSurface navMeshSurface;
    private bool navMeshRebuildQueued;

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
    }

    [SerializeField] private List<Expansion> expansions = new List<Expansion>();
    // Purchases are temporary and reset when the scene starts.
    private readonly HashSet<string> purchased = new HashSet<string>();
    public IReadOnlyList<Expansion> Expansions => expansions;

    private void Awake()
    {
        purchased.Clear();
        AutoCreateExpansionsFromSections();
        ApplyState();
    }

    private void AutoCreateExpansionsFromSections()
    {
        expansions.Clear();
        int supermarketLinked = LinkSections(GameObject.Find("Supermarket_Main")?.transform, 60, ExpansionType.Supermarket, "", "Expansion ", 250f);
        int storageLinked = LinkSections(GameObject.Find("Storage")?.transform, 23, ExpansionType.Storage, "Storage_", "Storage Expansion ", 400f, true);
        Debug.Log($"[ExpansionManager] Linked {supermarketLinked}/60 supermarket sections and {storageLinked}/21 storage sections.");
    }

    private int LinkSections(Transform root, int count, ExpansionType type, string idPrefix, string displayPrefix, float basePrice, bool usePlainNumberNames = false)
    {
        if (root == null)
        {
            Debug.LogWarning("[ExpansionManager] Parent object not found for category " + type + ".");
            return 0;
        }

        int linked = 0;
        for (int i = 1; i <= count; i++)
        {
            string sectionName = usePlainNumberNames ? i.ToString() : "1_" + i;
            Transform section = FindChildByExactName(root, sectionName);
            if (section == null)
            {
                Debug.LogWarning($"[ExpansionManager] {type} section missing: {sectionName}");
                continue;
            }

            string expansionId = idPrefix + sectionName;
            float price = basePrice + (i * 200f) + (i * i * 25f);
            expansions.Add(new Expansion
            {
                id = expansionId,
                displayName = displayPrefix + i,
                type = type,
                price = price,
                objectsToEnable = Array.Empty<GameObject>(),
                objectsToDisable = new GameObject[] { section.gameObject }
            });
            linked++;
        }
        return linked;
    }

    private static Transform FindChildByExactName(Transform root, string targetName)
    {
        if (root == null) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform result = FindChildByExactName(root.GetChild(i), targetName);
            if (result != null) return result;
        }
        return null;
    }

    // Returns the generated expansion ID that controls the dragged Hierarchy section object.
    public string GetExpansionIdForObject(GameObject target)
    {
        if (target == null) return null;
        foreach (Expansion expansion in expansions)
        {
            if (expansion == null || expansion.objectsToDisable == null) continue;
            foreach (GameObject controlledObject in expansion.objectsToDisable)
                if (controlledObject == target) return expansion.id;
        }
        return null;
    }

    public bool IsPurchased(Expansion e) => e != null && !string.IsNullOrWhiteSpace(e.id) && purchased.Contains(e.id);
    public bool IsAvailableToPurchase(Expansion e) => e != null && (LevelRewardBridge.Instance == null || LevelRewardBridge.Instance.IsExpansionAvailableToBuy(e.id));

    public bool Purchase(Expansion e, out string message)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.id)) { message = "Expansion setup is invalid."; return false; }
        if (!IsAvailableToPurchase(e)) { message = "This expansion is locked. Reach the required level first."; return false; }
        if (IsPurchased(e)) { message = "Already purchased."; return false; }
        if (MoneyManager.Instance == null) { message = "Money Manager not found."; return false; }
        if (!MoneyManager.Instance.TrySpend(e.price, "Expansion: " + e.displayName, "Expansion")) { message = "Not enough money."; return false; }

        purchased.Add(e.id);
        ApplyExpansionState(e, true);
        Physics.SyncTransforms();
        QueueNavMeshRebuild();
        message = "Expansion purchased!";
        return true;
    }

    private void QueueNavMeshRebuild()
    {
        if (navMeshRebuildQueued) return;
        navMeshRebuildQueued = true;
        StartCoroutine(RebuildNavMeshAfterExpansion());
    }

    private System.Collections.IEnumerator RebuildNavMeshAfterExpansion()
    {
        yield return null;
        yield return new WaitForFixedUpdate();
        if (navMeshSurface == null) navMeshSurface = FindObjectOfType<NavMeshSurface>();
        if (navMeshSurface == null)
        {
            Debug.LogError("[ExpansionManager] NavMeshSurface was not found. Assign the existing scene NavMeshSurface.");
            navMeshRebuildQueued = false;
            yield break;
        }
        navMeshSurface.BuildNavMesh();
        if (CustomerSystem.Instance != null) CustomerSystem.Instance.RefreshCustomersAfterNavMeshRebuild();
        navMeshRebuildQueued = false;
        Debug.Log("[ExpansionManager] NavMesh rebuilt after expansion purchase.");
    }

    private void ApplyState()
    {
        foreach (Expansion e in expansions)
            if (e != null) ApplyExpansionState(e, IsPurchased(e));
        Physics.SyncTransforms();
    }

    private static void ApplyExpansionState(Expansion e, bool isPurchased)
    {
        if (e.objectsToEnable != null)
            foreach (GameObject obj in e.objectsToEnable)
                if (obj != null) obj.SetActive(isPurchased);

        if (e.objectsToDisable != null)
            foreach (GameObject obj in e.objectsToDisable)
            {
                if (obj == null) continue;
                obj.SetActive(!isPurchased);
                if (isPurchased)
                {
                    Collider[] childColliders = obj.GetComponentsInChildren<Collider>(true);
                    foreach (Collider childCollider in childColliders)
                    {
                        if (childCollider == null) continue;
                        childCollider.enabled = false;
                        Destroy(childCollider);
                    }
                }
            }
    }

    [ContextMenu("Reset Purchased Expansions (Session)")]
    public void ResetPurchased()
    {
        purchased.Clear();
        ApplyState();
    }
}