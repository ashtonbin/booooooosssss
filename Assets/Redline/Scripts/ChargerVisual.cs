using UnityEngine;

namespace Redline
{
    /// <summary>High-resolution, smoothly filtered top-down Charger. Local +Y is the nose.</summary>
    public sealed class ChargerVisual : MonoBehaviour
    {
        const float BodyWidth = 2.18f;
        const float BodyLength = 5.16f;
        public SpriteRenderer Body { get; private set; }
        public bool UsesDetailedTexture { get; private set; }
        public RectInt AlphaCrop { get; private set; }
        public float SteerAmount { get; private set; }
        SpriteRenderer leftBrake, rightBrake;
        Transform chassis;
        Texture2D bodyTexture, lampTexture;
        Sprite bodySprite, lampSprite;
        Material spriteMaterial;
        bool ownsBodyTexture;

        public static ChargerVisual Create(Transform parent)
        {
            var go = new GameObject("Gloss black and pink Charger widebody");
            go.transform.SetParent(parent, false);
            var visual = go.AddComponent<ChargerVisual>();
            visual.Build();
            return visual;
        }

        void Build()
        {
            chassis = new GameObject("Charger chassis").transform;
            chassis.SetParent(transform, false);
            bodyTexture = Resources.Load<Texture2D>("ChargerBlackPink");
            UsesDetailedTexture = bodyTexture != null;
            if (!bodyTexture)
            {
                Debug.LogWarning("ChargerBlackPink.png is not imported. Showing the smooth loading silhouette.");
                bodyTexture = MakeLoadingSilhouette();
                ownsBodyTexture = true;
            }
            bodyTexture.filterMode = FilterMode.Trilinear;
            bodyTexture.wrapMode = TextureWrapMode.Clamp;
            bodyTexture.anisoLevel = 4;
            AlphaCrop = FindAlphaBounds(bodyTexture);
            var crop = new Rect(AlphaCrop.x, AlphaCrop.y, AlphaCrop.width, AlphaCrop.height);
            float pixelsPerMetre = AlphaCrop.height / BodyLength;
            bodySprite = Sprite.Create(bodyTexture, crop, new Vector2(.5f, .5f), pixelsPerMetre, 0, SpriteMeshType.FullRect);
            bodySprite.name = "Detailed black and pink widebody Charger";
            var template = Resources.Load<Material>("RedlineSprite");
            if (template) spriteMaterial = new Material(template);
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (shader) spriteMaterial = new Material(shader);
            }
            Body = MakeRenderer("Detailed Charger body", bodySprite, 10);
            Body.transform.localPosition = new Vector3(0, 0, -.10f);
            float sourceWidth = AlphaCrop.width / pixelsPerMetre;
            Body.transform.localScale = new Vector3(BodyWidth / sourceWidth, 1, 1);

            // Tail lamps remain on the rear bumper and cast no light onto the ground.
            lampTexture = MakeLampTexture();
            lampSprite = Sprite.Create(lampTexture, new Rect(0, 0, lampTexture.width, lampTexture.height),
                Vector2.one * .5f, lampTexture.width, 0, SpriteMeshType.FullRect);
            leftBrake = MakeRenderer("Left brake lamp", lampSprite, 11);
            rightBrake = MakeRenderer("Right brake lamp", lampSprite, 11);
            SetLampTransform(leftBrake, -.49f);
            SetLampTransform(rightBrake, .49f);
            SetBrake(0);
        }

        static RectInt FindAlphaBounds(Texture2D texture)
        {
            Color32[] pixels = texture.GetPixels32();
            int minX = texture.width, minY = texture.height, maxX = -1, maxY = -1;
            for (int y = 0; y < texture.height; y++)
            for (int x = 0; x < texture.width; x++)
            {
                if (pixels[y * texture.width + x].a <= 18) continue;
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
            if (maxX < minX || maxY < minY) return new RectInt(0, 0, texture.width, texture.height);
            int padding = Mathf.Max(2, Mathf.RoundToInt(texture.height * .0015f));
            minX = Mathf.Max(0, minX - padding); minY = Mathf.Max(0, minY - padding);
            maxX = Mathf.Min(texture.width - 1, maxX + padding);
            maxY = Mathf.Min(texture.height - 1, maxY + padding);
            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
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

        static void SetLampTransform(SpriteRenderer lamp, float x)
        {
            lamp.transform.localPosition = new Vector3(x, -BodyLength * .42f, -.12f);
            lamp.transform.localScale = new Vector3(.43f, .43f, 1);
        }

        public void SetBrake(float amount)
        {
            float brake = Mathf.Clamp01(amount);
            Color color = new Color(1, .075f, .10f, brake * .86f);
            if (leftBrake) leftBrake.color = color;
            if (rightBrake) rightBrake.color = color;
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

        static Texture2D MakeLampTexture()
        {
            const int width = 256, height = 32;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float px = Mathf.Abs(x + .5f - width * .5f) - (width * .5f - height * .5f - 1);
                float py = y + .5f - height * .5f;
                float distance = new Vector2(Mathf.Max(px, 0), py).magnitude - (height * .5f - 2);
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(.5f - distance) * 255);
                pixels[y * width + x] = new Color32(255, 255, 255, alpha);
            }
            texture.SetPixels32(pixels); texture.Apply(true, false);
            texture.name = "Contained tail-lamp lens";
            texture.filterMode = FilterMode.Trilinear; texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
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
