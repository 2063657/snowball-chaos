using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using SnowballChaos.Core;
using SnowballChaos.Motion;

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Coordinates score, combo, head/squat dodge detection, freeze triggers, live gifter banners,
    /// floating hit popups, URP Bloom/Snow atmosphere auto-bootstrap, and procedural SFX.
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
        private ChristmasAtmosphereController _atmosphere;
        private Canvas _uiCanvas;
        private Font _uiFont;
        private GameObject _bannerPillObj;
        private Image _bannerBgImage;
        private Text _bannerLabelText;
        private float _bannerHideAt;

        private AudioSource _audioSource;
        private AudioClip _sfxGift;
        private AudioClip _sfxCoal;
        private AudioClip _sfxFreeze;
        private AudioClip _sfxThaw;

        public int Score => _score;

        private void Awake()
        {
            // Auto-bootstrap HDR Bloom, Falling Snow, Rim Light, and Windows Spout2 Bridge
            _atmosphere = GetComponent<ChristmasAtmosphereController>();
            if (_atmosphere == null) _atmosphere = gameObject.AddComponent<ChristmasAtmosphereController>();

            if (GetComponent<ObsGpuBroadcastBridge>() == null)
            {
                gameObject.AddComponent<ObsGpuBroadcastBridge>();
            }

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _sfxGift = CreateToneClip("GiftPop", 660f, 1080f, 0.14f);
            _sfxCoal = CreateToneClip("CoalThud", 180f, 82f, 0.20f);
            _sfxFreeze = CreateToneClip("IceFreeze", 560f, 210f, 0.30f);
            _sfxThaw = CreateToneClip("IceThaw", 440f, 920f, 0.22f);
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
            if (scoreText != null)
            {
                _uiCanvas = scoreText.canvas;
                _uiFont = scoreText.font;
            }
            if (_uiFont == null)
            {
                _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                       ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            }

            EnsureGifterBannerUi();
            UpdateScoreHud();
        }

        private void EnsureGifterBannerUi()
        {
            if (_uiCanvas == null || _bannerPillObj != null) return;

            _bannerPillObj = new GameObject("GifterAlertBanner");
            _bannerPillObj.transform.SetParent(_uiCanvas.transform, false);
            RectTransform rt = _bannerPillObj.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -155f);
            rt.sizeDelta = new Vector2(860f, 78f);

            _bannerBgImage = _bannerPillObj.AddComponent<Image>();
            _bannerBgImage.sprite = ProceduralVfxFactory.GetRoundedPillSprite();
            _bannerBgImage.type = Image.Type.Sliced;
            _bannerBgImage.color = new Color(0.10f, 0.20f, 0.38f, 0.88f);
            _bannerBgImage.raycastTarget = false;

            GameObject txtObj = new GameObject("BannerLabel");
            txtObj.transform.SetParent(_bannerPillObj.transform, false);
            RectTransform trt = txtObj.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(20f, 4f);
            trt.offsetMax = new Vector2(-20f, -4f);

            _bannerLabelText = txtObj.AddComponent<Text>();
            _bannerLabelText.font = _uiFont;
            _bannerLabelText.fontSize = 34;
            _bannerLabelText.fontStyle = FontStyle.Bold;
            _bannerLabelText.alignment = TextAnchor.MiddleCenter;
            _bannerLabelText.color = Color.white;
            _bannerLabelText.raycastTarget = false;

            Outline ol = txtObj.AddComponent<Outline>();
            ol.effectColor = new Color(0f, 0f, 0f, 0.85f);
            ol.effectDistance = new Vector2(2f, -2f);

            _bannerPillObj.SetActive(false);
        }

        public void NotifyStreamEventBanner(string sender, string eventType, int count, string platform)
        {
            if (_bannerPillObj == null || _bannerLabelText == null) return;

            string who = string.IsNullOrEmpty(sender) ? "Viewer" : sender;
            Color pillCol;
            string msg;

            switch (eventType)
            {
                case "blizzard":
                    pillCol = new Color(0.38f, 0.14f, 0.72f, 0.92f);
                    msg = $"BLIZZARD! @{who} unleashed 5x Snowballs!";
                    _atmosphere?.TriggerCameraShake(0.08f, 0.22f);
                    break;
                case "gift":
                case "gift_box":
                case "present":
                    pillCol = new Color(0.72f, 0.12f, 0.18f, 0.92f);
                    msg = $"GIFT! @{who} sent Christmas Gift x{count}!";
                    break;
                case "coal":
                    pillCol = new Color(0.22f, 0.18f, 0.18f, 0.92f);
                    msg = $"NAUGHTY! @{who} tossed Smoldering Coal!";
                    break;
                default:
                    pillCol = new Color(0.06f, 0.42f, 0.68f, 0.92f);
                    msg = $"SNOWBALL! @{who} threw Snowball x{count}!";
                    break;
            }

            _bannerBgImage.color = pillCol;
            _bannerLabelText.text = msg;
            _bannerPillObj.SetActive(true);
            _bannerPillObj.transform.localScale = Vector3.one * 1.12f;
            _bannerHideAt = Time.unscaledTime + 2.6f;
        }

        private void Update()
        {
            UpdateTelemetryHud();

            if (_bannerPillObj != null && _bannerPillObj.activeSelf)
            {
                _bannerPillObj.transform.localScale = Vector3.Lerp(
                    _bannerPillObj.transform.localScale, Vector3.one, Time.deltaTime * 12f
                );
                if (Time.unscaledTime >= _bannerHideAt)
                {
                    _bannerPillObj.SetActive(false);
                }
            }
        }

        public void NotifyGiftSlashed(Vector3 worldPos, bool strongSlash)
        {
            _combo++;
            int pts = (strongSlash ? 120 : 80) + Mathf.Min(_combo * 10, 100);
            _score += pts;
            PlayClip(_sfxGift, 0.65f);
            _atmosphere?.TriggerCameraShake(0.05f, 0.10f);
            SpawnFloatingHitPopup(worldPos, $"+{pts}  x{_combo}!", new Color(1f, 0.90f, 0.25f));
            UpdateScoreHud();
        }

        public void NotifyCoalSlashed(Vector3 worldPos)
        {
            _combo = 0;
            _score = Mathf.Max(0, _score - 50);
            PlayClip(_sfxCoal, 0.75f);
            _atmosphere?.TriggerCameraShake(0.16f, 0.24f);
            SpawnFloatingHitPopup(worldPos, "-50 COAL!", new Color(1f, 0.35f, 0.25f));
            UpdateScoreHud();
        }

        public void NotifySnowballParried(Vector3 worldPos)
        {
            _score += 30;
            PlayClip(_sfxThaw, 0.45f);
            _atmosphere?.TriggerCameraShake(0.04f, 0.08f);
            SpawnFloatingHitPopup(worldPos, "+30 PARRY!", new Color(0.55f, 0.95f, 1f));
            UpdateScoreHud();
        }

        public bool CheckSnowballHitPlayer(Vector2 snowballViewportPos)
        {
            bool udpLive = motionReceiver != null && motionReceiver.IsConnected && motionReceiver.LatestPose != null;
            if (udpLive && motionReceiver.LatestPose.detected)
            {
                PosePacket pose = motionReceiver.LatestPose;
                if (pose.actions != null && pose.actions.is_squatting)
                {
                    return false;
                }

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
                if (Vector2.Distance(new Vector2(0.5f, 0.55f), snowballViewportPos) > snowballHitViewportRadius * 1.2f)
                {
                    return false;
                }
            }

            _combo = 0;
            PlayClip(_sfxFreeze, 0.78f);
            _atmosphere?.TriggerCameraShake(0.18f, 0.28f);
            freezeOverlay?.TriggerFreeze();
            UpdateScoreHud();
            return true;
        }

        private void HandleUnfrozen()
        {
            _score += 50;
            PlayClip(_sfxThaw, 0.75f);
            _atmosphere?.TriggerCameraShake(0.08f, 0.15f);
            UpdateScoreHud();
        }

        private void SpawnFloatingHitPopup(Vector3 worldPos, string label, Color color)
        {
            if (_uiCanvas == null || Camera.main == null) return;

            Vector3 screenPt = Camera.main.WorldToScreenPoint(worldPos);
            if (screenPt.z < 0f) return;

            GameObject popObj = new GameObject("HitPopup");
            popObj.transform.SetParent(_uiCanvas.transform, false);
            RectTransform rt = popObj.AddComponent<RectTransform>();
            rt.position = screenPt;
            rt.sizeDelta = new Vector2(420f, 90f);

            Text txt = popObj.AddComponent<Text>();
            txt.font = _uiFont;
            txt.fontSize = 46;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = color;
            txt.text = label;
            txt.raycastTarget = false;

            Outline ol = popObj.AddComponent<Outline>();
            ol.effectColor = new Color(0f, 0f, 0f, 0.9f);
            ol.effectDistance = new Vector2(3f, -3f);

            StartCoroutine(AnimatePopupRoutine(rt, txt));
        }

        private static IEnumerator AnimatePopupRoutine(RectTransform rt, Text txt)
        {
            float elapsed = 0f;
            const float duration = 0.70f;
            Vector3 startPos = rt.position;
            Color baseCol = txt.color;

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                if (rt == null) yield break;

                rt.position = startPos + new Vector3(0f, t * 95f, 0f);
                float scale = t < 0.2f ? Mathf.Lerp(0.6f, 1.2f, t / 0.2f) : Mathf.Lerp(1.2f, 0.95f, (t - 0.2f) / 0.8f);
                rt.localScale = Vector3.one * scale;
                txt.color = new Color(baseCol.r, baseCol.g, baseCol.b, 1f - Mathf.Pow(t, 1.8f));
                yield return null;
            }

            if (rt != null) Destroy(rt.gameObject);
        }

        private void UpdateScoreHud()
        {
            if (scoreText == null) return;
            scoreText.text = _combo > 1
                ? $"SCORE: {_score}   COMBO: x{_combo}!"
                : $"SCORE: {_score}";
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
