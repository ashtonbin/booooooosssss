using UnityEngine;

namespace Redline
{
    /// <summary>Shared player and traffic renderer. Local +Y is the nose.</summary>
    public sealed class ChargerVisual : MonoBehaviour
    {
        const float BodyWidth = 2.18f;
        const float BodyLength = 5.16f;
        public SpriteRenderer Body { get; private set; }
        public bool UsesDetailedTexture { get; private set; }
        public RectInt AlphaCrop { get; private set; }
        public float SteerAmount { get; private set; }
        SpriteRenderer brakeLenses;
        internal SpriteRenderer BrakeLenses => brakeLenses;
        MaterialPropertyBlock lampTint;
        static readonly int TintId = Shader.PropertyToID("_Color");
        float brakeTarget, brakeIntensity;
        Transform chassis;
        Texture2D bodyTexture, lampTexture;
        Sprite bodySprite, lampSprite;
        Material spriteMaterial;
        bool ownsBodyTexture;
        VehicleSpec vehicle;
        static readonly System.Collections.Generic.Dictionary<Texture2D, RectInt> crops = new();

        public static ChargerVisual Create(Transform parent, VehicleSpec spec = null)
        {
            var go = new GameObject("Gloss black and pink Charger widebody");
            go.transform.SetParent(parent, false);
            var visual = go.AddComponent<ChargerVisual>();
            visual.Build(spec);
            return visual;
        }

        void Build(VehicleSpec spec)
        {
            chassis = new GameObject("Charger chassis").transform;
            chassis.SetParent(transform, false);
            var template = Resources.Load<Material>("RedlineSprite");
            if (template) spriteMaterial = new Material(template);
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (shader) spriteMaterial = new Material(shader);
            }
            Body = MakeRenderer("Body", null, 10);
            Body.transform.localPosition = new Vector3(0, 0, -.10f);
            brakeLenses = MakeRenderer("Fitted brake lenses", null, 11);
            SetVehicle(spec);
        }

        // Keep renderer instances and their night materials intact when switching models.
        public void SetVehicle(VehicleSpec spec)
        {
            if (vehicle == spec && bodySprite) return;
            if (bodySprite) Destroy(bodySprite);
            if (ownsBodyTexture && bodyTexture) Destroy(bodyTexture);
            ownsBodyTexture = false;
            vehicle = spec;
            string key = spec?.Key ?? "ChargerBlackPink";
            name = spec?.Name ?? "Charger widebody";
            chassis.name = name + " chassis";
            bodyTexture = Resources.Load<Texture2D>(key);
            UsesDetailedTexture = bodyTexture != null;
            if (!bodyTexture)
            {
                Debug.LogWarning($"Missing vehicle texture {key}.png");
                bodyTexture = MakeLoadingSilhouette();
                ownsBodyTexture = true;
            }
            bodyTexture.filterMode = FilterMode.Trilinear;
            bodyTexture.wrapMode = TextureWrapMode.Clamp;
            bodyTexture.anisoLevel = 4;
            AlphaCrop = FindAlphaBounds(bodyTexture, !ownsBodyTexture);
            var crop = new Rect(AlphaCrop.x, AlphaCrop.y, AlphaCrop.width, AlphaCrop.height);
            float length = spec?.Length ?? BodyLength;
            float width = spec?.Width ?? BodyWidth;
            float pixelsPerMetre = AlphaCrop.height / length;
            bodySprite = Sprite.Create(bodyTexture, crop, new Vector2(.5f, .5f), pixelsPerMetre, 0, SpriteMeshType.FullRect);
            bodySprite.name = name;
            Body.sprite = bodySprite;
            float sourceWidth = AlphaCrop.width / pixelsPerMetre;
            Body.transform.localScale = new Vector3(width / sourceWidth, 1, 1);
            FitBrakeLenses(spec);
        }

