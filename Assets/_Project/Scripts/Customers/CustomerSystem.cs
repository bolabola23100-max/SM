using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

public class CustomerSystem : MonoBehaviour
{
    public static CustomerSystem Instance { get; private set; }
    private static readonly List<CustomerSystem> AllSystems = new List<CustomerSystem>();
    private CheckoutManager checkoutManager;
    private bool stationConfigured;
    public int QueueCount { get { checkoutQueue.RemoveAll(x => x == null); queueWaiters.RemoveAll(x => x == null); return checkoutQueue.Count + queueWaiters.Count; } }
    public void ConfigureStation(CheckoutManager manager, Transform scanner, Transform queue)
    {
        checkoutManager = manager; if (scanner != null) ScannerPoint = scanner; if (queue != null) queuePoint = queue; stationConfigured = true;
    }
    private static CustomerSystem GetShortestQueue(CustomerSystem fallback)
    {
        CustomerSystem best = null; int count = int.MaxValue;
        foreach (CustomerSystem candidate in AllSystems)
            if (candidate != null && candidate.isActiveAndEnabled && candidate.ScannerPoint != null && candidate.QueueCount < candidate.maxCheckoutQueue && candidate.QueueCount < count)
            { best = candidate; count = candidate.QueueCount; }
        return best != null ? best : fallback;
    }

    [Header("Customer Character Prefabs")]
    [Tooltip("Add all customer character prefabs here. One is selected randomly for each new customer.")]
    public List<GameObject> customerPrefabs = new List<GameObject>();

    [Header("Spawn Points")]
    [Tooltip("Add multiple Empty GameObjects around the store entrances.")]
    public List<Transform> customerSpawnPoints = new List<Transform>();
    [Min(0.5f)] public float minimumSpawnSpacing = 1.5f;

    [Header("Exit Points")]
    [Tooltip("Add multiple Empty GameObjects at the store exits.")]
    public List<Transform> customerExitPoints = new List<Transform>();

    [Header("Waiting Spots (when checkout queue is full)")]
    [Tooltip("Add separate Empty GameObjects in different clear areas around the supermarket. Waiting customers will use different spots.")]
    public List<Transform> queueWaitingPoints = new List<Transform>();
    [Min(1f)] public float minimumWaitingSpotSpacing = 2f;
    [Min(3f)] public float fallbackWaitingRadius = 7f;
    private readonly Dictionary<CustomerAgent, Vector3> assignedWaitingSpots = new Dictionary<CustomerAgent, Vector3>();

    [Header("Legacy Single Prefab / Points (Fallback)")]
    [Tooltip("Used only when the corresponding list above is empty.")]
    public GameObject customerPrefab;
    private Transform legacySpawnPoint;
    private Transform legacyExitPoint;

    [Header("No-Purchase Penalty")]
    [Tooltip("XP removed when a customer leaves without buying anything.")]
    [Min(0)] public int noPurchaseXP = 1;

    [Header("Automatic Customer Flow")]
    [Min(3f)] public float spawnInterval = 12f;
    [Range(3, 8)] public int maxCustomers = 6;
    [Min(1)] public int maxCheckoutQueue = 3;
    [Min(0.8f)] public float queueSpacing = 1.15f;
    [Tooltip("Runtime scanner fallback offset in front of CheckoutPoint.")]
    [Min(0.1f)] public float fallbackScannerForwardOffset = 0.85f;
    [Tooltip("Runtime queue anchor offset behind CheckoutPoint.")]
    [Min(0.1f)] public float fallbackQueueBackOffset = 1.2f;

    private Transform queuePoint;
    public Transform ScannerPoint { get; private set; }

    private readonly List<CustomerAgent> customers = new List<CustomerAgent>();
    private readonly List<CustomerAgent> checkoutQueue = new List<CustomerAgent>();
    private readonly List<CustomerAgent> queueWaiters = new List<CustomerAgent>();
    private float spawnTimer = 3f;
    private DayNightCycle dayNightCycle;
    private readonly Color[] customerColors =
    {
        new Color(0.16f, 0.42f, 0.78f),
        new Color(0.72f, 0.28f, 0.22f),
        new Color(0.22f, 0.58f, 0.38f),
        new Color(0.55f, 0.36f, 0.70f),
        new Color(0.82f, 0.55f, 0.18f)
    };

