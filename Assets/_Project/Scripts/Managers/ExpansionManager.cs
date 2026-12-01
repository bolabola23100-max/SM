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
    // Temporary test mode: expansion purchases are kept only in memory.
    private readonly HashSet<string> purchased = new HashSet<string>();

    public IReadOnlyList<Expansion> Expansions => expansions;

    private void Awake()
    {
        purchased.Clear();
        ApplyState();
    }

    public bool IsPurchased(Expansion e) =>
        e != null && !string.IsNullOrWhiteSpace(e.id) && purchased.Contains(e.id);

    public bool IsAvailableToPurchase(Expansion e) => e != null && (LevelRewardBridge.Instance == null || LevelRewardBridge.Instance.IsAvailableToBuy(e.id));

    public bool Purchase(Expansion e, out string message)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.id))
        {
            message = "Expansion setup is invalid.";
            return false;
        }

        if (!IsAvailableToPurchase(e))
        {
            message = "This expansion is locked. Reach the required level first.";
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
        // Let Unity finish activating the purchased floor area and removing wall colliders.
        yield return null;
        yield return new WaitForFixedUpdate();

        if (navMeshSurface == null)
            navMeshSurface = FindObjectOfType<NavMeshSurface>();

        if (navMeshSurface == null)
        {
            Debug.LogError("[ExpansionManager] NavMeshSurface was not found. Add/assign the existing scene NavMeshSurface.");
            navMeshRebuildQueued = false;
            yield break;
        }

        navMeshSurface.BuildNavMesh();

        if (CustomerSystem.Instance != null)
            CustomerSystem.Instance.RefreshCustomersAfterNavMeshRebuild();

        navMeshRebuildQueued = false;
        Debug.Log("[ExpansionManager] NavMesh rebuilt after expansion purchase.");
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

                // Remove every collider inside this selected group after purchase.
                // The group itself is assigned once; no per-collider setup is needed.
                // Destroy is runtime-only, so reloading the scene restores the authored colliders.
                if (isPurchased)
                {
                    Collider[] childColliders = obj.GetComponentsInChildren<Collider>(true);
                    foreach (Collider childCollider in childColliders)
                    {
                        if (childCollider == null)
                            continue;

                        childCollider.enabled = false;
                        Destroy(childCollider);
                    }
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
