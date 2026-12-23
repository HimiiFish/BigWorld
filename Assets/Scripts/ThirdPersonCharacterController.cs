using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
[DisallowMultipleComponent]
public class ThirdPersonCharacterController : MonoBehaviour
{
    [Header("输入")]
    [Tooltip("拖入 InputSystem_Actions。留空则直接读取键盘、鼠标和手柄。")]
    [SerializeField] private InputActionAsset inputActionAsset;

    [Header("移动")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private float walkSpeed = 4.5f;
    [SerializeField] private float sprintSpeed = 7.5f;
    [SerializeField] private float rotationSharpness = 12f;

    [Header("跳跃与重力")]
    [SerializeField] private float jumpHeight = 1.4f;
    [Tooltip("负值表示向下，例如 -20。")]
    [SerializeField] private float gravityAcceleration = -20f;
    [SerializeField] private float groundedStickVelocity = -2f;
    [SerializeField] private float maximumFallSpeed = 40f;

    [Header("落地")]
    [SerializeField] private LayerMask groundMask = ~0;
    [SerializeField] private bool alignToGroundOnStart = true;

    [Header("动画")]
    [SerializeField] private Animator characterAnimator;
    [SerializeField] private string movementSpeedParameter = "Speed";
    [SerializeField] private float animationDampTime = 0.1f;

    private CharacterController characterController;
    private InputAction movementAction;
    private InputAction jumpAction;
    private InputAction sprintAction;
    private float verticalVelocity;

    private void Reset()
    {
        CharacterController attachedCharacterController = GetComponent<CharacterController>();
        attachedCharacterController.height = 2f;
        attachedCharacterController.radius = 0.4f;
        attachedCharacterController.center = new Vector3(0f, 1f, 0f);
        attachedCharacterController.stepOffset = 0.4f;
        attachedCharacterController.slopeLimit = 50f;
    }

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();

        if (characterAnimator == null || !characterAnimator.enabled)
        {
            characterAnimator = null;
            Animator[] childAnimators = GetComponentsInChildren<Animator>(true);
            for (int animatorIndex = 0; animatorIndex < childAnimators.Length; animatorIndex++)
            {
                if (childAnimators[animatorIndex].enabled && childAnimators[animatorIndex].gameObject != gameObject)
                {
                    characterAnimator = childAnimators[animatorIndex];
                    break;
                }
            }
        }

        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        if (inputActionAsset == null)
        {
            return;
        }

        InputActionMap playerActionMap = inputActionAsset.FindActionMap("Player", true);
        movementAction = playerActionMap.FindAction("Move", true);
        jumpAction = playerActionMap.FindAction("Jump", true);
        sprintAction = playerActionMap.FindAction("Sprint", true);
    }

    private void OnEnable()
    {
        movementAction?.Enable();
        jumpAction?.Enable();
        sprintAction?.Enable();
    }

    private void Start()
    {
        if (alignToGroundOnStart)
        {
            AlignToGround();
        }
    }

    private void OnDisable()
    {
        movementAction?.Disable();
        jumpAction?.Disable();
        sprintAction?.Disable();
    }

    private void Update()
    {
        Vector2 movementInput = ReadMovementInput();
        bool isSprinting = ReadSprintPressed();
        bool jumpPressed = ReadJumpPressed();

        Vector3 worldMovementDirection = CalculateWorldMovementDirection(movementInput);
        float currentSpeed = isSprinting ? sprintSpeed : walkSpeed;
        Vector3 horizontalVelocity = worldMovementDirection * currentSpeed;

        bool isGrounded = characterController.isGrounded;
        if (isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = groundedStickVelocity;
        }

        if (isGrounded && jumpPressed)
        {
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravityAcceleration);
        }

        verticalVelocity += gravityAcceleration * Time.deltaTime;
        verticalVelocity = Mathf.Max(verticalVelocity, -maximumFallSpeed);

        Vector3 frameVelocity = horizontalVelocity;
        frameVelocity.y = verticalVelocity;
        characterController.Move(frameVelocity * Time.deltaTime);

