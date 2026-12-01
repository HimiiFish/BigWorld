using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
public class ThirdPersonCameraFollow : MonoBehaviour
{
    [Header("输入")]
    [Tooltip("拖入 InputSystem_Actions。留空则直接读取鼠标和手柄右摇杆。")]
    [SerializeField] private InputActionAsset inputActionAsset;

    [Header("跟随")]
    [SerializeField] private Transform followTarget;
    [SerializeField] private float pivotHeight = 1.6f;
    [SerializeField] private float followDistance = 5f;
    [SerializeField] private float minimumFollowDistance = 2f;
    [SerializeField] private float maximumFollowDistance = 10f;
    [SerializeField] private float positionSharpness = 18f;

    [Header("视角")]
    [SerializeField] private float mouseLookDegreesPerPixel = 0.12f;
    [SerializeField] private float gamepadLookDegreesPerSecond = 180f;
    [SerializeField] private float minimumPitchAngle = -30f;
    [SerializeField] private float maximumPitchAngle = 65f;
    [SerializeField] private float scrollZoomSpeed = 0.8f;

    [Header("遮挡")]
    [SerializeField] private float collisionRadius = 0.25f;
    [SerializeField] private float collisionSurfaceOffset = 0.15f;
    [SerializeField] private LayerMask collisionMask = ~0;

    private readonly RaycastHit[] collisionHits = new RaycastHit[16];
    private InputAction lookAction;
    private float yawAngle;
    private float pitchAngle = 15f;
    private float desiredFollowDistance;

    private void Awake()
    {
        if (followTarget == null)
        {
            ThirdPersonCharacterController characterController = FindAnyObjectByType<ThirdPersonCharacterController>();
            if (characterController != null)
            {
                followTarget = characterController.transform;
            }
        }

        if (followTarget != null)
        {
            yawAngle = followTarget.eulerAngles.y;
        }

        desiredFollowDistance = followDistance;

        if (inputActionAsset == null)
        {
            return;
        }

        InputActionMap playerActionMap = inputActionAsset.FindActionMap("Player", true);
        lookAction = playerActionMap.FindAction("Look", true);
    }

    private void OnEnable()
    {
        lookAction?.Enable();
        LockCursor();
    }

    private void OnDisable()
    {
        lookAction?.Disable();
        UnlockCursor();
    }

    private void LateUpdate()
    {
        if (followTarget == null)
        {
            return;
        }

        ToggleCursorLock();
        ApplyLook();
        ApplyZoom();
        UpdateCameraPose();
    }

    private void ApplyLook()
    {
        Vector2 lookDelta = ReadLookDelta();
        yawAngle += lookDelta.x;
        pitchAngle -= lookDelta.y;
        pitchAngle = Mathf.Clamp(pitchAngle, minimumPitchAngle, maximumPitchAngle);
    }

    private void ApplyZoom()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || Cursor.lockState != CursorLockMode.Locked)
        {
            return;
        }

        float scrollValue = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(scrollValue) < 0.01f)
        {
            return;
        }

        desiredFollowDistance -= Mathf.Sign(scrollValue) * scrollZoomSpeed;
        desiredFollowDistance = Mathf.Clamp(desiredFollowDistance, minimumFollowDistance, maximumFollowDistance);
    }

    private void UpdateCameraPose()
    {
        Vector3 pivotPosition = followTarget.position + Vector3.up * pivotHeight;
        Quaternion orbitRotation = Quaternion.Euler(pitchAngle, yawAngle, 0f);
        float blockedDistance = ResolveBlockedDistance(pivotPosition, orbitRotation);
        Vector3 desiredCameraPosition = pivotPosition - orbitRotation * Vector3.forward * blockedDistance;

        float positionInterpolation = 1f - Mathf.Exp(-positionSharpness * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, desiredCameraPosition, positionInterpolation);

        Vector3 lookDirection = pivotPosition - transform.position;
        if (lookDirection.sqrMagnitude > 0.0001f)
        {
            transform.rotation = Quaternion.LookRotation(lookDirection, Vector3.up);
        }
    }

    private float ResolveBlockedDistance(Vector3 pivotPosition, Quaternion orbitRotation)
    {
        Vector3 castDirection = -(orbitRotation * Vector3.forward);
        int hitCount = Physics.SphereCastNonAlloc(
            pivotPosition,
            collisionRadius,
            castDirection,
            collisionHits,
            desiredFollowDistance,
            collisionMask,
            QueryTriggerInteraction.Ignore);

        float blockedDistance = desiredFollowDistance;
        for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
        {
            Transform hitTransform = collisionHits[hitIndex].transform;
            if (hitTransform == followTarget || hitTransform.IsChildOf(followTarget))
            {
                continue;
            }

            float hitDistance = collisionHits[hitIndex].distance;
            if (hitDistance > 0f && hitDistance < blockedDistance)
            {
                blockedDistance = hitDistance;
            }
        }

        blockedDistance = Mathf.Max(minimumFollowDistance * 0.5f, blockedDistance - collisionSurfaceOffset);
        return blockedDistance;
    }

    private Vector2 ReadLookDelta()
    {
        if (lookAction != null)
        {
            return ConvertLookValue(lookAction.ReadValue<Vector2>(), lookAction.activeControl);
        }

        Mouse mouse = Mouse.current;
        if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
        {
            return mouse.delta.ReadValue() * mouseLookDegreesPerPixel;
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null)
        {
            return gamepad.rightStick.ReadValue() * gamepadLookDegreesPerSecond * Time.deltaTime;
        }

        return Vector2.zero;
    }

    private Vector2 ConvertLookValue(Vector2 lookValue, InputControl activeControl)
    {
        bool isPointerLook = activeControl == null || activeControl.device is Mouse || activeControl.device is Pointer;
        if (isPointerLook)
        {
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                return Vector2.zero;
            }

            return lookValue * mouseLookDegreesPerPixel;
        }

        return lookValue * gamepadLookDegreesPerSecond * Time.deltaTime;
    }

    private void ToggleCursorLock()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame)
        {
            return;
        }

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            UnlockCursor();
            return;
        }

        LockCursor();
    }

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
