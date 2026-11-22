using System;
using Retro.Player;
using UnityEngine;

namespace Retro.Movement
{
    [Serializable]
    public sealed class MovementSettings
    {
        [Header("Speed")]
        [Min(0)] public float WalkSpeed = 5f;
        [Min(0)] public float SprintSpeed = 9f, Acceleration = 12f, Deceleration = 10f;
        [Range(0, 1)] public float AirControl = 0.2f;
        public bool SprintIsToggle = true;
        public bool CrouchIsToggle = true;
        [Header("Jump and ground")]
        [Min(0)] public float JumpHeight = 1.8f;
        public float Gravity = -20f;
        [Range(0, 89)] public float SlopeLimit = 45f;
        [Min(0)] public float CoyoteTime = 0.15f, JumpBufferTime = 0.12f, GroundCheckDistance = 0.15f, StepDownDistance = 0.3f;
        public LayerMask GroundLayers = ~0;
        [Min(0)] public float SteepSlopeControl = 2f;
        [Header("Stance (standing dimensions come from CharacterController)")]
        [Min(0.1f)] public float CrouchHeight = 1.2f;
        [Min(0)] public float CrouchSpeed = 2.5f, HeightTransitionSpeed = 10f;
        [Header("Slide")]
        [Min(0)] public float MinSlideSpeed = 5.5f;
        [Min(0)] public float SlideInitialBoost = 11f, SlideFriction = 6f, SlideSteerControl = 2f;
        [Min(0.1f)] public float SlideHeight = 1f;
        [Min(0)] public float MinEndSlideSpeed = 3f, SlideCooldown = 0.4f;
        [Header("Traversal")]
        [Min(0)] public float LadderClimbSpeed = 3.5f;
        [Min(0)] public float PushForce = 2f;
        [Header("Stamina")]
        [Min(0)] public float MaxStamina = 100f;
        [Min(0)] public float StaminaDrain = 20f, StaminaRegen = 15f, StaminaRegenDelay = 1f;
    }

    // World-space intent: no camera, mouse or Input System dependencies in the motor.
    public struct MovementCommand
    {
        public Vector3 Move;
        public Vector3 ClimbSide;
        public Vector3 Facing;
        public float Climb;
        public bool JumpPressed, SprintPressed, SprintReleased, CrouchPressed, CrouchReleased;
    }

    public enum LocomotionState { Grounded, Airborne, Sliding, Climbing }

    /// <summary>One movement authority for every perspective; input adapters never move the collider.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
    [DefaultExecutionOrder(100)]
    public sealed class PlayerMovementMotor : MonoBehaviour
    {
        [SerializeField] MovementSettings _settings = new MovementSettings();
        [SerializeField, HideInInspector] bool _legacySettingsImported;
        CharacterController _controller;
        PlayerContext _context;
        PlayerControlAdapter _controls;
        readonly RaycastHit[] _groundHits = new RaycastHit[24];
        readonly Collider[] _clearanceHits = new Collider[24];
        Vector3 _standingCenter, _velocity, _groundNormal = Vector3.up, _slideDirection;
        float _standingHeight, _standingStepOffset, _coyoteTimer, _jumpBuffer, _slideCooldown, _slideSpeed, _stamina, _staminaDelay;
        bool _initialized, _grounded, _steep, _sliding, _sprinting, _wantsCrouch;
        Ladder _ladder;
        bool _exitingLadder;
        Vector3 _ladderExitFeet;

