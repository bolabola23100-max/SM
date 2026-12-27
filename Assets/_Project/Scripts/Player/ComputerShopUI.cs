using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using TMPro;

public class ComputerShopUI : MonoBehaviour
{
    [Header("Shop Data")]
    [SerializeField] private ProductDatabase productDatabase;
    [SerializeField] private ProductBox productBoxPrefab;
    [SerializeField] private Transform deliveryPoint;

    [Header("Furniture Shop")]
    [SerializeField] private FurnitureShopCatalog furnitureCatalog;
    [SerializeField] private Transform furnitureDeliveryPoint;

    [Header("Expansion Shop")]
    [SerializeField] private ExpansionManager expansionManager;

    [Header("Monitor UI")]
    [SerializeField] private ComputerInteraction computerInteraction;
    [Tooltip("Assign the flat front surface of the monitor. If empty, ComputerInteraction.Screen Surface is used.")]
    [SerializeField] private Transform screenSurface;
    [Min(0.1f)][SerializeField] private float screenWorldWidth = 1.5f;
    [SerializeField] private float surfaceOffset = 0.045f;
    [SerializeField] private Vector2 panelSize = new Vector2(1200f, 800f);


    [Header("Manual UI (Optional) - Assign these to use a hand-built UI shell")]
    [SerializeField] private Canvas manualCanvas;
    [SerializeField] private RectTransform manualPageRoot;
    [SerializeField] private RectTransform manualContentArea;
    [Tooltip("Navigation menu containing the computer page navigation buttons. Automatically uses the Main button parent if left empty.")]
    [SerializeField] private GameObject manualNavigationRoot;
    [SerializeField] private Button manualMainButton;
    [SerializeField] private Button manualBackToMainButton;
    [SerializeField] private Button manualStoreButton;
    [SerializeField] private Button manualCartButton;
    [SerializeField] private Button manualOrdersButton;
    [SerializeField] private Button manualFurnitureButton;
    [SerializeField] private Button manualExpansionButton;
    [SerializeField] private Button manualMarketPricesButton;
    [SerializeField] private Button manualEmployeesButton;
    [SerializeField] private Button manualExitButton;
    [SerializeField] private TMP_Text manualCartCountLabel;
    [SerializeField] private TMP_Text manualStorageCountLabel;
    [SerializeField] private TMP_Text manualStatusLabel;

    [Header("Click Fixes")]
    [Tooltip("Objects to hide while the computer is focused (e.g. mobile joystick/look-pad canvases " +
             "with a full-screen Raycast Target image that steal the clicks).")]
    [SerializeField] private GameObject[] hideWhileFocused;
    [Tooltip("Unlock and show the cursor while focused. Turn on only if ComputerInteraction does not already do it.")]
    [SerializeField] private bool unlockCursorWhileFocused = false;
    [Tooltip("Higher = a finger can wobble more before a tap turns into a drag (touch screens).")]
    [SerializeField] private int dragThreshold = 40;
    [Tooltip("Logs what is under the pointer on every click. Turn off when everything works.")]
    [SerializeField] private bool debugPointer = false;

    [Header("Delivery Layout")]
    [Tooltip("How many cartons per row at the delivery point.")]
    [SerializeField] private int cartonsPerRow = 3;
    [Min(1)][SerializeField] private int storageCapacity = 100;
    [Tooltip("Only cartons within this radius of the delivery point count as stored stock.")]
    [Min(1f)][SerializeField] private float storageRadius = 12f;
    [SerializeField] private float cartonSpacingY = 0.8f;
    [SerializeField] private float cartonSpacingX = 0.8f;
    [SerializeField] private float cartonSpacingZ = 0.8f;
    [Tooltip("Small lift so cartons never spawn inside the floor.")]
    [SerializeField] private float spawnLift = 0.15f;

    private sealed class OrderEntry
    {
        public string productName;
        public int quantity;
        public float total;
        public string time;
    }

    private readonly Dictionary<ProductData, int> selectedQuantities = new Dictionary<ProductData, int>();
    private readonly Dictionary<ProductData, int> cart = new Dictionary<ProductData, int>();
    private readonly Dictionary<FurnitureShopItem, int> furnitureCart = new Dictionary<FurnitureShopItem, int>();
    private readonly List<OrderEntry> orderHistory = new List<OrderEntry>();
    private readonly Dictionary<ProductData, TMP_Text> selectedQuantityLabels = new Dictionary<ProductData, TMP_Text>();
    private readonly List<RaycastResult> debugHits = new List<RaycastResult>();

    private Canvas canvas;
    private GraphicRaycaster raycaster;
    private RectTransform pageRoot;
    private TMP_Text cartCountLabel;
    private TMP_Text storageCountLabel;
    private TMP_Text statusLabel;
    private Button backToMainButton;
    private RectTransform contentArea;
    private GameObject navigationRoot;
    private RectTransform productsNavRoot;
    private bool wasFocused;
    private LevelRewardBridge subscribedRewardBridge;
    private bool hasMonitorSurface;
    private Transform monitorSurfaceTransform;
    private string currentPage = "Main";
    private bool showAllCategories = true;
    private ProductCategory selectedCategory = ProductCategory.Shelf;
    private ExpansionManager.ExpansionType selectedExpansionType = ExpansionManager.ExpansionType.Supermarket;

    private CursorLockMode previousLockState;
    private bool previousCursorVisible;
    private int previousDragThreshold;

    private readonly Color ink = new Color(0.08f, 0.11f, 0.14f);
    private readonly Color muted = new Color(0.32f, 0.37f, 0.42f);
    private readonly Color green = new Color(0.04f, 0.52f, 0.38f);
    private readonly Color pale = new Color(0.93f, 0.95f, 0.97f);

    private void Awake()
    {
        EnsureEventSystem();
        BuildInterface();
        if (canvas != null)
            canvas.gameObject.SetActive(false);
    }

    private void Start()
    {
        EnsureRewardBridgeSubscription();
    }

    private void EnsureRewardBridgeSubscription()
    {
        LevelRewardBridge currentBridge = LevelRewardBridge.Instance;
        if (subscribedRewardBridge == currentBridge)
            return;

        if (subscribedRewardBridge != null)
            subscribedRewardBridge.PurchaseUnlockAdded -= HandleProductUnlocked;

        subscribedRewardBridge = currentBridge;
        if (subscribedRewardBridge == null)
            return;

        subscribedRewardBridge.PurchaseUnlockAdded += HandleProductUnlocked;

        // The bridge may initialize after this UI. Rebuild an open product page
        // so starter products and already-claimed level rewards appear correctly.
        if (currentPage == "Store")
            BuildStorePageRefresh();
        else if (currentPage == "ManagePrices")
        {
            ClearContent();
            BuildPriceManagementPage();
        }
    }

    private void HandleProductUnlocked(string productId)
    {
        // Rebuild the visible product lists immediately when a level reward is purchased.
        if (currentPage == "Store")
            BuildStorePageRefresh();
        else if (currentPage == "ManagePrices")
        {
            ClearContent();
            BuildPriceManagementPage();
        }
    }

    private bool IsProductUnlockedForComputer(ProductData data)
    {
        if (data == null || data.productPrefab == null)
            return false;

        // Products stay out of every computer catalog until their level reward
        // has been purchased/claimed. If the bridge is still initializing, hide
        // them temporarily; EnsureRewardBridgeSubscription refreshes the page
        // as soon as the bridge becomes available.
        LevelRewardBridge bridge = LevelRewardBridge.Instance;
        return bridge != null && bridge.IsUnlocked(data.productPrefab.name);
    }

    private void Update()
    {
        EnsureRewardBridgeSubscription();

        bool focused = computerInteraction != null && computerInteraction.IsFocused;

        if (focused != wasFocused)
        {
            wasFocused = focused;
            if (focused)
                OnFocusEnter();
            else
                OnFocusExit();
        }

        if (focused && debugPointer)
            DebugPointerClick();
    }

    private void OnDisable()
    {
        // Make sure we never leave the game with hidden controls or a stuck cursor.
        if (wasFocused)
        {
            wasFocused = false;
            OnFocusExit();
        }

        if (subscribedRewardBridge != null)
        {
            subscribedRewardBridge.PurchaseUnlockAdded -= HandleProductUnlocked;
            subscribedRewardBridge = null;
        }
    }

