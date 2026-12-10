using UnityEngine;
using UnityEngine.UI;
using SnowballChaos.Core;
using SnowballChaos.Motion;

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Coordinates score, combo, head/squat dodge detection, freeze triggers, HUD telemetry, and procedural SFX.
    /// </summary>
    public class SnowballChaosGameManager : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private MotionUdpReceiver motionReceiver;
        [SerializeField] private FreezeOverlayController freezeOverlay;
        [SerializeField] private StreamAspectController aspectController;
        [SerializeField] private Text scoreText;
        [SerializeField] private Text telemetryText;

        [Header("Dodge Tuning")]
        [SerializeField] private float snowballHitViewportRadius = 0.22f;

        private int _score;
        private int _combo;
        private AudioSource _audioSource;
        private AudioClip _sfxGift;
        private AudioClip _sfxCoal;
        private AudioClip _sfxFreeze;
        private AudioClip _sfxThaw;

        public int Score => _score;

        private void Awake()
        {
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _sfxGift = CreateToneClip("GiftPop", 660f, 990f, 0.14f);
            _sfxCoal = CreateToneClip("CoalThud", 180f, 90f, 0.18f);
            _sfxFreeze = CreateToneClip("IceFreeze", 520f, 220f, 0.28f);
            _sfxThaw = CreateToneClip("IceThaw", 440f, 880f, 0.22f);
        }

        private void OnEnable()
        {
            if (motionReceiver == null) motionReceiver = FindAnyObjectByType<MotionUdpReceiver>();
            if (freezeOverlay == null) freezeOverlay = FindAnyObjectByType<FreezeOverlayController>();
            if (aspectController == null) aspectController = FindAnyObjectByType<StreamAspectController>();

            if (freezeOverlay != null)
            {
                freezeOverlay.OnUnfrozen += HandleUnfrozen;
            }
        }

        private void OnDisable()
        {
            if (freezeOverlay != null)
            {
                freezeOverlay.OnUnfrozen -= HandleUnfrozen;
            }
        }

        private void Start()
        {
            UpdateScoreHud();
        }

        private void Update()
        {
            UpdateTelemetryHud();
        }

        public void NotifyGiftSlashed(Vector3 worldPos, bool strongSlash)
        {
            _combo++;
            int pts = (strongSlash ? 120 : 80) + Mathf.Min(_combo * 10, 100);
            _score += pts;
            PlayClip(_sfxGift, 0.65f);
            UpdateScoreHud();
        }

        public void NotifyCoalSlashed(Vector3 worldPos)
        {
            _combo = 0;
            _score = Mathf.Max(0, _score - 50);
            PlayClip(_sfxCoal, 0.7f);
            UpdateScoreHud();
        }

        public void NotifySnowballParried(Vector3 worldPos)
        {
            _score += 30;
            PlayClip(_sfxThaw, 0.4f);
            UpdateScoreHud();
        }

        public bool CheckSnowballHitPlayer(Vector2 snowballViewportPos)
        {
            // Squatting dodges incoming snowballs cleanly
            bool udpLive = motionReceiver != null && motionReceiver.IsConnected && motionReceiver.LatestPose != null;
            if (udpLive && motionReceiver.LatestPose.detected)
            {
                PosePacket pose = motionReceiver.LatestPose;
                if (pose.actions != null && pose.actions.is_squatting)
                {
                    return false;
                }

                // If nose is tracked, check whether player moved head away from snowball
                if (pose.joints != null && pose.joints.nose != null && pose.joints.nose.IsValid(0.2f))
                {
                    Vector2 headVp = MotionUdpReceiver.ToUnityViewport(pose.joints.nose);
                    if (Vector2.Distance(headVp, snowballViewportPos) > snowballHitViewportRadius)
                    {
                        return false;
                    }
                }
            }
            else
            {
                // When testing without live pose, center zone counts as hit
                if (Vector2.Distance(new Vector2(0.5f, 0.55f), snowballViewportPos) > snowballHitViewportRadius * 1.2f)
                {
                    return false;
                }
            }

            _combo = 0;
            PlayClip(_sfxFreeze, 0.75f);
            freezeOverlay?.TriggerFreeze();
            UpdateScoreHud();
            return true;
        }

        private void HandleUnfrozen()
        {
            _score += 50;
            PlayClip(_sfxThaw, 0.7f);
            UpdateScoreHud();
        }

        private void UpdateScoreHud()
        {
            if (scoreText == null) return;
            scoreText.text = $"SCORE: {_score}   COMBO: x{_combo}";
        }

        private void UpdateTelemetryHud()
        {
            if (telemetryText == null) return;

            string modeLabel = aspectController != null && aspectController.CurrentMode == StreamAspectMode.TikTok_9_16
                ? "9:16 TikTok"
                : "16:9 Twitch";

            if (motionReceiver != null && motionReceiver.IsConnected && motionReceiver.LatestPose != null)
            {
                PosePacket p = motionReceiver.LatestPose;
                string stateFlags = "";
                if (p.actions.is_squatting) stateFlags += " [SQUAT]";
                if (p.actions.is_airborne) stateFlags += " [AIR]";
                telemetryText.text =
                    $"UDP 5005: LIVE ({p.fps:F0}fps / {p.infer_ms:F1}ms) | {modeLabel} [Tab]\n" +
                    $"Jumps: {p.actions.jump_count}{stateFlags} | Keys: [1]Snow [2]Gift [3]Coal [F]Freeze [Space]Jump";
            }
            else
            {
                telemetryText.text =
                    $"UDP 5005: WAITING (Mouse/Keys Ready) | {modeLabel} [Tab]\n" +
                    $"Keys: [1]Snow [2]Gift [3]Coal [F]Freeze [Space]Jump";
            }
        }

        private void PlayClip(AudioClip clip, float volume)
        {
            if (_audioSource != null && clip != null)
            {
                _audioSource.PlayOneShot(clip, volume);
            }
        }

        private static AudioClip CreateToneClip(string name, float startHz, float endHz, float durationSec)
        {
            int sampleRate = 44100;
            int samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            float[] data = new float[samples];
            double phase = 0.0;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / samples;
                float freq = Mathf.Lerp(startHz, endHz, t);
                phase += 2.0 * Mathf.PI * freq / sampleRate;
                float env = 1f - t;
                data[i] = Mathf.Sin((float)phase) * env * 0.45f;
            }
            AudioClip clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
