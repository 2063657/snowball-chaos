using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SnowballChaos.Core
{
    public enum StreamAspectMode
    {
        TikTok_9_16,
        Twitch_16_9
    }

    /// <summary>
    /// Switches canvas scaler & camera framing between TikTok 9:16 vertical and Twitch 16:9 horizontal.
    /// Press [Tab] in Play Mode to toggle live.
    /// </summary>
    public class StreamAspectController : MonoBehaviour
    {
        [SerializeField] private StreamAspectMode aspectMode = StreamAspectMode.TikTok_9_16;
        [SerializeField] private Camera targetCamera;
        [SerializeField] private CanvasScaler uiCanvasScaler;
        [SerializeField] private float portraitFov = 62f;
        [SerializeField] private float landscapeFov = 54f;

        public StreamAspectMode CurrentMode => aspectMode;

        private void Start()
        {
            ApplyMode(aspectMode);
        }

        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame)
            {
                ToggleMode();
            }
#endif
        }

        public void ToggleMode()
        {
            ApplyMode(aspectMode == StreamAspectMode.TikTok_9_16
                ? StreamAspectMode.Twitch_16_9
                : StreamAspectMode.TikTok_9_16);
        }

        public void ApplyMode(StreamAspectMode mode)
        {
            aspectMode = mode;

            if (targetCamera == null) targetCamera = Camera.main;
            if (targetCamera != null)
            {
                targetCamera.fieldOfView = mode == StreamAspectMode.TikTok_9_16 ? portraitFov : landscapeFov;
            }

            if (uiCanvasScaler != null)
            {
                uiCanvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                uiCanvasScaler.referenceResolution = mode == StreamAspectMode.TikTok_9_16
                    ? new Vector2(1080f, 1920f)
                    : new Vector2(1920f, 1080f);
                uiCanvasScaler.matchWidthOrHeight = mode == StreamAspectMode.TikTok_9_16 ? 0.5f : 0.5f;
            }
        }
    }
}
