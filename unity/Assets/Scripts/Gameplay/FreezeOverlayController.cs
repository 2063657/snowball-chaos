using UnityEngine;
using UnityEngine.UI;
using SnowballChaos.Motion;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Displays an icy screen freeze overlay when hit by a Snowball, requiring the streamer
    /// to jump 3 times (via MotionUdpReceiver jump_count deltas or Space key in Play Mode) to unfreeze.
    /// </summary>
    public class FreezeOverlayController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private MotionUdpReceiver motionReceiver;
        [SerializeField] private Image frostOverlayImage;
        [SerializeField] private Text freezeBannerText;

        [Header("Freeze Rules")]
        [SerializeField] private int requiredJumps = 3;
        [SerializeField] private float maxFrostAlpha = 0.72f;
        [SerializeField] private Color frostColor = new Color(0.62f, 0.90f, 1.0f, 0.72f);

        private int _jumpsRemaining;
        private float _currentAlpha;
        private float _shakeTimer;

        public bool IsFrozen { get; private set; }
        public int JumpsRemaining => _jumpsRemaining;

        public event System.Action OnFreezeStarted;
        public event System.Action<int> OnFreezeJumpProgress;
        public event System.Action OnUnfrozen;

        private void OnEnable()
        {
            if (motionReceiver == null) motionReceiver = FindAnyObjectByType<MotionUdpReceiver>();
            if (motionReceiver != null)
            {
                motionReceiver.OnJumpTriggered += HandleJumpDelta;
            }
        }

        private void OnDisable()
        {
            if (motionReceiver != null)
            {
                motionReceiver.OnJumpTriggered -= HandleJumpDelta;
            }
        }

        private void Start()
        {
            ApplyVisuals(0f, false);
        }

        public void TriggerFreeze()
        {
            if (IsFrozen)
            {
                // Re-hit resets jumps back to 3 for chaos!
                _jumpsRemaining = requiredJumps;
                _shakeTimer = 0.25f;
                UpdateBannerText();
                return;
            }

            IsFrozen = true;
            _jumpsRemaining = requiredJumps;
            _shakeTimer = 0.3f;
            UpdateBannerText();
            OnFreezeStarted?.Invoke();
        }

        private void HandleJumpDelta(int jumpDelta)
        {
            if (!IsFrozen || jumpDelta <= 0) return;

            _jumpsRemaining = Mathf.Max(0, _jumpsRemaining - jumpDelta);
            _shakeTimer = 0.18f;
            OnFreezeJumpProgress?.Invoke(_jumpsRemaining);

            if (_jumpsRemaining <= 0)
            {
                IsFrozen = false;
                OnUnfrozen?.Invoke();
            }

            UpdateBannerText();
        }

        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.fKey.wasPressedThisFrame)
                {
                    TriggerFreeze();
                }
                if (IsFrozen && Keyboard.current.spaceKey.wasPressedThisFrame)
                {
                    HandleJumpDelta(1);
                }
            }
#endif

            float targetAlpha = IsFrozen
                ? maxFrostAlpha * Mathf.Lerp(0.35f, 1f, (float)_jumpsRemaining / Mathf.Max(1, requiredJumps))
                : 0f;

            _currentAlpha = Mathf.Lerp(_currentAlpha, targetAlpha, Time.deltaTime * 10f);
            ApplyVisuals(_currentAlpha, IsFrozen);

            if (freezeBannerText != null && IsFrozen)
            {
                float pulse = 1f + 0.06f * Mathf.Sin(Time.unscaledTime * 8f);
                Vector3 jitter = _shakeTimer > 0f
                    ? new Vector3(Random.Range(-10f, 10f), Random.Range(-10f, 10f), 0f)
                    : Vector3.zero;
                if (_shakeTimer > 0f) _shakeTimer -= Time.deltaTime;
                freezeBannerText.rectTransform.localScale = Vector3.one * pulse;
                freezeBannerText.rectTransform.anchoredPosition = jitter;
            }
        }

        private void UpdateBannerText()
        {
            if (freezeBannerText == null) return;
            if (!IsFrozen)
            {
                freezeBannerText.gameObject.SetActive(false);
                return;
            }

            int done = requiredJumps - _jumpsRemaining;
            freezeBannerText.gameObject.SetActive(true);
            freezeBannerText.text = $"FROZEN!\nJUMP {requiredJumps} TIMES TO THAW\n({done} / {requiredJumps})";
        }

        private void ApplyVisuals(float alpha, bool showBanner)
        {
            if (frostOverlayImage != null)
            {
                Color c = frostColor;
                c.a = alpha;
                frostOverlayImage.color = c;
                frostOverlayImage.enabled = alpha > 0.01f;
            }

            if (freezeBannerText != null && !showBanner && alpha < 0.05f)
            {
                freezeBannerText.gameObject.SetActive(false);
            }
        }
    }
}