        public MovementSettings Settings => _settings;
        public CharacterController Controller { get { Initialize(); return _controller; } }
        public PlayerControlAdapter Controls => _controls;
        public Vector3 Velocity => _velocity;
        public Vector3 HorizontalVelocity => new Vector3(_velocity.x, 0, _velocity.z);
        public bool IsGrounded => _grounded;
        public bool IsSliding => _sliding;
        public bool IsClimbing => _ladder != null;
        public bool IsCrouching => _wantsCrouch || (_initialized && _controller.height < _standingHeight - 0.02f);
        public bool IsSprinting => _sprinting && !IsCrouching && !_sliding && !IsClimbing && HorizontalVelocity.sqrMagnitude > 0.01f;
        public float Stamina => _stamina;
        public float StaminaPercent => _settings.MaxStamina > 0 ? Mathf.Clamp01(_stamina / _settings.MaxStamina) : 0;
        public float StandingHeight { get { Initialize(); return _standingHeight; } }
        public float HeightFraction => _initialized ? _controller.height / _standingHeight : 1f;
        public float HeightReduction => _initialized ? _standingHeight - _controller.height : 0;
        public Vector3 FeetPosition { get { Initialize(); return transform.TransformPoint(_standingCenter - Vector3.up * (_standingHeight * 0.5f)); } }
        public LocomotionState State => IsClimbing ? LocomotionState.Climbing : _sliding ? LocomotionState.Sliding : _grounded ? LocomotionState.Grounded : LocomotionState.Airborne;
        public float LandingSpeed { get; private set; }

        void Awake() => Initialize();

        void Initialize()
        {
            if (_initialized) return;
            _controller = GetComponent<CharacterController>();
            _context = GetComponent<PlayerContext>();
            _standingHeight = _controller.height;
            _standingCenter = _controller.center;
            _standingStepOffset = _controller.stepOffset;
            _stamina = _settings.MaxStamina;
            _initialized = true;
        }

        // Old serialized adapter values are imported once. The motor Inspector then owns tuning.
        public void ImportLegacySettings(MovementSettings settings)
        {
            if (_legacySettingsImported) return;
            _settings = settings;
            _legacySettingsImported = true;
            _stamina = _settings.MaxStamina;
        }

        public void SetControls(PlayerControlAdapter controls)
        {
            Initialize();
            _controls = controls;
            _jumpBuffer = 0; // A press from the previous adapter must not fire after a switch.
        }

        void Update()
        {
            if (_controls == null || !_controls.isActiveAndEnabled || !_controller.enabled) return;
            if (_context == null) _context = GetComponent<PlayerContext>();
            if (_context != null && !_context.GameplayInputAllowed)
            {
                _controls.DiscardInput();
                _jumpBuffer = 0;
                _sprinting = false;
                return;
            }
            Simulate(_controls.ReadCommand(Time.deltaTime), Time.deltaTime);
        }

        /// <summary>Runs the same motor for live adapters, replay and deterministic regression fixtures.</summary>
        public void Simulate(MovementCommand command, float deltaTime)
        {
            Initialize();
            if (!_controller.enabled || deltaTime <= 0) return;
            LandingSpeed = 0;
            _controller.slopeLimit = _settings.SlopeLimit;
            _coyoteTimer = Mathf.Max(0, _coyoteTimer - deltaTime);
            _jumpBuffer = Mathf.Max(0, _jumpBuffer - deltaTime);
            _slideCooldown = Mathf.Max(0, _slideCooldown - deltaTime);
            if (command.JumpPressed) _jumpBuffer = Mathf.Max(_settings.JumpBufferTime, deltaTime);
            ProbeGround();
            if (_grounded && !_steep) _coyoteTimer = _settings.CoyoteTime;
            HandleActions(command);
            UpdateStance(deltaTime);
            if (IsClimbing) Climb(command, deltaTime);
            else Move(command, deltaTime);
            CollisionFlags collision = _controller.Move(_velocity * deltaTime);
            if ((collision & CollisionFlags.Above) != 0 && _velocity.y > 0) _velocity.y = 0;
            if ((collision & CollisionFlags.Below) != 0 && _velocity.y <= 0)
            {
                if (!_grounded) LandingSpeed = -_velocity.y;
                _grounded = true;
                _velocity.y = -2;
            }
            SnapToGround();
            UpdateStamina(deltaTime);
        }

