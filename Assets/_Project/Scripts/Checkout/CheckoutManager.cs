using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class CheckoutManager : MonoBehaviour
{
    public static CheckoutManager Instance { get; private set; }
    public static CheckoutManager ActiveCheckout { get; private set; }
    public CustomerSystem Customers { get; private set; }
    private CheckoutStation station;
    public bool IsReservedByWorker => station != null && station.IsReservedByWorker;

    [Header("References")]
    public PlayerMovement playerMovement;
    public ProductInteraction productInteraction;
    public MobileJoystick mobileJoystick;
    public TouchLook touchLook;
    public ComputerInteraction computerInteraction;
    [Tooltip("Place this Transform exactly on the cashier monitor where the checkout UI should appear.")]
    public Transform checkoutScreenPoint;

    [Header("Checkout Position & UI")]
    public Transform cashierStandPoint;
    public GameObject exitButton;

    [Header("Sales")]
    [Min(0.5f)] public float scanDistance = 4f;

    private bool active;
    public bool IsActive => active;
    private bool interactionWasEnabled, joystickWasEnabled, touchLookWasEnabled;
    private CharacterController characterController;
    private Button exitUnityButton;
    private Camera playerCamera;
    private Transform baggingPoint;
    private int baggedProductCount;
    // Prevents a second payment call from committing the same scanned cart twice.
    private bool saleProcessing;
    private bool employeeCheckout;
    private bool paymentPending;
    private bool paymentBelongsToCustomer;
    private CheckoutPaymentUI paymentUI;
    public bool HasPendingPayment => paymentPending;
    public Transform PaymentScreenPoint => checkoutScreenPoint != null
        ? checkoutScreenPoint
        : (computerInteraction != null ? computerInteraction.screenSurface : null);
    public Camera PaymentCamera => playerCamera;

    private readonly Dictionary<ProductItem, ScannedProduct> scannedProducts = new Dictionary<ProductItem, ScannedProduct>();
    private GameObject salesCanvas;
    private GameObject salesPanel;
    private TMP_Text headerText;
    private TMP_Text itemsText;
    private TMP_Text totalText;
    private TMP_Text statusText;

    private sealed class ScannedProduct
    {
        public ProductItem item;
        public long priceCents;
    }

    private static readonly RaycastHit[] scanHitBuffer = new RaycastHit[48];

    void Awake()
    {
        if (GetComponent<CustomerSystem>() != null || Instance == null) Instance = this;
    }

    public void BindStation(CheckoutStation owner, Transform stand, Transform bagging, Transform ui)
    {
        station = owner;
        if (stand != null) cashierStandPoint = stand;
        if (bagging != null) baggingPoint = bagging;
        if (ui != null) checkoutScreenPoint = ui;
    }

    void Start()
    {
        CustomerSystem centralCustomers = CustomerSystem.Instance;
        CheckoutManager primary = centralCustomers != null
            ? centralCustomers.GetComponent<CheckoutManager>()
            : null;

        if (primary == null && centralCustomers == null && GetComponent<CustomerSystem>() != null)
            primary = this;

        if (primary != null && primary != this)
        {
            primary.ResolveReferences();
            playerMovement = primary.playerMovement;
            productInteraction = primary.productInteraction;
            mobileJoystick = primary.mobileJoystick;
            touchLook = primary.touchLook;
            computerInteraction = primary.computerInteraction;
            exitButton = primary.exitButton;
            playerCamera = primary.playerCamera;
        }

        ResolveReferences();
        Customers = centralCustomers != null ? centralCustomers : GetComponent<CustomerSystem>();
        if (Customers == null)
        {
            Debug.LogError("[CheckoutManager] The central CustomerSystem on the primary CheckoutManager is missing. No CustomerSystem will be created on this cashier.", this);
            enabled = false;
            return;
        }

        if (station != null)
            Customers.RegisterCheckoutStation(this, station.ScannerPoint, station.QueuePoint, cashierStandPoint);

        // Every register uses the primary manager's shared exit button and player references.

        if (playerMovement) characterController = playerMovement.GetComponent<CharacterController>();
        if (exitButton)
        {
            exitUnityButton = exitButton.GetComponent<Button>();
            if (!exitUnityButton) exitUnityButton = exitButton.GetComponentInChildren<Button>(true);
            if (exitUnityButton)
            {
                exitUnityButton.onClick.RemoveListener(ExitCheckout);
                exitUnityButton.onClick.AddListener(ExitCheckout);
            }
            exitButton.SetActive(false);
        }

        BuildSalesUI();
        paymentUI = GetComponent<CheckoutPaymentUI>();
        if (paymentUI == null) paymentUI = gameObject.AddComponent<CheckoutPaymentUI>();
        paymentUI.Initialize(this);
        RefreshSalesUI();
    }

    private void ResolveReferences()
    {
        // Only the primary CheckoutManager resolves player-wide scene references.
        // Register managers receive those exact references from the primary manager.
        bool isPrimaryManager = GetComponent<CustomerSystem>() != null;
        if (isPrimaryManager)
        {
            if (!playerMovement) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (!productInteraction) productInteraction = FindFirstObjectByType<ProductInteraction>();
            if (!mobileJoystick) mobileJoystick = FindFirstObjectByType<MobileJoystick>();
            if (!touchLook) touchLook = FindFirstObjectByType<TouchLook>();
            if (!computerInteraction) computerInteraction = FindFirstObjectByType<ComputerInteraction>();
        }

        // Resolve the player camera from the player, product interaction, then MainCamera.
        if (playerCamera == null && playerMovement != null && playerMovement.playerCamera != null)
            playerCamera = playerMovement.playerCamera.GetComponent<Camera>();
        if (playerCamera == null && productInteraction != null)
            playerCamera = productInteraction.playerCamera;
        if (isPrimaryManager && playerCamera == null) playerCamera = Camera.main;

        // Wire the discovered references back into the related components as well.
        if (playerMovement != null)
        {
            if (playerMovement.playerCamera == null && playerCamera != null)
                playerMovement.playerCamera = playerCamera.transform;
            if (playerMovement.joystick == null && mobileJoystick != null)
                playerMovement.joystick = mobileJoystick;
            if (playerMovement.touchLook == null && touchLook != null)
                playerMovement.touchLook = touchLook;
        }

        if (productInteraction != null && productInteraction.playerCamera == null)
            productInteraction.playerCamera = playerCamera;

        if (computerInteraction != null)
        {
            if (computerInteraction.playerCamera == null)
                computerInteraction.playerCamera = playerCamera;
            if (computerInteraction.playerMovement == null)
                computerInteraction.playerMovement = playerMovement;
        }

        // Scene objects are resolved by their agreed names.
        
        
        if (cashierStandPoint == null)
        {

        }
        // Exit button is assigned on the primary CheckoutManager and shared by all stations.
    }

    void Update()
    {
        if (active && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame)
            ExitCheckout();
    }

    public void EnterCheckout()
    {
        if (active) return;
        ResolveReferences();
        if (!playerMovement) { Debug.LogError("[CheckoutManager] PlayerMovement not found."); return; }
        if (!characterController) characterController = playerMovement.GetComponent<CharacterController>();

        interactionWasEnabled = productInteraction != null && productInteraction.enabled;
        joystickWasEnabled = mobileJoystick != null && mobileJoystick.enabled;
        touchLookWasEnabled = touchLook != null && touchLook.enabled;

        if (IsReservedByWorker) { SetStatus("A worker is using this register"); return; }
        active = true;
        ActiveCheckout = this;
        playerMovement.MovementLocked = true;

        if (productInteraction) productInteraction.enabled = false;
        if (mobileJoystick)
        {
            mobileJoystick.ResetInput();
            mobileJoystick.enabled = false;
        }
        if (touchLook) touchLook.enabled = touchLookWasEnabled;

        if (cashierStandPoint)
        {
            if (characterController) characterController.enabled = false;
            playerMovement.transform.SetPositionAndRotation(cashierStandPoint.position, cashierStandPoint.rotation);
            if (characterController) characterController.enabled = true;
        }
        else Debug.LogWarning("[CheckoutManager] Assign CheckoutPoint to Cashier Stand Point.");

        if (exitButton) exitButton.SetActive(true);
        if (exitUnityButton) exitUnityButton.interactable = true;
        if (salesCanvas) salesCanvas.SetActive(true);
        if (paymentPending && paymentUI != null) paymentUI.ShowPendingPayment();
        RefreshSalesUI();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Debug.Log("[CheckoutManager] Checkout entered.");
    }

    public void ExitCheckout()
    {
        if (!active) return;
        active = false;
        if (ActiveCheckout == this) ActiveCheckout = null;

        if (playerMovement) playerMovement.MovementLocked = false;
        if (productInteraction) productInteraction.enabled = interactionWasEnabled;
        if (mobileJoystick)
        {
            mobileJoystick.enabled = joystickWasEnabled;
            mobileJoystick.ResetInput();
        }
        if (touchLook) touchLook.enabled = touchLookWasEnabled;
        if (exitButton) exitButton.SetActive(false);
        if (salesCanvas) salesCanvas.SetActive(false);
        // A pending payment intentionally survives leaving the register.

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        Debug.Log("[CheckoutManager] Checkout exited.");
    }

    /// <summary>Called by the existing Interact Button while checkout mode is active.</summary>
    public bool TryScanAimedProduct()
    {
        if (!active) return false;
        ResolveReferences();
        if (playerCamera == null)
        {
            SetStatus("Camera not found.");
            return false;
        }

        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        int count = Physics.RaycastNonAlloc(ray, scanHitBuffer, scanDistance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        ProductItem product = null;
        float nearestProductDistance = float.MaxValue;

        // The ray can hit the counter, shelf, or a trigger before reaching the item.
        // Select the nearest actual ProductItem instead of rejecting the whole ray
        // because a non-product collider happened to be closer.
        for (int i = 0; i < count; i++)
        {
            Collider col = scanHitBuffer[i].collider;
            if (!col) continue;
            if (playerMovement != null && col.transform.root == playerMovement.transform.root) continue;

            ProductItem candidate = col.GetComponentInParent<ProductItem>();
            if (candidate == null || candidate.Data == null) continue;

            if (scanHitBuffer[i].distance < nearestProductDistance)
            {
                nearestProductDistance = scanHitBuffer[i].distance;
                product = candidate;
            }
        }

        for (int i = 0; i < count; i++) scanHitBuffer[i] = default;

        if (product == null || product.Data == null)
        {
            SetStatus("Aim at a product, then tap INTERACT to scan.");
            return false;
        }

        if (scannedProducts.ContainsKey(product))
        {
            SetStatus("This product is already scanned.");
            return false;
        }

        if (scannedProducts.Count == 0)
            saleProcessing = false; // A new cart starts a new transaction.

        ProductDatabase database = ProductDatabase.Instance;
        float configuredSellPrice = database != null
            ? database.GetSellPrice(product.ProductId)
            : product.MarketPrice;
        long priceCents = ToCents(configuredSellPrice);
        scannedProducts.Add(product, new ScannedProduct { item = product, priceCents = priceCents });
        AudioManager.PlayCashierScan();

        // Remove the scanned item from the belt queue immediately; the next waiting
        // product advances into the freed slot before the next interaction.
        Customers?.NotifyProductScanned(product, this);
        MoveScannedProductToBaggingPoint(product);
        SetStatus("Scanned: " + product.ProductName);
        RefreshSalesUI();

        // The front customer's sale is automatic as soon as their last item is scanned.
        CustomerSystem customerSystem = Customers;
        if (customerSystem != null && customerSystem.IsFrontCustomerProduct(product, this) &&
            customerSystem.AreAllFrontCustomerProductsScanned(new List<ProductItem>(scannedProducts.Keys), this))
        {
            CompleteSale();
        }
        return true;
    }


    /// <summary>Scans a specific conveyor product for an employee-operated register.</summary>
    public bool TryScanProductForEmployee(ProductItem product)
    {
        if (product == null || product.Data == null || scannedProducts.ContainsKey(product))
            return false;

        if (scannedProducts.Count == 0)
            saleProcessing = false;

        ProductDatabase database = ProductDatabase.Instance;
        float configuredSellPrice = database != null
            ? database.GetSellPrice(product.ProductId)
            : product.MarketPrice;
        scannedProducts.Add(product, new ScannedProduct
        {
            item = product,
            priceCents = ToCents(configuredSellPrice)
        });
        AudioManager.PlayCashierScan();

        Customers?.NotifyProductScanned(product, this);
        MoveScannedProductToBaggingPoint(product);
        RefreshSalesUI();
        return true;
    }

    public void CompleteEmployeeSale()
    {
        employeeCheckout = true;
        CompleteSale();
        employeeCheckout = false;
    }

    private void MoveScannedProductToBaggingPoint(ProductItem product)
    {
        if (product == null) return;

        

        if (baggingPoint == null)
        {
            Debug.LogError("[CheckoutManager] BaggingPoint was not found. Create an Empty GameObject named BaggingPoint at the bagging area.");
            SetStatus("BaggingPoint not found.");
            return;
        }

        ShelfZone shelf = product.GetComponentInParent<ShelfZone>();
        if (shelf != null)
            shelf.UnregisterProduct(product.transform);

        Transform itemTransform = product.transform;
        itemTransform.SetParent(baggingPoint, true);
        float sideOffset = (baggedProductCount % 8) * 0.22f;
        int row = baggedProductCount / 8;
        itemTransform.SetPositionAndRotation(
            baggingPoint.position + baggingPoint.right * sideOffset + baggingPoint.forward * (row * 0.24f),
            baggingPoint.rotation);

        Rigidbody[] bodies = product.GetComponentsInChildren<Rigidbody>(true);
        foreach (Rigidbody body in bodies)
        {
            if (body == null) continue;
            body.isKinematic = true;
            body.useGravity = false;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        Collider[] colliders = product.GetComponentsInChildren<Collider>(true);
        foreach (Collider itemCollider in colliders)
            if (itemCollider != null) itemCollider.enabled = false;

        baggedProductCount++;
    }

    public void ClearScannedProducts()
    {
        if (!active || paymentPending) return;
        scannedProducts.Clear();
        SetStatus("Cart cleared. Aim at a product to scan.");
        RefreshSalesUI();
    }

    public void CompleteSale()
    {
        if (paymentPending || saleProcessing) return;
        if ((!active && !employeeCheckout) || scannedProducts.Count == 0)
        { SetStatus("Scan at least one product before payment."); return; }
        MoneyManager money = MoneyManager.Instance;
        if (money == null) { SetStatus("MoneyManager is missing. Sale was not completed."); return; }

        bool frontCustomerProductWasScanned = false;
        CustomerSystem customerSystem = Customers;
        if (customerSystem != null)
        {
            foreach (ScannedProduct entry in scannedProducts.Values)
                if (entry.item != null && customerSystem.IsFrontCustomerProduct(entry.item, this))
                { frontCustomerProductWasScanned = true; break; }
            if (frontCustomerProductWasScanned &&
                !customerSystem.AreAllFrontCustomerProductsScanned(new List<ProductItem>(scannedProducts.Keys), this))
            { SetStatus("Scan all products from this customer before payment."); return; }
        }

        paymentBelongsToCustomer = frontCustomerProductWasScanned;
        paymentPending = true;
        long totalCents = GetCartTotalCents();
        long finalCents = money.ApplyCustomerDiscountCents(totalCents);
        bool customerUsesCard = UnityEngine.Random.value < 0.5f;
        if (paymentUI == null)
        {
            paymentUI = GetComponent<CheckoutPaymentUI>();
            if (paymentUI == null) paymentUI = gameObject.AddComponent<CheckoutPaymentUI>();
            paymentUI.Initialize(this);
        }
        paymentUI.BeginPayment(totalCents, finalCents, customerUsesCard, employeeCheckout);
        SetStatus("Payment pending. Confirm the correct amount to finish.");
        if (employeeCheckout) paymentUI.ConfirmEmployeePayment();
    }

    private static long ToCents(float amount)
    {
        decimal safe = Math.Max(0m, (decimal)amount);
        return (long)decimal.Round(safe * 100m, 0, MidpointRounding.AwayFromZero);
    }

    private long GetCartTotalCents()
    {
        long total = 0;
        foreach (ScannedProduct entry in scannedProducts.Values)
            if (entry.item != null) total += entry.priceCents;
        return total;
    }

    public void ConfirmPayment(long tenderedCents, bool cardPayment)
    {
        if (!paymentPending || saleProcessing) return;
        MoneyManager money = MoneyManager.Instance;
        if (money == null) { AudioManager.PlayTransactionRejected(); paymentUI?.ShowError("MoneyManager missing."); return; }
        long originalCents = GetCartTotalCents();
        long finalCents = money.ApplyCustomerDiscountCents(originalCents);
        if (cardPayment && tenderedCents != finalCents)
        { AudioManager.PlayTransactionRejected(); paymentUI?.ShowError("Card amount must match the total exactly."); return; }
        if (!cardPayment && tenderedCents < finalCents)
        { AudioManager.PlayTransactionRejected(); paymentUI?.ShowError("Cash received is less than the total."); return; }

        int soldCount = 0;
        List<ProductItem> soldProducts = new List<ProductItem>();
        foreach (ScannedProduct entry in scannedProducts.Values)
        {
            ProductItem item = entry.item;
            if (item == null) continue;
            foreach (Collider itemCollider in item.GetComponentsInChildren<Collider>(true))
                if (itemCollider != null) itemCollider.enabled = false;
            soldProducts.Add(item); soldCount++;
        }
        if (soldCount == 0) { AudioManager.PlayTransactionRejected(); paymentUI?.ShowError("Scanned products are no longer available."); return; }

        saleProcessing = true;
        paymentPending = false;
        LevelProgressionManager.Instance?.AwardCustomerSaleXP();
        money.AddRevenueCents(finalCents, "Checkout sale (" + soldCount + " items)", "Sale");
        if (finalCents < originalCents) money.GiveDiscountCents(originalCents, finalCents, "Customer discount");
        scannedProducts.Clear();
        Customers?.NotifySaleCompleted(paymentBelongsToCustomer, this);
        foreach (ProductItem soldProduct in soldProducts)
            if (soldProduct != null) Destroy(soldProduct.gameObject);
        baggedProductCount = 0;
        paymentBelongsToCustomer = false;
        AudioManager.PlaySaleCompleted();
        paymentUI?.PaymentFinished(!cardPayment ? tenderedCents - finalCents : 0);
        SetStatus("Payment successful. Received " + (finalCents / 100m).ToString("0.00") + ".");
        RefreshSalesUI();
    }

    private void RefreshSalesUI()
    {
        if (headerText == null) return;

        int validCount = 0;
        StringBuilder lines = new StringBuilder();
        foreach (ScannedProduct entry in scannedProducts.Values)
        {
            if (entry.item == null) continue;
            validCount++;
            lines.Append(entry.item.ProductName);
            lines.Append("    ");
            lines.Append((entry.priceCents / 100m).ToString("0.00"));
            lines.AppendLine();
        }

        headerText.text = "CHECKOUT  |  " + validCount + " ITEM(S)";
        itemsText.text = validCount > 0 ? lines.ToString() : "No products scanned yet.\nAim at a product and tap INTERACT.";
        totalText.text = "TOTAL: " + (GetCartTotalCents() / 100m).ToString("0.00");
    }

    private void SetStatus(string message)
    {
        if (statusText != null) statusText.text = message;
    }

    private void BuildSalesUI()
    {
        if (salesCanvas != null) return;

        ResolveReferences();
        // First use the Inspector reference; if it was not assigned, find the exact point name in the scene.
        

        Transform monitorSurface = checkoutScreenPoint != null
            ? checkoutScreenPoint
            : (computerInteraction != null ? computerInteraction.screenSurface : null);
        if (monitorSurface == null)
        {
            Debug.LogError("[CheckoutManager] Assign Checkout Screen Point on CheckoutManager (or the computer Screen Surface).");
            return;
        }

        salesCanvas = new GameObject("CheckoutSalesCanvas",
            typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        Canvas canvas = salesCanvas.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = playerCamera != null ? playerCamera : Camera.main;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 60;
        GraphicRaycaster raycaster = salesCanvas.GetComponent<GraphicRaycaster>();
        raycaster.ignoreReversedGraphics = false;
        raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

        RectTransform canvasRect = salesCanvas.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(340f, 225f);
        canvasRect.localScale = Vector3.one * (0.65f / 340f);
        canvasRect.SetParent(monitorSurface, false);
        canvasRect.localPosition = Vector3.zero;
        canvasRect.localRotation = Quaternion.identity;

        salesPanel = CreateUIObject("SalesPanel", salesCanvas.transform, typeof(Image));
        RectTransform panelRect = salesPanel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.anchoredPosition = Vector2.zero;
        panelRect.sizeDelta = new Vector2(340f, 225f);
        Image panelImage = salesPanel.GetComponent<Image>();
        panelImage.color = new Color(0.02f, 0.28f, 0.78f, 0.98f);

        headerText = CreateText("Header", salesPanel.transform, "CHECKOUT", 18, FontStyles.Bold,
            new Vector2(14f, -10f), new Vector2(312f, 25f), TextAlignmentOptions.Left);
        headerText.color = new Color(0.35f, 0.95f, 0.68f);

        itemsText = CreateText("Items", salesPanel.transform, "No products scanned yet.", 13, FontStyles.Normal,
            new Vector2(14f, -42f), new Vector2(312f, 105f), TextAlignmentOptions.TopLeft);
        itemsText.color = Color.white;

        totalText = CreateText("Total", salesPanel.transform, "TOTAL: 0.00", 17, FontStyles.Bold,
            new Vector2(14f, -151f), new Vector2(312f, 25f), TextAlignmentOptions.Left);
        totalText.color = new Color(1f, 0.82f, 0.35f);

        statusText = CreateText("Status", salesPanel.transform, "Tap INTERACT while aiming at a product to scan.", 10, FontStyles.Normal,
            new Vector2(14f, -177f), new Vector2(312f, 18f), TextAlignmentOptions.Left);
        statusText.color = new Color(0.72f, 0.79f, 0.85f);

        // The monitor is display-only for now. Payment and clear controls will live on the external HUD.

        salesCanvas.SetActive(false);
    }

    private static GameObject CreateUIObject(string objectName, Transform parent, params System.Type[] components)
    {
        GameObject go = new GameObject(objectName, components);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static TMP_Text CreateText(string objectName, Transform parent, string value, int fontSize,
        FontStyles style, Vector2 position, Vector2 size, TextAlignmentOptions alignment)
    {
        GameObject go = CreateUIObject(objectName, parent, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        TextMeshProUGUI text = go.GetComponent<TextMeshProUGUI>();
        text.text = value;
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = Color.white;
        text.raycastTarget = false;
        return text;
    }

    private static void CreateActionButton(string objectName, Transform parent, string label,
        Vector2 position, Vector2 size, Color color, UnityEngine.Events.UnityAction action)
    {
        GameObject go = CreateUIObject(objectName, parent, typeof(RectTransform), typeof(Image), typeof(Button));
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        Image image = go.GetComponent<Image>();
        image.color = color;
        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        TMP_Text text = CreateText("Label", go.transform, label, 12, FontStyles.Bold,
            new Vector2(0f, 0f), size, TextAlignmentOptions.Center);
        RectTransform textRect = text.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.pivot = new Vector2(0.5f, 0.5f);
        textRect.anchoredPosition = Vector2.zero;
        textRect.sizeDelta = Vector2.zero;
    }

    private void OnDestroy()
    {
        if (station != null && Customers != null)
            Customers.UnregisterCheckoutStation(this);
        if (ActiveCheckout == this) ActiveCheckout = null;
        if (Instance == this) Instance = FindFirstObjectByType<CheckoutManager>();
    }
}