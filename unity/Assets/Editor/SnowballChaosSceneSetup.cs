using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using SnowballChaos.Core;
using SnowballChaos.Gameplay;
using SnowballChaos.Motion;

namespace SnowballChaos.Editor
{
    public static class SnowballChaosSceneSetup
    {
        private const string ScenePath = "Assets/Scenes/SnowballChaos.unity";

        [MenuItem("Snowball Chaos/Setup Main Scene")]
        public static void CreateMainScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Main Camera (URP)
            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            camObj.transform.position = Vector3.zero;
            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.07f, 0.14f, 1f);
            cam.fieldOfView = 62f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            camObj.AddComponent<AudioListener>();
            camObj.AddComponent<UniversalAdditionalCameraData>();

            // 2. Directional Light
            GameObject lightObj = new GameObject("Directional Light");
            Light dirLight = lightObj.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.intensity = 1.25f;
            dirLight.color = new Color(1f, 0.96f, 0.92f);
            lightObj.transform.rotation = Quaternion.Euler(35f, -25f, 0f);
            lightObj.AddComponent<UniversalAdditionalLightData>();

            // 3. AR Background Canvas (Screen-Space Camera behind 3D projectiles & sabers)
            GameObject bgCanvasObj = new GameObject("ARBackgroundCanvas");
            Canvas bgCanvas = bgCanvasObj.AddComponent<Canvas>();
            bgCanvas.renderMode = RenderMode.ScreenSpaceCamera;
            bgCanvas.worldCamera = cam;
            bgCanvas.planeDistance = 30f;
            bgCanvas.sortingOrder = -100;
            bgCanvasObj.AddComponent<CanvasScaler>();

            GameObject webcamObj = new GameObject("WebcamFeed");
            webcamObj.transform.SetParent(bgCanvasObj.transform, false);
            RectTransform wcRect = webcamObj.AddComponent<RectTransform>();
            wcRect.anchorMin = Vector2.zero;
            wcRect.anchorMax = Vector2.one;
            wcRect.offsetMin = Vector2.zero;
            wcRect.offsetMax = Vector2.zero;
            webcamObj.AddComponent<RawImage>();
            webcamObj.AddComponent<WebcamArBackground>();

            // 4. Overlay HUD & Freeze Canvas
            GameObject uiCanvasObj = new GameObject("OverlayUICanvas");
            Canvas uiCanvas = uiCanvasObj.AddComponent<Canvas>();
            uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            uiCanvas.sortingOrder = 10;
            CanvasScaler uiScaler = uiCanvasObj.AddComponent<CanvasScaler>();
            uiScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            uiScaler.referenceResolution = new Vector2(1080f, 1920f);
            uiScaler.matchWidthOrHeight = 0.5f;
            uiCanvasObj.AddComponent<GraphicRaycaster>();

            Font builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (builtinFont == null) builtinFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

            // Frost Overlay Image
            GameObject frostObj = new GameObject("FrostOverlay");
            frostObj.transform.SetParent(uiCanvasObj.transform, false);
            RectTransform frostRect = frostObj.AddComponent<RectTransform>();
            frostRect.anchorMin = Vector2.zero;
            frostRect.anchorMax = Vector2.one;
            frostRect.offsetMin = Vector2.zero;
            frostRect.offsetMax = Vector2.zero;
            Image frostImg = frostObj.AddComponent<Image>();
            frostImg.raycastTarget = false;
            frostImg.color = new Color(0.62f, 0.90f, 1f, 0f);
            frostImg.enabled = false;

            // Score Text (Top Center)
            Text scoreText = CreateUiText(
                "ScoreText",
                uiCanvasObj.transform,
                builtinFont,
                52,
                TextAnchor.UpperCenter,
                new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(0f, -48f),
                new Vector2(900f, 110f),
                "SCORE: 0   COMBO: x0",
                Color.white
            );

            // Freeze Banner Text (Center)
            Text freezeBanner = CreateUiText(
                "FreezeBannerText",
                uiCanvasObj.transform,
                builtinFont,
                70,
                TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(960f, 420f),
                "FROZEN!\nJUMP 3 TIMES TO THAW\n(0 / 3)",
                new Color(0.85f, 0.97f, 1f)
            );
            freezeBanner.gameObject.SetActive(false);

            // Telemetry Text (Bottom Left)
            Text telemetryText = CreateUiText(
                "TelemetryText",
                uiCanvasObj.transform,
                builtinFont,
                28,
                TextAnchor.LowerLeft,
                new Vector2(0f, 0f),
                new Vector2(0f, 0f),
                new Vector2(24f, 24f),
                new Vector2(1020f, 100f),
                "UDP 5005: WAITING",
                new Color(0.75f, 1f, 0.85f)
            );
            telemetryText.rectTransform.pivot = Vector2.zero;

            // 5. GameSystem Root & Wiring
            GameObject sysObj = new GameObject("SnowballChaosSystem");
            MotionUdpReceiver motionRx = sysObj.AddComponent<MotionUdpReceiver>();
            StreamEventUdpReceiver eventRx = sysObj.AddComponent<StreamEventUdpReceiver>();
            StreamAspectController aspectCtrl = sysObj.AddComponent<StreamAspectController>();
            FreezeOverlayController freezeCtrl = sysObj.AddComponent<FreezeOverlayController>();
            CandyCaneSaberController saberCtrl = sysObj.AddComponent<CandyCaneSaberController>();
            SnowballChaosGameManager gameMgr = sysObj.AddComponent<SnowballChaosGameManager>();
            ProjectileSpawner spawner = sysObj.AddComponent<ProjectileSpawner>();

            WireField(aspectCtrl, "targetCamera", cam);
            WireField(aspectCtrl, "uiCanvasScaler", uiScaler);

            WireField(freezeCtrl, "motionReceiver", motionRx);
            WireField(freezeCtrl, "frostOverlayImage", frostImg);
            WireField(freezeCtrl, "freezeBannerText", freezeBanner);

            WireField(saberCtrl, "motionReceiver", motionRx);
            WireField(saberCtrl, "projectileSpawner", spawner);
            WireField(saberCtrl, "targetCamera", cam);

            WireField(gameMgr, "motionReceiver", motionRx);
            WireField(gameMgr, "freezeOverlay", freezeCtrl);
            WireField(gameMgr, "aspectController", aspectCtrl);
            WireField(gameMgr, "scoreText", scoreText);
            WireField(gameMgr, "telemetryText", telemetryText);

            WireField(spawner, "gameManager", gameMgr);
            WireField(spawner, "eventReceiver", eventRx);
            WireField(spawner, "targetCamera", cam);

            // 6. Save Scene & Set Build Settings
            if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
            {
                AssetDatabase.CreateFolder("Assets", "Scenes");
            }
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            AssetDatabase.SaveAssets();
            Debug.Log($"[SnowballChaosSceneSetup] Created and saved {ScenePath}");
        }

        private static Text CreateUiText(
            string name,
            Transform parent,
            Font font,
            int fontSize,
            TextAnchor alignment,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 anchoredPos,
            Vector2 sizeDelta,
            string initialText,
            Color color)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            RectTransform rt = obj.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;

            Text txt = obj.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = alignment;
            txt.color = color;
            txt.text = initialText;
            txt.raycastTarget = false;

            Outline outline = obj.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(3f, -3f);
            return txt;
        }

        private static void WireField(Object target, string fieldName, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(fieldName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                Debug.LogWarning($"[SnowballChaosSceneSetup] Could not find field '{fieldName}' on {target.GetType().Name}");
            }
        }
    }
}