        void HandleActions(MovementCommand command)
        {
            if (command.SprintPressed)
            {
                _wantsCrouch = false;
                _sprinting = _stamina > 5 && (!_settings.SprintIsToggle || !_sprinting);
            }
            if (command.SprintReleased && !_settings.SprintIsToggle) _sprinting = false;
            if (command.CrouchPressed)
            {
                if (_sliding) { StopSlide(); _wantsCrouch = true; }
                else if (_grounded && !_steep && _slideCooldown <= 0 && !IsClimbing &&
                    (_sprinting || HorizontalVelocity.magnitude >= _settings.MinSlideSpeed) && command.Move.sqrMagnitude > 0.01f)
                {
                    _sliding = true;
                    _slideDirection = HorizontalVelocity.sqrMagnitude > 0.01f ? HorizontalVelocity.normalized : command.Move.normalized;
                    _slideSpeed = Mathf.Max(HorizontalVelocity.magnitude * 1.15f, _settings.SlideInitialBoost);
                    _wantsCrouch = true;
                }
                else _wantsCrouch = !_settings.CrouchIsToggle || !_wantsCrouch;
                _sprinting = false;
            }
            if (command.CrouchReleased && !_settings.CrouchIsToggle) { _wantsCrouch = false; StopSlide(); }
            if (_settings.SprintIsToggle && command.Move.sqrMagnitude < 0.001f) _sprinting = false;
        }

        void UpdateStance(float dt)
        {
            float minHeight = 2 * _controller.radius;
            float target = _sliding ? _settings.SlideHeight : _wantsCrouch ? _settings.CrouchHeight : _standingHeight;
            target = Mathf.Clamp(target, minHeight, _standingHeight);
            // Test the entire proposed standing capsule. Ignore our own colliders and triggers.
            if (target > _controller.height && !CanOccupyHeight(target)) target = _controller.height;
            float height = Mathf.MoveTowards(_controller.height, target, _settings.HeightTransitionSpeed * dt);
            _controller.stepOffset = Mathf.Min(_standingStepOffset, height - 0.01f);
            _controller.height = height;
            _controller.center = _standingCenter + Vector3.up * ((height - _standingHeight) * 0.5f);
        }

        public bool CanOccupyHeight(float height)
        {
            Initialize();
            float scaleY = Mathf.Abs(transform.lossyScale.y);
            float radius = WorldRadius - Mathf.Min(0.02f, _controller.skinWidth * 0.5f);
            Vector3 bottom = FeetPosition + Vector3.up * (WorldRadius + 0.01f);
            Vector3 top = FeetPosition + Vector3.up * (Mathf.Max(height * scaleY, 2 * WorldRadius) - WorldRadius);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, Mathf.Max(0.01f, radius), _clearanceHits,
                _settings.GroundLayers, QueryTriggerInteraction.Ignore);
            if (count == _clearanceHits.Length) return false;
            for (int i = 0; i < count; i++) if (!IsOwnCollider(_clearanceHits[i])) return false;
            return true;
        }

        float WorldRadius => _controller.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
        bool IsOwnCollider(Collider other) => other.transform == transform || other.transform.IsChildOf(transform);

