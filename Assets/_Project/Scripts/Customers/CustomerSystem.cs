using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

public class CustomerSystem : MonoBehaviour
{
    public static CustomerSystem Instance { get; private set; }
    private sealed class StationQueue
    {
        public CheckoutManager manager;
        public Transform scanner;
        public Transform queuePoint;
        public Transform standPoint;
        public readonly List<CustomerAgent> line = new List<CustomerAgent>();
        public readonly List<CustomerAgent> waiters = new List<CustomerAgent>();
        public int Count { get { line.RemoveAll(x => x == null); waiters.RemoveAll(x => x == null); return line.Count + waiters.Count; } }
    }
    private readonly List<StationQueue> stationQueues = new List<StationQueue>();
    private readonly Dictionary<CustomerAgent, StationQueue> customerStations = new Dictionary<CustomerAgent, StationQueue>();
    private StationQueue defaultQueue;
    public int QueueCount { get { int total = 0; foreach (StationQueue q in stationQueues) total += q.Count; return total; } }

    public void RegisterCheckoutStation(CheckoutManager manager, Transform scanner, Transform queue, Transform stand)
    {
        // The primary manager owns spawning and player references; it is never a cashier.
        if (manager == null || scanner == null || manager.GetComponent<CustomerSystem>() == this) return;
        StationQueue data = stationQueues.Find(q => q.manager == manager);
        if (data == null) { data = new StationQueue(); data.manager = manager; stationQueues.Add(data); }
        data.scanner = scanner;
        if (queue != null) data.queuePoint = queue;
        data.standPoint = stand;
        if (defaultQueue == null) defaultQueue = data;
    }

    public void UnregisterCheckoutStation(CheckoutManager manager)
    {
        StationQueue removed = stationQueues.Find(q => q.manager == manager);
        if (removed == null) return;
        List<CustomerAgent> affected = new List<CustomerAgent>();
        affected.AddRange(removed.line);
        affected.AddRange(removed.waiters);
        stationQueues.Remove(removed);
        if (defaultQueue == removed) defaultQueue = stationQueues.FirstOrDefault();

        foreach (CustomerAgent customer in affected)
        {
            if (customer == null) continue;
            removed.line.Remove(customer);
            removed.waiters.Remove(customer);
            customerStations.Remove(customer);
            StationQueue replacement = GetShortestQueue();
            if (replacement == null)
            {
                customer.WaitForQueueSlot();
                continue;
            }
            customerStations[customer] = replacement;
            if (replacement.line.Count < maxCheckoutQueue)
            {
                replacement.line.Add(customer);
                customer.RejoinCheckoutQueue();
            }
            else
            {
                replacement.waiters.Add(customer);
                customer.WaitForQueueSlot();
            }
            UpdateQueueNumbers(replacement);
        }
        foreach (StationQueue q in stationQueues)
        {
            RefreshQueuePositions(q);
            SendFrontCustomerToScanner(q);
        }
    }

    private StationQueue GetQueue(CustomerAgent customer)
    {
        if (customer != null && customerStations.TryGetValue(customer, out StationQueue assigned) && assigned != null)
            return assigned;
        return null;
    }

    public Transform GetScannerPoint(CustomerAgent customer)
    {
        StationQueue q = GetQueue(customer);
        return q != null && q.scanner != null ? q.scanner : ScannerPoint;
    }

    public Transform GetCashierPoint(CustomerAgent customer)
    {
        StationQueue q = GetQueue(customer);
        return q != null ? q.standPoint : null;
    }

