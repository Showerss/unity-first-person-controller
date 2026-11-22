using UnityEngine;

namespace FirstPerson.Interaction
{
    /// <summary>A perspective supplies a collider. PlayerInteraction handles the shared rules.</summary>
    public abstract class InteractionTargetProvider : MonoBehaviour
    {
        public abstract Collider FindTarget(PlayerInteraction player);
    }
}
