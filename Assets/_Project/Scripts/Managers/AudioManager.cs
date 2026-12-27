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
    private readonly HashSet<Button> hookedButtons = new HashSet<Button>();
    private readonly HashSet<ProductBox> hookedCartons = new HashSet<ProductBox>();
    private readonly HashSet<LevelProgressionManager> hookedLevels = new HashSet<LevelProgressionManager>();
    private readonly HashSet<DayNightCycle> hookedCycles = new HashSet<DayNightCycle>();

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
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) { HookSceneObjects(); }
    private void HookSceneObjects() { HookButtons(); HookEventSources(); }

    private void HookButtons()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Button button in buttons)
            if (button != null && hookedButtons.Add(button))
                button.onClick.AddListener(HandleButtonPressed);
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
            cycle.StoreOpenChanged += HandleStoreOpenChanged;
        }
    }

    private void HandleButtonPressed() { PlayClip(buttonPress); }
    private void HandleCartonOpened(ProductBox box) { PlayClip(cartonOpened); }
    private void HandleCartonClosed(ProductBox box) { PlayClip(cartonClosed); }
    private void HandleLevelUp(int oldLevel, int newLevel) { PlayClip(levelUp); }
    private void HandleRewardClaimed(int rewardLevel) { PlayClip(rewardClaimed); }
    private void HandleStoreOpenChanged(bool isOpen) { PlayClip(isOpen ? storeOpened : storeClosed); }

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
    public void SetSoundEffectsEnabled(bool enabled) { soundEffectsEnabled = enabled; }
    public void SetMusicVolume(float volume) { musicVolume = Mathf.Clamp01(volume); ApplyMusicSettings(); }
    public void SetSoundEffectsVolume(float volume) { soundEffectsVolume = Mathf.Clamp01(volume); }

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
        foreach (DayNightCycle cycle in hookedCycles)
        {
            if (cycle == null) continue;
            cycle.StoreOpenChanged -= HandleStoreOpenChanged;
        }
        Instance = null;
    }
}