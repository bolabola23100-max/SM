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

    [Header("Storage Unlock & Door")]
    [SerializeField, Min(0)] private float storageUnlockPrice = 350f;
    [SerializeField] private Transform leftDoorHingePivot;
    [SerializeField] private Transform rightDoorHingePivot;
    [SerializeField, Min(0.1f)] private float doorAnimationDuration = 0.8f;

    private const float LeftDoorOpenAngle = 170f;
    private const float RightDoorOpenAngle = -170f;
    private bool storageUnlocked;
    private bool storageDoorOpen;
    private Quaternion leftDoorClosedRotation;
    private Quaternion rightDoorClosedRotation;
    private Coroutine doorAnimation;

    [Header("Storage Purchase Camera Sequence")]
    [SerializeField] private Camera storageSequenceCamera;
    [SerializeField, Min(0.1f)] private float cameraMoveDuration = 1.1f;
    [SerializeField] private Vector3 cameraDoorOffset = new Vector3(0f, 1.5f, 3f);
    private bool storagePurchaseSequencePlaying;

    public bool StorageUnlocked => storageUnlocked;
    public bool IsStorageDoorOpen => storageDoorOpen;
    public float StorageUnlockPrice => storageUnlockPrice;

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
        storageUnlocked = false; // Session-only, like expansion purchases.
        storageDoorOpen = false;
        AutoFindStorageDoorPivots();
        AutoCreateExpansionsFromSections();
        ApplyState();
    }

    private void AutoCreateExpansionsFromSections()
    {
        expansions.Clear();
        int supermarketLinked = LinkSections(GameObject.Find("Supermarket_Main")?.transform, 60, ExpansionType.Supermarket, "", "Expansion ", 250f);
        int storageLinked = LinkSections(GameObject.Find("Storage")?.transform, 23, ExpansionType.Storage, "Storage_", "Storage Expansion ", 300f, true);
        Debug.Log($"[ExpansionManager] Linked {supermarketLinked}/60 supermarket sections and {storageLinked}/23 storage sections.");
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
            float price = basePrice + ((i - 1) * 125f);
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
    
    private void AutoFindStorageDoorPivots()
    {
        Transform storageRoot = GameObject.Find("Storage")?.transform;
        if (storageRoot == null) return;

        if (leftDoorHingePivot == null)
            leftDoorHingePivot = FindChildByExactName(storageRoot, "Left_Door_Hinge_Pivot");
        if (rightDoorHingePivot == null)
            rightDoorHingePivot = FindChildByExactName(storageRoot, "Right_Door_Hinge_Pivot");

        if (leftDoorHingePivot != null) leftDoorClosedRotation = leftDoorHingePivot.localRotation;
        if (rightDoorHingePivot != null) rightDoorClosedRotation = rightDoorHingePivot.localRotation;

        if (leftDoorHingePivot == null || rightDoorHingePivot == null)
            Debug.LogWarning("[ExpansionManager] Storage door hinge pivots were not found. Check the exact names under Storage.");
    }

    public bool PurchaseStorageUnlock(out string message)
    {
        if (storageUnlocked) { message = "Storage is already unlocked."; return false; }
        if (MoneyManager.Instance == null) { message = "Money Manager not found."; return false; }
        if (!MoneyManager.Instance.TrySpend(storageUnlockPrice, "Unlock Storage", "Expansion"))
        {
            message = "Not enough money to unlock storage.";
            return false;
        }

        storageUnlocked = true;
        AudioManager.PlayExpansionPurchased();

        // First purchase automatically plays the door/camera reveal. No door controls are exposed.
        AutoFindStorageDoorPivots();
        if (leftDoorHingePivot != null && rightDoorHingePivot != null)
        {
            storageDoorOpen = true;
            if (doorAnimation != null) StopCoroutine(doorAnimation);
            if (!storagePurchaseSequencePlaying)
                StartCoroutine(PlayStoragePurchaseSequence());
            message = "Storage unlocked. Opening storage doors...";
        }
        else
        {
            message = "Storage unlocked, but the door pivots could not be found.";
            Debug.LogError("[ExpansionManager] Storage was purchased, but one or both door hinge pivots are missing.");
        }

        return true;
    }

    private System.Collections.IEnumerator PlayStoragePurchaseSequence()
    {
        storagePurchaseSequencePlaying = true;
        if (storageSequenceCamera == null) storageSequenceCamera = Camera.main;

        Transform cameraTransform = storageSequenceCamera != null ? storageSequenceCamera.transform : null;
        PlayerMovement movement = cameraTransform != null
            ? cameraTransform.GetComponentInParent<PlayerMovement>()
            : FindObjectOfType<PlayerMovement>();

        Vector3 originalPosition = cameraTransform != null ? cameraTransform.position : Vector3.zero;
        Quaternion originalRotation = cameraTransform != null ? cameraTransform.rotation : Quaternion.identity;
        bool movementWasEnabled = movement != null && movement.enabled;
        if (movement != null) movement.enabled = false;

        if (cameraTransform != null && leftDoorHingePivot != null && rightDoorHingePivot != null)
        {
            Transform storageRoot = GameObject.Find("Storage")?.transform;
            Vector3 doorCenter = (leftDoorHingePivot.position + rightDoorHingePivot.position) * 0.5f;
            Vector3 forward = storageRoot != null ? storageRoot.forward : transform.forward;
            Vector3 targetPosition = doorCenter + forward * cameraDoorOffset.z + Vector3.up * cameraDoorOffset.y
                + (storageRoot != null ? storageRoot.right : transform.right) * cameraDoorOffset.x;
            Quaternion targetRotation = Quaternion.LookRotation(doorCenter - targetPosition, Vector3.up);

            yield return MoveStorageSequenceCamera(cameraTransform, targetPosition, targetRotation, cameraMoveDuration);

            doorAnimation = StartCoroutine(AnimateStorageDoor(true));
            yield return new WaitForSeconds(doorAnimationDuration);
            doorAnimation = null;

            yield return MoveStorageSequenceCamera(cameraTransform, originalPosition, originalRotation, cameraMoveDuration);
        }
        else
        {
            doorAnimation = StartCoroutine(AnimateStorageDoor(true));
            yield return new WaitForSeconds(doorAnimationDuration);
            doorAnimation = null;
        }

        if (movement != null) movement.enabled = movementWasEnabled;
        storagePurchaseSequencePlaying = false;
    }

    private static System.Collections.IEnumerator MoveStorageSequenceCamera(
        Transform cameraTransform, Vector3 targetPosition, Quaternion targetRotation, float duration)
    {
        if (cameraTransform == null) yield break;
        Vector3 startPosition = cameraTransform.position;
        Quaternion startRotation = cameraTransform.rotation;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            t = t * t * (3f - 2f * t);
            cameraTransform.SetPositionAndRotation(
                Vector3.Lerp(startPosition, targetPosition, t),
                Quaternion.Slerp(startRotation, targetRotation, t));
            yield return null;
        }
        cameraTransform.SetPositionAndRotation(targetPosition, targetRotation);
    }

    public bool ToggleStorageDoor(out string message)
    {
        if (!storageUnlocked) { message = "Unlock storage first."; return false; }
        if (leftDoorHingePivot == null || rightDoorHingePivot == null)
        {
            AutoFindStorageDoorPivots();
            if (leftDoorHingePivot == null || rightDoorHingePivot == null)
            {
                message = "Storage door pivots are missing.";
                return false;
            }
        }

        storageDoorOpen = !storageDoorOpen;
        if (doorAnimation != null) StopCoroutine(doorAnimation);
        doorAnimation = StartCoroutine(AnimateStorageDoor(storageDoorOpen));
        message = storageDoorOpen ? "Storage door opened." : "Storage door closed.";
        return true;
    }

    private System.Collections.IEnumerator AnimateStorageDoor(bool open)
    {
        Quaternion leftStart = leftDoorHingePivot.localRotation;
        Quaternion rightStart = rightDoorHingePivot.localRotation;
        Quaternion leftTarget = open
            ? leftDoorClosedRotation * Quaternion.Euler(0f, LeftDoorOpenAngle, 0f)
            : leftDoorClosedRotation;
        Quaternion rightTarget = open
            ? rightDoorClosedRotation * Quaternion.Euler(0f, RightDoorOpenAngle, 0f)
            : rightDoorClosedRotation;

        float elapsed = 0f;
        while (elapsed < doorAnimationDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / doorAnimationDuration);
            t = t * t * (3f - 2f * t);
            leftDoorHingePivot.localRotation = Quaternion.Slerp(leftStart, leftTarget, t);
            rightDoorHingePivot.localRotation = Quaternion.Slerp(rightStart, rightTarget, t);
            yield return null;
        }

        leftDoorHingePivot.localRotation = leftTarget;
        rightDoorHingePivot.localRotation = rightTarget;
        doorAnimation = null;
    }

    public bool IsAvailableToPurchase(Expansion e) => e != null && (LevelRewardBridge.Instance == null || LevelRewardBridge.Instance.IsExpansionAvailableToBuy(e.id));

    public bool Purchase(Expansion e, out string message)
    {
        if (e == null || string.IsNullOrWhiteSpace(e.id)) { message = "Expansion setup is invalid."; return false; }
        if (!IsAvailableToPurchase(e)) { message = "This expansion is locked. Reach the required level first."; return false; }
        if (IsPurchased(e)) { message = "Already purchased."; return false; }
        if (MoneyManager.Instance == null) { message = "Money Manager not found."; return false; }
        if (!MoneyManager.Instance.TrySpend(e.price, "Expansion: " + e.displayName, "Expansion")) { message = "Not enough money."; return false; }

        purchased.Add(e.id);
        AudioManager.PlayExpansionPurchased();
        ApplyExpansionState(e, true);
        if (e.type == ExpansionType.Supermarket && CustomerSystem.Instance != null)
            CustomerSystem.Instance.RefreshInsideCapacity();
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