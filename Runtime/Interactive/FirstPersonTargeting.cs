using UnityEngine;

namespace FirstPerson.Interaction
{
    /// <summary>First-person adapter: look straight ahead, with a little aim assistance.</summary>
    [DisallowMultipleComponent]
    public sealed class FirstPersonTargeting : InteractionTargetProvider
    {
        [SerializeField, Min(0f)] private float _aimAssistRadius = 0.15f;

        public void SetAimAssist(float radius) => _aimAssistRadius = Mathf.Max(0f, radius);

        public override Collider FindTarget(PlayerInteraction player)
        {
            Transform eye = player.CameraTransform;
            if (eye == null) return null;
            Ray ray = new Ray(eye.position, eye.forward);
            RaycastHit[] hits = Physics.RaycastAll(ray, player.InteractRange,
                player.InteractLayers, QueryTriggerInteraction.Collide);
            Collider target = FindNearest(player, hits);
            if (target != null || _aimAssistRadius <= 0f) return target;

            hits = Physics.SphereCastAll(ray, _aimAssistRadius, player.InteractRange,
                player.InteractLayers, QueryTriggerInteraction.Collide);
            return FindNearest(player, hits);
        }

        private static Collider FindNearest(PlayerInteraction player, RaycastHit[] hits)
        {
            Collider nearest = null;
            float bestDistance = float.MaxValue;
            foreach (RaycastHit hit in hits)
            {
                if (hit.distance >= bestDistance || !player.CanFocus(hit.collider)) continue;
                bestDistance = hit.distance;
                nearest = hit.collider;
            }
            return nearest;
        }
    }
}
