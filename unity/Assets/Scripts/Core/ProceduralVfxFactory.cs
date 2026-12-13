using UnityEngine;
using UnityEngine.Rendering;

namespace SnowballChaos.Core
{
    /// <summary>
    /// Generates and caches procedural textures, sprites, and URP HDR/transparent materials
    /// so lightsabers, particles, snowballs, and frost borders look crisp and glowing with zero external assets.
    /// </summary>
    public static class ProceduralVfxFactory
    {
        private static Texture2D _softGlowTex;
        private static Texture2D _candyStripeTex;
        private static Texture2D _snowNoiseTex;
        private static Sprite _frostVignetteSprite;
        private static Sprite _roundedPillSprite;

        public static Texture2D GetSoftGlowTexture()
        {
            if (_softGlowTex != null) return _softGlowTex;

            const int size = 64;
            _softGlowTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "SoftRadialGlow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float half = (size - 1) * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    // Smooth core + soft falloff
                    a = a * a * (3f - 2f * a);
                    float core = Mathf.Pow(a, 2.2f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, core);
                }
            }
            _softGlowTex.SetPixels(pixels);
            _softGlowTex.Apply();
            return _softGlowTex;
        }

        public static Texture2D GetCandyCaneStripeTexture()
        {
            if (_candyStripeTex != null) return _candyStripeTex;

            const int w = 128;
            const int h = 256;
            _candyStripeTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "CandyCaneSpiral",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            Color crimson = new Color(0.96f, 0.08f, 0.16f, 1f);
            Color pearl = new Color(0.99f, 0.98f, 1.0f, 1f);
            Color goldPin = new Color(1.0f, 0.84f, 0.25f, 1f);

            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    // Diagonal barber-pole spiral phase
                    float phase = Mathf.Repeat(u * 2f + v * 5f, 1f);
                    Color c;
                    if (phase < 0.44f)
                    {
                        float edge = Mathf.SmoothStep(0f, 0.04f, phase) * Mathf.SmoothStep(0.44f, 0.40f, phase);
                        c = Color.Lerp(goldPin, crimson, edge);
                    }
                    else if (phase < 0.50f || phase > 0.94f)
                    {
                        c = goldPin;
                    }
                    else
                    {
                        c = pearl;
                    }
                    pixels[y * w + x] = c;
                }
            }
            _candyStripeTex.SetPixels(pixels);
            _candyStripeTex.Apply();
            return _candyStripeTex;
        }

        public static Texture2D GetSnowballTexture()
        {
            if (_snowNoiseTex != null) return _snowNoiseTex;

            const int size = 128;
            _snowNoiseTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "SnowCrystalTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float n1 = Mathf.PerlinNoise(x * 0.09f + 3.1f, y * 0.09f + 7.4f);
                    float n2 = Mathf.PerlinNoise(x * 0.24f + 11.2f, y * 0.24f + 1.9f);
                    float n = 0.65f * n1 + 0.35f * n2;
                    Color icy = Color.Lerp(new Color(0.72f, 0.90f, 1f, 1f), Color.white, n);
                    pixels[y * size + x] = icy;
                }
            }
            _snowNoiseTex.SetPixels(pixels);
            _snowNoiseTex.Apply();
            return _snowNoiseTex;
        }

        public static Sprite GetFrostVignetteSprite()
        {
            if (_frostVignetteSprite != null) return _frostVignetteSprite;

            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "FrostCrystalVignette",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f; // -1..1
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f; // -1..1
                    // Rectangular + radial edge distance so all 4 screen borders freeze thickly
                    float edgeDist = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                    float radial = Mathf.Sqrt(nx * nx + ny * ny) * 0.78f;
                    float d = Mathf.Max(edgeDist, radial);

                    // Jagged crystalline frost noise along the inward freeze front
                    float angle = Mathf.Atan2(ny, nx);
                    float crystalSpikes = Mathf.PerlinNoise(angle * 4.5f + 10f, d * 6f) * 0.24f
                                        + Mathf.PerlinNoise(nx * 9f + 3f, ny * 9f + 5f) * 0.16f;

                    float frostMask = Mathf.SmoothStep(0.42f, 0.96f, d + crystalSpikes - 0.12f);
                    float sparkle = Mathf.PerlinNoise(x * 0.35f, y * 0.35f);
                    Color col = Color.Lerp(
                        new Color(0.45f, 0.84f, 1.0f, frostMask * 0.92f),
                        new Color(0.92f, 0.99f, 1.0f, frostMask),
                        sparkle * 0.7f
                    );
                    pixels[y * size + x] = col;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            _frostVignetteSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _frostVignetteSprite;
        }

        public static Sprite GetRoundedPillSprite()
        {
            if (_roundedPillSprite != null) return _roundedPillSprite;

            const int w = 128;
            const int h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "RoundedPill",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float r = h * 0.46f;
            var pixels = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float cx = Mathf.Clamp(x, r, w - 1 - r);
                    float cy = h * 0.5f;
                    float dist = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
                    float alpha = Mathf.Clamp01(r - dist + 1.0f);
                    // Subtle top border highlight
                    bool border = dist >= (r - 2.2f) && dist <= r;
                    Color c = border ? new Color(1f, 1f, 1f, alpha * 0.95f) : new Color(0.85f, 0.92f, 1f, alpha * 0.88f);
                    pixels[y * w + x] = c;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            _roundedPillSprite = Sprite.Create(
                tex,
                new Rect(0, 0, w, h),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                new Vector4(28, 20, 28, 20)
            );
            return _roundedPillSprite;
        }

        public static Material CreateLitMaterial(
            Color baseColor,
            Color hdrEmission,
            float smoothness = 0.65f,
            float metallic = 0.1f,
            Texture2D albedoTex = null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(s);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            else mat.color = baseColor;

            if (albedoTex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedoTex);
                mat.mainTexture = albedoTex;
            }

            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);

            if (hdrEmission.maxColorComponent > 0.005f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", hdrEmission);
            }
            return mat;
        }

        public static Material CreateGlowParticleMaterial(Color hdrTint, bool additive = true)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Sprites/Default");
            var mat = new Material(s);
            Texture2D tex = GetSoftGlowTexture();

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", hdrTint);
            else mat.color = hdrTint;

            // Explicit transparent / additive blend state so particles never render as opaque squares
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", additive ? (int)BlendMode.One : (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }
    }
}