    private void OnFocusEnter()
    {
        if (canvas == null || !hasMonitorSurface)
            return;

        // 1) Always give the world-space canvas a valid event camera.
        //    A null/wrong camera = raycasts never hit anything = dead buttons.
        Camera cam = computerInteraction.playerCamera != null
            ? computerInteraction.playerCamera
            : Camera.main;
        canvas.worldCamera = cam;

        // 2) Do not ignore graphics that face away from the camera
        //    (the canvas is rotated 180 degrees on the monitor).
        if (raycaster != null)
            raycaster.ignoreReversedGraphics = false;

        // 3) Make taps tolerant to small finger movement inside the ScrollRect.
        if (EventSystem.current != null)
        {
            previousDragThreshold = EventSystem.current.pixelDragThreshold;
            EventSystem.current.pixelDragThreshold = dragThreshold;
        }

        // 4) Hide overlay UI that sits on top of world-space canvases and eats clicks.
        if (hideWhileFocused != null)
        {
            foreach (GameObject go in hideWhileFocused)
                if (go != null)
                    go.SetActive(false);
        }

        // 5) Optional: free the cursor so the pointer position can move.
        if (unlockCursorWhileFocused)
        {
            previousLockState = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        canvas.gameObject.SetActive(true);
        ShowPage(currentPage);
    }

    private void OnFocusExit()
    {
        if (canvas != null)
            canvas.gameObject.SetActive(false);

        if (EventSystem.current != null)
            EventSystem.current.pixelDragThreshold = previousDragThreshold;

        if (hideWhileFocused != null)
        {
            foreach (GameObject go in hideWhileFocused)
                if (go != null)
                    go.SetActive(true);
        }

        if (unlockCursorWhileFocused)
        {
            Cursor.lockState = previousLockState;
            Cursor.visible = previousCursorVisible;
        }
    }

    private void DebugPointerClick()
    {
        bool mouseDown = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        bool touchDown = Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame;
        if (!mouseDown && !touchDown)
            return;

        Vector2 pos = touchDown
            ? Touchscreen.current.primaryTouch.position.ReadValue()
            : Mouse.current.position.ReadValue();

        PointerEventData data = new PointerEventData(EventSystem.current) { position = pos };
        debugHits.Clear();
        EventSystem.current.RaycastAll(data, debugHits);

        if (debugHits.Count == 0)
        {
            Debug.Log("[ComputerShopUI] Click at " + pos + " -> NO UI hit. " +
                "Check worldCamera, canvas direction, and cursor lock.");
        }
        else
        {
            Debug.Log("[ComputerShopUI] Click at " + pos + " -> first hit: " + debugHits[0].gameObject.name +
                " (total " + debugHits.Count + ")");
        }
    }

    private void EnsureEventSystem()
    {
        EventSystem eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
            DontDestroyOnLoad(eventSystemObject);
        }

        // This project uses the New Input System (Active Input Handling = Input System).
        // StandaloneInputModule does not receive its input in that mode.
        BaseInputModule[] modules = eventSystem.GetComponents<BaseInputModule>();
        foreach (BaseInputModule module in modules)
        {
            if (!(module is InputSystemUIInputModule))
                Destroy(module);
        }

        InputSystemUIInputModule inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputModule == null)
            inputModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();