    private StationQueue GetShortestQueue()
    {
        stationQueues.RemoveAll(q => q == null || q.manager == null || !q.manager.isActiveAndEnabled || q.scanner == null);
        StationQueue best = null;
        int count = int.MaxValue;
        foreach (StationQueue q in stationQueues)
            if (q.Count < maxCheckoutQueue && q.Count < count) { best = q; count = q.Count; }
        return best ?? (stationQueues.Count > 0 ? stationQueues.OrderBy(q => q.Count).First() : defaultQueue);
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

    [Header("Street Pedestrians")]
    [Tooltip("Exactly this many pooled pedestrians walk outside while the store is open or closed.")]
    [Min(1)] [SerializeField] private int streetPedestrianCount = 6;
    [Tooltip("NavMesh waypoints along the public street. Pedestrians walk between these points.")]
    [SerializeField] private List<Transform> streetWaypoints = new List<Transform>();
    [Min(0.1f)] [SerializeField] private float streetArrivalDistance = 0.6f;
    [Min(0.1f)] [SerializeField] private float streetMoveSpeed = 1.25f;
    [Min(0.1f)] [SerializeField] private float streetWaypointSampleRadius = 2f;

    [Header("Inside Customer Capacity")]
    [Min(0)] [SerializeField] private int baseInsideCustomers = 2;
    [Min(1)] [SerializeField] private int levelsPerCapacityIncrease = 3;
    [Min(0)] [SerializeField] private int capacityIncreasePerLevelMilestone = 1;
    [Min(0)] [SerializeField] private int capacityPerPurchasedExpansion = 2;
    [Min(1)] [SerializeField] private int maximumInsideCustomers = 15;
    [Min(0)] [SerializeField] private int extraCapacityPerStockedShelf = 2;

    [Header("Customer Entry Timing")]
    [Min(0.1f)] [SerializeField] private float levelOneEntryInterval = 12f;
    [Min(0.1f)] [SerializeField] private float fastestEntryInterval = 5f;
    [Min(1)] [SerializeField] private int intervalProgressionLastLevel = 100;
    [Min(0f)] [SerializeField] private float entryIntervalRandomness = 0.8f;
    [Min(0.1f)] [SerializeField] private float capacityRefreshInterval = 1f;
    private float capacityRefreshTimer;

    [Header("Checkout Queue")]
    [Min(1)] public int maxCheckoutQueue = 3;
    [Min(0.8f)] public float queueSpacing = 1.15f;
    [Tooltip("Runtime scanner fallback offset in front of CheckoutPoint.")]
    [Min(0.1f)] public float fallbackScannerForwardOffset = 0.85f;
    [Tooltip("Runtime queue anchor offset behind CheckoutPoint.")]
    [Min(0.1f)] public float fallbackQueueBackOffset = 1.2f;

    private Transform queuePoint;
    public Transform ScannerPoint { get; private set; }

    private readonly List<CustomerAgent> customers = new List<CustomerAgent>();
    private readonly List<StreetPedestrian> streetPedestrians = new List<StreetPedestrian>();
    private float spawnTimer = 3f;
    private int maxInsideCustomers = 2;
    private int pendingEntries;
    private bool useStreetPedestrians;
    public int MaxInsideCustomers => maxInsideCustomers;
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
        if (Instance != null && Instance != this)
        {
            Debug.LogError("[CustomerSystem] More than one CustomerSystem exists. Only the CustomerSystem on the primary CheckoutManager may run.", this);
            enabled = false;
            return;
        }
        Instance = this;
        if (GetComponent<CheckoutManager>() == null)
            Debug.LogError("[CustomerSystem] Attach the single CustomerSystem to the primary CheckoutManager.", this);
    }

