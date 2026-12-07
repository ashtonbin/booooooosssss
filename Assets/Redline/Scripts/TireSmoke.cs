using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    /// <summary>Soft rear-contact tire smoke, emitted from the car's interpolated presentation pose.</summary>
    [DefaultExecutionOrder(-50)]
    public sealed class TireSmoke : MonoBehaviour
    {
        Transform visual;
        ParticleSystem smoke;
        Texture2D puffTexture;
        Material puffMaterial;
        Vector2 velocity;
        float desiredStrength, strength, emissionRemainder;
        bool paused, wasPaused;
        uint random = 0xA34F8721;

        public int LiveParticleCount => smoke ? smoke.particleCount : 0;
        public float EmittingStrength => paused ? 0 : strength;
        public int TotalEmitted { get; private set; }

        public void Initialize(Transform carVisual)
        {
            visual = carVisual;
            if (smoke) return;
            puffTexture = MakePuffTexture();
            Shader shader = Resources.Load<Shader>("RedlineUnlit");
            if (!shader)
            {
                Debug.LogError("RedlineUnlit shader is missing for tire smoke.");
                enabled = false;
                return;
            }
            puffMaterial = new Material(shader) { name = "Soft neutral tire smoke", mainTexture = puffTexture };

            var cloud = new GameObject("Rear tire smoke clouds");
            cloud.transform.SetParent(transform, false);
            smoke = cloud.AddComponent<ParticleSystem>();
            smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = smoke.main;
            main.loop = true;
            main.duration = 5;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.startLifetime = 1.5f;
            main.startSpeed = 0;
            main.startSize = .42f;
            main.startColor = Color.white;
            main.gravityModifier = 0;
            main.maxParticles = 256;
            main.useUnscaledTime = false;

            var emission = smoke.emission; emission.enabled = false;
            var shape = smoke.shape; shape.enabled = false;
            var size = smoke.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(
                new Keyframe(0, .65f), new Keyframe(.18f, 1.65f),
                new Keyframe(.65f, 3.0f), new Keyframe(1, 4.4f)));

            var color = smoke.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .09f),
                    new GradientAlphaKey(.78f, .42f), new GradientAlphaKey(0, 1) });
            color.color = gradient;

            var rotation = smoke.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = new ParticleSystem.MinMaxCurve(-.30f, .30f);
            var noise = smoke.noise;
            noise.enabled = true;
            noise.separateAxes = true;
            noise.strengthX = .14f;
            noise.strengthY = .14f;
            noise.strengthZ = 0;
            noise.frequency = .8f;
            noise.scrollSpeed = .22f;
            noise.octaveCount = 2;
            noise.quality = ParticleSystemNoiseQuality.Low;

            var renderer = cloud.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = puffMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.sortingOrder = 7;
            renderer.sortMode = ParticleSystemSortMode.OldestInFront;
            renderer.minParticleSize = 0;
            renderer.maxParticleSize = .25f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream> {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV
            });
            smoke.Play(true);
        }

        /// <summary>Parent supplies road/wheelspin eligibility; zero intensity lets existing clouds dissipate.</summary>
        public void SetState(float intensity, Vector2 carVelocity, bool isPaused)
        {
            desiredStrength = Mathf.Clamp01(intensity);
            velocity = carVelocity;
            paused = isPaused;
        }

        void LateUpdate()
        {
            if (!smoke || !visual) return;
            if (paused)
            {
                if (!wasPaused) smoke.Pause(true);
                wasPaused = true;
                return;
            }
            if (wasPaused) smoke.Play(true);
            wasPaused = false;
            float dt = Mathf.Min(Time.deltaTime, .05f);
            strength = Mathf.MoveTowards(strength, desiredStrength, dt * (desiredStrength > strength ? 7 : 9));
            if (strength < .015f)
            {
                emissionRemainder = 0;
                return;
            }
            emissionRemainder += Mathf.Lerp(14, 43, strength) * strength * dt;
            int count = Mathf.Min(5, Mathf.FloorToInt(emissionRemainder));
            emissionRemainder -= count;
            for (int i = 0; i < count; i++)
            {
                EmitContact(-1);
                EmitContact(1);
            }
        }

        void EmitContact(float side)
        {
            Vector3 forward = visual.up, right = visual.right;
            Vector3 contact = visual.TransformPoint(new Vector3(side * .82f, -1.48f, -.065f));
            contact += right * Range(-.06f, .06f) + forward * Range(-.07f, .05f);
            Vector3 drift = (Vector3)(velocity * .10f) - forward * Range(.6f, 1.05f) +
                right * (side * Range(.14f, .35f) + Range(-.25f, .25f));
            drift.z = 0;
            float gray = Range(.80f, .96f);
            var puff = new ParticleSystem.EmitParams {
                position = contact,
                velocity = drift,
                startLifetime = Range(1.15f, 1.8f),
                startSize = Range(.36f, .50f),
                rotation = Range(0, 360),
                startColor = new Color(gray * .97f, gray * .985f, gray, Mathf.Lerp(.13f, .27f, strength)),
                applyShapeToPosition = false,
                randomSeed = NextRandom()
            };
            smoke.Emit(puff, 1);
            TotalEmitted++;
        }

        public void Clear()
        {
            desiredStrength = strength = emissionRemainder = 0;
            TotalEmitted = 0;
            if (smoke) smoke.Clear(true);
        }

        uint NextRandom()
        {
            random ^= random << 13; random ^= random >> 17; random ^= random << 5;
            return random;
        }
        float Range(float min, float max) => Mathf.Lerp(min, max, (NextRandom() & 65535) / 65535f);

        static Texture2D MakePuffTexture()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) {
                name = "Soft billowing tire smoke", filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp, anisoLevel = 2
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float px = (x + .5f) / size * 2 - 1, py = (y + .5f) / size * 2 - 1;
                float angle = Mathf.Atan2(py, px);
                float edge = .86f + Mathf.Sin(angle * 3 + .4f) * .075f + Mathf.Sin(angle * 7) * .025f;
                float radius = Mathf.Sqrt(px * px + py * py) / edge;
                float envelope = Mathf.Pow(Mathf.Clamp01(1 - radius * radius), 2.1f);
                float billow = .63f + .37f * Mathf.PerlinNoise(x * .045f + 3.1f, y * .045f + 8.7f);
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(envelope * billow) * 255);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        void OnDestroy()
        {
            if (smoke) Destroy(smoke.gameObject);
            if (puffTexture) Destroy(puffTexture);
            if (puffMaterial) Destroy(puffMaterial);
        }
    }
}
