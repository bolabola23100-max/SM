using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Temporary customer that shops, places one real product at ScannerPoint, and waits for payment.</summary>
public class CustomerAgent : MonoBehaviour
{
    private enum State { GoingToShelf, TakingProducts, GoingToQueue, WaitingInQueue, GoingToConveyor, WaitingAtScanner, WaitingForStock, WaitingForQueueSlot, Leaving }

    private State state;
    private CustomerSystem owner;
    private NavMeshAgent navAgent;
    private Animator customerAnimator;
    private Vector3 animationLastPosition;
    private bool animationPositionInitialized;
    private bool hasSpeedParameter;
    private bool hasBasketParameter;
    private bool hasPickingProductParameter;
    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int HasBasketHash = Animator.StringToHash("HasBasket");
    private static readonly int IsPickingProductHash = Animator.StringToHash("IsPickingProduct");
    private Transform carryPoint;
    private MaterialPropertyBlock bodyPropertyBlock;
    private readonly List<GameObject> shoppingBasketObjects = new List<GameObject>();
    private const string ShoppingBasketObjectName = "shopping_basket_reverse_grip";
    private readonly List<ProductItem> carriedProducts = new List<ProductItem>();
    private readonly List<ProductItem> conveyorProducts = new List<ProductItem>();
    private readonly HashSet<ProductItem> scannedConveyorProducts = new HashSet<ProductItem>();
    private int desiredProductCount = 1;
    private readonly List<string> orderProductIds = new List<string>();
    private readonly HashSet<string> decidedProductIds = new HashSet<string>();
    private string currentRequestedProductId;
    private TMP_Text speechText;
    private float speechTimer;
    private bool noPurchasePenaltyApplied;
    private float moveSpeed = 1.35f;
    private float arriveDistance = 0.35f;
    private Vector3 directTarget;
    private ShelfZone currentShelf;
    private float stockRetryTimer;
    private float noStockWaitTimer;
    private const float NoStockLeaveDelay = 6f;
    private float queueRetryTimer;
    private bool hasEnteredStore;
    private bool hasPurchased;

    [Header("Shopping Behaviour")]
    [Tooltip("How long the customer pauses at a shelf before taking the next product.")]
    [Min(0.2f)] public float productTakeDelay = 1.2f;
    [Tooltip("Random extra pause added to make product picking feel less robotic.")]
    [Min(0f)] public float productTakeRandomDelay = 0.5f;
    private float takeProductTimer;
    private bool productTakenThisVisit;
    private bool productHiddenInBasketThisVisit;
    private ProductItem animatedPickupProduct;
    private Vector3 pickupStartPosition;
    private Quaternion pickupStartRotation;
    private bool pickAnimationStartedThisVisit;
    private readonly Dictionary<ProductItem, Renderer[]> hiddenCarriedRenderers = new Dictionary<ProductItem, Renderer[]>();
    [Header("Checkout Conveyor")]
    [Tooltip("Maximum number of unscanned products visible on the conveyor. Remaining products stay hidden in the shopping basket until a slot opens.")]
    [Min(1)] public int maxVisibleConveyorProducts = 3;

    [Header("Product Pickup Animation")]
    [Tooltip("Normalized point in Pick Fruit when the customer takes the product from the shelf.")]
    [Range(0.1f, 0.95f)] public float productPickupAnimationPoint = 0.55f;
    [Tooltip("How far the Pick Fruit animation progresses before the product disappears into the basket.")]
    [Range(0.5f, 0.98f)] public float productBasketHideAnimationPoint = 0.82f;
    [Tooltip("How much faster the product moves from the shelf to the hand, independently of the pickup animation speed.")]
    [Range(1f, 2f)] public float productLiftSpeedMultiplier = 3f;

    public int QueueNumber { get; private set; }
    public void SetCheckoutOwner(CustomerSystem system) { if (system != null) owner = system; }

    // Hide the basket immediately when the customer prefab is instantiated,
    // before CustomerSystem calls Initialize or the customer starts moving.
    private void Awake()
    {
        CacheShoppingBasketObjects();
        SetShoppingBasketVisible(false);
    }

    public bool IsWaitingAtScanner => state == State.WaitingAtScanner;
    public bool IsWaitingInQueue => state == State.WaitingInQueue;
    public bool HasProducts => carriedProducts.Exists(product => product != null) || conveyorProducts.Exists(product => product != null);
    public IReadOnlyList<ProductItem> ConveyorProducts => conveyorProducts;

    public void SetQueueNumber(int number) { QueueNumber = number; gameObject.name = number > 0 ? "Customer " + number : "Customer Shopping"; }

