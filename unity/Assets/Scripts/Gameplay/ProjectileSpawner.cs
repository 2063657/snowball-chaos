using System.Collections.Generic;
using UnityEngine;
using SnowballChaos.Motion;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SnowballChaos.Gameplay
{
    /// <summary>
    /// Spawns 3D Snowballs, Christmas Gift Boxes, and Black Coal toward the camera plane.
    /// Supports automatic demo waves, keyboard triggers [1/2/3], and UDP 5006 danmaku events.
    /// </summary>
    public class ProjectileSpawner : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private SnowballChaosGameManager gameManager;
        [SerializeField] private StreamEventUdpReceiver eventReceiver;
        [SerializeField] private Camera targetCamera;

        [Header("Spawn Tuning")]
        [SerializeField] private bool autoSpawnWaves = true;
        [SerializeField] private float spawnIntervalSeconds = 1.65f;
        [SerializeField] private float spawnDistanceZ = 14f;
        [SerializeField] private float impactZOffset = 1.2f;
        [SerializeField] private float projectileSpeed = 6.2f;

        private float _timer;
        public List<ProjectileEntity> ActiveProjectiles { get; } = new List<ProjectileEntity>();

        public void RegisterProjectile(ProjectileEntity entity)
        {
            if (entity != null && !ActiveProjectiles.Contains(entity)) ActiveProjectiles.Add(entity);
        }

        public void UnregisterProjectile(ProjectileEntity entity)
        {
            ActiveProjectiles.Remove(entity);
        }

        private void OnEnable()
        {
            if (eventReceiver == null) eventReceiver = FindAnyObjectByType<StreamEventUdpReceiver>();
            if (eventReceiver != null)
            {
                eventReceiver.OnStreamEvent += HandleStreamEvent;
            }
        }

        private void OnDisable()
        {
            if (eventReceiver != null)
            {
                eventReceiver.OnStreamEvent -= HandleStreamEvent;
            }
        }

        private void Start()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            if (gameManager == null) gameManager = FindAnyObjectByType<SnowballChaosGameManager>();
        }

        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.digit1Key.wasPressedThisFrame) SpawnOne(ProjectileKind.Snowball);
                if (Keyboard.current.digit2Key.wasPressedThisFrame) SpawnOne(ProjectileKind.GiftBox);
                if (Keyboard.current.digit3Key.wasPressedThisFrame) SpawnOne(ProjectileKind.Coal);
            }
#endif

            if (!autoSpawnWaves) return;

            _timer += Time.deltaTime;
            if (_timer >= spawnIntervalSeconds)
            {
                _timer = 0f;
                float roll = Random.value;
                if (roll < 0.48f) SpawnOne(ProjectileKind.GiftBox);
                else if (roll < 0.84f) SpawnOne(ProjectileKind.Snowball);
                else SpawnOne(ProjectileKind.Coal);
            }
        }

        private void HandleStreamEvent(StreamEventPacket evt)
        {
            int count = Mathf.Clamp(evt.count, 1, 8);
            string t = evt.type.ToLowerInvariant();
            if (t == "blizzard")
            {
                for (int i = 0; i < 5; i++) SpawnOne(ProjectileKind.Snowball);
                return;
            }

            ProjectileKind kind = ProjectileKind.Snowball;
            if (t == "gift" || t == "gift_box" || t == "present") kind = ProjectileKind.GiftBox;
            else if (t == "coal") kind = ProjectileKind.Coal;

            for (int i = 0; i < count; i++)
            {
                SpawnOne(kind);
            }
        }

        public void SpawnOne(ProjectileKind kind)
        {
            if (targetCamera == null) return;

            // Aim at upper-mid viewport so targets are reachable by sabers or head dodge
            float targetVpX = Random.Range(0.24f, 0.76f);
            float targetVpY = kind == ProjectileKind.Snowball
                ? Random.Range(0.45f, 0.78f)
                : Random.Range(0.30f, 0.78f);

            float camZ = targetCamera.transform.position.z;
            float targetZ = camZ + impactZOffset;
            float spawnZ = camZ + spawnDistanceZ;

            Vector3 targetPos = targetCamera.ViewportToWorldPoint(new Vector3(targetVpX, targetVpY, impactZOffset));
            Vector3 startPos = targetCamera.ViewportToWorldPoint(new Vector3(
                Mathf.Clamp(targetVpX + Random.Range(-0.12f, 0.12f), 0.1f, 0.9f),
                Mathf.Clamp(targetVpY + Random.Range(-0.08f, 0.14f), 0.15f, 0.9f),
                spawnDistanceZ
            ));
            startPos.z = spawnZ;

            Vector3 dir = (targetPos - startPos).normalized;
            float speed = projectileSpeed * Random.Range(0.9f, 1.15f);

            GameObject go = BuildProjectileVisual(kind);
            ProjectileEntity entity = go.AddComponent<ProjectileEntity>();
            float radius = kind == ProjectileKind.GiftBox ? 0.42f : 0.34f;
            entity.Initialize(kind, startPos, dir * speed, radius, targetZ, gameManager, this, targetCamera);
        }

        private static GameObject BuildProjectileVisual(ProjectileKind kind)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            if (kind == ProjectileKind.Snowball)
            {
                GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ball.name = "Snowball";
                Destroy(ball.GetComponent<Collider>());
                ball.transform.localScale = Vector3.one * 0.52f;
                Material m = new Material(lit);
                SetMatColor(m, new Color(0.92f, 0.97f, 1f), new Color(0.25f, 0.55f, 0.85f));
                ball.GetComponent<Renderer>().material = m;
                return ball;
            }

            if (kind == ProjectileKind.GiftBox)
            {
                GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.name = "ChristmasGiftBox";
                Destroy(box.GetComponent<Collider>());
                box.transform.localScale = Vector3.one * 0.58f;
                Material redMat = new Material(lit);
                SetMatColor(redMat, new Color(0.88f, 0.12f, 0.16f), new Color(0.35f, 0.03f, 0.04f));
                box.GetComponent<Renderer>().material = redMat;

                Material goldMat = new Material(lit);
                SetMatColor(goldMat, new Color(1f, 0.82f, 0.18f), new Color(0.45f, 0.32f, 0.02f));

                GameObject ribbonA = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(ribbonA.GetComponent<Collider>());
                ribbonA.transform.SetParent(box.transform, false);
                ribbonA.transform.localScale = new Vector3(1.06f, 1.06f, 0.22f);
                ribbonA.GetComponent<Renderer>().material = goldMat;

                GameObject ribbonB = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(ribbonB.GetComponent<Collider>());
                ribbonB.transform.SetParent(box.transform, false);
                ribbonB.transform.localScale = new Vector3(0.22f, 1.06f, 1.06f);
                ribbonB.GetComponent<Renderer>().material = goldMat;
                return box;
            }

            // Coal
            GameObject coal = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            coal.name = "BlackCoal";
            Destroy(coal.GetComponent<Collider>());
            coal.transform.localScale = new Vector3(0.54f, 0.44f, 0.50f);
            Material coalMat = new Material(lit);
            SetMatColor(coalMat, new Color(0.11f, 0.11f, 0.13f), new Color(0.12f, 0.03f, 0.01f));
            coal.GetComponent<Renderer>().material = coalMat;
            return coal;
        }

        private static void SetMatColor(Material m, Color baseColor, Color emissionColor)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            else m.color = baseColor;

            if (m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emissionColor);
            }
        }
    }
}
