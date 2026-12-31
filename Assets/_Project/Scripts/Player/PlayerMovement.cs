using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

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

    [Header("Sprint Button")]
    [Tooltip("Drag the manually created RUN UI Button here. Hold to sprint.")]
    [SerializeField] private Button sprintButton;

    [Header("Look")]
    public float mouseSensitivity = 0.05f;
    public float touchSensitivity = 0.15f;

    private CharacterController controller;

    private float verticalVelocity;
    private float cameraRotationX;

    private bool jumpRequested;
    private bool sprintButtonHeld;
    private bool wasAirborneAfterJump;
    private EventTrigger sprintButtonTrigger;

    [HideInInspector] public bool MovementLocked;
    [HideInInspector] public bool LookLocked;

    void Start()
    {
        controller = GetComponent<CharacterController>();
        SetupSprintButton();
    }

    void Update()
    {
        if (sprintButton != null)
            sprintButton.gameObject.SetActive(!MovementLocked);

        if (!MovementLocked)
            MovePlayer();
        else
        {
            jumpRequested = false;
            sprintButtonHeld = false;
            AudioManager.StopMovementLoop(gameObject);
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

    private void SetupSprintButton()
    {
        if (sprintButton == null)
        {
            Debug.LogWarning("PlayerMovement: Assign the manually created RUN Button in the Inspector.");
            return;
        }

        sprintButtonTrigger = sprintButton.GetComponent<EventTrigger>();
        if (sprintButtonTrigger == null)
            sprintButtonTrigger = sprintButton.gameObject.AddComponent<EventTrigger>();

        if (sprintButtonTrigger.triggers == null)
            sprintButtonTrigger.triggers = new System.Collections.Generic.List<EventTrigger.Entry>();

        AddSprintTrigger(EventTriggerType.PointerDown, true);
        AddSprintTrigger(EventTriggerType.PointerUp, false);
        AddSprintTrigger(EventTriggerType.PointerExit, false);
    }

    private void AddSprintTrigger(EventTriggerType eventType, bool held)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = eventType };
        entry.callback.AddListener(_ => SetSprintButtonHeld(held));
        sprintButtonTrigger.triggers.Add(entry);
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

        Vector3 actualHorizontalVelocity = controller.velocity;
        actualHorizontalVelocity.y = 0f;
        bool movingOnGround = groundedAfterMove && actualHorizontalVelocity.sqrMagnitude > 0.04f;
        AudioManager.SetMovementLoop(gameObject, movingOnGround, sprinting);
    }

    private void OnDisable()
    {
        AudioManager.StopMovementLoop(gameObject);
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