        internal static RectInt FindAlphaBounds(Texture2D texture, bool cache = true)
        {
            if (crops.TryGetValue(texture, out var cached)) return cached;
            // Read the imported RGBA bank in place. Retain conversion for other formats.
            int width = texture.width, height = texture.height;
            bool direct = texture.format == TextureFormat.RGBA32;
            var raw = direct ? texture.GetPixelData<Color32>(0) : default;
            var converted = direct ? null : texture.GetPixels32();
            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                if ((direct ? raw[i] : converted[i]).a <= 18) continue;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
            if (maxX < minX || maxY < minY) return new RectInt(0, 0, texture.width, texture.height);
            int padding = Mathf.Max(2, Mathf.RoundToInt(texture.height * .0015f));
            minX = Mathf.Max(0, minX - padding); minY = Mathf.Max(0, minY - padding);
            maxX = Mathf.Min(texture.width - 1, maxX + padding);
            maxY = Mathf.Min(texture.height - 1, maxY + padding);
            var bounds = new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            if (cache) crops[texture] = bounds;
            return bounds;
        }

        SpriteRenderer MakeRenderer(string title, Sprite sprite, int order)
        {
            var child = new GameObject(title);
            child.transform.SetParent(chassis, false);
            var renderer = child.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingOrder = order;
            if (spriteMaterial) renderer.sharedMaterial = spriteMaterial;
            return renderer;
        }

        public void SetBrake(float amount) => brakeTarget = Mathf.Clamp01(amount);

        void LateUpdate()
        {
            if (brakeIntensity == brakeTarget || !lampSprite) return;
            brakeIntensity = Mathf.MoveTowards(brakeIntensity, brakeTarget,
                Time.deltaTime * (brakeTarget > brakeIntensity ? 24f : 13f));
            brakeLenses.enabled = brakeIntensity > 0;
            // Keep the night material shared with the other lenses. Alpha belongs to this car.
            lampTint.SetColor(TintId, new Color(1, 1, 1, Mathf.Sqrt(brakeIntensity)));
            brakeLenses.SetPropertyBlock(lampTint);
        }

        public void SetSteer(float input)
        {
            // Wheels are painted into the high-resolution body, without floating overlays.
            SteerAmount = Mathf.Clamp(input, -1, 1);
        }

        public Transform Chassis => chassis;

        public void SetSuspension(float roll, float pitch)
        {
            chassis.localRotation = Quaternion.Euler(pitch, roll, 0);
            chassis.localPosition = new Vector3(-roll * .0105f, -pitch * .010f, 0);
        }

        // Half outlines measured on the alpha-cropped sprites: distance from the
        // centreline in body widths, distance forward from the tail in body lengths.
        static readonly Vector2[] LexusBar = {
            new(0, .0446f), new(.088f, .0448f), new(.163f, .0463f), new(.217f, .0445f),
            new(.250f, .0457f), new(.291f, .0503f), new(.318f, .0548f), new(.331f, .0586f),
            new(.345f, .0656f), new(.350f, .0688f)
        };
        static readonly Vector2[] AmgLoop = {
            new(.262f, .070f), new(.295f, .075f), new(.334f, .082f), new(.354f, .087f),
            new(.367f, .095f), new(.373f, .104f), new(.373f, .112f), new(.367f, .109f),
            new(.354f, .100f), new(.334f, .094f), new(.301f, .085f), new(.281f, .079f),
            new(.262f, .070f)
        };
        static readonly Vector2[] ViperArc = {
            new(.219f, .0455f), new(.232f, .044f), new(.252f, .046f), new(.279f, .0504f),
            new(.305f, .056f), new(.326f, .0613f), new(.339f, .068f), new(.349f, .072f)
        };

        static readonly Vector2[] RevueltoY = {
            new(.189f,.078f), new(.315f,.101f), new(.379f,.135f),
            new(.315f,.101f), new(.352f,.084f)
        };

