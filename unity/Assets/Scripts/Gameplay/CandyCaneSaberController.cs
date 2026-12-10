using System.Collections.Generic;
using UnityEngine;
using SnowballChaos.Motion;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Drives left and right Candy Cane Lightsabers from MotionUdpReceiver wrist/elbow landmarks,
    /// with swept collision checks against flying projectiles and mouse fallback when UDP is offline.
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
        [SerializeField] private float saberLength = 0.95f;
        [SerializeField] private float saberHitRadius = 0.24f;
        [SerializeField] private bool useMouseFallbackWhenOffline = true;

        private SaberHand _leftSaber;
        private SaberHand _rightSaber;

        private class SaberHand
        {
            public string Name;
            public Transform Root;
            public Transform BladeTip;
            public TrailRenderer Trail;
            public Renderer[] StripeRenderers;
            public Color AccentColor;
            public Vector3 PrevHilt;
            public Vector3 PrevTip;
            public bool HasPrev;
            public bool IsVisible;
            public bool IsSlashing;
            public float Speed;
        }

        private void Start()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (motionReceiver == null) motionReceiver = FindAnyObjectByType<MotionUdpReceiver>();
            if (projectileSpawner == null) projectileSpawner = FindAnyObjectByType<ProjectileSpawner>();

            _leftSaber = CreateProceduralSaber("LeftCandyCaneSaber", new Color(1f, 0.22f, 0.28f));
            _rightSaber = CreateProceduralSaber("RightCandyCaneSaber", new Color(0.2f, 0.95f, 0.45f));
        }

        private SaberHand CreateProceduralSaber(string objName, Color glowColor)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(transform, false);

            // Hilt
            GameObject hilt = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hilt.name = "Hilt";
            Destroy(hilt.GetComponent<Collider>());
            hilt.transform.SetParent(root.transform, false);
            hilt.transform.localScale = new Vector3(0.055f, 0.11f, 0.055f);
            hilt.transform.localPosition = new Vector3(0f, 0f, 0f);
            SetUnlitOrLitColor(hilt.GetComponent<Renderer>(), new Color(0.15f, 0.16f, 0.2f), Color.black);

            // Candy-cane striped glowing blade segments
            int segments = 6;
            float segLen = saberLength / segments;
            var renderers = new Renderer[segments];
            for (int i = 0; i < segments; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                seg.name = $"BladeSeg_{i}";
                Destroy(seg.GetComponent<Collider>());
                seg.transform.SetParent(root.transform, false);
                seg.transform.localScale = new Vector3(0.042f, segLen * 0.5f, 0.042f);
                seg.transform.localPosition = new Vector3(0f, 0.11f + (i + 0.5f) * segLen, 0f);

                bool isRed = (i % 2 == 0);
                Color baseCol = isRed ? new Color(0.95f, 0.12f, 0.18f) : new Color(0.98f, 0.98f, 1f);
                Color emCol = isRed ? glowColor * 2.2f : Color.white * 1.1f;
                Renderer r = seg.GetComponent<Renderer>();
                SetUnlitOrLitColor(r, baseCol, emCol);
                renderers[i] = r;
            }

            // Curved Candy Cane Hook at the tip
            GameObject tipObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tipObj.name = "BladeTip";
            Destroy(tipObj.GetComponent<Collider>());
            tipObj.transform.SetParent(root.transform, false);
            tipObj.transform.localScale = Vector3.one * 0.075f;
            tipObj.transform.localPosition = new Vector3(0f, 0.11f + saberLength, 0f);
            SetUnlitOrLitColor(tipObj.GetComponent<Renderer>(), Color.white, glowColor * 2.5f);

            // Trail Renderer attached to tip
            TrailRenderer trail = tipObj.AddComponent<TrailRenderer>();
            trail.time = 0.16f;
            trail.startWidth = 0.14f;
            trail.endWidth = 0.01f;
            trail.minVertexDistance = 0.02f;
            Shader trailShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            Material trailMat = new Material(trailShader);
            trailMat.color = glowColor;
            trail.material = trailMat;

            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(glowColor, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) }
            );
            trail.colorGradient = grad;

            return new SaberHand
            {
                Name = objName,
                Root = root.transform,
                BladeTip = tipObj.transform,
                Trail = trail,
                StripeRenderers = renderers,
                AccentColor = glowColor
            };
        }

        private static void SetUnlitOrLitColor(Renderer r, Color baseCol, Color emissionCol)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(s);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseCol);
            else mat.color = baseCol;

            if (emissionCol.maxColorComponent > 0.01f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionCol);
            }
            r.material = mat;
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

            CheckSweptCollisions(_leftSaber);
            CheckSweptCollisions(_rightSaber);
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
                    // Aim blade along forearm direction with slight forward tilt toward incoming snowballs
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
            saber.Trail.startWidth = isSlashing ? 0.22f : 0.10f;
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
            _rightSaber.IsSlashing = mouseHeld || speed > 2.0f;
            _rightSaber.Speed = speed;
            _rightSaber.Root.rotation = targetCamera.transform.rotation * Quaternion.Euler(15f, 0f, -25f);
            _rightSaber.Trail.emitting = true;
            _rightSaber.Trail.startWidth = _rightSaber.IsSlashing ? 0.22f : 0.10f;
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

            Vector3 currHilt = saber.Root.position;
            Vector3 currTip = saber.BladeTip.position;

            if (projectileSpawner == null) return;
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
