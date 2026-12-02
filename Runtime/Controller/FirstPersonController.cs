using FirstPerson.Interaction;
using UnityEngine;
using UnityEngine.InputSystem;
using Retro.Movement;

[RequireComponent(typeof(CharacterController))]
[DisallowMultipleComponent]
public class FirstPersonController : PlayerControlAdapter
{
    // Legacy movement fields retain prefab values for one-time migration to the motor.
    [Header("Movement Speed")]
    [SerializeField, HideInInspector] float _walkSpeed = 5f;
    [SerializeField, HideInInspector] float _sprintSpeed = 9f;
    [SerializeField, HideInInspector] float _acceleration = 12f;
    [SerializeField, HideInInspector] float _deceleration = 10f;
    [SerializeField, HideInInspector] float _airControl = 0.2f;
    [SerializeField, HideInInspector] bool _sprintIsToggle = true;

    [Header("Jumping & Gravity")]
    [SerializeField, HideInInspector] float _jumpHeight = 1.8f;
    [SerializeField, HideInInspector] float _gravity = -20f;
    [SerializeField, HideInInspector] float _slopeLimit = 45f;
    [SerializeField, HideInInspector] float _slideControl = 2f;

    [Header("Look")]
    [SerializeField] float _sensitivity = 0.15f;
    [SerializeField] float _pitchClamp = 89f;
    [SerializeField] Transform _cameraTransform;

    [Header("Ground Check")]
    [SerializeField, HideInInspector] LayerMask _groundLayers = ~0; // Default to everything
    [SerializeField, HideInInspector] float _groundCheckDistance = 0.15f;

    [Header("Crouch Settings")]
    [SerializeField, HideInInspector] float _crouchHeight = 1.2f;
    [SerializeField, HideInInspector] float _crouchSpeed = 2.5f;
    [SerializeField, HideInInspector] float _crouchTransitionSpeed = 10f;

    [Header("Slide Settings")]
    [SerializeField, HideInInspector] float _minSlideSpeed = 5.5f;
    [SerializeField, HideInInspector] float _slideInitialBoost = 11f;
    [SerializeField, HideInInspector] float _slideFriction = 6f;
    [SerializeField, HideInInspector] float _slideSteerControl = 2f;
    [SerializeField, HideInInspector] float _slideHeight = 1.0f;
    [SerializeField, HideInInspector] float _minEndSlideSpeed = 3f;
    [SerializeField, HideInInspector] float _slideCooldown = 0.4f;
    [SerializeField] float _slideCameraTilt = -3f;

    [Header("Platforming Polish & Juice")]
    [SerializeField, HideInInspector] float _coyoteTime = 0.15f;
    [SerializeField, HideInInspector] float _jumpBufferTime = 0.12f;
    [SerializeField] float _strafeCameraTilt = 2.0f;
    [SerializeField] float _minImpactVelocity = 3.0f;
    [SerializeField] float _landingDipMultiplier = 0.025f;
    [SerializeField] float _maxLandingDip = 0.25f;
    [SerializeField, HideInInspector] float _stepDownDistance = 0.3f;

    [Header("Ladder Settings")]
    [SerializeField, HideInInspector] float _ladderClimbSpeed = 3.5f;

    [Header("Push Settings")]
    [SerializeField, HideInInspector] float _pushForce = 2.0f;

    [Header("Interaction Settings")]
    [SerializeField] float _interactionDuration = 0.2f;
    [SerializeField] Transform _armTransform;
    [SerializeField] Vector3 _armIdlePosition = new Vector3(0.4f, -0.4f, 0.5f);
    [SerializeField] Vector3 _armInteractPosition = new Vector3(0.2f, -0.2f, 0.8f);

    [Header("Sprint Camera Effects")]
    [SerializeField] float _fovSprintMultiplier = 1.15f;
    [SerializeField] float _fovTransitionSpeed = 8f;
    [SerializeField] bool _enableSprintHeadBob = true;
    [SerializeField] float _bobFrequency = 14f;
    [SerializeField] float _bobAmount = 0.05f;

    [Header("Stamina Settings")]
    [SerializeField, HideInInspector] float _maxStamina = 100f;
    [SerializeField, HideInInspector] float _staminaDepletionRate = 20f;
    [SerializeField, HideInInspector] float _staminaRegenRate = 15f;
    [SerializeField, HideInInspector] float _staminaRegenDelay = 1f;

    public override bool IsFirstPerson => true;

    public override MovementSettings ExportLegacySettings() => new MovementSettings
    {
        WalkSpeed = _walkSpeed,
        SprintSpeed = _sprintSpeed,
        Acceleration = _acceleration,
        Deceleration = _deceleration,
        AirControl = _airControl,
        SprintIsToggle = _sprintIsToggle,
        JumpHeight = _jumpHeight,
        Gravity = _gravity,
        SlopeLimit = _slopeLimit,
        SteepSlopeControl = _slideControl,
        CoyoteTime = _coyoteTime,
        JumpBufferTime = _jumpBufferTime,
        CrouchHeight = _crouchHeight,
        CrouchSpeed = _crouchSpeed,
        HeightTransitionSpeed = _crouchTransitionSpeed,
        MinSlideSpeed = _minSlideSpeed,
        SlideInitialBoost = _slideInitialBoost,
        SlideFriction = _slideFriction,
        SlideSteerControl = _slideSteerControl,
        SlideHeight = _slideHeight,
        MinEndSlideSpeed = _minEndSlideSpeed,
        SlideCooldown = _slideCooldown,
        LadderClimbSpeed = _ladderClimbSpeed,
        PushForce = _pushForce,
        MaxStamina = _maxStamina,
        StaminaDrain = _staminaDepletionRate,
        StaminaRegen = _staminaRegenRate,
        StaminaRegenDelay = _staminaRegenDelay,
        GroundLayers = _groundLayers,
        GroundCheckDistance = _groundCheckDistance,
        StepDownDistance = _stepDownDistance,
    };

