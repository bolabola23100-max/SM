using UnityEngine;

/// <summary>
/// Shows only the interaction buttons that match the item currently held by the player.
/// Attach this component to an always-active object (never to one of the buttons it controls).
/// </summary>
[DisallowMultipleComponent]
public class InteractionButtonsVisibility : MonoBehaviour
{
    [Header("Player Systems")]
    [SerializeField] private FurnitureController furnitureController;
    [SerializeField] private ProductInteraction productInteraction;

    [Header("Buttons")]
    [SerializeField] private GameObject rotateButton;
    [SerializeField] private GameObject cancelShelfButton;
    [SerializeField] private GameObject dropCartonButton;

    private void Awake()
    {
        RefreshButtons();
    }

    private void Update()
    {
        RefreshButtons();
    }

    private void RefreshButtons()
    {
        bool checkoutActive = CheckoutManager.Instance != null && CheckoutManager.Instance.IsActive;
        bool holdingShelf = !checkoutActive && furnitureController != null && furnitureController.IsHoldingShelf;
        bool holdingCarton = !checkoutActive && productInteraction != null && productInteraction.IsHoldingProduct;

        SetVisible(rotateButton, holdingShelf);
        SetVisible(cancelShelfButton, holdingShelf);
        SetVisible(dropCartonButton, holdingCarton);
    }

    private static void SetVisible(GameObject target, bool visible)
    {
        if (target != null && target.activeSelf != visible)
            target.SetActive(visible);
    }
}
