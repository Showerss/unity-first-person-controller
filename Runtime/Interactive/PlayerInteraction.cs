using System;
using Retro.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FirstPerson.Interaction
{
    /// <summary>
    /// Shared interaction rules. A perspective adapter chooses a collider; this component
    /// checks reach, walls, prompts and input before interacting.
    /// The original namespace and serialized fields keep old prefabs and bridges working.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerContext))]
    public sealed class PlayerInteraction : MonoBehaviour
    {
        [SerializeField] private Transform _cameraTransform;
        [SerializeField, Min(0f)] private float _interactRange = 2.5f;
        [SerializeField, Min(0f)] private float _aimAssistRadius = 0.15f;
        [SerializeField] private LayerMask _interactLayers = ~0;

        private PlayerContext _context;
        private PlayerInput _playerInput;
        private InputAction _interactAction;
        private string _controlScheme;
        private bool _interactRequested;
        private FirstPersonTargeting _firstPersonTargeting;
        private InteractionTargetProvider _targetProvider;
        private Collider _currentCollider;
        private Transform _currentAnchor;

        public IInteractable Current { get; private set; }
        public InteractionPrompt CurrentPrompt { get; private set; }
        public Vector3 CurrentAnchor => InteractionMarkerAnchor.Position(_currentAnchor, _currentCollider, Current as Component);
        public Transform CameraTransform => _context != null ? _context.AimOrigin : _cameraTransform;
        public LayerMask InteractLayers => _interactLayers;
        public float InteractRange => _interactRange;
        public bool CanInteract => isActiveAndEnabled && _context != null && _context.GameplayInputAllowed;
        public string InteractKeyLabel { get; private set; } = "E";
        public event Action<IInteractable> FocusChanged;
        public event Action<InteractionPrompt> PromptChanged;
        public event Action<IInteractable> Interacted;

        private void Awake()
        {
            _context = GetComponent<PlayerContext>();
            if (_context == null) _context = gameObject.AddComponent<PlayerContext>();
            _playerInput = GetComponent<PlayerInput>();
            _firstPersonTargeting = GetComponent<FirstPersonTargeting>();
            if (_firstPersonTargeting == null) _firstPersonTargeting = gameObject.AddComponent<FirstPersonTargeting>();
            _firstPersonTargeting.SetAimAssist(_aimAssistRadius);

            // Camera discovery is a legacy first-person adapter responsibility.
            if (_context.ViewCamera == null)
            {
                Camera camera = _cameraTransform != null ? _cameraTransform.GetComponent<Camera>() : GetComponentInChildren<Camera>(true);
                Transform eye = _cameraTransform != null ? _cameraTransform : camera != null ? camera.transform : transform;
                Transform hand = eye.Find("FirstPersonItemSocket");
                if (hand == null)
                {
                    hand = new GameObject("FirstPersonItemSocket").transform;
                    hand.SetParent(eye, false);
                    hand.localPosition = new Vector3(0.35f, -0.28f, 0.65f);
                }
                _context.ConfigureView(camera, eye, hand, hand, true);
            }
        }

        private void OnEnable()
        {
            if (_context != null) _context.SetInputBlocked(this, false);
            ConnectInput();
        }

        private void Start() => ConnectInput();

        private void OnDisable()
        {
            if (_interactAction != null) _interactAction.performed -= HandleInteract;
            _interactAction = null;
            _interactRequested = false;
            if (_context != null) _context.SetInputBlocked(this, true);
            SetFocus(null);
        }

        private void Update()
        {
            // PlayerInput can clone its actions after this component's Awake.
            ConnectInput();
            RefreshFocus();
        }

        private void LateUpdate()
        {
            // Input callbacks run before UI updates. Wait until UI knows what is under the pointer.
            if (!_interactRequested) return;
            _interactRequested = false;
            TryInteract();
        }

        public void SetTargetProvider(InteractionTargetProvider provider)
        {
            _targetProvider = provider;
            SetFocus(null);
        }

        public void RefreshFocus()
        {
            if (!CanInteract) { SetFocus(null); return; }
            InteractionTargetProvider provider = _targetProvider;
            if (provider == null || !provider.isActiveAndEnabled)
                provider = _context.IsFirstPerson ? _firstPersonTargeting : null;
            SetFocus(provider != null ? provider.FindTarget(this) : null);
        }

        /// <summary>Both adapters and the final button press use the same reach and wall checks.</summary>
        public bool CanFocus(Collider collider)
        {
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) return false;
            if (collider.transform.IsChildOf(transform)) return false;
            if ((_interactLayers.value & (1 << collider.gameObject.layer)) == 0) return false;
            IInteractable target = collider.GetComponentInParent<IInteractable>();
            if (target == null || target.GetPrompt(this).IsEmpty) return false;

            Vector3 origin = CameraTransform.position;
            if (Vector3.Distance(origin, collider.ClosestPoint(origin)) > _interactRange) return false;

            Vector3 direction = collider.bounds.center - origin;
            RaycastHit[] hits = Physics.RaycastAll(origin, direction.normalized, direction.magnitude,
                _interactLayers, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.collider.transform.IsChildOf(transform)) continue;
                if (hit.collider.GetComponentInParent<IInteractable>() == target) continue;
                return false; // A solid object blocks the target.
            }
            return true;
        }

        public bool TryInteract()
        {
            // Refresh now so a target from the previous frame cannot be collected out of reach.
            RefreshFocus();
            if (!CanInteract || Current == null || !CanFocus(_currentCollider)) return false;
            IInteractable target = Current;
            target.Interact(this);
            Interacted?.Invoke(target);
            RefreshFocus();
            return true;
        }

        private void SetFocus(Collider collider)
        {
            IInteractable target = collider != null ? collider.GetComponentInParent<IInteractable>() : null;
            InteractionPrompt prompt = target != null ? target.GetPrompt(this) : InteractionPrompt.None;
            _currentCollider = collider;
            if (!ReferenceEquals(target, Current))
            {
                Current = target;
                _currentAnchor = InteractionMarkerAnchor.Find(target as Component);
                FocusChanged?.Invoke(target);
            }
            if (prompt.Equals(CurrentPrompt)) return;
            CurrentPrompt = prompt;
            PromptChanged?.Invoke(prompt);
        }

        private void ConnectInput()
        {
            InputAction action = _playerInput != null && _playerInput.actions != null
                ? _playerInput.actions.FindAction("Interact") : null;
            string scheme = _playerInput != null ? _playerInput.currentControlScheme : null;
            if (action == _interactAction && scheme == _controlScheme) return;
            _controlScheme = scheme;
            if (action != _interactAction)
            {
                if (_interactAction != null) _interactAction.performed -= HandleInteract;
                _interactAction = action;
                if (_interactAction != null) _interactAction.performed += HandleInteract;
            }
            if (action == null) return;
            string label = string.IsNullOrEmpty(scheme) ? action.GetBindingDisplayString()
                : action.GetBindingDisplayString(InputBinding.MaskByGroup(scheme));
            if (string.IsNullOrEmpty(label) || label == InteractKeyLabel) return;
            InteractKeyLabel = label;
            PromptChanged?.Invoke(CurrentPrompt);
        }

        private void HandleInteract(InputAction.CallbackContext input)
        {
            if (input.ReadValueAsButton() && CanInteract) _interactRequested = true;
        }
    }
}
