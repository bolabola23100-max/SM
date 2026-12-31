using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class AudioManager : MonoBehaviour
{
    public static AudioManager Instance { get; private set; }

    [Header("Background Music")]
    [SerializeField] private AudioClip backgroundMusic;
    [Header("UI - Button Press")]
    [SerializeField] private AudioClip buttonPress;
    [Header("Player Movement")]
    [SerializeField] private AudioClip jump;
    [SerializeField] private AudioClip landing;
    [SerializeField] private AudioClip walkingFootstep;
    [SerializeField] private AudioClip runningFootstep;
    [Header("Player Interaction")]
    [SerializeField] private AudioClip productPickup;
    [SerializeField] private AudioClip productDrop;
    [Header("Cashier")]
    [SerializeField] private AudioClip cashierScan;
    [Header("Customers")]
    [SerializeField] private AudioClip customerSpawn;
    [Header("Shopping")]
    [SerializeField] private AudioClip addToCart;
    [SerializeField] private AudioClip orderConfirmed;
    [SerializeField] private AudioClip saleCompleted;
    [SerializeField] private AudioClip transactionRejected;
    [Header("Progression")]
    [SerializeField] private AudioClip levelUp;
    [SerializeField] private AudioClip rewardClaimed;
    [Header("Store")]
    [SerializeField] private AudioClip storeOpened;
    [SerializeField] private AudioClip storeClosed;
    [Header("Cartons")]
    [SerializeField] private AudioClip cartonOpened;
    [SerializeField] private AudioClip cartonClosed;
    [SerializeField] private AudioClip cartonThrown;
    [Header("Management")]
    [SerializeField] private AudioClip expansionPurchased;
    [SerializeField] private AudioClip employeeAssigned;
    [SerializeField] private AudioClip employeeFired;
    [Header("Music Settings")]
    [SerializeField] private bool musicEnabled = true;
    [Range(0f, 1f)] [SerializeField] private float musicVolume = 0.5f;
    [Header("Sound Effects Settings")]
    [SerializeField] private bool soundEffectsEnabled = true;
    [Range(0f, 1f)] [SerializeField] private float soundEffectsVolume = 1f;
    [Min(0f)] [SerializeField] private float minimumSaleSoundInterval = 0.45f;

    private AudioSource musicSource, sfxSource, saleSource;
    private float nextScanTime, lastSaleSoundTime = -100f;
    private readonly Dictionary<GameObject, AudioSource> movementSources = new Dictionary<GameObject, AudioSource>();
    private float nextMovementCleanupTime;
    private readonly HashSet<Button> hookedButtons = new HashSet<Button>();
    private readonly HashSet<ProductBox> hookedCartons = new HashSet<ProductBox>();
    private readonly HashSet<LevelProgressionManager> hookedLevels = new HashSet<LevelProgressionManager>();
    private readonly HashSet<DayNightCycle> hookedCycles = new HashSet<DayNightCycle>();
    private readonly Dictionary<DayNightCycle, bool> lastStoreOpenStates = new Dictionary<DayNightCycle, bool>();
    private readonly Dictionary<DayNightCycle, System.Action<bool>> storeStateHandlers = new Dictionary<DayNightCycle, System.Action<bool>>();

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        musicSource = CreateSource(true);
        sfxSource = CreateSource(false);
        saleSource = CreateSource(false);
        ApplyMusicSettings();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private AudioSource CreateSource(bool loop)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        return source;
    }

    private void Start() { HookSceneObjects(); }

    private void Update()
    {
        if (Time.unscaledTime < nextScanTime) return;
        nextScanTime = Time.unscaledTime + 0.35f;
        HookButtons();
        HookEventSources();
        CleanupMovementSources();
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) { HookSceneObjects(); }
    private void HookSceneObjects() { HookButtons(); HookEventSources(); }

    private void HookButtons()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Button button in buttons)
        {
            // Only buttons belonging to the in-game computer UI should play
            // the generic button click sound. HUD and other world buttons stay silent.
            if (button == null || !IsComputerButton(button)) continue;

            if (hookedButtons.Add(button))
                button.onClick.AddListener(HandleButtonPressed);
        }
    }

    private bool IsComputerButton(Button button)
    {
        Transform current = button.transform;
        while (current != null)
        {
            if (current.name.ToLowerInvariant().Contains("computer"))
                return true;

            current = current.parent;
        }

        return false;
    }

    private void HookEventSources()
    {
        foreach (ProductBox box in FindObjectsByType<ProductBox>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (box == null || !hookedCartons.Add(box)) continue;
            box.Opened += HandleCartonOpened;
            box.Closed += HandleCartonClosed;
        }
        foreach (LevelProgressionManager levels in FindObjectsByType<LevelProgressionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (levels == null || !hookedLevels.Add(levels)) continue;
            levels.LevelUp += HandleLevelUp;
            levels.RewardClaimed += HandleRewardClaimed;
        }
        foreach (DayNightCycle cycle in FindObjectsByType<DayNightCycle>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (cycle == null || !hookedCycles.Add(cycle)) continue;

            // Remember the current state before subscribing. The initial
            // StoreOpenChanged(false) event at scene startup is not a real
            // closing action and must not play the store-closed sound.
            lastStoreOpenStates[cycle] = cycle.IsStoreOpen;
            System.Action<bool> handler = isOpen => HandleStoreOpenChanged(cycle, isOpen);
            storeStateHandlers[cycle] = handler;
            cycle.StoreOpenChanged += handler;
        }
    }

    private void HandleButtonPressed() { PlayClip(buttonPress); }
    private void HandleCartonOpened(ProductBox box) { PlayClip(cartonOpened); }
    private void HandleCartonClosed(ProductBox box) { PlayClip(cartonClosed); }
    private void HandleLevelUp(int oldLevel, int newLevel) { PlayClip(levelUp); }
    private void HandleRewardClaimed(int rewardLevel) { PlayClip(rewardClaimed); }
    private void HandleStoreOpenChanged(DayNightCycle cycle, bool isOpen)
    {
        if (cycle == null) return;

        bool previousState;
        if (!lastStoreOpenStates.TryGetValue(cycle, out previousState))
        {
            lastStoreOpenStates[cycle] = isOpen;
            return;
        }

        if (previousState == isOpen) return;

        lastStoreOpenStates[cycle] = isOpen;
        PlayClip(isOpen ? storeOpened : storeClosed);
    }

    private void PlayClip(AudioClip clip)
    {
        if (!soundEffectsEnabled || clip == null || sfxSource == null) return;
        sfxSource.PlayOneShot(clip, soundEffectsVolume);
    }

    private void PlaySaleClip()
    {
        if (!soundEffectsEnabled || saleCompleted == null || saleSource == null) return;
        if (Time.unscaledTime - lastSaleSoundTime < minimumSaleSoundInterval) return;
        lastSaleSoundTime = Time.unscaledTime;
        saleSource.Stop();
        saleSource.PlayOneShot(saleCompleted, soundEffectsVolume);
    }

    private void ApplyMusicSettings()
    {
        if (musicSource == null) return;
        musicSource.volume = musicVolume;
        musicSource.mute = !musicEnabled;
        musicSource.clip = backgroundMusic;
        if (backgroundMusic != null && !musicSource.isPlaying) musicSource.Play();
        else if (backgroundMusic == null && musicSource.isPlaying) musicSource.Stop();
    }

    public void SetMusicEnabled(bool enabled) { musicEnabled = enabled; ApplyMusicSettings(); }
    public void SetSoundEffectsEnabled(bool enabled)
    {
        soundEffectsEnabled = enabled;
        if (!enabled)
            foreach (AudioSource source in movementSources.Values)
                if (source != null) source.Stop();
    }
    public void SetMusicVolume(float volume) { musicVolume = Mathf.Clamp01(volume); ApplyMusicSettings(); }
    public void SetSoundEffectsVolume(float volume)
    {
        soundEffectsVolume = Mathf.Clamp01(volume);
        foreach (AudioSource source in movementSources.Values)
            if (source != null) source.volume = soundEffectsVolume;
    }

    public static void SetMovementLoop(GameObject actor, bool moving, bool running = false)
    {
        if (Instance != null) Instance.UpdateMovementLoop(actor, moving, running);
    }

    public static void StopMovementLoop(GameObject actor)
    {
        if (Instance != null) Instance.UpdateMovementLoop(actor, false, false);
    }

    private void UpdateMovementLoop(GameObject actor, bool moving, bool running)
    {
        if (actor == null) return;

        AudioSource source = null;
        movementSources.TryGetValue(actor, out source);

        // Movement footsteps belong to the player only. NPCs (customers,
        // employees and pedestrians) must stay silent even if their AI calls
        // SetMovementLoop by mistake.
        if (actor.GetComponent<PlayerMovement>() == null)
        {
            if (source != null && source.isPlaying) source.Stop();
            return;
        }

        AudioClip clip = running ? runningFootstep : walkingFootstep;
        if (!moving || !soundEffectsEnabled || clip == null)
        {
            if (source != null && source.isPlaying) source.Stop();
            return;
        }

        if (source == null)
        {
            // A dedicated source keeps each character's movement audio independent.
            source = actor.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 1.5f;
            source.maxDistance = 14f;
            movementSources[actor] = source;
        }

        source.volume = soundEffectsVolume;
        if (source.clip != clip)
        {
            source.Stop();
            source.clip = clip;
            source.loop = true;
        }
        if (!source.isPlaying) source.Play();
    }

    private void CleanupMovementSources()
    {
        if (Time.unscaledTime < nextMovementCleanupTime) return;
        nextMovementCleanupTime = Time.unscaledTime + 2f;
        List<GameObject> destroyedActors = null;
        foreach (KeyValuePair<GameObject, AudioSource> pair in movementSources)
        {
            if (pair.Key != null) continue;
            if (destroyedActors == null) destroyedActors = new List<GameObject>();
            destroyedActors.Add(pair.Key);
        }
        if (destroyedActors != null)
            foreach (GameObject actor in destroyedActors) movementSources.Remove(actor);
    }

    public static void PlayJump() { if (Instance != null) Instance.PlayClip(Instance.jump); }
    public static void PlayLanding() { if (Instance != null) Instance.PlayClip(Instance.landing); }
    public static void PlayFootstep(bool running) { if (Instance != null) Instance.PlayClip(running ? Instance.runningFootstep : Instance.walkingFootstep); }
    public static void PlayProductPickup() { if (Instance != null) Instance.PlayClip(Instance.productPickup); }
    public static void PlayProductDrop() { if (Instance != null) Instance.PlayClip(Instance.productDrop); }
    public static void PlayCashierScan() { if (Instance != null) Instance.PlayClip(Instance.cashierScan); }
    public static void PlayCustomerSpawn() { if (Instance != null) Instance.PlayClip(Instance.customerSpawn); }
    public static void PlayAddToCart() { if (Instance != null) Instance.PlayClip(Instance.addToCart); }
    public static void PlayOrderConfirmed() { if (Instance != null) Instance.PlayClip(Instance.orderConfirmed); }
    public static void PlaySaleCompleted() { if (Instance != null) Instance.PlaySaleClip(); }
    public static void PlayTransactionRejected() { if (Instance != null) Instance.PlayClip(Instance.transactionRejected); }
    public static void PlayCartonThrown() { if (Instance != null) Instance.PlayClip(Instance.cartonThrown); }
    public static void PlayExpansionPurchased() { if (Instance != null) Instance.PlayClip(Instance.expansionPurchased); }
    public static void PlayEmployeeAssigned() { if (Instance != null) Instance.PlayClip(Instance.employeeAssigned); }
    public static void PlayEmployeeFired() { if (Instance != null) Instance.PlayClip(Instance.employeeFired); }

    private void OnDestroy()
    {
        if (Instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        foreach (Button button in hookedButtons)
            if (button != null) button.onClick.RemoveListener(HandleButtonPressed);
        foreach (ProductBox box in hookedCartons)
        {
            if (box == null) continue;
            box.Opened -= HandleCartonOpened;
            box.Closed -= HandleCartonClosed;
        }
        foreach (LevelProgressionManager levels in hookedLevels)
        {
            if (levels == null) continue;
            levels.LevelUp -= HandleLevelUp;
            levels.RewardClaimed -= HandleRewardClaimed;
        }
        foreach (KeyValuePair<DayNightCycle, System.Action<bool>> pair in storeStateHandlers)
        {
            if (pair.Key != null)
                pair.Key.StoreOpenChanged -= pair.Value;
        }
        storeStateHandlers.Clear();
        lastStoreOpenStates.Clear();
        foreach (AudioSource source in movementSources.Values)
        {
            if (source == null) continue;
            source.Stop();
            Destroy(source);
        }
        movementSources.Clear();
        Instance = null;
    }
}