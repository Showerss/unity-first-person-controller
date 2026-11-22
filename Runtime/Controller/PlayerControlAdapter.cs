using UnityEngine;
using UnityEngine.InputSystem;

namespace Retro.Movement
{
    /// <summary>Samples the selected PlayerInput map once per motor tick, regardless of notification mode.</summary>
    [RequireComponent(typeof(PlayerMovementMotor))]
    public abstract class PlayerControlAdapter : MonoBehaviour
    {
        PlayerMovementMotor _motor;
        PlayerInput _input;
        InputActionMap _map;
        InputAction _move, _look, _jump, _sprint, _crouch;
        bool _suppressEdges;
        bool _jumpPending, _sprintDown, _sprintUp, _crouchDown, _crouchUp;
        protected Vector2 MoveInput, LookInput;
        protected bool UsingGamepadLook;
        protected Mouse Pointer
        {
            get
            {
                if (_input != null && _input.devices.Count > 0)
                {
                    foreach (var device in _input.devices) if (device is Mouse mouse) return mouse;
                    return null;
                }
                return Mouse.current;
            }
        }
        public PlayerMovementMotor Motor { get { InitializeMotor(); return _motor; } }

        public void InitializeMotor()
        {
            if (_motor != null) return;
            _motor = GetComponent<PlayerMovementMotor>();
            if (_motor == null) _motor = gameObject.AddComponent<PlayerMovementMotor>();
            // Preserve existing first-person tuning when upgrading a prefab containing both adapters.
            var firstPerson = GetComponent<FirstPersonController>();
            _motor.ImportLegacySettings(firstPerson != null ? firstPerson.ExportLegacySettings() : ExportLegacySettings());
        }

        public abstract MovementSettings ExportLegacySettings();
        protected virtual void Awake() => InitializeMotor();
        protected virtual void OnEnable()
        {
            InitializeMotor();
            if (_motor.Controls == null) _motor.SetControls(this);
            DiscardInput();
        }
        protected virtual void OnDisable()
        {
            if (_motor != null && _motor.Controls == this) _motor.SetControls(null);
            UnbindButtons();
            _map = null;
            DiscardInput();
        }

        protected MovementCommand ReadActions()
        {
            BindActions();
            MoveInput = _move != null && _move.enabled ? _move.ReadValue<Vector2>() : Vector2.zero;
            LookInput = _look != null && _look.enabled ? _look.ReadValue<Vector2>() : Vector2.zero;
            if (_look?.activeControl != null) UsingGamepadLook = _look.activeControl.device is Gamepad;
            bool edges = !_suppressEdges;
            _suppressEdges = false;
            var command = new MovementCommand
            {
                JumpPressed = edges && _jumpPending,
                SprintPressed = edges && _sprintDown, SprintReleased = _sprintUp || (_sprint != null && !_sprint.IsPressed()),
                CrouchPressed = edges && _crouchDown, CrouchReleased = _crouchUp || (_crouch != null && !_crouch.IsPressed())
            };
            ClearButtons();
            return command;
        }

        bool AcceptButton()
        {
            if (!isActiveAndEnabled || _motor == null || _motor.Controls != this) return false;
            var context = GetComponent<Retro.Player.PlayerContext>();
            return context == null || context.GameplayInputAllowed;
        }
        void JumpPerformed(InputAction.CallbackContext context) { if (AcceptButton() && context.ReadValueAsButton()) _jumpPending = true; }
        void SprintPerformed(InputAction.CallbackContext context) { if (AcceptButton() && context.ReadValueAsButton()) _sprintDown = true; }
        void SprintCanceled(InputAction.CallbackContext context) { if (AcceptButton()) _sprintUp = true; }
        void CrouchPerformed(InputAction.CallbackContext context) { if (AcceptButton() && context.ReadValueAsButton()) _crouchDown = true; }
        void CrouchCanceled(InputAction.CallbackContext context) { if (AcceptButton()) _crouchUp = true; }
        void ClearButtons() { _jumpPending = _sprintDown = _sprintUp = _crouchDown = _crouchUp = false; }

        void UnbindButtons()
        {
            if (_jump != null) _jump.performed -= JumpPerformed;
            if (_sprint != null) { _sprint.performed -= SprintPerformed; _sprint.canceled -= SprintCanceled; }
            if (_crouch != null) { _crouch.performed -= CrouchPerformed; _crouch.canceled -= CrouchCanceled; }
            ClearButtons();
        }

        void BindActions()
        {
            if (_input == null) _input = GetComponent<PlayerInput>();
            if (_input == null || _input.actions == null || !_input.isActiveAndEnabled || !_input.inputIsActive)
            {
                UnbindButtons();
                _map = null; _move = _look = _jump = _sprint = _crouch = null;
                return;
            }
            if (_input.currentActionMap == null)
            {
                var playerMap = _input.actions.FindActionMap("Player", false);
                if (playerMap != null) _input.SwitchCurrentActionMap(playerMap.name);
            }
            var map = _input.currentActionMap;
            if (map == _map) return;
            UnbindButtons();
            _map = map;
            _move = map?.FindAction("Move", false); _look = map?.FindAction("Look", false);
            _jump = map?.FindAction("Jump", false); _sprint = map?.FindAction("Sprint", false);
            _crouch = map?.FindAction("Crouch", false);
            if (_jump != null) _jump.performed += JumpPerformed;
            if (_sprint != null) { _sprint.performed += SprintPerformed; _sprint.canceled += SprintCanceled; }
            if (_crouch != null) { _crouch.performed += CrouchPerformed; _crouch.canceled += CrouchCanceled; }
        }

        public void DiscardInput() { MoveInput = LookInput = Vector2.zero; ClearButtons(); _suppressEdges = true; }
        public abstract MovementCommand ReadCommand(float deltaTime);

        // Keep Send Messages assets valid. Sampling above avoids duplicate input when both adapters exist.
        public void OnMove(InputValue value) { }
        public void OnLook(InputValue value) { }
        public void OnJump(InputValue value) { }
        public void OnSprint(InputValue value) { }
        public void OnCrouch(InputValue value) { }
    }
}
