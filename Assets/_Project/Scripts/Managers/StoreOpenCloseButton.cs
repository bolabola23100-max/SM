using TMPro;
using UnityEngine;

/// <summary>
/// Connect this component to a manually-created 3D TextMeshPro store sign.
/// Call ToggleStore from a UnityEvent or the game's interaction system.
/// A Collider on the text object also enables mouse testing in the Editor.
/// </summary>
[DisallowMultipleComponent]
public class StoreOpenCloseButton : MonoBehaviour
{
    [SerializeField] private DayNightCycle dayNightCycle;
    [SerializeField] private TextMeshPro label;
    [SerializeField] private string openLabel = "OPEN STORE";
    [SerializeField] private string closeLabel = "CLOSE STORE";

    private void Awake()
    {
        if (dayNightCycle == null)
            dayNightCycle = FindObjectOfType<DayNightCycle>();

        if (label == null)
            label = GetComponent<TextMeshPro>();

        if (dayNightCycle == null)
            Debug.LogError("[StoreOpenCloseButton] DayNightCycle was not found.", this);
    }

    private void OnEnable()
    {
        if (dayNightCycle != null)
            dayNightCycle.StoreOpenChanged += RefreshLabel;

        RefreshLabel(dayNightCycle != null && dayNightCycle.IsStoreOpen);
    }

    private void OnDisable()
    {
        if (dayNightCycle != null)
            dayNightCycle.StoreOpenChanged -= RefreshLabel;
    }

    /// <summary>Assign this public method to the 3D text interaction / UnityEvent.</summary>
    public void ToggleStore()
    {
        if (dayNightCycle == null)
        {
            Debug.LogWarning("[StoreOpenCloseButton] Cannot toggle: DayNightCycle is missing.", this);
            return;
        }

        if (dayNightCycle.IsStoreOpen)
            dayNightCycle.CloseStore();
        else
            dayNightCycle.OpenStore();

        RefreshLabel(dayNightCycle.IsStoreOpen);
    }

    /// <summary>Allows quick mouse testing when this object has a Collider.</summary>
    private void OnMouseDown()
    {
        ToggleStore();
    }

    private void RefreshLabel(bool isOpen)
    {
        if (label != null)
            label.text = isOpen ? closeLabel : openLabel;
    }
}