    public void Initialize(CustomerSystem system, Vector3 spawnPosition, Color outfitColor)
    {
        owner = system;
        transform.position = spawnPosition;

        // Use the colliders already configured on the customer prefab.
        // This script does not create, resize, or modify customer colliders.
        IgnorePlayerCollisions();

        customerAnimator = GetComponentInChildren<Animator>(true);
        // Re-acquire the reference in case the prefab hierarchy changed before initialization.
        CacheShoppingBasketObjects();
        SetShoppingBasketVisible(false);
        if (shoppingBasketObjects.Count == 0)
            Debug.LogWarning("[CustomerAgent] Could not find child object named shopping_basket_reverse_grip. Check its spelling and make sure it is under LeftHand.");
        if (customerAnimator != null)
        {
            customerAnimator.applyRootMotion = false;
            customerAnimator.speed = 1f;
            animationLastPosition = transform.position;
            animationPositionInitialized = true;
            CacheSpeedParameter();
        }
        else Debug.LogWarning("[CustomerAgent] No Animator found under customer prefab root.");

        Renderer bodyRenderer = GetComponent<Renderer>();
        if (bodyRenderer != null)
        {
            // Use a property block instead of Renderer.material so spawning customers
            // does not instantiate a separate Material for every character.
            if (bodyPropertyBlock == null)
                bodyPropertyBlock = new MaterialPropertyBlock();

            bodyRenderer.GetPropertyBlock(bodyPropertyBlock, 0);
            bodyPropertyBlock.SetColor("_BaseColor", outfitColor);
            bodyPropertyBlock.SetColor("_Color", outfitColor);
            bodyRenderer.SetPropertyBlock(bodyPropertyBlock, 0);
            bodyRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        if (carryPoint != null) Destroy(carryPoint.gameObject);
        carriedProducts.Clear();
        conveyorProducts.Clear();
        scannedConveyorProducts.Clear();
        noPurchasePenaltyApplied = false;
        hasPurchased = false;
        GameObject hand = new GameObject("CustomerCarryPoint");
        carryPoint = hand.transform;
        Transform rightHand = customerAnimator != null && customerAnimator.isHuman
            ? customerAnimator.GetBoneTransform(HumanBodyBones.RightHand)
            : null;
        if (rightHand != null)
        {
            carryPoint.SetParent(rightHand, false);
            carryPoint.localPosition = Vector3.zero;
            carryPoint.localRotation = Quaternion.identity;
        }
        else
        {
            carryPoint.SetParent(transform, false);
            carryPoint.localPosition = new Vector3(0f, 0.55f, 0.48f);
        }

        navAgent = GetComponent<NavMeshAgent>();
        if (navAgent == null) navAgent = gameObject.AddComponent<NavMeshAgent>();
        navAgent.speed = moveSpeed;
        navAgent.angularSpeed = 360f;
        navAgent.acceleration = 8f;
        navAgent.radius = 0.28f;
        navAgent.height = 1.8f;
        // Customer spacing is controlled by the queue destinations, not agent avoidance.
        // Disabling avoidance lets customers pass through each other instead of sidestepping or bunching up.
        navAgent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;

        NavMeshHit hit;
        if (NavMesh.SamplePosition(spawnPosition, out hit, 2f, NavMesh.AllAreas))
        {
            navAgent.enabled = true;
            navAgent.Warp(hit.position);
        }
        else navAgent.enabled = false;

        desiredProductCount = owner.GetRandomProductCount();
        orderProductIds.Clear();
        orderProductIds.AddRange(owner.GetRandomAvailableProductIds(desiredProductCount));
        CreateSpeechBubble();
        if (orderProductIds.Count > 0) BeginNextOrderItem();
        else LeaveWithoutPurchase();
    }

    // Customers should not physically block the player, or be pushed by the player.
    private static Transform FindChildRecursive(Transform parent, string childName)
    {
        foreach (Transform child in parent)
        {
            if (child.name == childName) return child;
            Transform result = FindChildRecursive(child, childName);
            if (result != null) return result;
        }
        return null;
    }

    private void CacheShoppingBasketObjects()
    {
        shoppingBasketObjects.Clear();
        Transform[] allChildren = GetComponentsInChildren<Transform>(true);
        foreach (Transform child in allChildren)
            if (child != null && child.name == ShoppingBasketObjectName)
                shoppingBasketObjects.Add(child.gameObject);
    }

    private void SetShoppingBasketVisible(bool visible)
    {
        // Keep every matching copy in sync if the prefab contains duplicate basket meshes.
        for (int i = 0; i < shoppingBasketObjects.Count; i++)
        {
            GameObject basket = shoppingBasketObjects[i];
            if (basket != null && basket.activeSelf != visible)
                basket.SetActive(visible);
        }
    }

    private void IgnorePlayerCollisions()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null) return;