    private void Awake()
    {
        if (Instance == null) Instance = this;
        if (!AllSystems.Contains(this)) AllSystems.Add(this);
    }

    private void Start()
    {
        maxCustomers = Mathf.Clamp(maxCustomers, 3, 8);
        maxCheckoutQueue = Mathf.Max(1, maxCheckoutQueue);

        legacySpawnPoint = GameObject.Find("CustomerSpawnPoint")?.transform;
        legacyExitPoint = GameObject.Find("CustomerExitPoint")?.transform;

        if (!stationConfigured) queuePoint = GameObject.Find("CustomerQueuePoint")?.transform;
        if (!stationConfigured && queuePoint == null) queuePoint = GameObject.Find("CustommerQueuePint")?.transform;
        if (!stationConfigured && queuePoint == null) queuePoint = GameObject.Find("CustomerQueuePint")?.transform;

        if (!stationConfigured) ScannerPoint = GameObject.Find("ScannerPoint")?.transform;
        if (!stationConfigured && ScannerPoint == null)
            ScannerPoint = GameObject.Find("CustomerConveyorPoint")?.transform;

        // This scene has no dedicated scanner/queue anchors. Build separate runtime
        // positions from CheckoutPoint instead of sending customers to one location.
        Transform checkoutPoint = checkoutManager != null ? checkoutManager.cashierStandPoint : null;
        if (!stationConfigured && checkoutPoint == null) checkoutPoint = GameObject.Find("CheckoutPoint")?.transform;

        if (checkoutPoint != null)
        {
            if (ScannerPoint == null)
            {
                GameObject scannerAnchor = new GameObject("Runtime_CustomerScannerPoint");
                scannerAnchor.transform.SetPositionAndRotation(
                    checkoutPoint.position + checkoutPoint.forward * fallbackScannerForwardOffset,
                    checkoutPoint.rotation);
                ScannerPoint = scannerAnchor.transform;
                Debug.LogWarning("[CustomerSystem] ScannerPoint missing. Created runtime fallback in front of CheckoutPoint.");
            }
            if (queuePoint == null)
            {
                GameObject queueAnchor = new GameObject("Runtime_CustomerQueuePoint");
                queueAnchor.transform.SetPositionAndRotation(
                    checkoutPoint.position - checkoutPoint.forward * fallbackQueueBackOffset,
                    checkoutPoint.rotation);
                queuePoint = queueAnchor.transform;
                Debug.LogWarning("[CustomerSystem] CustomerQueuePoint missing. Created runtime fallback behind CheckoutPoint.");
            }
        }

        RemoveNullEntries(customerPrefabs);
        RemoveNullEntries(customerSpawnPoints);
        RemoveNullEntries(customerExitPoints);
        RemoveNullEntries(queueWaitingPoints);

        if (customerPrefabs.Count == 0 && customerPrefab == null)
        {
            Debug.LogError("[CustomerSystem] Assign at least one customer prefab in Customer Prefabs.");
            enabled = false;
            return;
        }

        if (customerSpawnPoints.Count == 0 && legacySpawnPoint == null)
        {
            Debug.LogError("[CustomerSystem] Add at least one Customer Spawn Point in the Inspector.");
            enabled = false;
            return;
        }

        if (ScannerPoint == null)
            Debug.LogError("[CustomerSystem] ScannerPoint was not found. Create an Empty named ScannerPoint at the conveyor surface.");
        if (queuePoint == null)
            Debug.LogWarning("[CustomerSystem] CustomerQueuePoint not found; CheckoutPoint will be used if available.");

        dayNightCycle = FindObjectOfType<DayNightCycle>();
        if (dayNightCycle == null)
            Debug.LogError("[CustomerSystem] DayNightCycle is required to control store hours.", this);

        spawnTimer = 2f;
    }

