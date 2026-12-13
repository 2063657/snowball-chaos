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
    /// Spawns sculpted 3D Frost Snowballs (with snow-mist trail & ice crystals),
    /// Bowed Christmas Gift Boxes (in festive palettes + fairy sparkles),
    /// and Smoldering Volcanic Black Coal (with glowing ember cracks).
    /// </summary>
    public class ProjectileSpawner : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private SnowballChaosGameManager gameManager;
        [SerializeField] private StreamEventUdpReceiver eventReceiver;
        [SerializeField] private Camera targetCamera;

        [Header("Spawn Tuning")]
        [SerializeField] private bool autoSpawnWaves = true;
        [SerializeField] private float spawnIntervalSeconds = 1.75f;
        [SerializeField] private float spawnDistanceZ = 14f;
        [SerializeField] private float impactZOffset = 1.2f;
        [SerializeField] private float projectileSpeed = 6.0f;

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
            gameManager?.NotifyStreamEventBanner(evt.sender, t, count, evt.platform);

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
            float radius = kind == ProjectileKind.GiftBox ? 0.44f : 0.36f;
            entity.Initialize(kind, startPos, dir * speed, radius, targetZ, gameManager, this, targetCamera);
        }

        private static GameObject BuildProjectileVisual(ProjectileKind kind)
        {
            if (kind == ProjectileKind.Snowball)
            {
                return BuildFrostSnowball();
            }
            if (kind == ProjectileKind.GiftBox)
            {
                return BuildFestiveGiftBox();
            }
            return BuildSmolderingCoal();
        }

        private static GameObject BuildFrostSnowball()
        {
            GameObject root = new GameObject("FrostSnowball");
            Texture2D snowTex = ProceduralVfxFactory.GetSnowballTexture();
            Material snowMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(0.94f, 0.98f, 1f),
                new Color(0.28f, 0.68f, 1.15f), // Soft HDR ice-blue glow
                smoothness: 0.40f,
                metallic: 0.05f,
                albedoTex: snowTex
            );

            // Multi-lump hand-packed snowball silhouette (organic bumpy snowpack, not a plastic cue ball)
            Vector3[] offsets =
            {
                Vector3.zero,
                new Vector3(0.08f, 0.05f, -0.04f),
                new Vector3(-0.07f, -0.06f, 0.05f),
                new Vector3(0.03f, -0.08f, -0.06f)
            };
            Vector3[] scales =
            {
                new Vector3(0.54f, 0.50f, 0.52f),
                new Vector3(0.42f, 0.40f, 0.44f),
                new Vector3(0.41f, 0.44f, 0.39f),
                new Vector3(0.38f, 0.37f, 0.42f)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                GameObject lump = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(lump.GetComponent<Collider>());
                lump.transform.SetParent(root.transform, false);
                lump.transform.localPosition = offsets[i];
                lump.transform.localScale = scales[i];
                lump.transform.localRotation = Random.rotation;
                lump.GetComponent<Renderer>().material = snowMat;
            }

            // Embedded sparkling ice crystal shards sticking out slightly
            Material iceShardMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(0.75f, 0.95f, 1f),
                new Color(0.55f, 1.35f, 2.1f),
                smoothness: 0.95f,
                metallic: 0.1f
            );
            for (int i = 0; i < 4; i++)
            {
                GameObject shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(shard.GetComponent<Collider>());
                shard.transform.SetParent(root.transform, false);
                shard.transform.localPosition = Random.onUnitSphere * 0.22f;
                shard.transform.localRotation = Random.rotation;
                shard.transform.localScale = new Vector3(0.07f, 0.16f, 0.07f);
                shard.GetComponent<Renderer>().material = iceShardMat;
            }

            // Billowing frosty snow-mist & ice-dust particle trail
            AttachFlightTrailParticles(
                root.transform,
                new Color(0.85f, 0.96f, 1f, 0.9f),
                new Color(0.45f, 0.85f, 1f, 0.7f),
                hdrTint: new Color(1.1f, 1.5f, 2.0f, 0.9f),
                rate: 38f,
                minSize: 0.08f,
                maxSize: 0.22f
            );

            return root;
        }

        private static GameObject BuildFestiveGiftBox()
        {
            // Randomize between 3 classic Christmas palettes
            int palette = Random.Range(0, 3);
            Color wrapBase, wrapEmit, ribBase, ribEmit;
            if (palette == 0)
            {
                // Santa Crimson + Gold
                wrapBase = new Color(0.88f, 0.10f, 0.15f);
                wrapEmit = new Color(0.35f, 0.02f, 0.04f);
                ribBase = new Color(1.0f, 0.84f, 0.20f);
                ribEmit = new Color(0.85f, 0.62f, 0.08f);
            }
            else if (palette == 1)
            {
                // Emerald Pine + Gold
                wrapBase = new Color(0.08f, 0.56f, 0.26f);
                wrapEmit = new Color(0.02f, 0.22f, 0.08f);
                ribBase = new Color(1.0f, 0.82f, 0.18f);
                ribEmit = new Color(0.95f, 0.65f, 0.10f);
            }
            else
            {
                // Royal Winter Sapphire + Silver-Cyan
                wrapBase = new Color(0.12f, 0.32f, 0.86f);
                wrapEmit = new Color(0.04f, 0.12f, 0.42f);
                ribBase = new Color(0.95f, 0.98f, 1.0f);
                ribEmit = new Color(0.65f, 0.90f, 1.35f);
            }

            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "ChristmasGiftBox";
            Destroy(box.GetComponent<Collider>());
            box.transform.localScale = Vector3.one * 0.58f;
            Material boxMat = ProceduralVfxFactory.CreateLitMaterial(wrapBase, wrapEmit, smoothness: 0.68f, metallic: 0.15f);
            Material ribMat = ProceduralVfxFactory.CreateLitMaterial(ribBase, ribEmit, smoothness: 0.90f, metallic: 0.75f);
            box.GetComponent<Renderer>().material = boxMat;

            // Slight overhanging Lid for realistic gift box silhouette
            GameObject lid = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(lid.GetComponent<Collider>());
            lid.transform.SetParent(box.transform, false);
            lid.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            lid.transform.localScale = new Vector3(1.06f, 0.22f, 1.06f);
            lid.GetComponent<Renderer>().material = boxMat;

            // Crossed Metallic Ribbons
            GameObject ribbonA = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(ribbonA.GetComponent<Collider>());
            ribbonA.transform.SetParent(box.transform, false);
            ribbonA.transform.localScale = new Vector3(1.09f, 1.09f, 0.20f);
            ribbonA.GetComponent<Renderer>().material = ribMat;

            GameObject ribbonB = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(ribbonB.GetComponent<Collider>());
            ribbonB.transform.SetParent(box.transform, false);
            ribbonB.transform.localScale = new Vector3(0.20f, 1.09f, 1.09f);
            ribbonB.GetComponent<Renderer>().material = ribMat;

            // 4-Loop 3D Festive Bowknot on Top
            for (int i = 0; i < 4; i++)
            {
                GameObject loop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(loop.GetComponent<Collider>());
                loop.transform.SetParent(box.transform, false);
                float ang = i * 90f + 45f;
                Quaternion rot = Quaternion.Euler(0f, ang, 28f);
                loop.transform.localRotation = rot;
                loop.transform.localPosition = new Vector3(0f, 0.62f, 0f) + (Quaternion.Euler(0f, ang, 0f) * new Vector3(0.18f, 0f, 0f));
                loop.transform.localScale = new Vector3(0.32f, 0.12f, 0.16f);
                loop.GetComponent<Renderer>().material = ribMat;
            }

            AttachFlightTrailParticles(
                box.transform,
                new Color(1f, 0.90f, 0.40f, 0.85f),
                Color.white,
                hdrTint: new Color(1.8f, 1.4f, 0.5f, 0.85f),
                rate: 18f,
                minSize: 0.05f,
                maxSize: 0.12f
            );

            return box;
        }

        private static GameObject BuildSmolderingCoal()
        {
            GameObject root = new GameObject("SmolderingBlackCoal");
            Material rockMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(0.09f, 0.09f, 0.11f),
                new Color(0.08f, 0.02f, 0.005f),
                smoothness: 0.22f,
                metallic: 0.05f
            );
            Material emberMat = ProceduralVfxFactory.CreateLitMaterial(
                new Color(1.0f, 0.35f, 0.05f),
                new Color(2.8f, 0.75f, 0.08f), // Molten HDR ember core
                smoothness: 0.8f
            );

            // Inner molten ember core peeking between dark coal chunks
            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(core.GetComponent<Collider>());
            core.transform.SetParent(root.transform, false);
            core.transform.localScale = Vector3.one * 0.39f;
            core.GetComponent<Renderer>().material = emberMat;

            // Jagged irregular volcanic coal chunks
            Vector3[] chunkPos =
            {
                new Vector3(0.07f, 0.05f, 0.04f),
                new Vector3(-0.08f, 0.04f, -0.05f),
                new Vector3(0.03f, -0.08f, -0.06f),
                new Vector3(-0.05f, -0.05f, 0.08f)
            };
            for (int i = 0; i < chunkPos.Length; i++)
            {
                GameObject chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(chunk.GetComponent<Collider>());
                chunk.transform.SetParent(root.transform, false);
                chunk.transform.localPosition = chunkPos[i];
                chunk.transform.localRotation = Quaternion.Euler(i * 37f + 15f, i * 63f, i * 29f);
                chunk.transform.localScale = new Vector3(0.34f, 0.28f, 0.32f);
                chunk.GetComponent<Renderer>().material = rockMat;
            }

            AttachFlightTrailParticles(
                root.transform,
                new Color(1.0f, 0.42f, 0.08f, 0.9f),
                new Color(0.35f, 0.30f, 0.30f, 0.7f),
                hdrTint: new Color(2.2f, 0.85f, 0.2f, 0.9f),
                rate: 24f,
                minSize: 0.05f,
                maxSize: 0.14f
            );

            return root;
        }

        private static void AttachFlightTrailParticles(
            Transform parent,
            Color colA,
            Color colB,
            Color hdrTint,
            float rate,
            float minSize,
            float maxSize)
        {
            GameObject trailObj = new GameObject("FlightTrailParticles");
            trailObj.transform.SetParent(parent, false);

            ParticleSystem ps = trailObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.75f);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.16f;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.material = ProceduralVfxFactory.CreateGlowParticleMaterial(hdrTint, additive: true);
        }
    }
}