    Camera _camera;
    PlayerInteraction _interaction;
    float _pitch, _defaultCameraY, _defaultFov, _bobTimer, _bobX, _bobY, _roll, _landingDip;
    float _interactionTimer;
    bool _interacting;
    Vector3 _cameraRest;

    public float Stamina => Motor.Stamina;
    public float MaxStamina => Motor.Settings.MaxStamina;
    public float StaminaPercent => Motor.StaminaPercent;
    public bool IsGrounded => Motor.IsGrounded;
    public bool IsSprinting => Motor.IsSprinting;
    public bool IsCrouching => Motor.IsCrouching;
    public bool IsSliding => Motor.IsSliding;
    public bool IsClimbing => Motor.IsClimbing;
    public bool IsInteracting => _interacting;
    public bool HasIFrame => _interactionTimer > 0;

    protected override void Awake()
    {
        base.Awake();
        _interaction = GetComponent<PlayerInteraction>();
        if (_cameraTransform == null)
        {
            Camera camera = GetComponentInChildren<Camera>(true);
            if (camera != null) _cameraTransform = camera.transform;
        }
        if (_cameraTransform != null)
        {
            _cameraRest = _cameraTransform.localPosition;
            _defaultCameraY = _cameraRest.y;
            _camera = _cameraTransform.GetComponent<Camera>();
            if (_camera != null) _defaultFov = _camera.fieldOfView;
        }
        if (_armTransform != null) _armTransform.localPosition = _armIdlePosition;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        if (_interaction != null) _interaction.Interacted += HandleInteracted;
    }
    protected override void OnDisable()
    {
        if (_interaction != null) _interaction.Interacted -= HandleInteracted;
        base.OnDisable();
    }
    void HandleInteracted(IInteractable target) => StartDoorInteraction();
    public void StartDoorInteraction() { _interacting = true; _interactionTimer = _interactionDuration; }

    public override MovementCommand ReadCommand(float deltaTime)
    {
        MovementCommand command = ReadActions();
        if (Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 look = LookInput * (UsingGamepadLook ? 180f * deltaTime : _sensitivity);
            transform.Rotate(Vector3.up, look.x);
            _pitch = Mathf.Clamp(_pitch - look.y, -_pitchClamp, _pitchClamp);
        }
        command.Move = transform.right * MoveInput.x + transform.forward * MoveInput.y;
        command.ClimbSide = transform.right * MoveInput.x;
        command.Climb = MoveInput.y;
        command.Facing = transform.forward;
        return command;
    }

    void LateUpdate()
    {
        if (Motor.Controls != this) return;
        var context = GetComponent<Retro.Player.PlayerContext>();
        if (context != null && !context.GameplayInputAllowed) return;
        float dt = Time.deltaTime;
        _interactionTimer = Mathf.Max(0, _interactionTimer - dt);
        _interacting = _interactionTimer > 0;
        if (Motor.LandingSpeed > _minImpactVelocity)
            _landingDip = Mathf.Min((Motor.LandingSpeed - _minImpactVelocity) * _landingDipMultiplier, _maxLandingDip);
        _landingDip = Mathf.Lerp(_landingDip, 0, 10 * dt);
        bool bob = IsSprinting && _enableSprintHeadBob;
        _bobTimer = bob ? _bobTimer + dt * _bobFrequency : 0;
        _bobX = Mathf.Lerp(_bobX, bob ? Mathf.Cos(_bobTimer * 0.5f) * _bobAmount * 0.5f : 0, 10 * dt);
        _bobY = Mathf.Lerp(_bobY, bob ? Mathf.Sin(_bobTimer) * _bobAmount : 0, 10 * dt);
        _roll = Mathf.Lerp(_roll, IsSliding ? _slideCameraTilt : -MoveInput.x * _strafeCameraTilt, 10 * dt);
        if (_cameraTransform != null)
        {
            _cameraTransform.localPosition = new Vector3(_cameraRest.x + _bobX, _defaultCameraY - Motor.HeightReduction + _bobY - _landingDip, _cameraRest.z);
            _cameraTransform.localRotation = Quaternion.Euler(_pitch, 0, _roll);
        }
        if (_camera != null)
        {
            float multiplier = IsSliding ? _fovSprintMultiplier * 1.05f : IsSprinting ? _fovSprintMultiplier : 1;
            _camera.fieldOfView = Mathf.Lerp(_camera.fieldOfView, _defaultFov * multiplier, _fovTransitionSpeed * dt);
        }
        if (_armTransform != null)
            _armTransform.localPosition = Vector3.Lerp(_armTransform.localPosition, _interacting ? _armInteractPosition : _armIdlePosition, 15 * dt);
    }

    public override void Teleport(Vector3 position, float yaw)
    {
        Motor.Teleport(position, yaw);
        _pitch = _roll = _landingDip = 0;
        if (_cameraTransform != null) _cameraTransform.localRotation = Quaternion.identity;
    }
}
