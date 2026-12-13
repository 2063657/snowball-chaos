using System.Collections.Generic;
using UnityEngine;
using SnowballChaos.Core;
using SnowballChaos.Motion;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Drives left and right HDR Candy Cane Lightsabers (spiral barber-pole stripes, glowing core,
    /// curved J-hook, dynamic point light, and silky additive glow trail) from MotionUdpReceiver.
    /// </summary>
    public class CandyCaneSaberController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private MotionUdpReceiver motionReceiver;
        [SerializeField] private ProjectileSpawner projectileSpawner;
        [SerializeField] private Camera targetCamera;

        [Header("Tracking & Smoothing")]
        [SerializeField] private float saberPlaneDistance = 2.4f;
        [SerializeField] private float positionLerpSpeed = 28f;
        [SerializeField] private float minKeypointConf = 0.15f;
        [SerializeField] private float saberLength = 0.96f;
        [SerializeField] private float saberHitRadius = 0.25f;
        [SerializeField] private bool useMouseFallbackWhenOffline = true;

        private SaberHand _leftSaber;
        private SaberHand _rightSaber;

        private class SaberHand
        {
            public string Name;
            public Transform Root;
            public Transform BladeTip;
            public TrailRenderer Trail;
            public Material OuterSpiralMat;
            public Light SaberLight;
            public ParticleSystem SlashSparks;
            public Color AccentColor;
            public Vector3 PrevHilt;
            public Vector3 PrevTip;
            public bool HasPrev;
            public bool IsVisible;
            public bool IsSlashing;
            public float Speed;
            public float ScrollOffset;
        }

        private void Start()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (motionReceiver == null) motionReceiver = FindAnyObjectByType<MotionUdpReceiver>();
            if (projectileSpawner == null) projectileSpawner = FindAnyObjectByType<ProjectileSpawner>();

            _leftSaber = CreateCandyCaneSaber("LeftCandyCaneSaber", new Color(1f, 0.18f, 0.28f));
            _rightSaber = CreateCandyCaneSaber("RightCandyCaneSaber", new Color(0.18f, 1.0f, 0.52f));
        }

        private SaberHand CreateCandyCaneSaber(string objName, Color glowColor)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(transform, false);

            // 1. Ornate Christmas Hilt (Pine green grip + Golden crossguard & pommel)
            Material goldMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(1f, 0.82f, 0.22f), glowColor * 0.45f, smoothness: 0.9f, metallic: 0.85f
            );
            Material gripMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(0.08f, 0.32f, 0.18f), Color.black, smoothness: 0.55f, metallic: 0.2f
            );

            GameObject grip = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(grip.GetComponent<Collider>());
            grip.transform.SetParent(root.transform, false);
            grip.transform.localScale = new Vector3(0.052f, 0.11f, 0.052f);
            grip.GetComponent<Renderer>().material = gripMat;

            GameObject guardRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(guardRing.GetComponent<Collider>());
            guardRing.transform.SetParent(root.transform, false);
            guardRing.transform.localPosition = new Vector3(0f, 0.11f, 0f);
            guardRing.transform.localScale = new Vector3(0.115f, 0.018f, 0.115f);
            guardRing.GetComponent<Renderer>().material = goldMat;

            GameObject pommel = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(pommel.GetComponent<Collider>());
            pommel.transform.SetParent(root.transform, false);
            pommel.transform.localPosition = new Vector3(0f, -0.115f, 0f);
            pommel.transform.localScale = Vector3.one * 0.075f;
            pommel.GetComponent<Renderer>().material = goldMat;

            // 2. White-Hot HDR Inner Plasma Core (drives URP Bloom)
            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            core.name = "PlasmaCore";
            Destroy(core.GetComponent<Collider>());
            core.transform.SetParent(root.transform, false);
            core.transform.localPosition = new Vector3(0f, 0.12f + saberLength * 0.5f, 0f);
            core.transform.localScale = new Vector3(0.026f, saberLength * 0.5f, 0.026f);
            core.GetComponent<Renderer>().material = ProceduralVfxFactory.CreateLitMaterial(
                Color.white, Color.white * 2.4f + glowColor * 1.8f, smoothness: 1.0f
            );

            // 3. Spiral Candy-Cane Striped Outer Blade Sheath
            GameObject sheath = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            sheath.name = "CandySpiralSheath";
            Destroy(sheath.GetComponent<Collider>());
            sheath.transform.SetParent(root.transform, false);
            sheath.transform.localPosition = new Vector3(0f, 0.12f + saberLength * 0.5f, 0f);
            sheath.transform.localScale = new Vector3(0.050f, saberLength * 0.5f, 0.050f);
            Material spiralMat = ProceduralVfxFactory.CreateLitMaterial(
                Color.white,
                glowColor * 1.65f,
                smoothness: 0.92f,
                metallic: 0.15f,
                albedoTex: ProceduralVfxFactory.GetCandyCaneStripeTexture()
            );
            sheath.GetComponent<Renderer>().material = spiralMat;

            // 4. Curved Candy Cane J-Hook Arc at the Tip
            float hookRadius = 0.085f;
            int hookSteps = 7;
            Vector3 hookCenter = new Vector3(hookRadius, 0.12f + saberLength, 0f);
            GameObject tipObj = null;
            for (int i = 0; i < hookSteps; i++)
            {
                float t = (float)i / (hookSteps - 1);
                float angle = Mathf.Lerp(Mathf.PI, 0.05f, t); // 180 deg -> 0 deg arch
                Vector3 pos = hookCenter + new Vector3(Mathf.Cos(angle) * hookRadius, Mathf.Sin(angle) * hookRadius, 0f);

                GameObject bead = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(bead.GetComponent<Collider>());
                bead.transform.SetParent(root.transform, false);
                bead.transform.localPosition = pos;
                bead.transform.localScale = Vector3.one * Mathf.Lerp(0.052f, 0.042f, t);
                bool redBead = (i % 2 == 0);
                bead.GetComponent<Renderer>().material = ProceduralVfxFactory.CreateLitMaterial(
                    redBead ? new Color(0.96f, 0.10f, 0.18f) : Color.white,
                    redBead ? glowColor * 2.2f : Color.white * 1.6f
                );

                if (i == 2)
                {
                    bead.name = "BladeApexTip";
                    tipObj = bead;
                }
            }

            // 5. Dynamic Point Light for illuminating nearby gifts & snowballs
            GameObject lightGo = new GameObject("SaberGlowLight");
            lightGo.transform.SetParent(tipObj.transform, false);
            Light ptLight = lightGo.AddComponent<Light>();
            ptLight.type = LightType.Point;
            ptLight.color = glowColor;
            ptLight.range = 2.8f;
            ptLight.intensity = 1.6f;

            // 6. Silky Additive Glow Ribbon Trail
            TrailRenderer trail = tipObj.AddComponent<TrailRenderer>();
            trail.time = 0.18f;
            trail.minVertexDistance = 0.015f;
            trail.numCornerVertices = 4;
            trail.numCapVertices = 4;
            trail.widthCurve = new AnimationCurve(
                new Keyframe(0f, 0.20f),
                new Keyframe(0.35f, 0.12f),
                new Keyframe(1f, 0.0f)
            );
            trail.material = ProceduralVfxFactory.CreateGlowParticleMaterial(glowColor * 2.2f, additive: true);
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(glowColor, 0.35f),
                    new GradientColorKey(glowColor, 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.55f, 0.45f),
                    new GradientAlphaKey(0f, 1f)
                }
            );
            trail.colorGradient = grad;

            // 7. Slash Sparkle Emitter (emits glowing sparkles during fast slashes)
            GameObject sparkGo = new GameObject("SlashSparks");
            sparkGo.transform.SetParent(tipObj.transform, false);
            ParticleSystem sparks = sparkGo.AddComponent<ParticleSystem>();
            var sm = sparks.main;
            sm.loop = true;
            sm.simulationSpace = ParticleSystemSimulationSpace.World;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.20f, 0.42f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2.2f);
            sm.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.11f);
            sm.startColor = new ParticleSystem.MinMaxGradient(Color.white, glowColor);
            sm.gravityModifier = 0.3f;
            var se = sparks.emission;
            se.rateOverTime = 0f;
            sparks.GetComponent<ParticleSystemRenderer>().material =
                ProceduralVfxFactory.CreateGlowParticleMaterial(glowColor * 2.4f, additive: true);

            return new SaberHand
            {
                Name = objName,
                Root = root.transform,
                BladeTip = tipObj.transform,
                Trail = trail,
                OuterSpiralMat = spiralMat,
                SaberLight = ptLight,
                SlashSparks = sparks,
                AccentColor = glowColor
            };
        }

        private void Update()
        {
            if (targetCamera == null) return;

            bool udpLive = motionReceiver != null && motionReceiver.IsConnected && motionReceiver.LatestPose != null && motionReceiver.LatestPose.detected;

            if (udpLive)
            {
                PosePacket pose = motionReceiver.LatestPose;
                UpdateHandFromJoints(
                    _leftSaber,
                    pose.joints.left_wrist,
                    pose.joints.left_elbow,
                    pose.actions.left_slash,
                    pose.actions.left_speed,
                    defaultTiltDeg: 22f
                );
                UpdateHandFromJoints(
                    _rightSaber,
                    pose.joints.right_wrist,
                    pose.joints.right_elbow,
                    pose.actions.right_slash,
                    pose.actions.right_speed,
                    defaultTiltDeg: -22f
                );
            }
            else if (useMouseFallbackWhenOffline)
            {
                UpdateMouseDebugSabers();
            }
            else
            {
                SetSaberVisible(_leftSaber, false);
                SetSaberVisible(_rightSaber, false);
            }

            AnimateSaberVfx(_leftSaber);
            AnimateSaberVfx(_rightSaber);

            CheckSweptCollisions(_leftSaber);
            CheckSweptCollisions(_rightSaber);
        }

        private static void AnimateSaberVfx(SaberHand saber)
        {
            if (saber == null || !saber.IsVisible) return;

            // Spin barber-pole stripes faster when slashing
            float spinRate = saber.IsSlashing ? 2.6f : 0.55f;
            saber.ScrollOffset = Mathf.Repeat(saber.ScrollOffset + Time.deltaTime * spinRate, 1f);
            if (saber.OuterSpiralMat != null)
            {
                Vector2 off = new Vector2(0f, -saber.ScrollOffset);
                saber.OuterSpiralMat.mainTextureOffset = off;
                if (saber.OuterSpiralMat.HasProperty("_BaseMap"))
                {
                    saber.OuterSpiralMat.SetTextureOffset("_BaseMap", off);
                }
            }

            if (saber.SaberLight != null)
            {
                saber.SaberLight.intensity = saber.IsSlashing ? 3.2f : 1.5f;
            }

            if (saber.SlashSparks != null)
            {
                var em = saber.SlashSparks.emission;
                em.rateOverTime = saber.IsSlashing ? 55f : 8f;
            }
        }

        private void UpdateHandFromJoints(
            SaberHand saber,
            JointPoint wrist,
            JointPoint elbow,
            bool isSlashing,
            float speed,
            float defaultTiltDeg)
        {
            if (wrist == null || !wrist.IsValid(minKeypointConf))
            {
                SetSaberVisible(saber, false);
                saber.HasPrev = false;
                return;
            }

            SetSaberVisible(saber, true);
            Vector2 vpWrist = MotionUdpReceiver.ToUnityViewport(wrist);
            Vector3 targetPos = targetCamera.ViewportToWorldPoint(new Vector3(vpWrist.x, vpWrist.y, saberPlaneDistance));

            Quaternion targetRot = targetCamera.transform.rotation * Quaternion.Euler(0f, 0f, defaultTiltDeg);
            if (elbow != null && elbow.IsValid(minKeypointConf))
            {
                Vector2 vpElbow = MotionUdpReceiver.ToUnityViewport(elbow);
                Vector3 elbowWorld = targetCamera.ViewportToWorldPoint(new Vector3(vpElbow.x, vpElbow.y, saberPlaneDistance));
                Vector3 forearm = targetPos - elbowWorld;
                if (forearm.sqrMagnitude > 0.0025f)
                {
                    Vector3 aimDir = (forearm.normalized + targetCamera.transform.forward * 0.25f).normalized;
                    targetRot = Quaternion.FromToRotation(Vector3.up, aimDir);
                }
            }

            float t = 1f - Mathf.Exp(-positionLerpSpeed * Time.deltaTime);
            saber.Root.position = Vector3.Lerp(saber.Root.position, targetPos, t);
            saber.Root.rotation = Quaternion.Slerp(saber.Root.rotation, targetRot, t);

            saber.IsSlashing = isSlashing;
            saber.Speed = speed;
            saber.Trail.emitting = true;
            saber.Trail.widthMultiplier = isSlashing ? 1.35f : 0.75f;
        }

        private void UpdateMouseDebugSabers()
        {
            SetSaberVisible(_leftSaber, false);
            _leftSaber.HasPrev = false;

#if ENABLE_INPUT_SYSTEM
            if (Mouse.current == null)
            {
                SetSaberVisible(_rightSaber, false);
                return;
            }
            Vector2 mousePx = Mouse.current.position.ReadValue();
            Vector3 vp = targetCamera.ScreenToViewportPoint(new Vector3(mousePx.x, mousePx.y, saberPlaneDistance));
            vp.z = saberPlaneDistance;
            Vector3 worldPos = targetCamera.ViewportToWorldPoint(vp);

            SetSaberVisible(_rightSaber, true);
            float t = 1f - Mathf.Exp(-positionLerpSpeed * Time.deltaTime);
            Vector3 delta = worldPos - _rightSaber.Root.position;
            _rightSaber.Root.position = Vector3.Lerp(_rightSaber.Root.position, worldPos, t);

            float speed = delta.magnitude / Mathf.Max(Time.deltaTime, 0.001f);
            bool mouseHeld = Mouse.current.leftButton.isPressed;
            _rightSaber.IsSlashing = mouseHeld || speed > 1.8f;
            _rightSaber.Speed = speed;
            _rightSaber.Root.rotation = targetCamera.transform.rotation * Quaternion.Euler(14f, 0f, -22f);
            _rightSaber.Trail.emitting = true;
            _rightSaber.Trail.widthMultiplier = _rightSaber.IsSlashing ? 1.35f : 0.75f;
#endif
        }

        private static void SetSaberVisible(SaberHand saber, bool visible)
        {
            if (saber.IsVisible == visible && saber.Root.gameObject.activeSelf == visible) return;
            saber.IsVisible = visible;
            saber.Root.gameObject.SetActive(visible);
        }

        private void CheckSweptCollisions(SaberHand saber)
        {
            if (!saber.IsVisible)
            {
                saber.HasPrev = false;
                return;
            }

            if (projectileSpawner == null) return;

            Vector3 currHilt = saber.Root.position;
            Vector3 currTip = saber.BladeTip.position;

            List<ProjectileEntity> activeList = projectileSpawner.ActiveProjectiles;
            for (int i = activeList.Count - 1; i >= 0; i--)
            {
                ProjectileEntity proj = activeList[i];
                if (proj == null || proj.IsConsumed) continue;

                float hitDist = saberHitRadius + proj.HitRadius;
                float dCurr = DistancePointToSegment(proj.transform.position, currHilt, currTip);
                float dSweep = saber.HasPrev
                    ? DistancePointToSegment(proj.transform.position, saber.PrevTip, currTip)
                    : dCurr;

                if (dCurr <= hitDist || dSweep <= hitDist)
                {
                    proj.OnSaberHit(saber.IsSlashing, currTip - (saber.HasPrev ? saber.PrevTip : currHilt));
                }
            }

            saber.PrevHilt = currHilt;
            saber.PrevTip = currTip;
            saber.HasPrev = true;
        }

        private static float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return Vector3.Distance(p, a);
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            Vector3 closest = a + ab * t;
            return Vector3.Distance(p, closest);
        }
    }
}