    private static void RemoveNullEntries<T>(List<T> list) where T : Object
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] == null) list.RemoveAt(i);
    }

    private void Update()
    {
        customers.RemoveAll(customer => customer == null);

        // New customers enter only while the store is open. Existing customers can finish shopping after closing.
        if (dayNightCycle == null || !dayNightCycle.IsOpen())
            return;

        spawnTimer -= Time.deltaTime;
        if (spawnTimer <= 0f && customers.Count < maxCustomers)
        {
            SpawnCustomer();
            spawnTimer = spawnInterval;
        }
    }

    private GameObject GetRandomCustomerPrefab()
    {
        if (customerPrefabs.Count > 0)
            return customerPrefabs[Random.Range(0, customerPrefabs.Count)];
        return customerPrefab;
    }

    private bool TryGetSpawnPosition(out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        List<Transform> candidates = new List<Transform>();
        foreach (Transform point in customerSpawnPoints)
            if (point != null) candidates.Add(point);
        if (candidates.Count == 0 && legacySpawnPoint != null)
            candidates.Add(legacySpawnPoint);
        if (candidates.Count == 0) return false;

        // Shuffle candidate order so busy or invalid points do not block other entrances.
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            Transform temp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = temp;
        }

        foreach (Transform point in candidates)
        {
            NavMeshHit hit;
            if (!NavMesh.SamplePosition(point.position, out hit, 2f, NavMesh.AllAreas))
                continue;

            bool occupied = false;
            foreach (CustomerAgent activeCustomer in customers)
            {
                if (activeCustomer != null &&
                    Vector3.Distance(activeCustomer.transform.position, hit.position) < minimumSpawnSpacing)
                {
                    occupied = true;
                    break;
                }
            }
            if (occupied) continue;

            position = hit.position;
            rotation = point.rotation;
            return true;
        }

        Debug.LogWarning("[CustomerSystem] No free spawn point is currently close to the NavMesh.");
        return false;
    }

    private void SpawnCustomer()
    {
        GameObject selectedPrefab = GetRandomCustomerPrefab();
        if (selectedPrefab == null)
        {
            Debug.LogError("[CustomerSystem] No valid customer prefab is assigned.");
            return;
        }

        Vector3 spawnPosition;
        Quaternion spawnRotation;
        if (!TryGetSpawnPosition(out spawnPosition, out spawnRotation)) return;

        GameObject body = Instantiate(selectedPrefab, spawnPosition, spawnRotation);
        body.name = "Customer";
        CustomerAgent agent = body.GetComponent<CustomerAgent>();
        if (agent == null)
        {
            Debug.LogError("[CustomerSystem] Customer prefab '" + selectedPrefab.name + "' is missing CustomerAgent.");
            Destroy(body);
            return;
        }

        // Let customers pass through each other; the checkout order is maintained
        // by assigned queue slots rather than physical collision.
        IgnoreExistingCustomerCollisions(agent);
        customers.Add(agent);
        agent.Initialize(this, body.transform.position, customerColors[Random.Range(0, customerColors.Length)]);
        Debug.Log("[CustomerSystem] Spawned customer prefab: " + selectedPrefab.name);
    }

    private void IgnoreExistingCustomerCollisions(CustomerAgent newCustomer)
    {
        if (newCustomer == null) return;
        Collider[] newColliders = newCustomer.GetComponentsInChildren<Collider>(true);
        foreach (CustomerAgent other in customers)
        {
            if (other == null || other == newCustomer) continue;
            Collider[] otherColliders = other.GetComponentsInChildren<Collider>(true);
            foreach (Collider a in newColliders)
            {
                if (a == null) continue;
                foreach (Collider b in otherColliders)
                {
                    if (b == null || a == b) continue;
                    Physics.IgnoreCollision(a, b, true);
                }
            }
        }

        // Also disable NavMeshAgent avoidance for the new customer and all active customers.
        // Physics.IgnoreCollision alone does not stop NavMeshAgent avoidance from steering them apart.
        NavMeshAgent newAgent = newCustomer.GetComponent<NavMeshAgent>();
        if (newAgent != null)
            newAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

        foreach (CustomerAgent other in customers)
        {
            if (other == null) continue;
            NavMeshAgent otherAgent = other.GetComponent<NavMeshAgent>();
            if (otherAgent != null)
                otherAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
        }
    }

    public void RefreshCustomersAfterNavMeshRebuild()
    {
        customers.RemoveAll(customer => customer == null);
        foreach (CustomerAgent customer in customers)
            if (customer != null) customer.RefreshNavigationAfterNavMeshRebuild();
    }

    public void RegisterCustomerNoPurchase()
    {
        int penalty = Mathf.Max(0, noPurchaseXP);
        if (penalty == 0) return;

        if (LevelProgressionManager.Instance != null)
            LevelProgressionManager.Instance.LoseXP(penalty, "Customer left without a purchase");
        else
            Debug.LogWarning("[CustomerSystem] LevelProgressionManager is missing; no-purchase XP penalty was not applied.");
    }

    public int GetRandomProductCount() { return Random.Range(1, 6); }

    public ShelfZone GetRandomStockedShelf()
    {
        ShelfZone[] zones = FindObjectsOfType<ShelfZone>();
        List<ShelfZone> stocked = new List<ShelfZone>();
        foreach (ShelfZone zone in zones)
            if (zone != null && zone.CustomerAccessible && zone.ProductCount > 0)
                stocked.Add(zone);
        return stocked.Count == 0 ? null : stocked[Random.Range(0, stocked.Count)];
    }

    public Vector3 GetQueuePosition(CustomerAgent customer)
    {
        if (queuePoint == null)
        {
            CheckoutManager checkout = checkoutManager;
            if (checkout != null && checkout.cashierStandPoint != null)
                return checkout.cashierStandPoint.position - checkout.cashierStandPoint.forward * 1.2f;
            return transform.position;
        }

        int index = Mathf.Max(0, checkoutQueue.IndexOf(customer));
        Vector3 position = queuePoint.position - queuePoint.forward * (index * queueSpacing);
        position.y = customer != null ? customer.transform.position.y : queuePoint.position.y;
        return position;
    }

    public Vector3 GetQueueWaitingPosition(CustomerAgent customer)
    {
        if (customer == null) return transform.position;

        List<Vector3> occupied = new List<Vector3>();
        foreach (KeyValuePair<CustomerAgent, Vector3> pair in assignedWaitingSpots)
            if (pair.Key != null && pair.Key != customer) occupied.Add(pair.Value);

        // Prefer hand-placed points so waiting customers are spread across the actual store layout.
        List<Transform> candidates = new List<Transform>(queueWaitingPoints);
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            Transform temp = candidates[i];
            candidates[i] = candidates[j];
            candidates[j] = temp;
        }

        foreach (Transform point in candidates)
        {
            if (point == null) continue;
            NavMeshHit hit;
            if (!NavMesh.SamplePosition(point.position, out hit, 2f, NavMesh.AllAreas)) continue;

            bool tooClose = false;
            foreach (Vector3 used in occupied)
                if (Vector3.Distance(used, hit.position) < minimumWaitingSpotSpacing) { tooClose = true; break; }

            if (!tooClose)
            {
                assignedWaitingSpots[customer] = hit.position;
                return hit.position;
            }
        }

        // Fallback: find a distinct NavMesh position near the store/customer instead of sending everyone to one shelf.
        Vector3 center = queuePoint != null ? queuePoint.position : customer.transform.position;
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector2 offset = Random.insideUnitCircle * fallbackWaitingRadius;
            Vector3 candidate = center + new Vector3(offset.x, 0f, offset.y);
            NavMeshHit hit;
            if (!NavMesh.SamplePosition(candidate, out hit, 2f, NavMesh.AllAreas)) continue;

            bool tooClose = false;
            foreach (Vector3 used in occupied)
                if (Vector3.Distance(used, hit.position) < minimumWaitingSpotSpacing) { tooClose = true; break; }

            if (!tooClose)
            {
                assignedWaitingSpots[customer] = hit.position;
                return hit.position;
            }
        }

        // Last-resort offset still prevents multiple waiters from sharing the same exact destination.
        Vector3 fallback = customer.transform.position + customer.transform.right * (minimumWaitingSpotSpacing * (queueWaiters.IndexOf(customer) + 1));
        NavMeshHit fallbackHit;
        if (NavMesh.SamplePosition(fallback, out fallbackHit, 3f, NavMesh.AllAreas))
            fallback = fallbackHit.position;
        assignedWaitingSpots[customer] = fallback;
        return fallback;
    }

    public void ReleaseQueueWaitingSpot(CustomerAgent customer)
    {
        if (customer != null) assignedWaitingSpots.Remove(customer);
    }

    public Vector3 GetExitPosition()
    {
        List<Transform> candidates = new List<Transform>();
        foreach (Transform point in customerExitPoints)
            if (point != null) candidates.Add(point);
        if (candidates.Count == 0 && legacyExitPoint != null)
            candidates.Add(legacyExitPoint);
        if (candidates.Count == 0 && legacySpawnPoint != null)
            candidates.Add(legacySpawnPoint);

        while (candidates.Count > 0)
        {
            int index = Random.Range(0, candidates.Count);
            Transform point = candidates[index];
            candidates.RemoveAt(index);
            NavMeshHit hit;
            if (point != null && NavMesh.SamplePosition(point.position, out hit, 3f, NavMesh.AllAreas))
                return hit.position;
        }

        // Never use the CustomerSystem object as an exit: it may be placed at the
        // centre of the field, causing customers to walk there and disappear.
        Transform safeFallback = legacySpawnPoint;
        if (safeFallback == null)
            foreach (Transform spawn in customerSpawnPoints)
                if (spawn != null) { safeFallback = spawn; break; }

        if (safeFallback != null && NavMesh.SamplePosition(safeFallback.position, out NavMeshHit safeHit, 3f, NavMesh.AllAreas))
            return safeHit.position;

        Debug.LogError("[CustomerSystem] No valid Customer Exit Point or safe spawn-point fallback. Assign an Exit Point on the NavMesh.");
        return customers.Count > 0 && customers[0] != null ? customers[0].transform.position : Vector3.zero;
    }

    public bool TryJoinQueue(CustomerAgent customer)
    {
        if (customer == null || !customer.HasProducts) return false;
        CustomerSystem shortest = GetShortestQueue(this);
        if (shortest != null && shortest != this)
        {
            customers.Remove(customer); if (!shortest.customers.Contains(customer)) shortest.customers.Add(customer);
            customer.SetCheckoutOwner(shortest); return shortest.TryJoinQueueLocal(customer);
        }
        return TryJoinQueueLocal(customer);
    }
    private bool TryJoinQueueLocal(CustomerAgent customer)
    {
        if (customer == null || !customer.HasProducts) return false;
        if (checkoutQueue.Contains(customer)) return true;
        if (checkoutQueue.Count >= maxCheckoutQueue)
        {
            if (!queueWaiters.Contains(customer)) queueWaiters.Add(customer);
            customer.WaitForQueueSlot();
            UpdateQueueNumbers();
            return false;
        }
        queueWaiters.Remove(customer);
        checkoutQueue.Add(customer);
        UpdateQueueNumbers();
        for (int i = 1; i < checkoutQueue.Count; i++)
            if (checkoutQueue[i] != null) checkoutQueue[i].MoveForwardInQueue(GetQueuePosition(checkoutQueue[i]));
        if (checkoutQueue.Count == 1) SendFrontCustomerToScanner();
        Debug.Log("[CustomerSystem] Customer admitted to checkout queue. Queue size: " + checkoutQueue.Count);
        return true;
    }

    public void NotifyCustomerWaiting(CustomerAgent customer)
    {
        if (customer == null || !customer.HasProducts) return;
        if (!checkoutQueue.Contains(customer)) TryJoinQueue(customer);
        else if (checkoutQueue.Count > 0 && checkoutQueue[0] == customer) SendFrontCustomerToScanner();
    }

    public void NotifyCustomerAtScanner(CustomerAgent customer)
    {
        Debug.Log("[CustomerSystem] Front customer is ready for scanning.");
    }

    private void SendFrontCustomerToScanner()
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        if (checkoutQueue.Count == 0 || ScannerPoint == null) return;
        CustomerAgent front = checkoutQueue[0];
        if (front != null && front.IsWaitingInQueue && front.HasProducts)
            front.GoToConveyor(ScannerPoint);
    }

    /// <summary>Returns the current checkout customer for an employee-operated register.</summary>
    public bool TryGetFrontCustomerForEmployee(out CustomerAgent customer)
    {
        checkoutQueue.RemoveAll(entry => entry == null);
        customer = checkoutQueue.Count > 0 ? checkoutQueue[0] : null;
        return customer != null;
    }

    public bool IsFrontCustomerProduct(ProductItem item)
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        if (item == null || checkoutQueue.Count == 0) return false;
        CustomerAgent front = checkoutQueue[0];
        return front != null && front.IsWaitingAtScanner && front.ConveyorProducts.Contains(item);
    }

    public void NotifyProductScanned(ProductItem product)
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        if (checkoutQueue.Count == 0 || product == null) return;
        CustomerAgent front = checkoutQueue[0];
        if (front != null && front.IsWaitingAtScanner && front.ConveyorProducts.Contains(product))
            front.OnProductScanned(product);
    }

    public bool AreAllFrontCustomerProductsScanned(ICollection<ProductItem> scannedItems)
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        if (checkoutQueue.Count == 0 || scannedItems == null) return false;
        CustomerAgent front = checkoutQueue[0];
        if (front == null || !front.IsWaitingAtScanner || front.ConveyorProducts.Count == 0) return false;
        foreach (ProductItem product in front.ConveyorProducts)
            if (product != null && !scannedItems.Contains(product)) return false;
        return true;
    }

    public void NotifySaleCompleted(bool frontCustomerProductsWereScanned)
    {
        customers.RemoveAll(customer => customer == null);
        checkoutQueue.RemoveAll(customer => customer == null);
        if (!frontCustomerProductsWereScanned || checkoutQueue.Count == 0)
        {
            Debug.Log("[CustomerSystem] Sale did not include the front customer's conveyor product; queue unchanged.");
            return;
        }

        CustomerAgent frontCustomer = checkoutQueue[0];
        if (frontCustomer != null && frontCustomer.IsWaitingAtScanner)
        {
            checkoutQueue.RemoveAt(0);
            frontCustomer.LeaveAfterPayment();
            PromoteQueueWaiter();
            Debug.Log("[CustomerSystem] Front customer paid and is leaving.");
            RefreshQueuePositions();
            SendFrontCustomerToScanner();
        }
    }

    private void PromoteQueueWaiter()
    {
        queueWaiters.RemoveAll(c => c == null);
        while (checkoutQueue.Count < maxCheckoutQueue && queueWaiters.Count > 0)
        {
            CustomerAgent next = queueWaiters[0];
            queueWaiters.RemoveAt(0);
            ReleaseQueueWaitingSpot(next);
            if (next == null || !next.HasProducts) continue;
            checkoutQueue.Add(next);
            next.MoveForwardInQueue(GetQueuePosition(next));
            UpdateQueueNumbers();
        }
    }

    private void RefreshQueuePositions()
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        UpdateQueueNumbers();
        for (int i = 1; i < checkoutQueue.Count; i++)
            if (checkoutQueue[i] != null) checkoutQueue[i].MoveForwardInQueue(GetQueuePosition(checkoutQueue[i]));
    }

    private void UpdateQueueNumbers()
    {
        checkoutQueue.RemoveAll(customer => customer == null);
        for (int i = 0; i < checkoutQueue.Count; i++)
            checkoutQueue[i].SetQueueNumber(i + 1);
    }

    public void RemoveCustomer(CustomerAgent customer)
    {
        if (customer == null) return;
        checkoutQueue.Remove(customer);
        queueWaiters.Remove(customer);
        ReleaseQueueWaitingSpot(customer);
        PromoteQueueWaiter();
        RefreshQueuePositions();
        customers.Remove(customer);
    }

    private void OnDestroy()
    {
        AllSystems.Remove(this);
        if (Instance == this) Instance = AllSystems.Count > 0 ? AllSystems[0] : null;
    }
}