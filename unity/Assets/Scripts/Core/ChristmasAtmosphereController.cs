using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SnowballChaos.Core
{
    /// <summary>
    /// Bootstraps URP Post-Processing (HDR Bloom, Contrast/Saturation, Vignette),
    /// 3D falling Christmas snow & golden bokeh dust, festive studio lighting, and camera impact shake.
    /// Automatically attached at runtime so existing scenes upgrade instantly on Play.
    /// </summary>
    public class ChristmasAtmosphereController : MonoBehaviour
    {
        private Camera _cam;
        private Vector3 _camBaseLocalPos;
        private float _shakeTimer;
        private float _shakeDuration;
        private float _shakeAmplitude;

        private void Awake()
        {
            _cam = Camera.main;
            if (_cam != null)
            {
                _camBaseLocalPos = _cam.transform.localPosition;
                SetupCameraHdrAndPostProcessing(_cam);
            }

            SetupGlobalPostProcessVolume();
            SetupFestiveRimLighting();
            SetupAmbientSnowfallParticles();
        }

        private static void SetupCameraHdrAndPostProcessing(Camera cam)
        {
            cam.allowHDR = true;
            cam.backgroundColor = new Color(0.03f, 0.06f, 0.14f, 1f);
            var camData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (camData == null) camData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
        }

        private void SetupGlobalPostProcessVolume()
        {
            if (FindAnyObjectByType<Volume>() != null) return;

            GameObject volObj = new GameObject("ChristmasPostProcessVolume");
            volObj.transform.SetParent(transform, false);
            Volume vol = volObj.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();

            // HDR Neon Bloom for Candy Cane Lightsabers, Gift Gold Ribbons & Ice Sparks
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0.82f);
            bloom.intensity.Override(1.75f);
            bloom.scatter.Override(0.70f);
            bloom.highQualityFiltering.Override(true);

            // Punchy broadcast colors
            ColorAdjustments colorAdj = profile.Add<ColorAdjustments>(true);
            colorAdj.contrast.Override(14f);
            colorAdj.saturation.Override(16f);

            // Subtle winter framing vignette
            Vignette vignette = profile.Add<Vignette>(true);
            vignette.color.Override(new Color(0.02f, 0.06f, 0.16f));
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.45f);

            vol.sharedProfile = profile;
        }

        private void SetupFestiveRimLighting()
        {
            // Cool icy rim light + warm Christmas golden fill so 3D gifts & snowballs pop in 3D
            GameObject rimObj = new GameObject("IcyRimLight");
            rimObj.transform.SetParent(transform, false);
            rimObj.transform.rotation = Quaternion.Euler(-20f, 145f, 0f);
            Light rim = rimObj.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.color = new Color(0.45f, 0.80f, 1.0f);
            rim.intensity = 0.85f;
            rimObj.AddComponent<UniversalAdditionalLightData>();
        }

        private void SetupAmbientSnowfallParticles()
        {
            GameObject snowObj = new GameObject("AmbientChristmasSnowfall");
            snowObj.transform.SetParent(transform, false);
            snowObj.transform.position = new Vector3(0f, 5.5f, 6.5f);

            ParticleSystem ps = snowObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.maxParticles = 220;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 8.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.17f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.80f, 0.94f, 1f, 0.75f),
                new Color(1f, 0.95f, 0.78f, 0.65f)
            );
            main.gravityModifier = 0.12f;

            var emission = ps.emission;
            emission.rateOverTime = 28f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(11f, 1f, 10f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);
            vel.y = new ParticleSystem.MinMaxCurve(-1.2f, -0.5f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.material = ProceduralVfxFactory.CreateGlowParticleMaterial(new Color(1.3f, 1.4f, 1.6f, 0.85f), additive: true);
        }

        public void TriggerCameraShake(float amplitude = 0.10f, float duration = 0.18f)
        {
            _shakeAmplitude = Mathf.Max(_shakeAmplitude, amplitude);
            _shakeDuration = Mathf.Max(0.01f, duration);
            _shakeTimer = _shakeDuration;
        }

        private void LateUpdate()
        {
            if (_cam == null) return;

            if (_shakeTimer > 0f)
            {
                _shakeTimer -= Time.deltaTime;
                float ratio = Mathf.Clamp01(_shakeTimer / _shakeDuration);
                Vector2 offset = Random.insideUnitCircle * (_shakeAmplitude * ratio);
                _cam.transform.localPosition = _camBaseLocalPos + new Vector3(offset.x, offset.y, 0f);
                if (_shakeTimer <= 0f)
                {
                    _shakeAmplitude = 0f;
                    _cam.transform.localPosition = _camBaseLocalPos;
                }
            }
        }
    }
}
