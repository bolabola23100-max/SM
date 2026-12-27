using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem.UI;
using TMPro;

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("References")]
    public Transform playerCamera;
    public MobileJoystick joystick;
    public TouchLook touchLook;

    [Header("Movement")]
    public float moveSpeed = 4f;
    public float gravity = -20f;
    public float jumpHeight = 1.2f;
    [Min(1f)] public float sprintSpeedMultiplier = 1.65f;
    [Min(0.05f)] public float walkingFootstepInterval = 0.48f;
    [Min(0.05f)] public float runningFootstepInterval = 0.32f;

    [Header("Sprint Button")]
    [SerializeField] private bool createSprintButton = true;
    [SerializeField] private Vector2 sprintButtonSize = new Vector2(150f, 105f);
    [SerializeField] private Vector2 sprintButtonOffset = new Vector2(-185f, 165f);
    [SerializeField] private string sprintButtonLabel = "RUN";

    [Header("Look")]
    public float mouseSensitivity = 0.05f;
    public float touchSensitivity = 0.15f;

    private CharacterController controller;

    private float verticalVelocity;
    private float cameraRotationX;

    private bool jumpRequested;
    private bool sprintButtonHeld;
    private bool wasAirborneAfterJump;
    private float nextFootstepTime;
    private GameObject sprintButtonObject;

    [HideInInspector] public bool MovementLocked;
    [HideInInspector] public bool LookLocked;

    void Start()
    {
        controller = GetComponent<CharacterController>();
        if (createSprintButton)
            CreateSprintButton();
    }

    void Update()
    {
        if (sprintButtonObject != null)
            sprintButtonObject.SetActive(!MovementLocked);

        if (!MovementLocked)
            MovePlayer();
        else
        {
            jumpRequested = false;
            sprintButtonHeld = false;
        }

        if (!LookLocked)
            LookAround();
    }

    public void Jump()
    {
        jumpRequested = true;
    }

    public void SetSprintButtonHeld(bool held)
    {
        sprintButtonHeld = held;
    }

    private void CreateSprintButton()
    {
        if (EventSystem.current == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        Canvas canvas = null;
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Canvas candidate in canvases)
        {
            if (candidate != null && candidate.isRootCanvas && candidate.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                canvas = candidate;
                break;
            }
        }

        if (canvas == null)
        {
            GameObject canvasObject = new GameObject("SprintButtonCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 80;
            CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
        }

        sprintButtonObject = new GameObject("SprintButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(EventTrigger));
        RectTransform rect = sprintButtonObject.GetComponent<RectTransform>();
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = sprintButtonOffset;
        rect.sizeDelta = sprintButtonSize;

        Image image = sprintButtonObject.GetComponent<Image>();
        image.color = new Color(0.08f, 0.48f, 0.18f, 0.88f);
        Button button = sprintButtonObject.GetComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.highlightedColor = new Color(0.16f, 0.68f, 0.28f, 1f);
        colors.pressedColor = new Color(0.04f, 0.3f, 0.1f, 1f);
        button.colors = colors;

        GameObject labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform labelRect = labelObject.GetComponent<RectTransform>();
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;
        TextMeshProUGUI label = labelObject.GetComponent<TextMeshProUGUI>();
        label.text = sprintButtonLabel;
        label.fontSize = 30f;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;

        EventTrigger trigger = sprintButtonObject.GetComponent<EventTrigger>();
        trigger.triggers = new System.Collections.Generic.List<EventTrigger.Entry>();
        AddSprintTrigger(trigger, EventTriggerType.PointerDown, true);
        AddSprintTrigger(trigger, EventTriggerType.PointerUp, false);
        AddSprintTrigger(trigger, EventTriggerType.PointerExit, false);
    }

    private void AddSprintTrigger(EventTrigger trigger, EventTriggerType eventType, bool held)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = eventType };
        entry.callback.AddListener(_ => SetSprintButtonHeld(held));
        trigger.triggers.Add(entry);
    }

    void MovePlayer()
    {
        float x = 0f;
        float z = 0f;

        // Keyboard - New Input System
        if (Keyboard.current != null)
        {
            if (Keyboard.current.aKey.isPressed)
                x = -1f;

            if (Keyboard.current.dKey.isPressed)
                x = 1f;

            if (Keyboard.current.wKey.isPressed)
                z = 1f;

            if (Keyboard.current.sKey.isPressed)
                z = -1f;

            if (Keyboard.current.spaceKey.wasPressedThisFrame)
                jumpRequested = true;
        }

        // Mobile Joystick
        if (joystick != null &&
            joystick.InputDirection.sqrMagnitude > 0.01f)
        {
            x = joystick.InputDirection.x;
            z = joystick.InputDirection.y;
        }

        Vector3 direction =
            transform.right * x +
            transform.forward * z;

        direction = Vector3.ClampMagnitude(direction, 1f);

        bool groundedBeforeMove = controller.isGrounded;
        bool sprinting = sprintButtonHeld || (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed);
        float currentSpeed = moveSpeed * (sprinting ? sprintSpeedMultiplier : 1f);

        if (groundedBeforeMove)
        {
            if (verticalVelocity < 0f)
                verticalVelocity = -2f;

            if (jumpRequested)
            {
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                AudioManager.PlayJump();
                wasAirborneAfterJump = true;
            }
        }

        jumpRequested = false;
        verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = direction * currentSpeed;
        velocity.y = verticalVelocity;
        controller.Move(velocity * Time.deltaTime);

        bool groundedAfterMove = controller.isGrounded;
        if (wasAirborneAfterJump && groundedAfterMove)
        {
            AudioManager.PlayLanding();
            wasAirborneAfterJump = false;
        }

        bool movingOnGround = groundedAfterMove && direction.sqrMagnitude > 0.04f;
        if (movingOnGround && Time.time >= nextFootstepTime)
        {
            AudioManager.PlayFootstep(sprinting);
            nextFootstepTime = Time.time + (sprinting ? runningFootstepInterval : walkingFootstepInterval);
        }
    }

    void LookAround()
    {
        float mouseX = 0f;
        float mouseY = 0f;

        // New Input System Mouse
        if (Mouse.current != null)
        {
            Vector2 mouseDelta =
                Mouse.current.delta.ReadValue();

            mouseX = mouseDelta.x * mouseSensitivity;
            mouseY = mouseDelta.y * mouseSensitivity;
        }

        Vector2 touchDelta = Vector2.zero;

        if (touchLook != null)
        {
            touchDelta = touchLook.ConsumeDelta();
        }

        float lookX =
            mouseX + touchDelta.x * touchSensitivity;

        float lookY =
            mouseY + touchDelta.y * touchSensitivity;

        transform.Rotate(Vector3.up * lookX);

        cameraRotationX -= lookY;

        cameraRotationX =
            Mathf.Clamp(cameraRotationX, -80f, 80f);

        playerCamera.localRotation =
            Quaternion.Euler(cameraRotationX, 0f, 0f);
    }
}