using UnityEngine;
using SnowballChaos.Core;

namespace SnowballChaos.Gameplay
{
    public enum ProjectileKind
    {
        Snowball,
        GiftBox,
        Coal
    }

    /// <summary>
    /// Flying 3D projectile (Snowball, Christmas Gift Box, Black Coal) moving toward the camera plane,
    /// with soft HDR bokeh burst explosions on impact/slash.
    /// </summary>
    public class ProjectileEntity : MonoBehaviour
    {
        public ProjectileKind Kind { get; private set; }
        public float HitRadius { get; private set; } = 0.36f;
        public bool IsConsumed { get; private set; }

        private Vector3 _velocity;
        private Vector3 _spinAxis;
        private float _spinSpeed;
        private float _impactZThreshold;
        private SnowballChaosGameManager _gameManager;
        private ProjectileSpawner _spawner;
        private Camera _targetCamera;

        public void Initialize(
            ProjectileKind kind,
            Vector3 startPos,
            Vector3 velocity,
            float hitRadius,
            float impactZThreshold,
            SnowballChaosGameManager gameManager,
            ProjectileSpawner spawner,
            Camera targetCamera)
        {
            Kind = kind;
            transform.position = startPos;
            _velocity = velocity;
            HitRadius = hitRadius;
            _impactZThreshold = impactZThreshold;
            _gameManager = gameManager;
            _spawner = spawner;
            _targetCamera = targetCamera;
            _spinAxis = Random.onUnitSphere;
            _spinSpeed = Random.Range(95f, 235f);
            IsConsumed = false;
            _spawner?.RegisterProjectile(this);
        }

        private void OnDisable()
        {
            _spawner?.UnregisterProjectile(this);
        }

        private void Update()
        {
            if (IsConsumed) return;

            transform.position += _velocity * Time.deltaTime;
            transform.Rotate(_spinAxis, _spinSpeed * Time.deltaTime, Space.World);

            if (transform.position.z <= _impactZThreshold)
            {
                HandleReachedCameraPlane();
            }
        }

        public void OnSaberHit(bool strongSlash, Vector3 slashDir)
        {
            if (IsConsumed) return;

            switch (Kind)
            {
                case ProjectileKind.GiftBox:
                    IsConsumed = true;
                    _gameManager?.NotifyGiftSlashed(transform.position, strongSlash);
                    SpawnHdrBurstParticles(
                        new Color(1f, 0.92f, 0.35f, 1f),
                        new Color(1f, 0.25f, 0.35f, 1f),
                        hdrTint: new Color(2.4f, 1.7f, 0.7f, 1f),
                        count: 42
                    );
                    Destroy(gameObject);
                    break;

                case ProjectileKind.Coal:
                    IsConsumed = true;
                    _gameManager?.NotifyCoalSlashed(transform.position);
                    SpawnHdrBurstParticles(
                        new Color(1f, 0.38f, 0.08f, 1f),
                        new Color(0.3f, 0.25f, 0.25f, 0.9f),
                        hdrTint: new Color(2.5f, 0.8f, 0.2f, 1f),
                        count: 34
                    );
                    Destroy(gameObject);
                    break;

                case ProjectileKind.Snowball:
                    if (strongSlash)
                    {
                        IsConsumed = true;
                        _gameManager?.NotifySnowballParried(transform.position);
                        SpawnHdrBurstParticles(
                            Color.white,
                            new Color(0.50f, 0.90f, 1f, 1f),
                            hdrTint: new Color(1.5f, 2.1f, 2.8f, 1f),
                            count: 38
                        );
                        Destroy(gameObject);
                    }
                    break;
            }
        }

        private void HandleReachedCameraPlane()
        {
            IsConsumed = true;

            if (Kind == ProjectileKind.Snowball && _gameManager != null && _targetCamera != null)
            {
                Vector3 vp = _targetCamera.WorldToViewportPoint(transform.position);
                bool hitPlayer = _gameManager.CheckSnowballHitPlayer(new Vector2(vp.x, vp.y));
                if (hitPlayer)
                {
                    SpawnHdrBurstParticles(
                        Color.white,
                        new Color(0.45f, 0.88f, 1f, 1f),
                        hdrTint: new Color(1.4f, 2.0f, 2.6f, 1f),
                        count: 48
                    );
                }
            }

            Destroy(gameObject);
        }

        private void SpawnHdrBurstParticles(Color colA, Color colB, Color hdrTint, int count)
        {
            GameObject fx = new GameObject($"{Kind}_HdrBurst");
            fx.transform.position = transform.position;

            ParticleSystem ps = fx.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.75f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 7.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);
            main.gravityModifier = 0.75f;
            main.loop = false;

            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.14f;

            var sizeOverLife = ps.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.material = ProceduralVfxFactory.CreateGlowParticleMaterial(hdrTint, additive: true);

            // Brief flash point light for impact punch
            Light flash = fx.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = colA;
            flash.range = 4.5f;
            flash.intensity = 3.5f;

            Destroy(flash, 0.12f);
            Destroy(fx, 1.4f);
        }
    }
}
