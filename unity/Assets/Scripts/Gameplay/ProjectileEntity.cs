using System.Collections.Generic;
using UnityEngine;

namespace SnowballChaos.Gameplay
{
    public enum ProjectileKind
    {
        Snowball,
        GiftBox,
        Coal
    }

    /// <summary>
    /// Flying 3D projectile (Snowball, Christmas Gift Box, Black Coal) moving toward the camera plane.
    /// </summary>
    public class ProjectileEntity : MonoBehaviour
    {
        public ProjectileKind Kind { get; private set; }
        public float HitRadius { get; private set; } = 0.35f;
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
            _spinSpeed = Random.Range(90f, 240f);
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
                    SpawnBurstParticles(new Color(1f, 0.25f, 0.2f), new Color(1f, 0.85f, 0.2f), 26);
                    Destroy(gameObject);
                    break;

                case ProjectileKind.Coal:
                    IsConsumed = true;
                    _gameManager?.NotifyCoalSlashed(transform.position);
                    SpawnBurstParticles(new Color(0.18f, 0.18f, 0.2f), new Color(0.45f, 0.25f, 0.15f), 20);
                    Destroy(gameObject);
                    break;

                case ProjectileKind.Snowball:
                    // Fast slash can parry a snowball; slow touch still deflects/scatters lightly
                    if (strongSlash)
                    {
                        IsConsumed = true;
                        _gameManager?.NotifySnowballParried(transform.position);
                        SpawnBurstParticles(Color.white, new Color(0.65f, 0.9f, 1f), 22);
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
                    SpawnBurstParticles(Color.white, new Color(0.55f, 0.85f, 1f), 32);
                }
            }

            Destroy(gameObject);
        }

        private void SpawnBurstParticles(Color colA, Color colB, int count)
        {
            GameObject fx = new GameObject($"{Kind}_Burst");
            fx.transform.position = transform.position;

            ParticleSystem ps = fx.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 6.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);
            main.gravityModifier = 0.8f;
            main.loop = false;

            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.15f;

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            psr.material = new Material(s);

            Destroy(fx, 1.5f);
        }
    }
}