    private void Start()
    {
        maxCheckoutQueue = Mathf.Max(1, maxCheckoutQueue);

        legacySpawnPoint = GameObject.Find("CustomerSpawnPoint")?.transform;
        legacyExitPoint = GameObject.Find("CustomerExitPoint")?.transform;

        queuePoint = GameObject.Find("CustommerQueuePint")?.transform;
        ScannerPoint = GameObject.Find("ScannerPoint")?.transform;
        if (ScannerPoint == null) ScannerPoint = GameObject.Find("CustomerConveyorPoint")?.transform;

        // This scene has no dedicated scanner/queue anchors. Build separate runtime
        // positions from CheckoutPoint instead of sending customers to one location.
        Transform checkoutPoint = GameObject.Find("CheckoutPoint")?.transform;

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
        RemoveNullEntries(streetWaypoints);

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
        // Street waypoints are optional for compatibility with scenes created before
        // the pedestrian system was added. Missing waypoints must not disable all customers.
        useStreetPedestrians = streetWaypoints.Count >= 2;
        if (!useStreetPedestrians)
            Debug.LogWarning("[CustomerSystem] No Street Waypoints assigned. Using direct customer spawning until at least two street waypoints are assigned.", this);

        // Register-specific ScannerPoint and CustommerQueuePint anchors are registered
        // by each CheckoutStation's CheckoutManager during Start.

        dayNightCycle = FindObjectOfType<DayNightCycle>();
        if (dayNightCycle == null)
            Debug.LogError("[CustomerSystem] DayNightCycle is required to control store hours.", this);

        LevelProgressionManager levelManager = LevelProgressionManager.Instance;
        if (levelManager != null) levelManager.LevelUp += HandleLevelUp;
        if (useStreetPedestrians)
        {
            InitializeStreetPedestrians();
            // If the waypoints are not close to a baked NavMesh, keep the shop usable
            // by falling back to the configured customer spawn points.
            useStreetPedestrians = streetPedestrians.Count > 0;
            if (!useStreetPedestrians)
                Debug.LogWarning("[CustomerSystem] No street pedestrians could be placed on the NavMesh. Falling back to direct customer spawning.", this);
        }
        RefreshInsideCapacity();
        spawnTimer = GetNextEntryDelay();
    }

