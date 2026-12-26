using UnityEngine;

/// <summary>
/// One shared employee standing point for an entire shelf unit.
/// Put this component on the shelf unit root. Assign one child Transform
/// positioned in front of the unit; it rotates together with the shelf.
/// Every child ShelfZone automatically uses the same point.
/// </summary>
[DisallowMultipleComponent]
public class ShelfStockingPoint : MonoBehaviour
{
    [SerializeField, Tooltip("One point in front of the whole shelf unit. Make it a child of this shelf root so it follows the unit when rotated.")]
    private Transform standingPoint;

    public Transform StandingPoint => standingPoint;
}