        bool GroundCast(float distance, out RaycastHit closest)
        {
            float radius = WorldRadius * 0.95f;
            const float lift = 0.08f;
            Vector3 origin = FeetPosition + Vector3.up * (WorldRadius + lift);
            int count = Physics.SphereCastNonAlloc(origin, radius, Vector3.down, _groundHits,
                distance + lift + WorldRadius - radius, _settings.GroundLayers, QueryTriggerInteraction.Ignore);
            closest = default;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _groundHits[i];
                if (IsOwnCollider(hit.collider) || hit.normal.y <= 0.01f || hit.distance >= nearest) continue;
                nearest = hit.distance;
                closest = hit;
            }
            return nearest < float.PositiveInfinity;
        }

        void ProbeGround()
        {
            bool wasGrounded = _grounded;
            RaycastHit hit = default;
            _grounded = !IsClimbing && _velocity.y <= 0.01f && GroundCast(_settings.GroundCheckDistance, out hit);
            _groundNormal = Vector3.up;
            if (_grounded) _groundNormal = hit.normal;
            _steep = _grounded && Vector3.Angle(Vector3.up, _groundNormal) > _settings.SlopeLimit;
            if (!wasGrounded && _grounded) LandingSpeed = Mathf.Max(0, -_velocity.y);
        }

        void Move(MovementCommand command, float dt)
        {
            Vector3 input = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(command.Move, Vector3.up), 1);
            if (_sliding && !_grounded) StopSlide();
            bool jump = _jumpBuffer > 0 && (_grounded || _coyoteTimer > 0) && !_steep;
            if (_sliding)
            {
                Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, _groundNormal).normalized;
                float alignment = Vector3.Dot(_slideDirection, downhill);
                _slideSpeed += (alignment > 0.01f ? alignment * Mathf.Abs(_settings.Gravity) * 0.8f : -_settings.SlideFriction) * dt;
                if (input.sqrMagnitude > 0.01f)
                    _slideDirection = Vector3.Slerp(_slideDirection, input.normalized, _settings.SlideSteerControl * dt).normalized;
                Vector3 slide = Vector3.ProjectOnPlane(_slideDirection, _groundNormal).normalized * _slideSpeed;
                _velocity.x = slide.x; _velocity.z = slide.z;
                if (_slideSpeed <= _settings.MinEndSlideSpeed) StopSlide();
            }
            else
            {
                float speed = IsCrouching ? _settings.CrouchSpeed : _sprinting ? _settings.SprintSpeed : _settings.WalkSpeed;
                Vector3 target = input * speed;
                if (_grounded) target = Vector3.ProjectOnPlane(input, _groundNormal).normalized * input.magnitude * speed;
                float acceleration = _grounded ? (input.sqrMagnitude > 0.001f ? _settings.Acceleration : _settings.Deceleration) : _settings.Acceleration * _settings.AirControl;
                Vector3 horizontal = Vector3.MoveTowards(HorizontalVelocity, new Vector3(target.x, 0, target.z), acceleration * dt);
                if (_steep)
                {
                    Vector3 downhill = Vector3.ProjectOnPlane(Vector3.down, _groundNormal).normalized;
                    horizontal = HorizontalVelocity + downhill * (Mathf.Abs(_settings.Gravity) * dt);
                    horizontal = Vector3.Lerp(horizontal, input * (_settings.WalkSpeed * _settings.SteepSlopeControl), dt);
                }
                _velocity.x = horizontal.x; _velocity.z = horizontal.z;
            }
            if (jump)
            {
                _velocity.y = Mathf.Sqrt(_settings.JumpHeight * -2 * Mathf.Min(-0.01f, _settings.Gravity));
                _jumpBuffer = _coyoteTimer = 0;
                _grounded = false;
                if (_sliding) { StopSlide(); _wantsCrouch = false; }
            }
            else if (_grounded && _velocity.y <= 0) _velocity.y = -2;
            else _velocity.y += _settings.Gravity * dt;
        }

        void SnapToGround()
        {
            if (!_grounded || _steep || _sliding || IsClimbing || _velocity.y > 0 || _settings.StepDownDistance <= 0) return;
            if (GroundCast(_settings.StepDownDistance, out RaycastHit hit) && Vector3.Angle(Vector3.up, hit.normal) <= _settings.SlopeLimit)
            {
                float distance = hit.distance - 0.08f - WorldRadius * 0.05f;
                if (distance > 0.001f) _controller.Move(Vector3.down * distance);
            }
        }

        void UpdateStamina(float dt)
        {
            if (IsSprinting)
            {
                _stamina = Mathf.Max(0, _stamina - _settings.StaminaDrain * dt);
                _staminaDelay = _settings.StaminaRegenDelay;
                if (_stamina <= 0) _sprinting = false;
            }
            else if (_staminaDelay > 0) _staminaDelay -= dt;
            else _stamina = Mathf.Min(_settings.MaxStamina, _stamina + _settings.StaminaRegen * dt);
        }

        void Climb(MovementCommand command, float dt)
        {
            float speed = _ladder.ClimbSpeedOverride > 0 ? _ladder.ClimbSpeedOverride : _settings.LadderClimbSpeed;
            _velocity = command.ClimbSide * (speed * 0.5f) + Vector3.up * (command.Climb * speed);
            if (_jumpBuffer <= 0)
            {
                if (command.Climb < 0) _exitingLadder = false;
                if (!_exitingLadder && command.Climb > 0) TryBeginLadderExit();
                if (_exitingLadder)
                {
                    Vector3 remaining = _ladderExitFeet - FeetPosition;
                    // Clear the lip vertically before moving the capsule across it.
                    if (remaining.y > 0.001f)
                        _velocity = Vector3.up * Mathf.Min(speed, remaining.y / dt);
                    else
                    {
                        remaining.y = 0;
                        _velocity = Vector3.ClampMagnitude(remaining / dt, speed);
                        if (remaining.sqrMagnitude < 0.0001f)
                        {
                            _ladder = null;
                            _exitingLadder = false;
                            _velocity = Vector3.down * 2;
                        }
                    }
                }
                return;
            }
            _ladder = null;
            _exitingLadder = false;
            Vector3 push = command.Facing.sqrMagnitude > 0.01f ? -command.Facing.normalized : -transform.forward;
            _velocity = (push + Vector3.up).normalized * Mathf.Sqrt(_settings.JumpHeight * -2 * Mathf.Min(-0.01f, _settings.Gravity));
            _jumpBuffer = _coyoteTimer = 0;
            _grounded = false;
        }

        void TryBeginLadderExit()
        {
            // Ladder forward points into the landing, independent of camera/aim direction.
            Vector3 forward = Vector3.ProjectOnPlane(_ladder.transform.forward, Vector3.up).normalized;
            Vector3 feet = FeetPosition;
            Collider volume = _ladder.GetComponent<Collider>();
            float reach = WorldRadius * 2 + 0.3f;
            if (volume != null)
            {
                // Contact begins with the capsule outside the trigger. Measure from the
                // far edge of the volume so a front-edge grab can still find the landing.
                Bounds bounds = volume.bounds;
                Vector3 absoluteForward = new Vector3(Mathf.Abs(forward.x), Mathf.Abs(forward.y), Mathf.Abs(forward.z));
                float farEdge = Vector3.Dot(bounds.center - feet, forward) + Vector3.Dot(bounds.extents, absoluteForward);
                reach = Mathf.Max(reach, farEdge + WorldRadius + 0.1f);
            }
            float lift = Mathf.Max(0.1f, _standingStepOffset) + _controller.skinWidth;
            Vector3 origin = feet + forward * reach + Vector3.up * lift;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, _groundHits, lift + 0.05f,
                _settings.GroundLayers, QueryTriggerInteraction.Ignore);
            float bottom = volume != null ? volume.bounds.min.y : _ladder.transform.position.y;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _groundHits[i];
                if (IsOwnCollider(hit.collider) || hit.distance >= nearest ||
                    Vector3.Angle(hit.normal, Vector3.up) > _settings.SlopeLimit ||
                    hit.point.y <= bottom + _standingStepOffset + WorldRadius) continue;
                nearest = hit.distance;
                _ladderExitFeet = new Vector3(origin.x, hit.point.y + _controller.skinWidth + 0.01f, origin.z);
            }
            _exitingLadder = nearest < float.PositiveInfinity;
        }

        void StopSlide() { if (!_sliding) return; _sliding = false; _slideCooldown = _settings.SlideCooldown; }

        public void Teleport(Vector3 position, float yaw)
        {
            Initialize();
            bool wasEnabled = _controller.enabled;
            _controller.enabled = false;
            transform.SetPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
            _controller.enabled = wasEnabled;
            _velocity = Vector3.zero;
            _ladder = null;
            _exitingLadder = false;
            _sliding = _sprinting = _grounded = false;
            _jumpBuffer = _coyoteTimer = 0;
            Physics.SyncTransforms();
        }

        void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out Ladder ladder)) return;
            _ladder = ladder; _exitingLadder = false; _velocity = Vector3.zero; StopSlide();
        }
        void OnTriggerExit(Collider other) { if (!_exitingLadder && _ladder != null && other.gameObject == _ladder.gameObject) _ladder = null; }
        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            Rigidbody body = hit.collider.attachedRigidbody;
            if (body == null || body.isKinematic || hit.moveDirection.y < -0.3f) return;
            body.AddForceAtPosition(new Vector3(hit.moveDirection.x, 0, hit.moveDirection.z) * _settings.PushForce, hit.point, ForceMode.Impulse);
        }
    }
}