        Collider[] customerColliders = GetComponentsInChildren<Collider>(true);
        Collider[] playerColliders = player.GetComponentsInChildren<Collider>(true);
        foreach (Collider customerCollider in customerColliders)
        {
            if (customerCollider == null) continue;
            foreach (Collider playerCollider in playerColliders)
            {
                if (playerCollider != null && customerCollider != playerCollider)
                    Physics.IgnoreCollision(customerCollider, playerCollider, true);
            }
        }
    }

    /// <summary>Validates the parameters used by CustomerController.</summary>
    private void CacheSpeedParameter()
    {
        hasSpeedParameter = false;
        hasBasketParameter = false;
        hasPickingProductParameter = false;

        if (customerAnimator == null || customerAnimator.runtimeAnimatorController == null)
        {
            Debug.LogWarning("[CustomerAgent] Animator has no Controller assigned.");
            return;
        }

        foreach (AnimatorControllerParameter parameter in customerAnimator.parameters)
        {
            if (parameter.nameHash == SpeedHash && parameter.type == AnimatorControllerParameterType.Float)
                hasSpeedParameter = true;
            else if (parameter.nameHash == HasBasketHash && parameter.type == AnimatorControllerParameterType.Bool)
                hasBasketParameter = true;
            else if (parameter.nameHash == IsPickingProductHash && parameter.type == AnimatorControllerParameterType.Bool)
                hasPickingProductParameter = true;
        }

        if (!hasSpeedParameter)
            Debug.LogWarning("[CustomerAgent] Missing Float parameter 'Speed' in Animator Controller.");
        if (!hasBasketParameter)
            Debug.LogWarning("[CustomerAgent] Missing Bool parameter 'HasBasket' in Animator Controller.");
        if (!hasPickingProductParameter)
            Debug.LogWarning("[CustomerAgent] Missing Bool parameter 'IsPickingProduct' in Animator Controller.");
    }

    private void Update()
    {
        // Enforce basket visibility every frame so an Animator, prefab state,
        // or another gameplay callback cannot leave it visible outside the store.
        SetShoppingBasketVisible(hasEnteredStore);
        UpdateAnimation();
        bool isMoving = navAgent != null && navAgent.enabled && navAgent.isOnNavMesh &&
                        !navAgent.isStopped && navAgent.velocity.sqrMagnitude > 0.04f;
        AudioManager.SetMovementLoop(gameObject, isMoving, false);
        if (speechText != null && speechText.gameObject.activeSelf)
        {
            speechTimer -= Time.deltaTime;
            if (speechTimer <= 0f) speechText.gameObject.SetActive(false);
        }
        if (state == State.WaitingInQueue || state == State.WaitingAtScanner)
        {
            // Keep every customer in the checkout line facing the cashier,
            // including customers behind the front customer whose movement
            // direction would otherwise leave them facing away.
            FaceCashier();
            return;
        }

        if (state == State.TakingProducts)
        {
            bool pickAnimationPlaying = IsPickFruitAnimationPlaying();
            if (pickAnimationPlaying)
            {
                pickAnimationStartedThisVisit = true;
                AnimatorStateInfo pickState = customerAnimator.GetCurrentAnimatorStateInfo(0);
                if (customerAnimator.IsInTransition(0) &&
                    customerAnimator.GetNextAnimatorStateInfo(0).IsName("Pick Fruit"))
                    pickState = customerAnimator.GetNextAnimatorStateInfo(0);

                // Lift the real product from the shelf as soon as Pick Fruit starts.
                if (!productTakenThisVisit)
                    productTakenThisVisit = TryTakeOneProduct();

                if (productTakenThisVisit && animatedPickupProduct != null)
                {
                    float liftProgress = Mathf.InverseLerp(0f, productPickupAnimationPoint, pickState.normalizedTime * productLiftSpeedMultiplier);
                    UpdateAnimatedPickupToHand(liftProgress);
                    if (pickState.normalizedTime >= productPickupAnimationPoint / Mathf.Max(1f, productLiftSpeedMultiplier))
                        AttachPickupProductToHand();
                }

                // Hide the item a little before the animation fully ends, making the
                // hand-to-basket placement feel quicker while preserving the full clip.
                if (productTakenThisVisit && !productHiddenInBasketThisVisit &&
                    pickState.normalizedTime >= productBasketHideAnimationPoint)
                {
                    HideCarriedProductsInBasket();
                    productHiddenInBasketThisVisit = true;
                }

                // Let the remaining pickup animation finish before leaving.
                if (pickState.normalizedTime >= 0.98f &&
                    !customerAnimator.IsInTransition(0))
                {
                    AttachPickupProductToHand();
                    HideCarriedProductsInBasket();
                    CompleteShelfVisit(productTakenThisVisit);
                }
            }
            else if (pickAnimationStartedThisVisit)
            {
                // The one-shot clip has exited to Idle. Finish this shelf visit instead
                // of requesting Pick Fruit again and accidentally restarting the clip.
                AttachPickupProductToHand();
                HideCarriedProductsInBasket();
                CompleteShelfVisit(productTakenThisVisit);
            }
            else
            {
                takeProductTimer -= Time.deltaTime;
                // Start the pickup clip explicitly once the shelf pause is over.
                // This avoids depending on a fragile Animator transition condition.
                if (takeProductTimer <= 0f)
                {
                    int pickStateHash = Animator.StringToHash("Base Layer.Pick Fruit");
                    if (customerAnimator != null &&
                        customerAnimator.enabled &&
                        customerAnimator.HasState(0, pickStateHash))
                    {
                        pickAnimationStartedThisVisit = true;
                        customerAnimator.SetBool(IsPickingProductHash, false);
                        customerAnimator.Play(pickStateHash, 0, 0f);
                    }
                    else
                    {
                        // Fallback for customer prefabs whose controller has no Pick Fruit state.
                        if (!productTakenThisVisit)
                            productTakenThisVisit = TryTakeOneProduct();
                        AttachPickupProductToHand();
                        HideCarriedProductsInBasket();
                        CompleteShelfVisit(productTakenThisVisit);
                    }
                }
            }
            return;
        }

        if (state == State.WaitingForQueueSlot)
        {
            queueRetryTimer -= Time.deltaTime;
            if (queueRetryTimer <= 0f)
            {
                if (owner != null && owner.TryJoinQueue(this)) return;
                if (owner != null)
                    SetDestination(owner.GetQueueWaitingPosition(this));
                queueRetryTimer = 3f;
            }
            // Stay at the individually assigned waiting spot until a checkout slot opens.
            return;
        }

        if (state == State.WaitingForStock)
        {
            noStockWaitTimer -= Time.deltaTime;
            stockRetryTimer -= Time.deltaTime;
            // Do not start the no-purchase countdown until the customer has actually
            // reached a browsing point inside the store.
            if (hasEnteredStore && noStockWaitTimer <= 0f)
            {
                Debug.Log("[CustomerAgent] Customer entered the store, found no products, and is leaving.");
                LeaveWithoutPurchase();
                return;
            }
            if (stockRetryTimer <= 0f)
            {
                ShelfZone availableShelf = owner != null ? owner.GetRandomStockedShelf() : null;
                if (availableShelf != null) GoToShelf(availableShelf);
                else { WanderAroundStore(); stockRetryTimer = 2f; }
            }
            if (HasReachedDestination())
            {
                // Reaching an in-store browsing destination confirms the customer entered.
                hasEnteredStore = true;
                SetShoppingBasketVisible(true);
                WanderAroundStore();
            }
            return;
        }

        if (HasReachedDestination())
        {
            if (state == State.GoingToShelf)
            {
                hasEnteredStore = true;
                SetShoppingBasketVisible(true);
                // Do not take anything until the customer is physically at the shelf-front point.
                if (currentShelf == null || !currentShelf.CustomerAccessible)
                {
                    WaitForStock();
                    return;
                }

                if (!currentShelf.IsCustomerAtStandPoint(transform.position))
                {
                    SetDestination(currentShelf.CustomerStandPosition);
                    return;
                }

                Vector3 faceDirection = currentShelf.transform.position - transform.position;
                faceDirection.y = 0f;
                if (faceDirection.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.LookRotation(faceDirection.normalized);

                // Pause at the shelf before taking a product; the actual product is still removed
                // from the real ShelfZone only when this timer finishes.
                state = State.TakingProducts;
                SetShoppingBasketVisible(true);
                productTakenThisVisit = false;
                productHiddenInBasketThisVisit = false;
                animatedPickupProduct = null;
                pickAnimationStartedThisVisit = false;
                takeProductTimer = productTakeDelay + Random.Range(0f, productTakeRandomDelay);
            }
            else if (state == State.GoingToQueue)
            {
                state = State.WaitingInQueue;
                owner.NotifyCustomerWaiting(this);
            }
            else if (state == State.GoingToConveyor)
            {
                // A customer reassigned after a register was removed may already have
                // products on the old conveyor. Reposition those products at the new scanner.
                bool alreadyOnConveyor = conveyorProducts.Exists(product => product != null);
                if (alreadyOnConveyor)
                    ArrangeConveyorProducts();

                if (alreadyOnConveyor || PlaceProductOnConveyor())
                {
                    FaceCashier();
                    state = State.WaitingAtScanner;
                    owner.NotifyCustomerAtScanner(this);
                }
                else
                {
                    Debug.LogWarning("[CustomerAgent] Customer has no products yet; waiting for available stock.");
                    WaitForStock();
                }
            }
            else if (state == State.Leaving)
            {
                // Hide the shopping basket only once the customer has actually reached the exit.
                SetShoppingBasketVisible(false);

                // Any customer who entered the store and reaches the exit without
                // completing a purchase loses XP, regardless of why they are leaving.
                if (hasEnteredStore && !hasPurchased && !noPurchasePenaltyApplied && owner != null)
                {
                    noPurchasePenaltyApplied = true;
                    owner.RegisterCustomerNoPurchase();
                }

                // The customer has now reached the outside exit area.
                // Switch back to the normal walking state before cleanup.
                hasEnteredStore = false;
                if (hasBasketParameter && customerAnimator != null)
                    customerAnimator.SetBool(HasBasketHash, false);

                if (owner != null) owner.ReturnCustomerToStreet(this);
                else Destroy(gameObject);
            }
            return;
        }

        if (navAgent == null || !navAgent.enabled || !navAgent.isOnNavMesh)
        {
            Vector3 flatTarget = new Vector3(directTarget.x, transform.position.y, directTarget.z);
            Vector3 direction = flatTarget - transform.position;
            if (direction.sqrMagnitude > 0.001f)
            {
                transform.position = Vector3.MoveTowards(transform.position, flatTarget, moveSpeed * Time.deltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation,
                    Quaternion.LookRotation(direction.normalized), 8f * Time.deltaTime);
            }
        }
    }


    /// <summary>Reattaches this customer to the rebuilt NavMesh and resumes its current target.</summary>
    public void RefreshNavigationAfterNavMeshRebuild()
    {
        if (navAgent == null || !navAgent.enabled) return;

        NavMeshHit currentHit;
        if (!NavMesh.SamplePosition(transform.position, out currentHit, 3f, NavMesh.AllAreas))
        {
            // Keep the current agent enabled; it may be temporarily away from the walkable floor.
            return;
        }

        navAgent.Warp(currentHit.position);
        if (!navAgent.isOnNavMesh) return;

        navAgent.ResetPath();

        // Stationary checkout/scanner states must remain stationary.
        if (state == State.WaitingInQueue || state == State.WaitingAtScanner)
            return;

        NavMeshHit targetHit;
        if (NavMesh.SamplePosition(directTarget, out targetHit, 3f, NavMesh.AllAreas))
            navAgent.SetDestination(targetHit.position);
    }

    private void UpdateAnimation()
    {
        if (customerAnimator == null)
        {
            customerAnimator = GetComponentInChildren<Animator>(true);
            if (customerAnimator != null) CacheSpeedParameter();
        }
        if (customerAnimator == null || !customerAnimator.enabled) return;

        // Speed up only the shelf-pick animation; keep walking and idle at normal speed.
        customerAnimator.speed = 1f;

        if (hasSpeedParameter)
        {
            float measuredSpeed = 0f;

            // Prefer the NavMeshAgent's real velocity; root displacement is the fallback.
            if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
            {
                Vector3 velocity = navAgent.velocity;
                velocity.y = 0f;
                measuredSpeed = velocity.magnitude;
            }

            if (!animationPositionInitialized)
            {
                animationLastPosition = transform.position;
                animationPositionInitialized = true;
            }

            Vector3 displacement = transform.position - animationLastPosition;
            displacement.y = 0f;
            float transformSpeed = displacement.magnitude / Mathf.Max(Time.deltaTime, 0.0001f);
            animationLastPosition = transform.position;

            if (transformSpeed > measuredSpeed || measuredSpeed < 0.05f)
                measuredSpeed = transformSpeed;

            // Keep the Animator in sync with NavMesh movement without enabling root motion.
            customerAnimator.SetFloat(SpeedHash, Mathf.Clamp(measuredSpeed, 0f, 3f), 0.1f, Time.deltaTime);
        }

        // Use the shopping-bag walk only after the customer has finished
        // collecting products and is heading to checkout (or is already in the queue).
        // While moving between shelves, keep the normal walking animation.
        if (hasBasketParameter)
        {
            // Inside the supermarket, customers use the shopping-bag walk
            // regardless of whether they have picked up products yet.
            // Outside (before entering or after reaching the exit), use normal Walking.
            customerAnimator.SetBool(HasBasketHash, hasEnteredStore);
        }

        // Request Pick Fruit while stopped at a shelf. Clear the bool as soon as
        // the Animator starts entering that state, so the one-shot clip won't loop.
        if (hasPickingProductParameter)
        {
            AnimatorStateInfo currentState = customerAnimator.GetCurrentAnimatorStateInfo(0);
            bool pickStateActive = currentState.IsName("Pick Fruit");
            bool pickStateNext = customerAnimator.IsInTransition(0) &&
                                 customerAnimator.GetNextAnimatorStateInfo(0).IsName("Pick Fruit");

            // Lock this shelf visit the instant the Animator starts entering Pick Fruit.
            // This prevents the Bool condition from being re-armed during the transition
            // and replaying the same pickup animation several times for one product.
            if (state == State.TakingProducts && (pickStateActive || pickStateNext))
                pickAnimationStartedThisVisit = true;

            bool shouldPick = state == State.TakingProducts && !pickAnimationStartedThisVisit;
            customerAnimator.SetBool(IsPickingProductHash, shouldPick);
        }
    }

    private void OnDisable()
    {
        AudioManager.StopMovementLoop(gameObject);
    }

    private bool HasReachedDestination()
    {
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
            return !navAgent.pathPending && navAgent.remainingDistance <= Mathf.Max(arriveDistance, navAgent.stoppingDistance + 0.05f);

        Vector3 a = new Vector3(transform.position.x, 0f, transform.position.z);
        Vector3 b = new Vector3(directTarget.x, 0f, directTarget.z);
        return Vector3.Distance(a, b) <= arriveDistance;
    }

    private void SetDestination(Vector3 position)
    {
        directTarget = position;
        if (navAgent != null && navAgent.enabled && navAgent.isOnNavMesh)
        {
            NavMeshHit hit;
            if (NavMesh.SamplePosition(position, out hit, 2f, NavMesh.AllAreas))
                navAgent.SetDestination(hit.position);
            else
                Debug.LogWarning("[CustomerAgent] Destination is not close to the baked NavMesh: " + position);
        }
    }

    private void GoToShelf(ShelfZone shelf)
    {
        if (shelf == null || !shelf.CustomerAccessible)
            return;

        currentShelf = shelf;
        state = State.GoingToShelf;
        // Customers navigate to the dedicated floor point in front of this shelf,
        // never to the shelf centre or through its storage-side geometry.
        SetDestination(shelf.CustomerStandPosition);
    }

    private void CompleteShelfVisit(bool productWasTaken)
    {
        if (productWasTaken)
        {
            if (!string.IsNullOrEmpty(currentRequestedProductId))
                orderProductIds.Remove(currentRequestedProductId);
            currentRequestedProductId = null;
            BeginNextOrderItem();
            return;
        }

        if (!string.IsNullOrEmpty(currentRequestedProductId))
        {
            ProductData missing = ProductDatabase.Instance != null
                ? ProductDatabase.Instance.GetProduct(currentRequestedProductId) : null;
            ShowSpeech("Couldn't find " + (missing != null ? missing.productName : currentRequestedProductId));
            orderProductIds.Remove(currentRequestedProductId);
            currentRequestedProductId = null;
        }
        BeginNextOrderItem();
    }

    private void BeginNextOrderItem()
    {
        while (orderProductIds.Count > 0)
        {
            currentRequestedProductId = orderProductIds[0];
            ShelfZone shelf = owner != null ? owner.FindShelfWithProduct(currentRequestedProductId) : null;
            if (shelf != null)
            {
                GoToShelf(shelf);
                return;
            }

            ProductData missing = ProductDatabase.Instance != null
                ? ProductDatabase.Instance.GetProduct(currentRequestedProductId) : null;
            ShowSpeech("ملقتش " + (missing != null ? missing.productName : currentRequestedProductId));
            orderProductIds.RemoveAt(0);
            currentRequestedProductId = null;
        }

        if (carriedProducts.Exists(p => p != null)) GoToQueue();
        else
        {
            // The shopper reached the store but could not collect any requested item.
            hasEnteredStore = true;
            SetShoppingBasketVisible(true);
            LeaveWithoutPurchase();
        }
    }

    private void CreateSpeechBubble()
    {
        GameObject bubble = new GameObject("CustomerSpeech");
        bubble.transform.SetParent(transform, false);
        bubble.transform.localPosition = new Vector3(0f, 2.15f, 0f);
        speechText = bubble.AddComponent<TextMeshPro>();
        speechText.alignment = TextAlignmentOptions.Center;
        speechText.fontSize = 4f;
        speechText.color = Color.white;
        speechText.outlineWidth = 0.2f;
        speechText.outlineColor = Color.black;
        speechText.text = "";
        bubble.SetActive(false);
    }

    private void ShowSpeech(string message)
    {
        if (speechText == null) CreateSpeechBubble();
        speechText.text = message;
        speechText.gameObject.SetActive(true);
        speechTimer = 2.4f;
    }

    private bool IsPickFruitAnimationPlaying()
    {
        if (customerAnimator == null || !customerAnimator.enabled || customerAnimator.layerCount == 0)
            return false;

        AnimatorStateInfo current = customerAnimator.GetCurrentAnimatorStateInfo(0);
        if (current.IsName("Pick Fruit"))
            return true;

        return customerAnimator.IsInTransition(0) &&
               customerAnimator.GetNextAnimatorStateInfo(0).IsName("Pick Fruit");
    }

    private bool TryTakeOneProduct()
    {
        if (currentShelf == null || carryPoint == null) return false;

        // Remove the item from shelf inventory immediately, but leave it visible
        // at its original shelf position so the pickup animation can lift it.
        while (true)
        {
            Transform productTransform = currentShelf.GetLastRegisteredProductForId(currentRequestedProductId);
            if (productTransform == null)
                return false;

            ProductItem item = productTransform.GetComponent<ProductItem>();
            if (item == null || item.Data == null)
            {
                currentShelf.UnregisterProduct(productTransform);
                continue;
            }

            currentShelf.UnregisterProduct(productTransform);

            if (decidedProductIds.Add(item.ProductId))
            {
                ProductDatabase database = ProductDatabase.Instance;
                float sellPrice = database != null ? database.GetSellPrice(item.ProductId) : item.MarketPrice;
                float marketPrice = item.MarketPrice;
                float ratio = marketPrice <= 0.001f ? 0f : sellPrice / marketPrice;
                float chance = ratio <= 1f ? 1f : ratio >= 1.5f ? 0f : (1.5f - ratio) / 0.5f;
                bool acceptsPrice = ratio <= 1f || (ratio < 1.5f && Random.value < chance);
                if (!acceptsPrice)
                {
                    currentShelf.RegisterProduct(productTransform);
                    orderProductIds.Remove(currentRequestedProductId);
                    currentRequestedProductId = null;
                    ShowSpeech("Too expensive!");
                    return false;
                }
            }

            carriedProducts.Add(item);
            AudioManager.PlayAddToCart();

            Rigidbody body = item.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.isKinematic = true;
                body.useGravity = false;
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            Collider[] colliders = item.GetComponentsInChildren<Collider>(true);
            foreach (Collider itemCollider in colliders) itemCollider.enabled = false;

            Renderer[] renderers = item.GetComponentsInChildren<Renderer>(true);
            hiddenCarriedRenderers[item] = renderers;
            foreach (Renderer itemRenderer in renderers)
                itemRenderer.enabled = true;

            pickupStartPosition = item.transform.position;
            pickupStartRotation = item.transform.rotation;
            item.transform.SetParent(null, true);
            animatedPickupProduct = item;
            return true;
        }
    }

    // Move the visible product from its shelf position toward the animated hand.
    private void UpdateAnimatedPickupToHand(float progress)
    {
        if (animatedPickupProduct == null || carryPoint == null) return;
        float easedProgress = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(progress));
        animatedPickupProduct.transform.position =
            Vector3.Lerp(pickupStartPosition, carryPoint.position, easedProgress);
        animatedPickupProduct.transform.rotation =
            Quaternion.Slerp(pickupStartRotation, carryPoint.rotation, easedProgress);
    }

    // Once the item reaches the hand, parent it so it follows the hand naturally.
    private void AttachPickupProductToHand()
    {
        if (animatedPickupProduct == null || carryPoint == null) return;
        animatedPickupProduct.transform.SetParent(carryPoint, true);
        animatedPickupProduct = null;
    }

    // The picked product is visible in the customer's hand during the reach animation,
    // then hidden once the hand returns so it looks like the item was placed in the basket.
    private void HideCarriedProductsInBasket()
    {
        foreach (ProductItem product in carriedProducts)
        {
            if (product == null) continue;
            if (!hiddenCarriedRenderers.TryGetValue(product, out Renderer[] renderers)) continue;
            foreach (Renderer itemRenderer in renderers)
                if (itemRenderer != null) itemRenderer.enabled = false;
        }
    }

    private static float SafeScaleDivide(float value, float divisor)
    {
        return Mathf.Abs(divisor) < 0.0001f ? value : value / divisor;
    }

    private void WaitForStock()
    {
        state = State.WaitingForStock;
        stockRetryTimer = 0.1f;
        noStockWaitTimer = NoStockLeaveDelay;
        WanderAroundStore();
    }

    private void WanderAroundStore()
    {
        // Visit nearby shelf fronts even when their shelves are empty, as if browsing.
        ShelfZone[] shelves = FindObjectsOfType<ShelfZone>();
        if (shelves != null && shelves.Length > 0)
        {
            List<ShelfZone> customerShelves = new List<ShelfZone>();
            foreach (ShelfZone shelf in shelves)
                if (shelf != null && shelf.CustomerAccessible) customerShelves.Add(shelf);

            if (customerShelves.Count > 0)
            {
                ShelfZone target = customerShelves[Random.Range(0, customerShelves.Count)];
                SetDestination(target.CustomerStandPosition);
            }
            return;
        }
        Vector3 randomOffset = Random.insideUnitSphere * 3f;
        randomOffset.y = 0f;
        NavMeshHit hit;
        if (NavMesh.SamplePosition(transform.position + randomOffset, out hit, 4f, NavMesh.AllAreas))
            SetDestination(hit.position);
    }

    private void LeaveWithoutPurchase()
    {
        if (state == State.Leaving) return;
        state = State.Leaving;
        SetDestination(owner != null ? owner.GetExitPosition() : transform.position);
    }

    public void WaitForQueueSlot()
    {
        state = State.WaitingForQueueSlot;
        queueRetryTimer = 2f;
        if (owner != null)
            SetDestination(owner.GetQueueWaitingPosition(this));
    }

    private void GoToQueue()
    {
        // A customer never leaves just because shelves are temporarily empty.
        if (!HasProducts)
        {
            WaitForStock();
            return;
        }
        state = State.GoingToQueue;
        SetDestination(owner.GetQueuePosition(this));
    }

    public void RejoinCheckoutQueue()
    {
        if (!HasProducts || owner == null || state == State.Leaving) return;
        state = State.GoingToQueue;
        SetDestination(owner.GetQueuePosition(this));
    }

    public void MoveForwardInQueue(Vector3 position)
    {
        if (!HasProducts || state == State.Leaving || state == State.WaitingAtScanner) return;
        state = State.GoingToQueue;
        SetDestination(position);
    }

    public void GoToConveyor(Transform point)
    {
        if (!HasProducts || point == null || state == State.Leaving || state == State.WaitingAtScanner) return;
        state = State.GoingToConveyor;
        SetDestination(point.position);
    }

    private Transform GetBasketStorageParent()
    {
        if (shoppingBasketObjects.Count > 0 && shoppingBasketObjects[0] != null)
            return shoppingBasketObjects[0].transform;
        return carryPoint != null ? carryPoint : transform;
    }

    private void SetProductRenderersVisible(ProductItem product, bool visible)
    {
        if (product == null) return;

        if (!hiddenCarriedRenderers.TryGetValue(product, out Renderer[] renderers))
        {
            renderers = product.GetComponentsInChildren<Renderer>(true);
            hiddenCarriedRenderers[product] = renderers;
        }

        foreach (Renderer itemRenderer in renderers)
            if (itemRenderer != null) itemRenderer.enabled = visible;
    }

    private void SetProductCollidersEnabled(ProductItem product, bool enabled)
    {
        if (product == null) return;
        Collider[] colliders = product.GetComponentsInChildren<Collider>(true);
        foreach (Collider itemCollider in colliders)
            if (itemCollider != null) itemCollider.enabled = enabled;
    }

    private void StoreProductHiddenInBasket(ProductItem product)
    {
        if (product == null) return;

        Transform itemTransform = product.transform;
        itemTransform.SetParent(GetBasketStorageParent(), false);
        itemTransform.localPosition = Vector3.zero;
        itemTransform.localRotation = Quaternion.identity;
        SetProductRenderersVisible(product, false);
        SetProductCollidersEnabled(product, false);
    }

    private bool PlaceProductOnConveyor()
    {
        if (carriedProducts.Count == 0 || owner.GetScannerPoint(this) == null)
        {
            Debug.LogWarning("[CustomerAgent] No products or missing ScannerPoint; checkout entry blocked.");
            return false;
        }

        conveyorProducts.Clear();
        scannedConveyorProducts.Clear();

        for (int i = 0; i < carriedProducts.Count; i++)
        {
            ProductItem product = carriedProducts[i];
            if (product == null) continue;

            Rigidbody body = product.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.useGravity = false;
                body.isKinematic = true;
            }

            // Keep every item hidden inside the basket first. ArrangeConveyorProducts
            // reveals only the first available belt slots.
            StoreProductHiddenInBasket(product);
            conveyorProducts.Add(product);
        }

        carriedProducts.Clear();
        if (conveyorProducts.Count == 0) return false;

        ArrangeConveyorProducts();
        Debug.Log("[CustomerAgent] Customer brought " + conveyorProducts.Count +
                  " products to checkout. Visible conveyor capacity: " + Mathf.Max(1, maxVisibleConveyorProducts) + ".");
        return true;
    }

    /// <summary>Marks one item as scanned, hides it, and reveals the next item from the basket.</summary>
    public void OnProductScanned(ProductItem product)
    {
        if (product == null || !conveyorProducts.Contains(product) || scannedConveyorProducts.Contains(product))
            return;

        scannedConveyorProducts.Add(product);
        StoreProductHiddenInBasket(product);
        ArrangeConveyorProducts();
    }

    private void ArrangeConveyorProducts()
    {
        if (owner == null || owner.GetScannerPoint(this) == null) return;

        int visibleBeltIndex = 0;
        int visibleCapacity = Mathf.Max(1, maxVisibleConveyorProducts);

        for (int i = 0; i < conveyorProducts.Count; i++)
        {
            ProductItem product = conveyorProducts[i];
            if (product == null) continue;

            // Scanned items and items waiting for a free slot remain invisible in the basket.
            if (scannedConveyorProducts.Contains(product) || visibleBeltIndex >= visibleCapacity)
            {
                StoreProductHiddenInBasket(product);
                continue;
            }

            Transform itemTransform = product.transform;
            itemTransform.SetParent(null, true);

            // Preserve the familiar left / centre / right layout for the default capacity of 3.
            float sideOffset = (visibleBeltIndex - (visibleCapacity - 1) * 0.5f) * 0.32f;
            Transform scanner = owner.GetScannerPoint(this);
            Vector3 position = scanner.position + scanner.right * sideOffset;
            itemTransform.SetPositionAndRotation(position, scanner.rotation);

            SetProductRenderersVisible(product, true);
            SetProductCollidersEnabled(product, true);
            visibleBeltIndex++;
        }
    }

    private void FaceCashier()
    {
        Transform cashierPoint = owner != null ? owner.GetCashierPoint(this) : null;
        if (cashierPoint == null) return;

        Vector3 direction = cashierPoint.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(direction.normalized);
    }

    public void LeaveAfterPayment()
    {
        if (state == State.Leaving) return;
        hasPurchased = true;
        state = State.Leaving;
        conveyorProducts.Clear();
        scannedConveyorProducts.Clear();
        carriedProducts.Clear();
        hiddenCarriedRenderers.Clear();
        SetDestination(owner != null ? owner.GetExitPosition() : transform.position);
    }
}