    private static void RemoveNullEntries<T>(List<T> list) where T : Object
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] == null) list.RemoveAt(i);
    }

    private void Update()
    {
        customers.RemoveAll(customer => customer == null);
        streetPedestrians.RemoveAll(pedestrian => pedestrian == null);

        // Stocked shelf count can change at runtime; refresh it periodically to avoid
        // running scene-wide searches every frame. Level-ups and expansion purchases
        // still call RefreshInsideCapacity immediately.
        capacityRefreshTimer -= Time.deltaTime;
        if (capacityRefreshTimer <= 0f)
        {
            capacityRefreshTimer = Mathf.Max(0.1f, capacityRefreshInterval);
            RefreshInsideCapacity();
        }

        // Street pedestrians keep walking regardless of store hours. Only conversion
        // into a shopping customer is gated by the store-open state.
        if (dayNightCycle == null || !dayNightCycle.IsOpen())
        {
            // If the store closes while a passerby is walking to the entrance,
            // cancel that pending entry immediately and send them back to the street.
            if (pendingEntries > 0)
            {
                foreach (StreetPedestrian pedestrian in streetPedestrians)
                    if (pedestrian != null && pedestrian.IsEnteringStore)
                        pedestrian.CancelEnteringStore();
                pendingEntries = 0;
            }
            return;
        }

        spawnTimer -= Time.deltaTime;
        if (spawnTimer <= 0f && customers.Count + pendingEntries < maxInsideCustomers)
        {
            if (useStreetPedestrians)
                ConvertStreetPedestrianToCustomer();
            else
                SpawnCustomer();
            spawnTimer = GetNextEntryDelay();
        }
    }

    private void HandleLevelUp(int oldLevel, int newLevel)
    {
        RefreshInsideCapacity();
        spawnTimer = Mathf.Min(spawnTimer, GetNextEntryDelay());
    }

    public void RefreshInsideCapacity()
    {
        int level = LevelProgressionManager.Instance != null
            ? Mathf.Max(1, LevelProgressionManager.Instance.CurrentLevel) : 1;
        int milestoneCount = Mathf.Max(0, (level - 1) / Mathf.Max(1, levelsPerCapacityIncrease));
        int purchasedMarketExpansions = 0;
        ExpansionManager expansionManager = FindObjectOfType<ExpansionManager>();
        if (expansionManager != null)
        {
            foreach (ExpansionManager.Expansion expansion in expansionManager.Expansions)
                if (expansion != null &&
                    expansion.type == ExpansionManager.ExpansionType.Supermarket &&
                    expansionManager.IsPurchased(expansion))
                    purchasedMarketExpansions++;
        }

        int formulaCapacity = baseInsideCustomers
            + milestoneCount * capacityIncreasePerLevelMilestone
            + purchasedMarketExpansions * capacityPerPurchasedExpansion;
        HashSet<Transform> stockedShelfUnits = new HashSet<Transform>();
        foreach (ShelfZone zone in FindObjectsOfType<ShelfZone>())
        {
            if (zone == null || !zone.CustomerAccessible || zone.ProductCount <= 0) continue;
            ShelfStockingPoint sharedPoint = zone.GetComponentInParent<ShelfStockingPoint>();
            stockedShelfUnits.Add(sharedPoint != null ? sharedPoint.transform : zone.transform);
        }

        int shelfLimitedCapacity = stockedShelfUnits.Count + extraCapacityPerStockedShelf;
        int inspectorMaximum = Mathf.Clamp(maximumInsideCustomers, 1, 15);
        maxInsideCustomers = Mathf.Min(formulaCapacity, shelfLimitedCapacity, inspectorMaximum);
    }

    private float GetNextEntryDelay()
    {
        int level = LevelProgressionManager.Instance != null
            ? Mathf.Max(1, LevelProgressionManager.Instance.CurrentLevel) : 1;
        float progress = Mathf.Clamp01((float)(level - 1) / Mathf.Max(1, intervalProgressionLastLevel - 1));
        float interval = Mathf.Lerp(levelOneEntryInterval, fastestEntryInterval, progress);
        return Mathf.Max(0.1f, interval + Random.Range(-entryIntervalRandomness, entryIntervalRandomness));
    }

    private void InitializeStreetPedestrians()
    {
        int count = Mathf.Max(1, streetPedestrianCount);
        for (int i = 0; i < count; i++)
        {
            GameObject prefab = GetRandomCustomerPrefab();
            if (prefab == null) continue;

            Transform point = streetWaypoints[Random.Range(0, streetWaypoints.Count)];
            if (!TrySampleStreetPoint(point.position, out Vector3 position)) continue;

            GameObject body = Instantiate(prefab, position, point.rotation);
            body.name = "Street Pedestrian";
            CustomerAgent customer = body.GetComponent<CustomerAgent>();
            if (customer == null)
            {
                Debug.LogError("[CustomerSystem] Street pedestrian prefab is missing CustomerAgent.", body);
                Destroy(body);
                continue;
            }

            customer.enabled = false;
            StreetPedestrian pedestrian = body.GetComponent<StreetPedestrian>();
            if (pedestrian == null) pedestrian = body.AddComponent<StreetPedestrian>();
            pedestrian.Initialize(this, streetWaypoints, streetMoveSpeed, streetArrivalDistance, streetWaypointSampleRadius);
            streetPedestrians.Add(pedestrian);
        }

        if (streetPedestrians.Count != count)
            Debug.LogWarning("[CustomerSystem] Created " + streetPedestrians.Count + " of " + count +
                " street pedestrians. Check that street waypoints are on the street NavMesh.");
    }

    private bool TrySampleStreetPoint(Vector3 source, out Vector3 position)
    {
        if (NavMesh.SamplePosition(source, out NavMeshHit hit, streetWaypointSampleRadius, NavMesh.AllAreas))
        {
            position = hit.position;
            return true;
        }
        position = Vector3.zero;
        return false;
    }

    private void ConvertStreetPedestrianToCustomer()
    {
        StreetPedestrian pedestrian = streetPedestrians
            .Where(p => p != null && p.IsAvailable)
            .OrderBy(p => Random.value)
            .FirstOrDefault();
        if (pedestrian == null) return;

        List<Transform> entrances = customerSpawnPoints.Count > 0
            ? customerSpawnPoints
            : (legacySpawnPoint != null ? new List<Transform> { legacySpawnPoint } : new List<Transform>());
        if (entrances.Count == 0) return;
        if (pedestrian.BeginEnteringStore(entrances)) pendingEntries++;
    }

    public void OnStreetPedestrianReachedEntrance(StreetPedestrian pedestrian)
    {
        pendingEntries = Mathf.Max(0, pendingEntries - 1);
        if (pedestrian == null) return;

        if (dayNightCycle == null || !dayNightCycle.IsOpen() || customers.Count >= maxInsideCustomers)
        {
            pedestrian.CancelEnteringStore();
            return;
        }

        CustomerAgent customer = pedestrian.GetComponent<CustomerAgent>();
        if (customer == null)
        {
            pedestrian.CancelEnteringStore();
            return;
        }

        Vector3 entryPosition = customer.transform.position;
        pedestrian.SetInStore();
        pedestrian.enabled = false;
        customer.enabled = true;
        customers.Add(customer);
        IgnoreExistingCustomerCollisions(customer);
        customer.Initialize(this, entryPosition, customerColors[Random.Range(0, customerColors.Length)]);
    }

    public void ReturnCustomerToStreet(CustomerAgent customer)
    {
        if (customer == null) return;
        RemoveCustomer(customer);

        // Without a valid street route, remove the finished shopper instead of
        // attaching a pedestrian that has nowhere to walk.
        if (!useStreetPedestrians)
        {
            Destroy(customer.gameObject);
            return;
        }

        customer.enabled = false;
        StreetPedestrian pedestrian = customer.GetComponent<StreetPedestrian>();
        if (pedestrian == null) pedestrian = customer.gameObject.AddComponent<StreetPedestrian>();
        pedestrian.Initialize(this, streetWaypoints, streetMoveSpeed, streetArrivalDistance, streetWaypointSampleRadius);
        pedestrian.enabled = true;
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

    public List<string> GetRandomAvailableProductIds(int count)
    {
        List<string> available = new List<string>();
        ProductDatabase database = ProductDatabase.Instance;
        if (database == null) return available;
        LevelRewardBridge bridge = LevelRewardBridge.Instance;
        foreach (ProductData product in database.Products)
        {
            if (product == null || string.IsNullOrWhiteSpace(product.productId) || product.productPrefab == null) continue;
            if (bridge != null && !bridge.IsAvailableToBuy(product.productPrefab.name)) continue;
            available.Add(product.productId);
        }

        // Pick unique products so each requested item has one clear price decision.
        for (int i = available.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            string temp = available[i]; available[i] = available[j]; available[j] = temp;
        }
        if (available.Count > count) available.RemoveRange(count, available.Count - count);
        return available;
    }

    public ShelfZone FindShelfWithProduct(string productId)
    {
        if (string.IsNullOrWhiteSpace(productId)) return null;
        ShelfZone[] zones = FindObjectsOfType<ShelfZone>();
        List<ShelfZone> matches = new List<ShelfZone>();
        foreach (ShelfZone zone in zones)
        {
            if (zone == null || !zone.CustomerAccessible) continue;
            foreach (Transform product in zone.Products)
            {
                if (product == null) continue;
                ProductItem item = product.GetComponent<ProductItem>();
                if (item != null && string.Equals(item.ProductId, productId, System.StringComparison.OrdinalIgnoreCase))
                { matches.Add(zone); break; }
            }
        }
        return matches.Count == 0 ? null : matches[Random.Range(0, matches.Count)];
    }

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
        StationQueue q = GetQueue(customer);
        if (q == null) q = GetShortestQueue();
        Transform anchor = q != null ? q.queuePoint : queuePoint;
        if (anchor == null)
        {
            Transform stand = q != null ? q.standPoint : null;
            return stand != null ? stand.position - stand.forward * fallbackQueueBackOffset : transform.position;
        }
        int index = q != null ? Mathf.Max(0, q.line.IndexOf(customer)) : 0;
        Vector3 position = anchor.position - anchor.forward * (index * queueSpacing);
        position.y = customer != null ? customer.transform.position.y : anchor.position.y;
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
        Vector3 fallback = customer.transform.position + customer.transform.right * (minimumWaitingSpotSpacing * (0 + 1));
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
        StationQueue q = GetQueue(customer);
        if (q == null) q = GetShortestQueue();
        if (q == null) { customer.WaitForQueueSlot(); return false; }

        // A customer can belong to exactly one station and one queue collection.
        foreach (StationQueue other in stationQueues)
        {
            if (other == q) continue;
            other.line.Remove(customer);
            other.waiters.Remove(customer);
        }
        customerStations[customer] = q;
        if (q.line.Contains(customer)) return true;
        if (q.waiters.Contains(customer) && q.line.Count >= maxCheckoutQueue) return false;
        q.waiters.Remove(customer);
        if (q.line.Count >= maxCheckoutQueue)
        {
            q.waiters.Add(customer);
            customer.WaitForQueueSlot();
            UpdateQueueNumbers(q);
            return false;
        }
        q.line.Add(customer);
        UpdateQueueNumbers(q);
        if (q.line.Count == 1 && customer.IsWaitingInQueue)
            SendFrontCustomerToScanner(q);
        else
            customer.MoveForwardInQueue(GetQueuePosition(customer));

        if (q.line.Count > 1)
            RefreshQueuePositions(q);
        return true;
    }

    public void NotifyCustomerWaiting(CustomerAgent customer)
    {
        if (customer == null || !customer.HasProducts) return;
        StationQueue q = GetQueue(customer);
        if (q == null || (!q.line.Contains(customer) && !q.waiters.Contains(customer)))
            TryJoinQueue(customer);
        else if (q.line.Count > 0 && q.line[0] == customer) SendFrontCustomerToScanner(q);
    }

    public void NotifyCustomerAtScanner(CustomerAgent customer) { }

    private void SendFrontCustomerToScanner(StationQueue q)
    {
        if (q == null) return;
        q.line.RemoveAll(customer => customer == null);
        if (q.line.Count == 0 || q.scanner == null) return;
        CustomerAgent front = q.line[0];
        if (front != null && front.IsWaitingInQueue && front.HasProducts)
            front.GoToConveyor(q.scanner);
    }

    public bool TryGetFrontCustomerForEmployee(out CustomerAgent customer)
    {
        StationQueue q = stationQueues.Where(x => x != null).OrderBy(x => x.Count).FirstOrDefault(x => x.line.Count > 0);
        customer = q != null && q.line.Count > 0 ? q.line[0] : null;
        return customer != null;
    }

    public bool TryGetFrontCustomerForEmployee(CheckoutManager manager, out CustomerAgent customer)
    {
        StationQueue q = stationQueues.Find(x => x.manager == manager);
        customer = q != null && q.line.Count > 0 ? q.line[0] : null;
        return customer != null;
    }

    private StationQueue FindQueueForProduct(ProductItem item)
    {
        if (item == null) return null;
        foreach (StationQueue q in stationQueues)
            if (q.line.Count > 0 && q.line[0] != null && q.line[0].IsWaitingAtScanner && q.line[0].ConveyorProducts.Contains(item))
                return q;
        return null;
    }

    public bool IsFrontCustomerProduct(ProductItem item) { return FindQueueForProduct(item) != null; }
    public bool IsFrontCustomerProduct(ProductItem item, CheckoutManager manager)
    {
        StationQueue q = stationQueues.Find(x => x.manager == manager);
        return q != null && q.line.Count > 0 && q.line[0] != null &&
               q.line[0].IsWaitingAtScanner && q.line[0].ConveyorProducts.Contains(item);
    }

    public void NotifyProductScanned(ProductItem product) { NotifyProductScanned(product, null); }
    public void NotifyProductScanned(ProductItem product, CheckoutManager manager)
    {
        StationQueue q = manager != null ? stationQueues.Find(x => x.manager == manager) : FindQueueForProduct(product);
        if (q != null && (q.line.Count == 0 || q.line[0] == null || !q.line[0].ConveyorProducts.Contains(product))) q = null;
        if (q == null) return;
        CustomerAgent front = q.line[0];
        if (front != null) front.OnProductScanned(product);
    }

    public bool AreAllFrontCustomerProductsScanned(ICollection<ProductItem> scannedItems)
        => AreAllFrontCustomerProductsScanned(scannedItems, null);

    public bool AreAllFrontCustomerProductsScanned(ICollection<ProductItem> scannedItems, CheckoutManager manager)
    {
        if (scannedItems == null) return false;
        IEnumerable<StationQueue> queues = manager != null
            ? stationQueues.Where(x => x.manager == manager)
            : stationQueues;
        foreach (StationQueue q in queues)
        {
            if (q.line.Count == 0) continue;
            CustomerAgent front = q.line[0];
            if (front == null || !front.IsWaitingAtScanner) continue;
            bool found = false;
            foreach (ProductItem item in front.ConveyorProducts)
            {
                if (item == null) continue;
                found = true;
                if (!scannedItems.Contains(item)) return false;
            }
            if (found) return true;
        }
        return false;
    }

    public void NotifySaleCompleted(bool frontCustomerProductsWereScanned)
        => NotifySaleCompleted(frontCustomerProductsWereScanned, null);

    public void NotifySaleCompleted(bool frontCustomerProductsWereScanned, CheckoutManager manager)
    {
        if (!frontCustomerProductsWereScanned) return;
        IEnumerable<StationQueue> queues = manager != null
            ? stationQueues.Where(x => x.manager == manager)
            : stationQueues;
        foreach (StationQueue q in queues)
        {
            if (q.line.Count == 0) continue;
            CustomerAgent front = q.line[0];
            if (front == null || !front.IsWaitingAtScanner) continue;
            bool belongs = false;
            foreach (ProductItem item in front.ConveyorProducts)
                if (item != null) { belongs = true; break; }
            if (!belongs) continue;
            q.line.RemoveAt(0);
            customerStations.Remove(front);
            front.LeaveAfterPayment();
            PromoteQueueWaiter(q);
            RefreshQueuePositions(q);
            SendFrontCustomerToScanner(q);
            return;
        }
    }

    private void PromoteQueueWaiter(StationQueue q)
    {
        if (q == null) return;
        q.waiters.RemoveAll(c => c == null);
        while (q.line.Count < maxCheckoutQueue && q.waiters.Count > 0)
        {
            CustomerAgent next = q.waiters[0];
            q.waiters.RemoveAt(0);
            ReleaseQueueWaitingSpot(next);
            if (next == null || !next.HasProducts) continue;
            q.line.Add(next);
            customerStations[next] = q;
            next.MoveForwardInQueue(GetQueuePosition(next));
        }
        UpdateQueueNumbers(q);
    }

    private void RefreshQueuePositions(StationQueue q)
    {
        if (q == null) return;
        q.line.RemoveAll(customer => customer == null);
        UpdateQueueNumbers(q);
        for (int i = 1; i < q.line.Count; i++)
            if (q.line[i] != null) q.line[i].MoveForwardInQueue(GetQueuePosition(q.line[i]));
    }

    private void UpdateQueueNumbers(StationQueue q)
    {
        if (q == null) return;
        q.line.RemoveAll(customer => customer == null);
        for (int i = 0; i < q.line.Count; i++) q.line[i].SetQueueNumber(i + 1);
        foreach (CustomerAgent waiter in q.waiters)
            if (waiter != null) waiter.SetQueueNumber(0);
    }

    public void RemoveCustomer(CustomerAgent customer)
    {
        if (customer == null) return;
        foreach (StationQueue q in stationQueues)
        {
            q.line.Remove(customer);
            q.waiters.Remove(customer);
            PromoteQueueWaiter(q);
            RefreshQueuePositions(q);
            SendFrontCustomerToScanner(q);
        }
        customerStations.Remove(customer);
        ReleaseQueueWaitingSpot(customer);
        customers.Remove(customer);
    }

    private void OnDestroy()
    {
        LevelProgressionManager levelManager = LevelProgressionManager.Instance;
        if (levelManager != null) levelManager.LevelUp -= HandleLevelUp;
        if (Instance == this) Instance = FindFirstObjectByType<CustomerSystem>();
    }
}
