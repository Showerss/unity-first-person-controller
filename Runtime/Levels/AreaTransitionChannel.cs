using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FirstPerson.Levels
{
    /// <summary>A shared asset routes scene-local doors to Boot's loader without cross-scene object references.</summary>
    [CreateAssetMenu(menuName = "Retro/Area Transition Channel", fileName = "SO_AreaTransitions")]
    public sealed class AreaTransitionChannel : ScriptableObject
    {
        private Func<GameObject, Scene, string, bool> _handler;
        private UnityEngine.Object _owner;

        internal bool Bind(UnityEngine.Object owner, Func<GameObject, Scene, string, bool> handler)
        {
            if (_owner != null && _owner != owner) return false;
            _owner = owner;
            _handler = handler;
            return true;
        }

        internal void Unbind(UnityEngine.Object owner)
        {
            if (_owner != owner) return;
            _owner = null;
            _handler = null;
        }

        public bool TryTransition(GameObject player, Scene source, string destination)
            => _owner != null && _handler != null && _handler(player, source, destination);
    }
}
