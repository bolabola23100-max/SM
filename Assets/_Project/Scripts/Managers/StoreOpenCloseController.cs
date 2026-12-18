using TMPro;
using UnityEngine;

/// <summary>
/// Attach this to the 3D store sign. The existing Interact button calls TryToggleStore
/// when the player's camera ray is aimed at this sign.
/// </summary>
public class StoreOpenCloseController : MonoBehaviour
{
    [Header("Sign Text")]
    [SerializeField] private TMP_Text signText;
    [SerializeField] private string openText = "STORE OPEN";
    [SerializeField] private string closedText = "STORE CLOSED";

    [Header("Bright Sign Colors")]
    [SerializeField] private Color openColor = new Color(0.12f, 1f, 0.18f, 1f);
    [SerializeField] private Color closedColor = new Color(1f, 0.035f, 0.025f, 1f);
    [Range(0f, 5f)] [SerializeField] private float glowStrength = 2.5f;

    private DayNightCycle dayNightCycle;
    private Material runtimeTextMaterial;

    private void Awake()
    {
        dayNightCycle = FindObjectOfType<DayNightCycle>();
        if (dayNightCycle != null)
            dayNightCycle.StoreOpenChanged += HandleStoreOpenChanged;

        if (signText != null && signText.fontMaterial != null)
        {
            runtimeTextMaterial = new Material(signText.fontMaterial);
            signText.fontMaterial = runtimeTextMaterial;
        }
    }

    private void Start()
    {
        if (dayNightCycle == null)
        {
            Debug.LogError("[StoreOpenCloseController] DayNightCycle was not found in the scene.", this);
            enabled = false;
            return;
        }

        RefreshSign();
    }

    /// <summary>Called by HoldInteractionButton when the player aims at this sign and presses Interact.</summary>
    public bool TryToggleStore()
    {
        if (dayNightCycle == null || !enabled)
            return false;

        if (dayNightCycle.IsStoreOpen)
            dayNightCycle.CloseStore();
        else
            dayNightCycle.OpenStore();

        RefreshSign();
        return true;
    }

    private void HandleStoreOpenChanged(bool isOpen)
    {
        RefreshSign();
    }

    private void RefreshSign()
    {
        bool isOpen = dayNightCycle != null && dayNightCycle.IsStoreOpen;
        Color stateColor = isOpen ? openColor : closedColor;

        if (signText != null)
        {
            signText.text = isOpen ? openText : closedText;
            signText.color = stateColor;
        }

        if (runtimeTextMaterial != null)
        {
            runtimeTextMaterial.EnableKeyword("GLOW_ON");

            if (runtimeTextMaterial.HasProperty("_GlowColor"))
                runtimeTextMaterial.SetColor("_GlowColor", stateColor * glowStrength);

            if (runtimeTextMaterial.HasProperty("_GlowPower"))
                runtimeTextMaterial.SetFloat("_GlowPower", 0.8f);

            if (runtimeTextMaterial.HasProperty("_GlowOuter"))
                runtimeTextMaterial.SetFloat("_GlowOuter", 0.5f);
        }
    }

    private void OnDestroy()
    {
        if (dayNightCycle != null)
            dayNightCycle.StoreOpenChanged -= HandleStoreOpenChanged;

        if (runtimeTextMaterial != null)
            Destroy(runtimeTextMaterial);
    }
}
