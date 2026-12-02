using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FirstPerson.UI;
using Retro.Player;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FirstPerson.Levels
{
    /// <summary>Boot owns the coroutine and fade, so unloading the departing area cannot interrupt cleanup.</summary>
    [DisallowMultipleComponent]
    public sealed class AreaTransitionService : MonoBehaviour
    {
        [Tooltip("Shared by the area's transition doors. Put this service beneath GameBootstrap in Boot.")]
        [SerializeField] private AreaTransitionChannel _channel;
        [Tooltip("Seconds for each half of the fade; loading can extend the black interval.")]
        [SerializeField, Min(0f)] private float _fadeDuration = 0.18f;
        [Tooltip("Release assets no longer referenced after the old scene unloads, while the screen is black.")]
        [SerializeField] private bool _releaseUnusedAssets = true;

        private ScreenFader _fader;
        private PlayerContext _departingPlayer;
        private string _playerState;
        private readonly List<PlayerContext> _arrivingPlayers = new List<PlayerContext>();
        public bool IsTransitioning { get; private set; }

        private void Awake()
        {
            var overlay = new GameObject("Area Fade", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            overlay.transform.SetParent(transform, false);
            var canvas = overlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var image = new GameObject("Black", typeof(RectTransform), typeof(Image));
            image.transform.SetParent(overlay.transform, false);
            var rect = image.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            image.GetComponent<Image>().color = Color.black;
            image.GetComponent<Image>().raycastTarget = false;
            _fader = overlay.AddComponent<ScreenFader>();
        }

        private void OnEnable()
        {
            if (_channel != null && !_channel.Bind(this, TryStartTransition))
                Debug.LogError("Only one area loader may own an AreaTransitionChannel.", this);
        }

        private void OnDisable()
        {
            if (_channel != null) _channel.Unbind(this);
            StopAllCoroutines();
            if (_departingPlayer != null) _departingPlayer.SetInputBlocked(this, false);
            ReleaseArrivingPlayers();
            if (_fader != null) _fader.Alpha = 0f;
            _departingPlayer = null;
            _playerState = null;
            IsTransitioning = false;
        }

        private bool TryStartTransition(GameObject player, Scene source, string destination)
        {
            if (IsTransitioning || !isActiveAndEnabled || player == null || !source.IsValid() ||
                !source.isLoaded || source == gameObject.scene || string.IsNullOrEmpty(destination)) return false;
            if (!Application.CanStreamedLevelBeLoaded(destination))
            {
                Debug.LogWarning($"Area '{destination}' is unavailable. Add it to Build Settings.", this);
                return false;
            }
            Scene existing = destination.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                ? SceneManager.GetSceneByPath(destination) : SceneManager.GetSceneByName(destination);
            if (existing.IsValid() && existing.isLoaded) return false;
            IsTransitioning = true;
            var state = player.GetComponent<IAreaTransitionState>();
            try { _playerState = state != null ? state.CaptureTravelState() : null; }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                IsTransitioning = false;
                return false;
            }
            _departingPlayer = player.GetComponent<PlayerContext>();
            if (_departingPlayer != null) _departingPlayer.SetInputBlocked(this, true);
            StartCoroutine(Transition(source, destination));
            return true;
        }

        private IEnumerator Transition(Scene source, string destination)
        {
            PlayerInput departingInput = _departingPlayer != null ? _departingPlayer.GetComponent<PlayerInput>() : null;
            string savedControlScheme = departingInput != null ? departingInput.currentControlScheme : null;
            InputDevice[] savedDevices = departingInput != null && departingInput.devices.Count > 0 ? departingInput.devices.ToArray() : null;

            try
            {
                yield return _fader.FadeTo(1f, _fadeDuration);

                // Release device pairings and unregister departing player before loading destination.
                // In additive scene loading where each scene has its own authored player:
                // If departing player is still active, incoming player cannot pair to Keyboard/Mouse
                // (which are locked by departing player) and is forced into Gamepad or no device,
                // leaving input completely unresponsive once departing player unloads.
                if (departingInput != null)
                {
                    departingInput.enabled = false;
                }

                AsyncOperation load = null;
                try { load = SceneManager.LoadSceneAsync(destination, LoadSceneMode.Additive); }
                catch (Exception exception) { Debug.LogException(exception, this); }
                if (load != null)
                {
                    yield return load;
                    Scene next = destination.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                        ? SceneManager.GetSceneByPath(destination) : SceneManager.GetSceneByName(destination);
                    if (next.IsValid() && next.isLoaded && SceneManager.SetActiveScene(next))
                    {
                        foreach (GameObject root in next.GetRootGameObjects())
                            foreach (PlayerContext context in root.GetComponentsInChildren<PlayerContext>(true))
                            {
                                context.SetInputBlocked(this, true);
                                _arrivingPlayers.Add(context);
                            }

                        // Restore control scheme and device pairings to arriving players.
                        foreach (PlayerContext context in _arrivingPlayers)
                        {
                            var arrivingInput = context.GetComponent<PlayerInput>();
                            if (arrivingInput != null && arrivingInput.user.valid && !string.IsNullOrEmpty(savedControlScheme))
                            {
                                try
                                {
                                    if (savedDevices != null && savedDevices.Length > 0)
                                        arrivingInput.SwitchCurrentControlScheme(savedControlScheme, savedDevices);
                                    else
                                        arrivingInput.SwitchCurrentControlScheme(savedControlScheme);
                                }
                                catch (Exception exception)
                                {
                                    Debug.LogWarning($"[AreaTransitionService] Could not switch control scheme: {exception.Message}", this);
                                }
                            }
                        }

                        bool restored = true;
                        try
                        {
                            if (!string.IsNullOrEmpty(_playerState))
                                foreach (PlayerContext context in _arrivingPlayers)
                                {
                                    var state = context.GetComponent<IAreaTransitionState>();
                                    if (state == null) throw new InvalidOperationException("Destination player has no travel-state adapter.");
                                    state.RestoreTravelState(_playerState);
                                }
                        }
                        catch (Exception exception) { restored = false; Debug.LogException(exception, this); }
                        if (restored) yield return SceneManager.UnloadSceneAsync(source);
                        else
                        {
                            SceneManager.SetActiveScene(source);
                            yield return SceneManager.UnloadSceneAsync(next);
                            if (departingInput != null) departingInput.enabled = true;
                        }
                        if (_releaseUnusedAssets) yield return Resources.UnloadUnusedAssets();
                    }
                    else
                    {
                        if (departingInput != null) departingInput.enabled = true;
                    }
                }
                else
                {
                    if (departingInput != null) departingInput.enabled = true;
                }
                yield return _fader.FadeTo(0f, _fadeDuration);
            }
            finally
            {
                if (_departingPlayer != null)
                {
                    _departingPlayer.SetInputBlocked(this, false);
                    if (departingInput != null && !departingInput.enabled) departingInput.enabled = true;
                }
                ReleaseArrivingPlayers();
                _departingPlayer = null;
                _playerState = null;
                IsTransitioning = false;
                if (_fader != null) _fader.Alpha = 0f;
            }
        }

        private void ReleaseArrivingPlayers()
        {
            foreach (PlayerContext player in _arrivingPlayers)
                if (player != null) player.SetInputBlocked(this, false);
            _arrivingPlayers.Clear();
        }
    }
}
