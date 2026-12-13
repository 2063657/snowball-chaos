using UnityEngine;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using Klak.Spout;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SnowballChaos.Core
{
    /// <summary>
    /// Windows RTX 5080 Spout2 zero-copy GPU texture sender ("SnowballChaos").
    /// Compiles as a harmless no-op on macOS and activates automatically on Windows.
    /// </summary>
    public class ObsGpuBroadcastBridge : MonoBehaviour
    {
        [SerializeField] private string streamName = "SnowballChaos";
        [SerializeField] private bool keepAlpha = true;

        private void Awake()
        {
            Application.runInBackground = true;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            SpoutSender spout = GetComponent<SpoutSender>();
            if (spout == null)
            {
                spout = gameObject.AddComponent<SpoutSender>();
            }
#if UNITY_EDITOR
            var res = AssetDatabase.LoadAssetAtPath<SpoutResources>(
                "Packages/jp.keijiro.klak.spout/Editor/SpoutResources.asset"
            );
            if (res != null) spout.SetResources(res);
#endif
            spout.captureMethod = CaptureMethod.GameView;
            spout.keepAlpha = keepAlpha;
            spout.spoutName = streamName;
            Debug.Log($"[ObsGpuBroadcastBridge] Windows Spout2 Sender active -> '{streamName}'");
#endif
        }
    }
}
