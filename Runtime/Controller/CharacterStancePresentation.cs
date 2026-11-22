using UnityEngine;

namespace Retro.Movement
{
    /// <summary>Optional capsule prototype presentation. Animated characters can read the same motor state.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(PlayerMovementMotor))]
    public sealed class CharacterStancePresentation : MonoBehaviour
    {
        [Tooltip("Optional centered capsule mesh. Its feet stay fixed as the collider crouches. Do not assign an animated rig here.")]
        [SerializeField] Transform _capsuleVisual;
        [SerializeField] bool _hideInFirstPerson = true;
        [Header("Prototype Running Lean")]
        [Tooltip("Tilts only the capsule mesh toward actual movement. Set to zero when a run animation supplies the pose.")]
        [SerializeField, Range(0f, 10f)] float _sprintLeanAngle = 3f;
        [SerializeField, Min(0.05f)] float _leanSmoothTime = 0.15f;
        PlayerMovementMotor _motor;
        Retro.Player.PlayerContext _context;
        Vector3 _restPosition, _restScale;
        Quaternion _restRotation;
        Vector3 _lean, _leanVelocity;
        Renderer[] _renderers;

        void Awake()
        {
            _motor = GetComponent<PlayerMovementMotor>();
            _context = GetComponent<Retro.Player.PlayerContext>();
            if (!HasSafeVisual) return;
            _restPosition = _capsuleVisual.localPosition;
            _restScale = _capsuleVisual.localScale;
            _restRotation = _capsuleVisual.localRotation;
            _renderers = _capsuleVisual.GetComponentsInChildren<Renderer>(true);
        }

        void LateUpdate()
        {
            if (!HasSafeVisual) return;
            _capsuleVisual.localScale = new Vector3(_restScale.x, _restScale.y * _motor.HeightFraction, _restScale.z);
            Vector3 position = _restPosition - Vector3.up * (_motor.HeightReduction * 0.5f);
            Vector3 velocity = _motor.HorizontalVelocity;
            bool running = _motor.Controls != null && _motor.Controls.isActiveAndEnabled &&
                !(_motor.Controls is FirstPersonController) && _motor.IsGrounded && _motor.IsSprinting &&
                (_context == null || _context.GameplayInputAllowed);
            Vector3 desiredLean = running
                ? _capsuleVisual.parent.InverseTransformDirection(velocity) /
                    Mathf.Max(0.01f, _motor.Settings.SprintSpeed) : Vector3.zero;
            _lean = Vector3.SmoothDamp(_lean, Vector3.ClampMagnitude(desiredLean, 1f), ref _leanVelocity, _leanSmoothTime);
            Quaternion tilt = Quaternion.Euler(_lean.z * _sprintLeanAngle, 0f, -_lean.x * _sprintLeanAngle);
            // Pivot around the feet instead of swinging the capsule's bottom through the floor.
            Vector3 feet = transform.TransformPoint(_motor.Controller.center - Vector3.up * (_motor.Controller.height * 0.5f));
            Vector3 pivot = _capsuleVisual.parent.InverseTransformPoint(feet);
            _capsuleVisual.localPosition = pivot + tilt * (position - pivot);
            _capsuleVisual.localRotation = tilt * _restRotation;
            bool visible = !_hideInFirstPerson || !(_motor.Controls is FirstPersonController);
            foreach (Renderer bodyRenderer in _renderers) if (bodyRenderer != null) bodyRenderer.enabled = visible;
        }

        bool HasSafeVisual => _capsuleVisual != null && _capsuleVisual != transform && _capsuleVisual.IsChildOf(transform);

        void OnDisable()
        {
            _lean = _leanVelocity = Vector3.zero;
            if (!HasSafeVisual) return;
            _capsuleVisual.localRotation = _restRotation;
            _capsuleVisual.localPosition = _restPosition - Vector3.up * (_motor.HeightReduction * 0.5f);
        }
    }
}