        void FitBrakeLenses(VehicleSpec spec)
        {
            brakeIntensity = brakeTarget = 0;
            brakeLenses.enabled = false;
            brakeLenses.SetPropertyBlock(null);
            brakeLenses.sprite = null;
            if (lampSprite) Destroy(lampSprite);
            if (lampTexture) Destroy(lampTexture);
            if (spec == null || !UsesDetailedTexture) return;

            // Bake the two lenses and soft spill into one small mipmapped sprite
            // when the model changes. No point lights or per-frame texture work.
            lampTint ??= new MaterialPropertyBlock();
            var line = spec.Index == 0 ? LexusBar : spec.Index == 1 ? AmgLoop : spec.Index == 3 ? RevueltoY : ViperArc;
            const int width = 384, height = 144;
            const float pixelsPerMetre = 128, centreY = .34f;
            var scale = new Vector2(spec.Width, spec.Length);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width / 2; x++)
            {
                var p = new Vector2((x + .5f) / pixelsPerMetre, centreY + (y + .5f - height * .5f) / pixelsPerMetre);
                float nearest = float.MaxValue;
                Vector2 a = Vector2.Scale(line[0], scale);
                for (int j = 1; j < line.Length; j++)
                {
                    Vector2 b = Vector2.Scale(line[j], scale), ab = b - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                    nearest = Mathf.Min(nearest, (p - a - t * ab).sqrMagnitude);
                    a = b;
                }
                float d = Mathf.Sqrt(nearest);
                float core = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.009f, .029f, d));
                float glow = .31f * Mathf.Exp(-32 * d) + .086f * Mathf.Exp(-38 * nearest);
                float hot = Mathf.Exp(-7600 * nearest);
                Color32 color = new Color(1, .06f + .47f * hot, .08f + .24f * hot, Mathf.Max(core, glow));
                int mid = y * width + width / 2;
                pixels[mid + x] = pixels[mid - 1 - x] = color;
            }
            lampTexture = new Texture2D(width, height, TextureFormat.RGBA32, true) {
                name = spec.Name + " brake lenses", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            lampTexture.SetPixels32(pixels);
            lampTexture.Apply(true, true);
            lampSprite = Sprite.Create(lampTexture, new Rect(0, 0, width, height), Vector2.one * .5f,
                pixelsPerMetre, 0, SpriteMeshType.FullRect);
            brakeLenses.sprite = lampSprite;
            // A renderer can retain the previous model's per-renderer texture
            // across a sprite swap. Bind the new lens and its tint together.
            lampTint.Clear();
            lampTint.SetTexture("_MainTex", lampTexture);
            brakeLenses.transform.localPosition = new Vector3(0, centreY - spec.Length * .5f, -.12f);
        }

        static Texture2D MakeLoadingSilhouette()
        {
            const int width = 512, height = 1280;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Vector2 p = new Vector2(Mathf.Abs(x + .5f - width * .5f) - 190,
                    Mathf.Abs(y + .5f - height * .5f) - 560);
                float distance = new Vector2(Mathf.Max(p.x, 0), Mathf.Max(p.y, 0)).magnitude +
                    Mathf.Min(Mathf.Max(p.x, p.y), 0) - 45;
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(.5f - distance) * 255);
                bool stripe = Mathf.Abs(x - width * .5f) > 7 && Mathf.Abs(x - width * .5f) < 54;
                pixels[y * width + x] = stripe ? new Color32(212, 28, 133, alpha) : new Color32(19, 26, 33, alpha);
            }
            texture.SetPixels32(pixels); texture.Apply(true, false);
            texture.name = "Smooth Charger loading silhouette";
            return texture;
        }

        void OnDestroy()
        {
            if (bodySprite) Destroy(bodySprite);
            if (lampSprite) Destroy(lampSprite);
            if (lampTexture) Destroy(lampTexture);
            if (spriteMaterial) Destroy(spriteMaterial);
            if (ownsBodyTexture && bodyTexture) Destroy(bodyTexture);
        }
    }
}
