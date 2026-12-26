using UnityEngine;

/// <summary>
/// One shared employee standing point for an entire shelf unit.
/// Put this component on the shelf unit root and assign a scene-level
/// standing point that is NOT parented to the rotating shelf.
/// Every child ShelfZone automatically uses the same point.
/// </summary>
[DisallowMultipleComponent]
public class ShelfStockingPoint : MonoBehaviour
{
    [SerializeField, Tooltip("One fixed point in front of this whole shelf unit. Keep this Transform outside the rotating shelf hierarchy.")]
    private Transform standingPoint;

    public Transform StandingPoint => standingPoint;
}
