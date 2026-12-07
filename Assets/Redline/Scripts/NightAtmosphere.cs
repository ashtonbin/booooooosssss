using UnityEngine;

namespace Redline
{
    /// <summary>Texture-preserving night light and a route-following fog bank.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class NightAtmosphere : MonoBehaviour
    {
        public float HeadlightReach => 62f;
        public bool IsEnabled { get; private set; }
        public Vector2 FogWorldPosition { get; private set; }
        public Vector2 HeadlightOrigin { get; private set; }
        public Vector2 HeadlightForward { get; private set; } = Vector2.up;

        static readonly int NightId = Shader.PropertyToID("_RallyNight");
        static readonly int HeadlightId = Shader.PropertyToID("_RallyHeadlightPose");
        static readonly int FogId = Shader.PropertyToID("_RallyFog");
        RedlineBootstrap game;
        SpriteRenderer[] carRenderers;
        Material[] originalCarMaterials;
        Material bodyMaterial, lampMaterial;
        GameObject lamps;
        Texture2D glowTexture;
        Sprite glowSprite;
        float fogDistance;
        bool fogActive;

        public void Initialize(RedlineBootstrap owner)
        {
            game = owner;
            Shader shader = Resources.Load<Shader>("RedlineUnlit");
            if (!game || !game.Car || !game.Car.Visual || !shader) return;
            carRenderers = game.Car.Visual.GetComponentsInChildren<SpriteRenderer>();
            originalCarMaterials = new Material[carRenderers.Length];
            for (int i = 0; i < carRenderers.Length; i++) originalCarMaterials[i] = carRenderers[i].sharedMaterial;
            bodyMaterial = new Material(shader) { name = "Charger night body" };
            bodyMaterial.SetFloat("_NightEmission", .48f);
            lampMaterial = new Material(shader) { name = "Contained warm headlamp lenses" };
            lampMaterial.SetFloat("_NightEmission", .95f);
            MakeLamps();
            SetEnabled(false);
        }

        void MakeLamps()
        {
            const int size = 64;
            glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
                name = "Soft headlamp lens", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2((x + .5f) / size * 2 - 1, (y + .5f) / size * 2 - 1);
                float alpha = Mathf.Pow(Mathf.Clamp01(1 - p.sqrMagnitude), 2);
                pixels[y * size + x] = new Color(1, 1, 1, alpha);
            }
            glowTexture.SetPixels(pixels); glowTexture.Apply();
            glowSprite = Sprite.Create(glowTexture, new Rect(0, 0, size, size), Vector2.one * .5f, size);
            lamps = new GameObject("Faint yellow headlamps");
            lamps.transform.SetParent(game.Car.Visual.transform, false);
            for (int side = -1; side <= 1; side += 2)
            {
                AddLamp("Headlamp lens", side * .78f, new Vector2(.64f, .20f), new Color(1, .95f, .70f, .90f));
                AddLamp("Small headlamp halo", side * .78f, new Vector2(1.1f, .48f), new Color(1, .94f, .64f, .15f));
            }
        }

        void AddLamp(string title, float x, Vector2 scale, Color color)
        {
            var lamp = new GameObject(title);
            lamp.transform.SetParent(lamps.transform, false);
            lamp.transform.localPosition = new Vector3(x, 2.28f, -.125f);
            lamp.transform.localScale = new Vector3(scale.x, scale.y, 1);
            var renderer = lamp.AddComponent<SpriteRenderer>();
            renderer.sprite = glowSprite;
            renderer.sharedMaterial = lampMaterial;
            renderer.color = color;
            renderer.sortingOrder = 12;
        }

        public void SetEnabled(bool value)
        {
            IsEnabled = value;
            Shader.SetGlobalFloat(NightId, value ? 1 : 0);
            if (lamps) lamps.SetActive(value);
            if (carRenderers != null)
                for (int i = 0; i < carRenderers.Length; i++)
                    if (carRenderers[i]) carRenderers[i].sharedMaterial = value
                        ? (carRenderers[i] == game.Car.Visual.Body ? bodyMaterial : lampMaterial)
                        : originalCarMaterials[i];
            if (game && game.View)
                game.View.backgroundColor = value ? new Color(.045f, .059f, .075f) : new Color(.19f, .24f, .16f);
            if (!value) Shader.SetGlobalVector(FogId, Vector4.zero);
        }

        public void SetFog(float routeDistance, bool active)
        {
            fogDistance = routeDistance;
            fogActive = active;
            UpdateFog();
        }

        void UpdateFog()
        {
            if (!game || !game.Track || !game.Track.IsRally) return;
            var surface = game.Track.GetAtDistance(Mathf.Max(0, fogDistance));
            FogWorldPosition = surface.point + surface.tangent * Mathf.Min(0, fogDistance);
            Shader.SetGlobalVector(FogId, new Vector4(FogWorldPosition.x, FogWorldPosition.y,
                IsEnabled && fogActive ? 1 : 0, Time.time));
        }

        void LateUpdate()
        {
            if (!IsEnabled || !game || !game.Car) return;
            Vector2 position = game.Car.RenderPosition;
            HeadlightForward = game.Car.RenderRotation * Vector3.up;
            HeadlightOrigin = position + HeadlightForward * 2.35f;
            Shader.SetGlobalVector(HeadlightId, new Vector4(position.x, position.y, HeadlightForward.x, HeadlightForward.y));
            UpdateFog();
        }

        /// <summary>Matches the shader's smooth twin beams for deterministic QA.</summary>
        public static float EvaluateHeadlight(Vector2 point, Vector2 carPosition, Vector2 forward)
        {
            forward.Normalize();
            Vector2 right = new Vector2(forward.y, -forward.x);
            float light = 0;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 delta = point - (carPosition + forward * 2.35f + right * (.78f * side));
                float along = Vector2.Dot(delta, forward), across = Mathf.Abs(Vector2.Dot(delta, right));
                float width = .65f + Mathf.Max(along, 0) * .185f;
                float cone = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(width * .52f, width, across));
                float far = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(17, 62, along));
                float near = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.5f, 1.1f, along));
                light += cone * far * near;
            }
            return Mathf.Clamp01(light * .72f);
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(NightId, 0);
            Shader.SetGlobalVector(FogId, Vector4.zero);
            if (lamps) Destroy(lamps);
            if (bodyMaterial) Destroy(bodyMaterial);
            if (lampMaterial) Destroy(lampMaterial);
            if (glowSprite) Destroy(glowSprite);
            if (glowTexture) Destroy(glowTexture);
        }
    }
}