        inputModule.AssignDefaultActions();
        eventSystem.enabled = true;
        inputModule.enabled = true;
    }

    private void BuildInterface()
    {
        if (manualCanvas != null && manualPageRoot != null && manualContentArea != null)
        {
            BuildManualInterfaceShell();
            return;
        }
        BuildInterfaceAuto();
    }

    private void BuildManualInterfaceShell()
    {
        canvas = manualCanvas;
        raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster == null) raycaster = canvas.gameObject.AddComponent<GraphicRaycaster>();
        raycaster.ignoreReversedGraphics = false;
        raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 50;
        canvasRectSetup();
        pageRoot = manualPageRoot;
        contentArea = manualContentArea;
        navigationRoot = manualNavigationRoot != null ? manualNavigationRoot : (manualMainButton != null ? manualMainButton.transform.parent.gameObject : null);
        productsNavRoot = null;
        cartCountLabel = manualCartCountLabel;
        storageCountLabel = manualStorageCountLabel;
        statusLabel = manualStatusLabel;
        if (manualMainButton != null) { manualMainButton.onClick.RemoveAllListeners(); manualMainButton.onClick.AddListener(() => ShowPage("Main")); }
        if (manualBackToMainButton != null)
        {
            backToMainButton = manualBackToMainButton;
            backToMainButton.onClick.RemoveAllListeners();
            backToMainButton.onClick.AddListener(() => ShowPage("Main"));
        }
        if (manualStoreButton != null) manualStoreButton.onClick.AddListener(() => ShowPage("Store"));
        if (manualCartButton != null) manualCartButton.onClick.AddListener(() => ShowPage("Cart"));
        if (manualOrdersButton != null) manualOrdersButton.onClick.AddListener(() => ShowPage("Orders"));
        if (manualFurnitureButton != null) manualFurnitureButton.onClick.AddListener(() => ShowPage("Furniture"));
        if (manualExpansionButton != null) { manualExpansionButton.onClick.RemoveAllListeners(); manualExpansionButton.onClick.AddListener(() => ShowPage("Expansions")); }
        if (manualMarketPricesButton != null) manualMarketPricesButton.onClick.AddListener(() => ShowPage("ManagePrices"));
        if (manualEmployeesButton != null) { manualEmployeesButton.onClick.RemoveAllListeners(); manualEmployeesButton.onClick.AddListener(() => ShowPage("Employees")); }
        if (manualExitButton != null) manualExitButton.onClick.AddListener(() => { if (computerInteraction != null) computerInteraction.ExitComputer(); });
        RefreshHeader();
        ShowPage("Main");
    }

    private void canvasRectSetup()
    {
        Transform surface = screenSurface != null ? screenSurface : (computerInteraction != null ? computerInteraction.screenSurface : null);
        RectTransform canvasRect = canvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = panelSize;
        canvasRect.localScale = Vector3.one * (screenWorldWidth / Mathf.Max(1f, panelSize.x));
        if (surface != null)
        {
            hasMonitorSurface = true;
            monitorSurfaceTransform = surface;
            if (canvasRect.parent != surface) canvasRect.SetParent(surface, false);
            canvasRect.localPosition = Vector3.forward * surfaceOffset;
            canvasRect.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        else Debug.LogError("ComputerShopUI: Assign Screen Surface to the flat front of the computer monitor.");
        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler != null) { scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize; scaler.scaleFactor = 1f; }
    }

    private void BuildInterfaceAuto()
    {
        Transform monitorSurface = screenSurface != null
            ? screenSurface
            : (computerInteraction != null ? computerInteraction.screenSurface : null);

        GameObject canvasObject = new GameObject("ComputerShopCanvas",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = canvasObject.GetComponent<Canvas>();
        raycaster = canvasObject.GetComponent<GraphicRaycaster>();
        raycaster.ignoreReversedGraphics = false;
        raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = computerInteraction != null && computerInteraction.playerCamera != null
            ? computerInteraction.playerCamera : Camera.main;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 50;

        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        canvasRect.sizeDelta = panelSize;
        canvasRect.localScale = Vector3.one * (screenWorldWidth / Mathf.Max(1f, panelSize.x));
        if (monitorSurface != null)
        {
            hasMonitorSurface = true;
            monitorSurfaceTransform = monitorSurface;
            canvasRect.SetParent(monitorSurface, false);
            canvasRect.localPosition = Vector3.forward * surfaceOffset;
            canvasRect.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        else
        {
            Debug.LogError("ComputerShopUI: Assign Screen Surface to the flat front of the computer monitor.");
            canvasObject.SetActive(false);
            return;
        }
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;

        Image background = CreatePanel(canvasObject.transform, "ShopBackground", new Vector2(0.5f, 0.5f),
            Vector2.zero, panelSize, new Color(0.03f, 0.32f, 0.78f, 1f));
        pageRoot = background.rectTransform;
        CreateText(pageRoot, "SUPERMARKET  /  MANAGEMENT", 40, FontStyle.Bold,
            new Vector2(0.035f, 0.91f), new Vector2(0.60f, 0.99f), TextAnchor.MiddleLeft, ink);
        GameObject productsNav = new GameObject("ProductsNavigation", typeof(RectTransform));
        productsNavRoot = productsNav.GetComponent<RectTransform>();
        productsNavRoot.SetParent(pageRoot, false);
        productsNavRoot.anchorMin = new Vector2(0.035f, 0.835f);
        productsNavRoot.anchorMax = new Vector2(0.70f, 0.90f);
        productsNavRoot.offsetMin = Vector2.zero;
        productsNavRoot.offsetMax = Vector2.zero;
        CreateButton(productsNavRoot, "STORE", new Vector2(0.0f, 0f), new Vector2(0.25f, 1f),
            new Color(1f, 0.82f, 0.12f), new Color(0.04f, 0.10f, 0.20f), () => ShowPage("Store"), 20);
        CreateButton(productsNavRoot, "CART", new Vector2(0.27f, 0f), new Vector2(0.50f, 1f),
            new Color(0.85f, 0.89f, 0.92f), ink, () => ShowPage("Cart"), 20);
        CreateButton(productsNavRoot, "MY ORDERS", new Vector2(0.52f, 0f), new Vector2(0.75f, 1f),
            new Color(0.85f, 0.89f, 0.92f), ink, () => ShowPage("Orders"), 17);
        CreateButton(productsNavRoot, "EMPLOYEES", new Vector2(0.77f, 0f), new Vector2(1f, 1f),
            new Color(0.12f, 0.48f, 0.34f), Color.white, () => ShowPage("Employees"), 17);
        cartCountLabel = CreateText(pageRoot, "0 / 50", 22, FontStyle.Bold,
            new Vector2(0.205f, 0.775f), new Vector2(0.36f, 0.83f), TextAnchor.MiddleCenter, green);
        storageCountLabel = CreateText(pageRoot, "", 22, FontStyle.Bold,
            new Vector2(0.55f, 0.775f), new Vector2(0.80f, 0.83f), TextAnchor.MiddleLeft, new Color(0.05f, 0.45f, 0.65f));
        contentArea = CreatePanel(pageRoot, "PageContent", new Vector2(0.5f, 0.47f), Vector2.zero,
            new Vector2(panelSize.x * 0.93f, panelSize.y * 0.59f), new Color(0.78f, 0.89f, 1f, 1f)).rectTransform;
        statusLabel = CreateText(pageRoot, "", 22, FontStyle.Bold,
            new Vector2(0.035f, 0.035f), new Vector2(0.72f, 0.105f), TextAnchor.MiddleLeft, new Color(0.55f, 0.34f, 0.05f));
        CreateButton(pageRoot, "EXIT COMPUTER", new Vector2(0.76f, 0.035f), new Vector2(0.965f, 0.11f),
            new Color(0.18f, 0.25f, 0.31f), Color.white,
            () => { if (computerInteraction != null) computerInteraction.ExitComputer(); });
        RefreshHeader();
        ShowPage("Main");
    }

    private void ShowPage(string page)
    {
        if (page == "Products") page = "Store";

        currentPage = page;
        bool isMainNavigation = page == "Main";
        if (navigationRoot != null) navigationRoot.SetActive(isMainNavigation);
        if (contentArea != null) contentArea.gameObject.SetActive(!isMainNavigation);
        if (manualBackToMainButton != null) manualBackToMainButton.gameObject.SetActive(!isMainNavigation);
        if (backToMainButton != null)
            backToMainButton.gameObject.SetActive(page != "Main");
        bool showingProducts = !isMainNavigation && (page == "Store" || page == "Furniture" || page == "Cart" || page == "Orders" || page == "Employees");
        if (productsNavRoot != null)
            productsNavRoot.gameObject.SetActive(showingProducts);
        if (cartCountLabel != null)
            cartCountLabel.gameObject.SetActive(showingProducts);
        if (storageCountLabel != null)
            storageCountLabel.gameObject.SetActive(showingProducts);
        ClearContent();
        SetStatus(string.Empty);
        RefreshHeader();

        if (page == "Main")
            return;
        else if (page == "ManagePrices")
            BuildPriceManagementPage();
        else if (page == "Furniture")
            BuildFurniturePage();
        else if (page == "Expansions")
            BuildExpansionPage();
        else if (page == "Employees")
            BuildEmployeesPage();
        else if (page == "Cart")
            BuildCartPage();
        else if (page == "Orders")
            BuildOrdersPage();
        else
            BuildStorePage();
    }

    private void BuildMainPage() { }

    private void BuildEmployeesPage()
    {
        CreateText(contentArea, "EMPLOYEE MANAGEMENT", 30, FontStyle.Bold,
            new Vector2(0.025f, 0.90f), new Vector2(0.72f, 0.99f), TextAnchor.MiddleLeft, ink);
        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.77f, 0.90f), new Vector2(0.975f, 0.99f),
            new Color(0.14f, 0.30f, 0.40f), Color.white, () => ShowPage("Main"));

        WorkerManagementSystem workers = WorkerManagementSystem.Instance;
        if (workers == null)
        {
            CreateText(contentArea, "WORKER MANAGEMENT SYSTEM IS NOT ASSIGNED IN THE SCENE.",
                22, FontStyle.Bold, new Vector2(0.04f, 0.48f), new Vector2(0.96f, 0.75f),
                TextAnchor.MiddleCenter, new Color(0.65f, 0.12f, 0.10f));
            return;
        }

        CreateText(contentArea, "DAILY WAGES: $" + workers.GetDailyWageTotal().ToString("0.00"),
            22, FontStyle.Bold, new Vector2(0.04f, 0.81f), new Vector2(0.55f, 0.88f),
            TextAnchor.MiddleLeft, green);

        IReadOnlyList<WorkerManagementSystem.WorkerJob> jobs = workers.AvailableWorkers;
        float jobY = 0.70f;
        int shownJobs = 0;
        for (int i = 0; i < jobs.Count && shownJobs < 3; i++)
        {
            WorkerManagementSystem.WorkerJob job = jobs[i];
            if (job == null) continue;
            shownJobs++;
            int hiredCount = workers.GetHiredCount(job);
            string label = job.displayName.ToUpperInvariant() + "  |  $" +
                job.purchasePrice.ToString("0.00") + "  |  $" + job.dailyWage.ToString("0.00") +
                "/DAY  (" + hiredCount + "/" + job.maximumEmployees + ")";
            CreateText(contentArea, label, 18, FontStyle.Bold,
                new Vector2(0.04f, jobY), new Vector2(0.70f, jobY + 0.075f), TextAnchor.MiddleLeft, ink);

            Button hireButton = CreateButton(contentArea, "BUY", new Vector2(0.75f, jobY),
                new Vector2(0.94f, jobY + 0.075f), green, Color.white,
                () => HireWorkerFromPage(job), 18);
            hireButton.interactable = hiredCount < job.maximumEmployees &&
                job.characterPrefab != null && job.spawnPoint != null && job.standingPoint != null;
            jobY -= 0.09f;
        }

        if (shownJobs == 0)
        {
            CreateText(contentArea, "ADD WORKER TYPES TO WORKER MANAGEMENT SYSTEM IN THE INSPECTOR.",
                18, FontStyle.Bold, new Vector2(0.04f, 0.62f), new Vector2(0.96f, 0.75f),
                TextAnchor.MiddleCenter, muted);
        }

        CreateText(contentArea, "YOUR EMPLOYEES", 22, FontStyle.Bold,
            new Vector2(0.04f, 0.40f), new Vector2(0.60f, 0.47f), TextAnchor.MiddleLeft, ink);

        IReadOnlyList<WorkerManagementSystem.HiredWorker> hired = workers.HiredWorkers;
        float hiredY = 0.31f;
        int shownWorkers = 0;
        for (int i = 0; i < hired.Count && shownWorkers < 4; i++)
        {
            WorkerManagementSystem.HiredWorker worker = hired[i];
            if (worker == null || worker.instance == null) continue;
            shownWorkers++;
            string label = worker.workerName + "  |  " + worker.role + "  |  $" +
                worker.dailyWage.ToString("0.00") + "/DAY";
            CreateText(contentArea, label, 16, FontStyle.Normal,
                new Vector2(0.04f, hiredY), new Vector2(0.72f, hiredY + 0.06f),
                TextAnchor.MiddleLeft, muted);
            GameObject target = worker.instance;
            CreateButton(contentArea, "FIRE", new Vector2(0.76f, hiredY),
                new Vector2(0.94f, hiredY + 0.06f), new Color(0.70f, 0.16f, 0.13f),
                Color.white, () => FireWorkerFromPage(target), 15);
            hiredY -= 0.065f;
        }

        if (shownWorkers == 0)
        {
            CreateText(contentArea, "NO WORKERS HIRED YET.",
                17, FontStyle.Normal, new Vector2(0.04f, 0.20f), new Vector2(0.70f, 0.28f),
                TextAnchor.MiddleLeft, muted);
        }
    }

    private void HireWorkerFromPage(WorkerManagementSystem.WorkerJob job)
    {
        WorkerManagementSystem workers = WorkerManagementSystem.Instance;
        if (workers == null) return;
        string message;
        workers.Hire(job, out message);
        SetStatus(message);
        ClearContent();
        BuildEmployeesPage();
    }

    private void FireWorkerFromPage(GameObject worker)
    {
        WorkerManagementSystem workers = WorkerManagementSystem.Instance;
        if (workers == null) return;
        string message;
        workers.Fire(worker, out message);
        SetStatus(message);
        ClearContent();
        BuildEmployeesPage();
    }

    private void BuildExpansionPage()
    {
        CreateText(contentArea, "EXPANSIONS", 30, FontStyle.Bold,
            new Vector2(0.025f, 0.90f), new Vector2(0.62f, 0.99f), TextAnchor.MiddleLeft, ink);
        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.77f, 0.90f), new Vector2(0.975f, 0.99f),
            new Color(0.14f, 0.30f, 0.40f), Color.white, () => ShowPage("Main"));

        CreateButton(contentArea, "SUPERMARKET", new Vector2(0.025f, 0.79f), new Vector2(0.49f, 0.875f),
            selectedExpansionType == ExpansionManager.ExpansionType.Supermarket ? green : new Color(0.14f, 0.30f, 0.40f),
            Color.white, () => SelectExpansionCategory(ExpansionManager.ExpansionType.Supermarket), 20);
        CreateButton(contentArea, "STORAGE", new Vector2(0.51f, 0.79f), new Vector2(0.975f, 0.875f),
            selectedExpansionType == ExpansionManager.ExpansionType.Storage ? green : new Color(0.14f, 0.30f, 0.40f),
            Color.white, () => SelectExpansionCategory(ExpansionManager.ExpansionType.Storage), 20);

        if (expansionManager == null)
            expansionManager = FindObjectOfType<ExpansionManager>();

        if (expansionManager == null)
        {
            CreateText(contentArea, "EXPANSION MANAGER NOT ASSIGNED.", 25, FontStyle.Bold,
                new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.65f), TextAnchor.MiddleCenter, muted);
            return;
        }

        IReadOnlyList<ExpansionManager.Expansion> items = expansionManager.Expansions;
        if (items == null || items.Count == 0)
        {
            CreateText(contentArea, "NO EXPANSIONS CONFIGURED. ADD ITEMS IN EXPANSION MANAGER.",
                24, FontStyle.Bold, new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.65f),
                TextAnchor.MiddleCenter, muted);
            return;
        }

        if (selectedExpansionType == ExpansionManager.ExpansionType.Storage)
        {
            if (!expansionManager.StorageUnlocked)
            {
                CreatePanel(contentArea, "StorageUnlockPanel", new Vector2(0.5f, 0.47f),
                    new Vector2(0.08f, 0.22f), new Vector2(0.92f, 0.68f),
                    new Color(0.91f, 0.94f, 0.96f, 1f));

                CreateText(contentArea, "UNLOCK THE STORAGE", 27, FontStyle.Bold,
                    new Vector2(0.12f, 0.53f), new Vector2(0.88f, 0.64f),
                    TextAnchor.MiddleCenter, ink);
                CreateText(contentArea, "Pay $800 once to access the storage room and its 23 expansions.",
                    19, FontStyle.Normal, new Vector2(0.14f, 0.40f), new Vector2(0.86f, 0.53f),
                    TextAnchor.MiddleCenter, muted);
                Button unlockButton = CreateButton(contentArea, "UNLOCK STORAGE - $800",
                    new Vector2(0.28f, 0.27f), new Vector2(0.72f, 0.39f),
                    green, Color.white, null, 20);
                unlockButton.onClick.AddListener(PurchaseStorageUnlock);
                return;
            }

        }

        CreateScrollArea(contentArea, new Vector2(0.025f, 0.035f),
            new Vector2(0.975f, selectedExpansionType == ExpansionManager.ExpansionType.Storage ? 0.68f : 0.76f),
            out RectTransform listContent);

        int visibleCount = 0;
        foreach (ExpansionManager.Expansion expansion in items)
        {
            if (expansion == null || expansion.type != selectedExpansionType)
                continue;

            visibleCount++;
            Image row = CreatePanel(listContent, "Expansion_" + expansion.id,
                new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, Color.white);
            row.raycastTarget = false;
            LayoutElement layout = row.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = 112f;
            layout.preferredHeight = 112f;

            RectTransform r = row.rectTransform;
            CreateText(r, expansion.displayName, 23, FontStyle.Bold,
                new Vector2(0.025f, 0.53f), new Vector2(0.58f, 0.94f),
                TextAnchor.MiddleLeft, ink);
            CreateText(r, "PRICE: " + expansion.price.ToString("0.##"),
                18, FontStyle.Normal, new Vector2(0.025f, 0.34f), new Vector2(0.64f, 0.52f),
                TextAnchor.MiddleLeft, muted);

            bool purchased = expansionManager.IsPurchased(expansion);
            bool levelLocked = !expansionManager.IsAvailableToPurchase(expansion);
            LevelRewardBridge rewardBridge = LevelRewardBridge.Instance;
            int requiredLevel = rewardBridge != null
                ? rewardBridge.GetRequiredLevelForExpansion(expansion.id) : 0;
            if (levelLocked && requiredLevel > 0)
            {
                CreateText(r, "LOCKED - OPENS AT LEVEL " + requiredLevel, 16, FontStyle.Bold,
                    new Vector2(0.025f, 0.06f), new Vector2(0.66f, 0.31f),
                    TextAnchor.MiddleLeft, new Color(0.72f, 0.30f, 0.12f));
            }
            string actionLabel = purchased ? "PURCHASED" : (levelLocked ? "LOCKED" : "BUY");
            Button actionButton = CreateButton(r, actionLabel,
                new Vector2(0.70f, 0.20f), new Vector2(0.97f, 0.80f),
                (purchased || levelLocked) ? new Color(0.72f, 0.86f, 0.78f) : green,
                (purchased || levelLocked) ? new Color(0.08f, 0.35f, 0.18f) : Color.white, null, 18);

            if (purchased || levelLocked)
                actionButton.interactable = false;
            else
                actionButton.onClick.AddListener(() => PurchaseExpansion(expansion, actionButton));
        }

        if (visibleCount == 0)
        {
            CreateText(listContent, selectedExpansionType == ExpansionManager.ExpansionType.Supermarket
                    ? "NO SUPERMARKET EXPANSIONS CONFIGURED."
                    : "NO STORAGE EXPANSIONS CONFIGURED.",
                22, FontStyle.Bold, new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.65f),
                TextAnchor.MiddleCenter, muted);
        }
    }

    private void SelectExpansionCategory(ExpansionManager.ExpansionType type)
    {
        selectedExpansionType = type;
        ClearContent();
        BuildExpansionPage();
        SetStatus(string.Empty);
    }

    private void PurchaseStorageUnlock()
    {
        if (expansionManager == null) return;
        if (expansionManager.PurchaseStorageUnlock(out string message))
        {
            SetStatus(message);
            ClearContent();
            BuildExpansionPage();
        }
        else SetStatus(message);
    }

    private void PurchaseExpansion(ExpansionManager.Expansion expansion, Button purchaseButton)
    {
        if (expansionManager == null)
        {
            SetStatus("EXPANSION MANAGER NOT FOUND.");
            return;
        }

        if (expansionManager.Purchase(expansion, out string message))
        {
            // Update only this button; rebuilding the ScrollRect would jump to its top.
            if (purchaseButton != null)
            {
                purchaseButton.interactable = false;
                Image buttonImage = purchaseButton.GetComponent<Image>();
                if (buttonImage != null)
                    buttonImage.color = new Color(0.72f, 0.86f, 0.78f);

                TMP_Text buttonText = purchaseButton.GetComponentInChildren<TMP_Text>();
                if (buttonText != null)
                {
                    buttonText.text = "PURCHASED";
                    buttonText.color = new Color(0.08f, 0.35f, 0.18f);
                }
            }
            SetStatus(message + " " + expansion.displayName);
        }
        else
        {
            SetStatus(message);
        }
    }

    private void BuildPriceManagementPage()
    {
        ProductDatabase database = productDatabase != null ? productDatabase : ProductDatabase.Instance;
        CreateText(contentArea, "PRODUCT PRICE MANAGEMENT", 30, FontStyle.Bold,
            new Vector2(0.025f, 0.90f), new Vector2(0.72f, 0.99f), TextAnchor.MiddleLeft, ink);
        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.77f, 0.90f), new Vector2(0.975f, 0.99f),
            new Color(0.14f, 0.30f, 0.40f), Color.white, () => ShowPage("Main"));

        if (database == null || database.Products.Count == 0)
        {
            CreateText(contentArea, "PRODUCT DATABASE NOT ASSIGNED.", 25, FontStyle.Bold,
                new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.65f), TextAnchor.MiddleCenter, muted);
            return;
        }

        CreateScrollArea(contentArea, new Vector2(0.02f, 0.035f), new Vector2(0.98f, 0.87f),
            out RectTransform content);

        Dictionary<ProductData, int> stockSnapshot = BuildStockSnapshot();
        int visible = 0;
        foreach (ProductData data in database.Products)
        {
            if (data == null || !IsProductUnlockedForComputer(data)) continue;
            visible++;
            stockSnapshot.TryGetValue(data, out int stock);
            CreatePriceProductRow(content, data, database, stock);
        }

        if (visible == 0)
            CreateText(content, "NO PRODUCTS FOUND.", 25, FontStyle.Bold,
                new Vector2(0.05f, 0.7f), new Vector2(0.95f, 0.9f), TextAnchor.MiddleCenter, muted);
    }

    private void CreatePriceProductRow(RectTransform parent, ProductData data, ProductDatabase database, int stock)
    {
        Image row = CreatePanel(parent, "Price_" + data.productId,
            new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.22f, 0.34f, 1f));
        row.raycastTarget = false;
        LayoutElement layout = row.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = 184f;
        layout.preferredHeight = 184f;

        RectTransform rect = row.rectTransform;
        GameObject iconObject = new GameObject("ProductIcon", typeof(RectTransform), typeof(Image));
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.SetParent(rect, false);
        iconRect.anchorMin = new Vector2(0.015f, 0.12f);
        iconRect.anchorMax = new Vector2(0.13f, 0.88f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;
        Image icon = iconObject.GetComponent<Image>();
        icon.sprite = data.productIcon;
        icon.preserveAspect = true;
        icon.color = data.productIcon != null ? Color.white : new Color(0.18f, 0.28f, 0.34f);
        icon.raycastTarget = false;
        if (data.productIcon == null)
        {
            TMP_Text placeholder = CreateText(iconRect, "NO IMAGE", 15, FontStyle.Bold,
                Vector2.zero, Vector2.one, TextAnchor.MiddleCenter, Color.white);
            placeholder.raycastTarget = false;
        }

        // On first setup, start the editable selling price at the supplier's buy cost.
        // Once the player has chosen a selling price, keep showing that custom value.
        float baseSellPrice = database.HasCustomSellPrice(data.productId)
            ? database.GetBaseSellPrice(data.productId)
            : data.buyPrice;
        float discountPercent = database.GetDiscountPercent(data.productId);
        CreateText(rect, data.productName, 20, FontStyle.Bold,
            new Vector2(0.15f, 0.61f), new Vector2(0.34f, 0.94f), TextAnchor.MiddleLeft, Color.white);
        CreateText(rect, "IN STOCK: " + stock, 18, FontStyle.Bold,
            new Vector2(0.15f, 0.34f), new Vector2(0.34f, 0.60f), TextAnchor.MiddleLeft,
            new Color(0.45f, 1f, 0.68f));
        CreateText(rect,
            "BUY / UNIT: " + data.buyPrice.ToString("0.##") +
            "\nBUY / CARTON: " + data.PackCost.ToString("0.##") +
            "\nMARKET / UNIT: " + data.marketPrice.ToString("0.##"),
            15, FontStyle.Normal,
            new Vector2(0.35f, 0.25f), new Vector2(0.54f, 0.94f), TextAnchor.MiddleLeft, Color.white);

        CreateText(rect, "YOUR SELL PRICE", 19, FontStyle.Bold,
            new Vector2(0.57f, 0.66f), new Vector2(0.72f, 0.92f), TextAnchor.MiddleCenter, Color.white);
        TMP_InputField priceInput = CreatePriceInput(rect, "SellPriceInput", baseSellPrice.ToString("0.##"),
            new Vector2(0.57f, 0.35f), new Vector2(0.72f, 0.64f));

        CreateText(rect, "DISCOUNT %", 19, FontStyle.Bold,
            new Vector2(0.73f, 0.66f), new Vector2(0.88f, 0.92f), TextAnchor.MiddleCenter, Color.white);
        TMP_InputField discountInput = CreatePriceInput(rect, "DiscountInput", discountPercent.ToString("0.##"),
            new Vector2(0.73f, 0.35f), new Vector2(0.88f, 0.64f));

        TMP_Text summaryLabel = CreateText(rect, "", 18, FontStyle.Bold,
            new Vector2(0.15f, 0.04f), new Vector2(0.99f, 0.28f),
            TextAnchor.MiddleLeft, Color.white);

        priceInput.onValueChanged.AddListener(_ =>
            UpdatePriceSummary(data, priceInput, discountInput, stock, summaryLabel));
        discountInput.onValueChanged.AddListener(_ =>
            UpdatePriceSummary(data, priceInput, discountInput, stock, summaryLabel));

        priceInput.onEndEdit.AddListener(_ =>
            SaveProductPricing(data, priceInput, discountInput, database, stock, summaryLabel));
        discountInput.onEndEdit.AddListener(_ =>
            SaveProductPricing(data, priceInput, discountInput, database, stock, summaryLabel));

        UpdatePriceSummary(data, priceInput, discountInput, stock, summaryLabel);
    }

    private static TMP_InputField CreatePriceInput(RectTransform parent, string objectName, string value,
        Vector2 anchorMin, Vector2 anchorMax)
    {
        GameObject fieldObject = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
        RectTransform fieldRect = fieldObject.GetComponent<RectTransform>();
        fieldRect.SetParent(parent, false);
        fieldRect.anchorMin = anchorMin;
        fieldRect.anchorMax = anchorMax;
        fieldRect.offsetMin = new Vector2(5f, 3f);
        fieldRect.offsetMax = new Vector2(-5f, -3f);

        Image background = fieldObject.GetComponent<Image>();
        background.color = new Color(0.92f, 0.95f, 0.97f, 1f);
        background.raycastTarget = true;

        TMP_InputField input = fieldObject.GetComponent<TMP_InputField>();
        input.targetGraphic = background;
        input.caretColor = new Color(0.03f, 0.12f, 0.20f, 1f);
        input.customCaretColor = true;
        input.caretWidth = 3;
        input.selectionColor = new Color(0.20f, 0.55f, 0.95f, 0.45f);
        input.contentType = TMP_InputField.ContentType.DecimalNumber;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = 5;
        input.onValueChanged.AddListener(v => LimitInputToFourDigits(input, v));
        input.navigation = new Navigation { mode = Navigation.Mode.None };

        // Proper viewport: TMP's caret and selection need a separate clipped viewport,
        // not the text object's own RectTransform.
        GameObject viewportObject = new GameObject("TextViewport", typeof(RectTransform), typeof(RectMask2D));
        RectTransform viewportRect = viewportObject.GetComponent<RectTransform>();
        viewportRect.SetParent(fieldRect, false);
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = new Vector2(8f, 2f);
        viewportRect.offsetMax = new Vector2(-8f, -2f);

        GameObject textObject = new GameObject("TMP_Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.SetParent(viewportRect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = 19;
        text.color = new Color(0.05f, 0.10f, 0.14f);
        text.alignment = TextAlignmentOptions.Center;
        text.richText = false;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        input.textComponent = text;
        input.textViewport = viewportRect;

        GameObject placeholderObject = new GameObject("Placeholder", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform placeholderRect = placeholderObject.GetComponent<RectTransform>();
        placeholderRect.SetParent(viewportRect, false);
        placeholderRect.anchorMin = Vector2.zero;
        placeholderRect.anchorMax = Vector2.one;
        placeholderRect.offsetMin = Vector2.zero;
        placeholderRect.offsetMax = Vector2.zero;
        TextMeshProUGUI placeholder = placeholderObject.GetComponent<TextMeshProUGUI>();
        placeholder.font = text.font;
        placeholder.fontSize = 15;
        placeholder.fontStyle = FontStyles.Italic;
        placeholder.color = new Color(0.45f, 0.50f, 0.55f);
        placeholder.alignment = TextAlignmentOptions.Center;
        placeholder.text = "0";
        placeholder.raycastTarget = false;
        input.placeholder = placeholder;
        input.text = value;

        Color normalColor = new Color(0.92f, 0.95f, 0.97f, 1f);
        Color selectedColor = new Color(0.72f, 0.86f, 1f, 1f);
        input.onSelect.AddListener(_ => background.color = selectedColor);
        input.onDeselect.AddListener(_ => background.color = normalColor);
        return input;
    }
    private static void LimitInputToFourDigits(TMP_InputField input, string value)
    {
        if (input == null || string.IsNullOrEmpty(value))
            return;

        int digitCount = 0;
        bool decimalFound = false;
        System.Text.StringBuilder filtered = new System.Text.StringBuilder(5);

        foreach (char character in value)
        {
            if (character >= '0' && character <= '9')
            {
                if (digitCount >= 4)
                    continue;

                filtered.Append(character);
                digitCount++;
            }
            else if ((character == '.' || character == ',') && !decimalFound)
            {
                filtered.Append('.');
                decimalFound = true;
            }
        }

        string result = filtered.ToString();
        if (result != value)
        {
            int caret = Mathf.Min(input.caretPosition, result.Length);
            input.SetTextWithoutNotify(result);
            input.caretPosition = caret;
            input.stringPosition = caret;
        }
    }

    private Dictionary<ProductData, int> BuildStockSnapshot()
    {
        Dictionary<ProductData, int> stock = new Dictionary<ProductData, int>();
        HashSet<Transform> countedProducts = new HashSet<Transform>();

        // Products physically stocked on shelves.
        ShelfZone[] zones = FindObjectsOfType<ShelfZone>();
        foreach (ShelfZone zone in zones)
        {
            if (zone == null) continue;
            foreach (Transform stored in zone.Products)
            {
                if (stored == null || !countedProducts.Add(stored)) continue;
                ProductItem item = stored.GetComponent<ProductItem>();
                if (item != null && item.Data != null)
                    AddStock(stock, item.Data, 1);
            }
        }

        // Remaining units in cartons, including stock cartons in the storage area.
        ProductBox[] cartons = FindObjectsOfType<ProductBox>();
        foreach (ProductBox carton in cartons)
        {
            if (carton == null || carton.Data == null) continue;
            AddStock(stock, carton.Data, Mathf.Max(0, carton.RemainingCount));
        }

        return stock;
    }

    private static void AddStock(Dictionary<ProductData, int> stock, ProductData data, int amount)
    {
        if (data == null || amount <= 0) return;
        stock.TryGetValue(data, out int current);
        stock[data] = current + amount;
    }

    private void UpdatePriceSummary(ProductData data, TMP_InputField priceInput,
        TMP_InputField discountInput, int stock, TMP_Text summaryLabel)
    {
        if (data == null || priceInput == null || discountInput == null || summaryLabel == null)
            return;

        bool validPrice = float.TryParse(priceInput.text, NumberStyles.Float,
            CultureInfo.InvariantCulture, out float basePrice) &&
            !float.IsNaN(basePrice) && !float.IsInfinity(basePrice) && basePrice >= 0f;
        bool validDiscount = float.TryParse(discountInput.text, NumberStyles.Float,
            CultureInfo.InvariantCulture, out float discount) &&
            !float.IsNaN(discount) && !float.IsInfinity(discount);

        if (!validPrice || !validDiscount)
        {
            summaryLabel.text = "ENTER VALID PRICE AND DISCOUNT";
            summaryLabel.color = Color.white;
            return;
        }

        discount = Mathf.Clamp(discount, 0f, 100f);
        float finalPrice = basePrice * (1f - discount / 100f);
        float profitPerUnit = finalPrice - data.buyPrice;
        float totalProfit = profitPerUnit * stock;

        summaryLabel.text = "FINAL PRICE: " + finalPrice.ToString("0.##") +
            "     |     PROFIT / UNIT: " + profitPerUnit.ToString("0.##") +
            "     |     TOTAL PROFIT: " + totalProfit.ToString("0.##");
        summaryLabel.color = Mathf.Approximately(profitPerUnit, 0f)
            ? Color.white
            : (profitPerUnit > 0f ? new Color(0.45f, 1f, 0.68f) : new Color(1f, 0.35f, 0.35f));
    }

    private void SaveProductPricing(ProductData data, TMP_InputField priceInput,
        TMP_InputField discountInput, ProductDatabase database, int stock, TMP_Text summaryLabel)
    {
        if (data == null || priceInput == null || discountInput == null || database == null)
            return;

        if (!float.TryParse(priceInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out float basePrice) ||
            float.IsNaN(basePrice) || float.IsInfinity(basePrice) || basePrice < 0f ||
            !float.TryParse(discountInput.text, NumberStyles.Float, CultureInfo.InvariantCulture, out float discount) ||
            float.IsNaN(discount) || float.IsInfinity(discount))
        {
            SetStatus("ENTER VALID PRICE AND DISCOUNT VALUES.");
            return;
        }

        discount = Mathf.Clamp(discount, 0f, 100f);
        database.SetPricing(data.productId, basePrice, discount);
        UpdatePriceSummary(data, priceInput, discountInput, stock, summaryLabel);
        SetStatus(data.productName + " PRICING SAVED AUTOMATICALLY.");
        // Do not rebuild the page here: rebuilding resets the ScrollRect to the top
        // and destroys the active input field/caret while the player is editing.
    }

    private void BuildStorePage()
    {
        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.77f, 0.91f), new Vector2(0.975f, 0.99f), new Color(0.14f, 0.30f, 0.40f), Color.white, () => ShowPage("Main"));
        CreateText(contentArea, "AVAILABLE PRODUCTS", 32, FontStyle.Bold,
            new Vector2(0.025f, 0.91f), new Vector2(0.70f, 0.99f), TextAnchor.MiddleLeft, ink);

        // Category tabs use the exact ProductCategory values assigned on ProductData assets.
        string[] labels = { "ALL", "SHELF", "FRIDGE", "FREEZER", "VEGETABLES", "BAKERY", "CAKES" };
        ProductCategory[] categories = {
            ProductCategory.Shelf, ProductCategory.Shelf, ProductCategory.Fridge,
            ProductCategory.Freezer, ProductCategory.Vegetables, ProductCategory.Bakery,
            ProductCategory.Cakes
        };
        int tabCount = labels.Length;
        float left = 0.02f;
        float right = 0.98f;
        float gap = 0.012f;
        float tabWidth = (right - left - gap * (tabCount - 1)) / tabCount;

        for (int i = 0; i < tabCount; i++)
        {
            int tabIndex = i;
            bool active = i == 0 ? showAllCategories : (!showAllCategories && selectedCategory == categories[i]);
            Color tabColor = active ? green : new Color(0.14f, 0.30f, 0.40f);
            Color textColor = Color.white;
            float xMin = left + i * (tabWidth + gap);
            float xMax = xMin + tabWidth;
            CreateButton(contentArea, labels[i],
                new Vector2(xMin, 0.79f), new Vector2(xMax, 0.88f),
                tabColor, textColor, () =>
                {
                    if (tabIndex == 0) showAllCategories = true;
                    else { showAllCategories = false; selectedCategory = categories[tabIndex]; }
                    BuildStorePageRefresh();
                });
        }

        CreateScrollArea(contentArea, new Vector2(0.02f, 0.04f), new Vector2(0.98f, 0.76f),
            out RectTransform content);
        if (productDatabase == null || productDatabase.Products.Count == 0)
        {
            CreateText(content, "NO PRODUCTS FOUND IN PRODUCT DATABASE.", 28, FontStyle.Bold,
                new Vector2(0.05f, 0.7f), new Vector2(0.95f, 0.9f), TextAnchor.MiddleCenter, muted);
            return;
        }

        selectedQuantityLabels.Clear();
        int visibleProducts = 0;
        foreach (ProductData data in productDatabase.Products)
        {
            if (data == null || data.productPrefab == null || !IsProductUnlockedForComputer(data))
                continue;
            if (!showAllCategories && data.category != selectedCategory)
                continue;

            visibleProducts++;
            if (!selectedQuantities.ContainsKey(data))
                selectedQuantities[data] = 1;
            CreateStoreProductRow(content, data);
        }

        if (visibleProducts == 0)
            CreateText(content, "NO PRODUCTS IN THIS CATEGORY.", 26, FontStyle.Bold,
                new Vector2(0.05f, 0.7f), new Vector2(0.95f, 0.9f), TextAnchor.MiddleCenter, muted);
    }

    private void BuildStorePageRefresh()
    {
        ClearContent();
        SetStatus(string.Empty);
        RefreshHeader();
        BuildStorePage();
    }

    private void CreateStoreProductRow(RectTransform parent, ProductData data)
    {
        Image row = CreatePanel(parent, "StoreProduct_" + data.productId,
            new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.22f, 0.34f, 1f));
        row.raycastTarget = false;

        LayoutElement element = row.gameObject.AddComponent<LayoutElement>();
        element.minHeight = 150f;
        element.preferredHeight = 150f;

        RectTransform r = row.rectTransform;

        // Product image: manually assigned on the ProductData asset.
        GameObject iconObject = new GameObject("ProductIcon", typeof(RectTransform), typeof(Image));
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.SetParent(r, false);
        iconRect.anchorMin = new Vector2(0.025f, 0.10f);
        iconRect.anchorMax = new Vector2(0.25f, 0.90f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;
        Image icon = iconObject.GetComponent<Image>();
        icon.sprite = data.productIcon;
        icon.preserveAspect = true;
        icon.color = data.productIcon != null ? Color.white : new Color(0.18f, 0.28f, 0.34f, 1f);
        icon.raycastTarget = false;

        if (data.productIcon == null)
        {
            TMP_Text placeholder = CreateText(iconRect, "NO IMAGE", 18, FontStyle.Bold,
                Vector2.zero, Vector2.one, TextAnchor.MiddleCenter, new Color(0.75f, 0.82f, 0.86f));
            placeholder.raycastTarget = false;
        }

        CreateText(r, data.productName, 26, FontStyle.Bold,
            new Vector2(0.28f, 0.65f), new Vector2(0.56f, 0.92f),
            TextAnchor.MiddleLeft, Color.white);
        CreateText(r, data.category.ToString().ToUpperInvariant(), 17, FontStyle.Normal,
            new Vector2(0.28f, 0.48f), new Vector2(0.56f, 0.65f),
            TextAnchor.MiddleLeft, new Color(0.70f, 0.84f, 0.90f));
        CreateText(r, "PACK: " + data.packSize + " UNITS",
            18, FontStyle.Normal, new Vector2(0.28f, 0.22f), new Vector2(0.56f, 0.46f),
            TextAnchor.MiddleLeft, Color.white);
        CreateText(r, "CARTON PRICE  " + data.PackCost.ToString("0.##"),
            20, FontStyle.Bold, new Vector2(0.28f, 0.06f), new Vector2(0.56f, 0.22f),
            TextAnchor.MiddleLeft, new Color(0.38f, 1f, 0.65f));

        LevelRewardBridge rewardBridge = LevelRewardBridge.Instance;
        int requiredLevel = rewardBridge != null && data.productPrefab != null
            ? rewardBridge.GetRequiredLevelForProduct(data.productPrefab.name) : 0;
        bool productLocked = rewardBridge != null && requiredLevel > 0 &&
            !rewardBridge.IsUnlocked(data.productPrefab.name);

        if (productLocked)
        {
            CreateText(r, "LOCKED - OPENS AT LEVEL " + requiredLevel, 19, FontStyle.Bold,
                new Vector2(0.59f, 0.12f), new Vector2(0.975f, 0.88f),
                TextAnchor.MiddleCenter, new Color(1f, 0.72f, 0.30f));
            return;
        }

        CreateButton(r, "−", new Vector2(0.59f, 0.58f), new Vector2(0.65f, 0.90f),
            new Color(0.14f, 0.30f, 0.40f), Color.white, () => ChangeSelectedQuantity(data, -1));
        TMP_Text quantity = CreateText(r, selectedQuantities[data].ToString(), 27, FontStyle.Bold,
            new Vector2(0.65f, 0.58f), new Vector2(0.71f, 0.90f),
            TextAnchor.MiddleCenter, Color.white);
        selectedQuantityLabels[data] = quantity;
        CreateButton(r, "+", new Vector2(0.71f, 0.58f), new Vector2(0.77f, 0.90f),
            new Color(0.14f, 0.30f, 0.40f), Color.white, () => ChangeSelectedQuantity(data, 1));

        CreateButton(r, "ADD TO CART", new Vector2(0.59f, 0.10f), new Vector2(0.975f, 0.48f),
            new Color(0.03f, 0.68f, 0.26f), Color.white, () => AddToCart(data));
    }

    private void ChangeSelectedQuantity(ProductData data, int delta)
    {
        selectedQuantities[data] = Mathf.Clamp(selectedQuantities[data] + delta, 1, 10);
        if (selectedQuantityLabels.TryGetValue(data, out TMP_Text label) && label != null)
            label.text = selectedQuantities[data].ToString();
    }

    private void AddToCart(ProductData data)
    {
        int amount = selectedQuantities.TryGetValue(data, out int value) ? value : 1;
        int alreadyForProduct = cart.TryGetValue(data, out int old) ? old : 0;
        int currentTotal = GetCartCartonCount();
        int allowedForProduct = Mathf.Max(0, 10 - alreadyForProduct);
        int allowedOverall = Mathf.Max(0, 50 - currentTotal);
        int accepted = Mathf.Min(amount, allowedForProduct, allowedOverall);

        if (accepted <= 0)
        {
            SetStatus(alreadyForProduct >= 10
                ? "MAXIMUM 10 CARTONS PER PRODUCT."
                : "CART LIMIT REACHED: 50 CARTONS.");
            return;
        }

        cart[data] = alreadyForProduct + accepted;
        RefreshHeader();
        SetStatus(accepted < amount
            ? "ADDED " + accepted + ". LIMITS: 10 PER PRODUCT / 50 TOTAL."
            : "ADDED " + accepted + " CARTON(S) OF " + data.productName + " TO CART.");
    }

    private void BuildFurniturePage()
    {
        CreateText(contentArea, "FURNITURE STORE", 32, FontStyle.Bold, new Vector2(0.025f, 0.90f), new Vector2(0.72f, 0.99f), TextAnchor.MiddleLeft, ink);
        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.77f, 0.90f), new Vector2(0.975f, 0.99f), new Color(0.14f, 0.30f, 0.40f), Color.white, () => ShowPage("Main"));
        if (furnitureCatalog == null || furnitureCatalog.items == null || furnitureCatalog.items.Count == 0)
        { CreateText(contentArea, "FURNITURE CATALOG NOT ASSIGNED OR EMPTY.", 25, FontStyle.Bold, new Vector2(0.05f, 0.40f), new Vector2(0.95f, 0.65f), TextAnchor.MiddleCenter, muted); return; }
        CreateScrollArea(contentArea, new Vector2(0.02f, 0.04f), new Vector2(0.98f, 0.87f), out RectTransform list);
        foreach (FurnitureShopItem item in furnitureCatalog.items)
        {
            if (item == null || item.prefab == null) continue;
            Image row=CreatePanel(list,"Furniture_"+item.itemName,new Vector2(.5f,.5f),Vector2.zero,Vector2.zero,Color.white);row.raycastTarget=false;
            LayoutElement le=row.gameObject.AddComponent<LayoutElement>();le.minHeight=110;le.preferredHeight=110;RectTransform rect=row.rectTransform;
            if(item.icon!=null){GameObject g=new GameObject("Icon",typeof(RectTransform),typeof(Image));RectTransform ir=g.GetComponent<RectTransform>();ir.SetParent(rect,false);ir.anchorMin=new Vector2(.02f,.12f);ir.anchorMax=new Vector2(.18f,.88f);ir.offsetMin=Vector2.zero;ir.offsetMax=Vector2.zero;Image im=g.GetComponent<Image>();im.sprite=item.icon;im.preserveAspect=true;im.raycastTarget=false;}
            CreateText(rect,item.itemName,22,FontStyle.Bold,new Vector2(.20f,.25f),new Vector2(.52f,.75f),TextAnchor.MiddleLeft,ink);
            CreateText(rect,"PRICE: "+item.price.ToString("0.##"),20,FontStyle.Normal,new Vector2(.53f,.25f),new Vector2(.72f,.75f),TextAnchor.MiddleCenter,muted);
            CreateButton(rect,"ADD TO CART",new Vector2(.75f,.20f),new Vector2(.97f,.80f),green,Color.white,()=>AddFurnitureToCart(item));
        }
    }
    private void AddFurnitureToCart(FurnitureShopItem item)
    {
        if (item == null || item.prefab == null) { SetStatus("INVALID FURNITURE ITEM."); return; }
        furnitureCart.TryGetValue(item, out int amount);
        int total = GetTotalCartItemCount();
        if (amount >= 10) { SetStatus("MAXIMUM 10 UNITS PER FURNITURE."); return; }
        if (total >= 50) { SetStatus("CART LIMIT REACHED: 50 ITEMS TOTAL."); return; }
        furnitureCart[item] = amount + 1;
        ShowPage("Furniture");
        SetStatus(item.itemName + " ADDED TO CART.");
    }
    private void ChangeFurnitureQuantity(FurnitureShopItem item, int delta)
    {
        if (!furnitureCart.TryGetValue(item, out int amount)) return;
        if (delta > 0 && GetTotalCartItemCount() >= 50) { SetStatus("CART LIMIT REACHED: 50 ITEMS TOTAL."); return; }
        amount += delta;
        if (amount <= 0) furnitureCart.Remove(item);
        else furnitureCart[item] = Mathf.Min(amount, 10);
        ShowPage("Cart");
    }
    private void CreateFurnitureCartRow(RectTransform parent,FurnitureShopItem item,int amount)
    {
        Image row=CreatePanel(parent,"FurnitureCart_"+item.itemName,new Vector2(.5f,.5f),Vector2.zero,Vector2.zero,Color.white);row.raycastTarget=false;
        LayoutElement e=row.gameObject.AddComponent<LayoutElement>();e.minHeight=76;e.preferredHeight=76;RectTransform r=row.rectTransform;
        CreateText(r,item.itemName+" × "+amount,24,FontStyle.Bold,new Vector2(.025f,.15f),new Vector2(.55f,.85f),TextAnchor.MiddleLeft,ink);
        CreateText(r,"TOTAL: "+(item.price*amount).ToString("0.##"),22,FontStyle.Normal,new Vector2(.56f,.15f),new Vector2(.80f,.85f),TextAnchor.MiddleCenter,muted);
        CreateButton(r,"−",new Vector2(.83f,.18f),new Vector2(.89f,.82f),new Color(.86f,.89f,.92f),ink,()=>ChangeFurnitureQuantity(item,-1));
        CreateButton(r,"+",new Vector2(.90f,.18f),new Vector2(.96f,.82f),new Color(.86f,.89f,.92f),ink,()=>ChangeFurnitureQuantity(item,1));
    }
    private float CalculateFurnitureCartTotal(){float total=0;foreach(var e in furnitureCart)if(e.Key!=null)total+=e.Key.price*e.Value;return total;}
    
    private void BuildCartPage()
    {
        CreateText(contentArea, "SHOPPING CART", 32, FontStyle.Bold,
            new Vector2(0.025f, 0.91f), new Vector2(0.70f, 0.99f), TextAnchor.MiddleLeft, ink);

        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.76f, 0.91f), new Vector2(0.975f, 0.99f),
            new Color(0.84f, 0.89f, 0.93f), ink, () => ShowPage("Main"));

        if (cart.Count == 0 && furnitureCart.Count == 0)
        {
            CreateText(contentArea, "YOUR CART IS EMPTY. GO TO STORE TO ADD PRODUCTS OR FURNITURE.",
                27, FontStyle.Bold, new Vector2(0.06f, 0.48f), new Vector2(0.94f, 0.72f),
                TextAnchor.MiddleCenter, muted);
            return;
        }

        CreateScrollArea(contentArea, new Vector2(0.02f, 0.20f), new Vector2(0.98f, 0.88f),
            out RectTransform content);

        foreach (KeyValuePair<ProductData, int> entry in cart)
        { if (entry.Key != null) CreateCartRow(content, entry.Key, entry.Value); }
        foreach (KeyValuePair<FurnitureShopItem,int> entry in furnitureCart) if(entry.Key!=null) CreateFurnitureCartRow(content,entry.Key,entry.Value);

        float total = CalculateCartTotal() + CalculateFurnitureCartTotal();
        CreateText(contentArea, "CART TOTAL: " + total.ToString("0.##"),
            20, FontStyle.Bold, new Vector2(0.03f, 0.08f), new Vector2(0.55f, 0.18f),
            TextAnchor.MiddleLeft, ink);
        CreateButton(contentArea, "PLACE ORDER", new Vector2(0.70f, 0.055f), new Vector2(0.975f, 0.18f),
            green, Color.white, PlaceOrder);
    }

    private void CreateCartRow(RectTransform parent, ProductData data, int amount)
    {
        Image row = CreatePanel(parent, "Cart_" + data.productId,
            new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, Color.white);
        row.raycastTarget = false;

        LayoutElement element = row.gameObject.AddComponent<LayoutElement>();
        element.minHeight = 76f;
        element.preferredHeight = 76f;

        RectTransform r = row.rectTransform;
        CreateText(r, data.productName + "  ×  " + amount, 27, FontStyle.Bold,
            new Vector2(0.025f, 0.15f), new Vector2(0.55f, 0.85f), TextAnchor.MiddleLeft, ink);
        CreateText(r, "TOTAL: " + (data.PackCost * amount).ToString("0.##"),
            24, FontStyle.Normal, new Vector2(0.56f, 0.15f), new Vector2(0.80f, 0.85f),
            TextAnchor.MiddleCenter, muted);
        CreateButton(r, "−", new Vector2(0.83f, 0.18f), new Vector2(0.89f, 0.82f),
            new Color(0.86f, 0.89f, 0.92f), ink, () => ChangeCartQuantity(data, -1));
        CreateButton(r, "+", new Vector2(0.90f, 0.18f), new Vector2(0.96f, 0.82f),
            new Color(0.86f, 0.89f, 0.92f), ink, () => ChangeCartQuantity(data, 1));
    }

    private void ChangeCartQuantity(ProductData data, int delta)
    {
        if (!cart.TryGetValue(data, out int amount))
            return;

        amount += delta;
        if (amount <= 0)
            cart.Remove(data);
        else
        {
            int otherCartons = GetCartCartonCount() - cart[data];
            amount = Mathf.Min(amount, 10, Mathf.Max(0, 50 - otherCartons));
            if (amount <= 0) cart.Remove(data);
            else cart[data] = amount;
        }

        ShowPage("Cart");
    }

    private void BuildOrdersPage()
    {
        CreateText(contentArea, "ORDER HISTORY", 32, FontStyle.Bold,
            new Vector2(0.025f, 0.91f), new Vector2(0.70f, 0.99f), TextAnchor.MiddleLeft, ink);

        CreateButton(contentArea, "BACK TO MAIN", new Vector2(0.76f, 0.91f), new Vector2(0.975f, 0.99f),
            new Color(0.84f, 0.89f, 0.93f), ink, () => ShowPage("Main"));

        if (orderHistory.Count == 0)
        {
            CreateText(contentArea, "NO PURCHASED ORDERS YET.", 27, FontStyle.Bold,
                new Vector2(0.06f, 0.48f), new Vector2(0.94f, 0.72f),
                TextAnchor.MiddleCenter, muted);
            return;
        }

        CreateScrollArea(contentArea, new Vector2(0.02f, 0.04f), new Vector2(0.98f, 0.88f),
            out RectTransform content);

        for (int i = orderHistory.Count - 1; i >= 0; i--)
        {
            OrderEntry order = orderHistory[i];
            Image row = CreatePanel(content, "Order_" + i, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, Color.white);
            row.raycastTarget = false;

            LayoutElement element = row.gameObject.AddComponent<LayoutElement>();
            element.minHeight = 74f;
            element.preferredHeight = 74f;
            RectTransform r = row.rectTransform;

            CreateText(r, order.productName + "  ×  " + order.quantity, 27, FontStyle.Bold,
                new Vector2(0.025f, 0.15f), new Vector2(0.58f, 0.85f), TextAnchor.MiddleLeft, ink);
            CreateText(r, order.time, 21, FontStyle.Normal,
                new Vector2(0.59f, 0.15f), new Vector2(0.80f, 0.85f), TextAnchor.MiddleCenter, muted);
            CreateText(r, order.total.ToString("0.##"), 25, FontStyle.Bold,
                new Vector2(0.81f, 0.15f), new Vector2(0.97f, 0.85f), TextAnchor.MiddleCenter, green);
        }
    }

    private void PlaceOrder()
    {
        if(cart.Count==0 && furnitureCart.Count==0){SetStatus("YOUR CART IS EMPTY.");return;}
        if(cart.Count>0 && (productBoxPrefab==null||deliveryPoint==null)){SetStatus("ASSIGN PRODUCT BOX PREFAB AND DELIVERY POINT.");return;}
        if(furnitureCart.Count>0 && furnitureDeliveryPoint==null){SetStatus("ASSIGN FURNITURE DELIVERY POINT IN THE INSPECTOR.");return;}
        int stored=CountStoredCartons(), cartons=GetCartCartonCount();
        if(cartons>0 && stored+cartons>storageCapacity){SetStatus("STORAGE FULL. "+stored+"/"+storageCapacity+" CARTONS.");RefreshHeader();return;}
        float raw=CalculateCartTotal()+CalculateFurnitureCartTotal();MoneyManager money=MoneyManager.Instance;
        if(money==null){SetStatus("MONEY MANAGER IS NOT AVAILABLE.");return;}
        float final=money.ApplySupplierDiscount(raw);
        if(money.Balance<final){SetStatus("INSUFFICIENT FUNDS. REQUIRED: "+final.ToString("0.##")+" | AVAILABLE: "+money.Balance.ToString("0.##"));return;}
        foreach(var e in cart)if(e.Key==null||e.Key.productPrefab==null||e.Value<=0){SetStatus("INVALID PRODUCT IN CART.");return;}
        foreach(var e in furnitureCart)if(e.Key==null||e.Key.prefab==null||e.Value<=0){SetStatus("INVALID FURNITURE IN CART.");return;}
        if(cartons>0){
            int perRow=Mathf.Max(1,cartonsPerRow),depthRows=10;float heightLimit=4f,step=Mathf.Max(.45f,cartonSpacingY);
            int perLevel=perRow*depthRows,maxLevels=Mathf.Max(1,Mathf.FloorToInt((heightLimit-spawnLift)/step)+1);
            if(stored+cartons>perLevel*maxLevels){SetStatus("RECEIVING AREA HEIGHT LIMIT REACHED.");return;}
        }
        if(!money.TryPurchaseStock(raw,"Supplier order (products and furniture)",out final)){SetStatus("INSUFFICIENT FUNDS.");RefreshHeader();return;}
        AudioManager.PlayOrderConfirmed();
        int index=stored,perRow2=Mathf.Max(1,cartonsPerRow),perLevel2=perRow2*10;float step2=Mathf.Max(.45f,cartonSpacingY);
        foreach(var e in cart){
            ProductData d=e.Key;orderHistory.Add(new OrderEntry{productName=d.productName,quantity=e.Value,total=money.ApplySupplierDiscount(d.PackCost*e.Value),time=DateTime.Now.ToString("HH:mm")});
            for(int n=0;n<e.Value;n++){int column=index%perRow2,slot=index%perLevel2,depth=slot/perRow2,level=index/perLevel2;
                Vector3 p=deliveryPoint.position+deliveryPoint.right*(column*cartonSpacingX)+deliveryPoint.forward*(depth*cartonSpacingZ)+Vector3.up*(spawnLift+level*step2);
                try{ProductBox box=Instantiate(productBoxPrefab,p,deliveryPoint.rotation);box.SetProduct(d,d.packSize);}catch(Exception ex){Debug.LogError("[Order] Carton spawn failed: "+ex);}index++;}
        }
        foreach(var e in furnitureCart){
            FurnitureShopItem item=e.Key;orderHistory.Add(new OrderEntry{productName=item.itemName,quantity=e.Value,total=money.ApplySupplierDiscount(item.price*e.Value),time=DateTime.Now.ToString("HH:mm")});
            for(int n=0;n<e.Value;n++)
            {
                Vector3 p = furnitureDeliveryPoint.position
                    + furnitureDeliveryPoint.right * (n % 4 * 1.1f)
                    + furnitureDeliveryPoint.forward * (n / 4 * 1.1f);
                GameObject cartonObject = new GameObject("FurnitureCarton_" + item.itemName);
                cartonObject.transform.SetPositionAndRotation(p, furnitureDeliveryPoint.rotation);
                cartonObject.AddComponent<Rigidbody>();
                cartonObject.AddComponent<BoxCollider>();
                FurnitureShippingBox shippingBox = cartonObject.AddComponent<FurnitureShippingBox>();
                shippingBox.Initialize(item.prefab, item.itemName);
            }
        }
        int purchasedCartons = cartons;
        cart.Clear();furnitureCart.Clear();RefreshHeader();ShowPage("Orders");SetStatus("ORDER CONFIRMED. ITEMS DELIVERED TO RECEIVING AREAS.");
        LevelProgressionManager.Instance?.AwardCartonPurchaseXP(purchasedCartons);
    }
    
    private int CountStoredCartons()
    {
        if (deliveryPoint == null) return 0;
        ProductBox[] cartons = FindObjectsOfType<ProductBox>();
        int count = 0;
        float radiusSq = storageRadius * storageRadius;
        foreach (ProductBox carton in cartons)
        {
            if (carton == null) continue;
            if ((carton.transform.position - deliveryPoint.position).sqrMagnitude <= radiusSq)
                count++;
        }
        return count;
    }

    private int GetCartCartonCount()
    {
        int count = 0;
        foreach (int value in cart.Values)
            count += value;
        return count;
    }

    // Furniture purchases share the same 50-item cart limit as product cartons.
    private int GetTotalCartItemCount()
    {
        return GetCartCartonCount() + GetFurnitureCartItemCount();
    }

    private int GetFurnitureCartItemCount()
    {
        int count = 0;
        foreach (int value in furnitureCart.Values)
            count += value;
        return count;
    }

    private float CalculateCartTotal()
    {
        float total = 0f;
        foreach (KeyValuePair<ProductData, int> entry in cart)
            if (entry.Key != null)
                total += entry.Key.PackCost * entry.Value;
        return total;
    }

    private void RefreshHeader()
    {
        if (cartCountLabel != null)
        {
            cartCountLabel.text = GetTotalCartItemCount() + " / 50";
            if (storageCountLabel != null)
                storageCountLabel.text = "STORAGE: " + CountStoredCartons() + " / " + storageCapacity;
        }
    }

    private void ClearContent()
    {
        for (int i = contentArea.childCount - 1; i >= 0; i--)
        {
            GameObject child = contentArea.GetChild(i).gameObject;
            // Destroy() is delayed until the end of the frame. Deactivate and detach first so the
            // old buttons can never be hit by a raycast (or sit under the new ones) in the meantime.
            child.SetActive(false);
            child.transform.SetParent(null, false);
            Destroy(child);
        }
    }

    private void SetStatus(string message)
    {
        if (statusLabel != null)
            statusLabel.text = message;
    }

    private static GameObject CreateScrollArea(RectTransform parent, Vector2 anchorMin,
        Vector2 anchorMax, out RectTransform contentRect)
    {
        GameObject scrollObject = new GameObject("ScrollArea",
            typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        RectTransform scrollRect = scrollObject.GetComponent<RectTransform>();
        scrollRect.SetParent(parent, false);
        scrollRect.anchorMin = anchorMin;
        scrollRect.anchorMax = anchorMax;
        scrollRect.offsetMin = Vector2.zero;
        scrollRect.offsetMax = Vector2.zero;
        scrollObject.GetComponent<Image>().color = new Color(0.88f, 0.91f, 0.94f, 1f);

        GameObject viewport = new GameObject("Viewport",
            typeof(RectTransform), typeof(Image), typeof(Mask));
        RectTransform viewportRect = viewport.GetComponent<RectTransform>();
        viewportRect.SetParent(scrollRect, false);
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;
        viewport.GetComponent<Image>().color = Color.white;
        viewport.GetComponent<Mask>().showMaskGraphic = false;

        GameObject content = new GameObject("Content",
            typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentRect = content.GetComponent<RectTransform>();
        contentRect.SetParent(viewportRect, false);
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = Vector2.one;
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;

        VerticalLayoutGroup layout = content.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(10, 10, 10, 10);
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scroll = scrollObject.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        return scrollObject;
    }

    private static Image CreatePanel(Transform parent, string objectName, Vector2 anchor,
        Vector2 anchoredPosition, Vector2 size, Color color)
    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = anchor;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static TextAlignmentOptions ConvertAlignment(TextAnchor alignment)
    {
        switch (alignment)
        {
            case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
            case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
            case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
            case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
            case TextAnchor.MiddleCenter: return TextAlignmentOptions.Center;
            case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
            case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
            case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
            case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
            default: return TextAlignmentOptions.Center;
        }
    }

    private static TMP_Text CreateText(Transform parent, string value, int fontSize, FontStyle style,
        Vector2 anchorMin, Vector2 anchorMax, TextAnchor alignment, Color color)
    {
        GameObject go = new GameObject("TMP_Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        TMP_Text text = go.GetComponent<TMP_Text>();
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style == FontStyle.Bold ? FontStyles.Bold : style == FontStyle.Italic ? FontStyles.Italic : style == FontStyle.BoldAndItalic ? (FontStyles.Bold | FontStyles.Italic) : FontStyles.Normal;
        text.alignment = ConvertAlignment(alignment);
        text.color = color;
        text.raycastTarget = false;
        return text;
    }

    private static Button CreateButton(Transform parent, string label, Vector2 anchorMin,
        Vector2 anchorMax, Color background, Color foreground, UnityEngine.Events.UnityAction action,
        int fontSize = 26)
    {
        GameObject go = new GameObject("Button_" + label, typeof(RectTransform),
            typeof(Image), typeof(Button));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Image image = go.GetComponent<Image>();
        image.color = background;
        image.raycastTarget = true;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.interactable = true;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        // Use Unity's standard Button click event. InputSystemUIInputModule
        // dispatches pointer clicks to this event; no EventTrigger or legacy
        // input polling is required.
        button.onClick.RemoveAllListeners();
        if (action != null)
            button.onClick.AddListener(action);

        TMP_Text text = CreateText(rect, label, fontSize, FontStyle.Bold,
            Vector2.zero, Vector2.one, TextAnchor.MiddleCenter, foreground);
        text.raycastTarget = false;
        text.enabled = true;

        rect.SetAsLastSibling();
        return button;
    }
}