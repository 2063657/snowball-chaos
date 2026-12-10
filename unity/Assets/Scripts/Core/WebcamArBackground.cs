using UnityEngine;
using UnityEngine.UI;

namespace SnowballChaos.Core
{
    /// <summary>
    /// Renders live webcam feed on a Screen-Space Camera Canvas behind 3D URP objects.
    /// Supports horizontal mirror (matching Python pose_sender.py), aspect-preserving cover fit,
    /// and a clean fallback / transparent Spout2 mode for OBS compositing on Windows.
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public class WebcamArBackground : MonoBehaviour
    {
        [Header("Webcam Config")]
        [SerializeField] private bool enableWebcam = true;
        [SerializeField] private int deviceIndex = 0;
        [SerializeField] private string preferredDeviceNameContains = "";
        [SerializeField] private int requestedWidth = 1280;
        [SerializeField] private int requestedHeight = 720;
        [SerializeField] private int requestedFps = 60;
        [SerializeField] private bool mirrorHorizontal = true;

        [Header("Fallback / OBS Spout2")]
        [SerializeField] private Color fallbackColor = new Color(0.06f, 0.09f, 0.16f, 1f);
        [SerializeField] private bool transparentForSpout = false;

        private RawImage _rawImage;
        private AspectRatioFitter _fitter;
        private WebCamTexture _webcam;

        public bool IsWebcamPlaying => _webcam != null && _webcam.isPlaying && _webcam.width > 16;

        private void Awake()
        {
            _rawImage = GetComponent<RawImage>();
            _fitter = GetComponent<AspectRatioFitter>();
            if (_fitter == null)
            {
                _fitter = gameObject.AddComponent<AspectRatioFitter>();
            }
            _fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        }

        private void Start()
        {
            if (transparentForSpout)
            {
                _rawImage.enabled = false;
                return;
            }

            if (enableWebcam)
            {
                StartWebcam();
            }
            else
            {
                ApplyFallback();
            }
        }

        public void StartWebcam()
        {
            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
            {
                Debug.LogWarning("[WebcamArBackground] No webcam devices found; using fallback background.");
                ApplyFallback();
                return;
            }

            string selectedName = devices[Mathf.Clamp(deviceIndex, 0, devices.Length - 1)].name;
            if (!string.IsNullOrEmpty(preferredDeviceNameContains))
            {
                foreach (var dev in devices)
                {
                    if (dev.name.ToLowerInvariant().Contains(preferredDeviceNameContains.ToLowerInvariant()))
                    {
                        selectedName = dev.name;
                        break;
                    }
                }
            }

            _webcam = new WebCamTexture(selectedName, requestedWidth, requestedHeight, requestedFps);
            _rawImage.texture = _webcam;
            _rawImage.color = Color.white;
            _webcam.Play();
            Debug.Log($"[WebcamArBackground] Started webcam '{selectedName}'");
        }

        private void ApplyFallback()
        {
            _rawImage.texture = null;
            _rawImage.color = fallbackColor;
            _rawImage.uvRect = new Rect(0f, 0f, 1f, 1f);
        }

        private void Update()
        {
            if (_webcam == null || !_webcam.isPlaying || _webcam.width <= 16) return;

            float aspect = (float)_webcam.width / Mathf.Max(1, _webcam.height);
            _fitter.aspectRatio = aspect;

            // Handle webcam vertical flip + optional horizontal mirror
            bool vertFlip = _webcam.videoVerticallyMirrored;
            float uX = mirrorHorizontal ? 1f : 0f;
            float uW = mirrorHorizontal ? -1f : 1f;
            float vY = vertFlip ? 1f : 0f;
            float vH = vertFlip ? -1f : 1f;
            _rawImage.uvRect = new Rect(uX, vY, uW, vH);
        }

        public void SetMirror(bool mirror)
        {
            mirrorHorizontal = mirror;
        }

        private void OnDestroy()
        {
            if (_webcam != null)
            {
                if (_webcam.isPlaying) _webcam.Stop();
                Destroy(_webcam);
                _webcam = null;
            }
        }
    }
}