        RotateTowardMovement(worldMovementDirection);
        UpdateMovementAnimation(horizontalVelocity);
    }

    private void UpdateMovementAnimation(Vector3 horizontalVelocity)
    {
        if (characterAnimator == null || string.IsNullOrEmpty(movementSpeedParameter))
        {
            return;
        }

        float horizontalSpeed = new Vector3(horizontalVelocity.x, 0f, horizontalVelocity.z).magnitude;
        characterAnimator.SetFloat(movementSpeedParameter, horizontalSpeed, animationDampTime, Time.deltaTime);
    }

    private Vector3 CalculateWorldMovementDirection(Vector2 movementInput)
    {
        Vector3 forward = transform.forward;
        Vector3 right = transform.right;

        if (cameraTransform != null)
        {
            forward = cameraTransform.forward;
            right = cameraTransform.right;
        }

        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();

        Vector3 worldMovementDirection = right * movementInput.x + forward * movementInput.y;
        if (worldMovementDirection.sqrMagnitude > 1f)
        {
            worldMovementDirection.Normalize();
        }

        return worldMovementDirection;
    }

    private void RotateTowardMovement(Vector3 worldMovementDirection)
    {
        if (worldMovementDirection.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Quaternion targetRotation = Quaternion.LookRotation(worldMovementDirection, Vector3.up);
        float rotationInterpolation = 1f - Mathf.Exp(-rotationSharpness * Time.deltaTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationInterpolation);
    }

    private void AlignToGround()
    {
        Vector3 rayOrigin = new Vector3(transform.position.x, transform.position.y + 1000f, transform.position.z);
        RaycastHit[] groundHits = Physics.RaycastAll(rayOrigin, Vector3.down, 2000f, groundMask, QueryTriggerInteraction.Ignore);
        float nearestGroundDistance = float.PositiveInfinity;
        bool foundGround = false;
        Vector3 groundPoint = Vector3.zero;

        for (int hitIndex = 0; hitIndex < groundHits.Length; hitIndex++)
        {
            Transform hitTransform = groundHits[hitIndex].transform;
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
            {
                continue;
            }

            if (groundHits[hitIndex].distance < nearestGroundDistance)
            {
                nearestGroundDistance = groundHits[hitIndex].distance;
                groundPoint = groundHits[hitIndex].point;
                foundGround = true;
            }
        }

        if (!foundGround)
        {
            return;
        }

        float bottomOffset = characterController.center.y - characterController.height * 0.5f;
        Vector3 groundedPosition = transform.position;
        groundedPosition.y = groundPoint.y - bottomOffset + 0.05f;
        transform.position = groundedPosition;
    }

    private Vector2 ReadMovementInput()
    {
        if (movementAction != null)
        {
            return Vector2.ClampMagnitude(movementAction.ReadValue<Vector2>(), 1f);
        }

        Vector2 movementInput = Vector2.zero;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
            {
                movementInput.y += 1f;
            }

            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
            {
                movementInput.y -= 1f;
            }

            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            {
                movementInput.x -= 1f;
            }

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            {
                movementInput.x += 1f;
            }
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null)
        {
            Vector2 stickInput = gamepad.leftStick.ReadValue();
            if (stickInput.sqrMagnitude > movementInput.sqrMagnitude)
            {
                movementInput = stickInput;
            }
        }

        return Vector2.ClampMagnitude(movementInput, 1f);
    }

    private bool ReadJumpPressed()
    {
        if (jumpAction != null)
        {
            return jumpAction.WasPressedThisFrame();
        }

        bool keyboardJump = Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
        bool gamepadJump = Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame;
        return keyboardJump || gamepadJump;
    }

    private bool ReadSprintPressed()
    {
        if (sprintAction != null)
        {
            return sprintAction.IsPressed();
        }

        bool keyboardSprint = Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
        bool gamepadSprint = Gamepad.current != null && Gamepad.current.leftStickButton.isPressed;
        return keyboardSprint || gamepadSprint;
    }
}
