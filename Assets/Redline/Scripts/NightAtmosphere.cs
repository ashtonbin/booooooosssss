using UnityEngine;

namespace Redline
{
    /// <summary>Texture-preserving night light and a route-following fog bank.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class NightAtmosphere : MonoBehaviour
    {
        const float FaultCycle = 53f, BlackoutStart = 40.75f, BlackoutEnd = 43.1f;
        static readonly float[] BriefFaultStarts = { 4.8f, 9.3f, 17.9f, 21.4f, 30.6f, 34.9f, 38.1f, 46.4f, 50.7f };
        public float HeadlightReach => 62f;
        public Vector2 LeftLensLocalPosition => new Vector2(-RightLensLocalPosition.x, RightLensLocalPosition.y);
        public Vector2 RightLensLocalPosition { get; private set; }
        public bool IsEnabled { get; private set; }
        public Vector2 FogWorldPosition { get; private set; }
        public Vector2 HeadlightOrigin { get; private set; }
        public Vector2 HeadlightForward { get; private set; } = Vector2.up;

        static readonly int NightId = Shader.PropertyToID("_RallyNight");
        static readonly int HeadlightId = Shader.PropertyToID("_RallyHeadlightPose");
        static readonly int FogId = Shader.PropertyToID("_RallyFog");
        static readonly int GrieferId = Shader.PropertyToID("_GrieferNight");
        static readonly int TealId = Shader.PropertyToID("_LevelThreeTint");
        static readonly Color ReferenceTeal = new Color32(36, 92, 96, 255);
        static readonly int HairpinRevealId = Shader.PropertyToID("_GrieferHairpinReveal");
        static readonly int LightningId = Shader.PropertyToID("_GrieferLightning");
        static readonly int LampPowerId = Shader.PropertyToID("_RallyLampPower");
        readonly System.Random storm = new System.Random();
        float flashStart, flashDuration, flashPeak;
        Vector2 flashDirection;
        public float LightningStrength { get; private set; }
        RedlineBootstrap game;
        SpriteRenderer[] carRenderers;
        Material[] originalCarMaterials;
        Material bodyMaterial, lampMaterial;
        readonly Material[] headlamps = new Material[2];
        Color lampTint = Color.white;
        public Vector2 LampPower { get; private set; } = Vector2.one;
        GameObject lamps;
        VehicleSpec fittedVehicle;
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
            bodyMaterial = new Material(shader) { name = "Player night body" };
            bodyMaterial.SetFloat("_NightEmission", .48f);
            lampMaterial = new Material(shader) { name = "Contained warm headlamp lenses" };
            lampMaterial.SetFloat("_NightEmission", .95f);
            MakeLamps();
            SetEnabled(false);
        }

        void MakeLamps()
        {
            const int size = 128;
            glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
                name = "Curved headlamp strip", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color[size * size];
            // The texture's housings curve from the inner nose outward and back.
            // Draw that narrow trace, rather than floating an oval above the bumper.
            Vector2 a = new Vector2(.17f, .15f), b = new Vector2(-.085f, .035f), c = new Vector2(-.16f, -.145f);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(((x + .5f) / size - .5f) * .40f, ((y + .5f) / size - .5f) * .42f);
                float distance = float.MaxValue;
                for (int s = 0; s <= 40; s++)
                {
                    float t = s / 40f, u = 1-t;
                    Vector2 curve = u*u*a + 2*u*t*b + t*t*c;
                    distance = Mathf.Min(distance, (p-curve).magnitude);
                }
                float alpha = 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.0065f,.016f,distance));
                pixels[y * size + x] = new Color(1, 1, 1, alpha);
            }
            glowTexture.SetPixels(pixels); glowTexture.Apply();
            glowSprite = Sprite.Create(glowTexture, new Rect(0, 0, size, size), Vector2.one * .5f, size);
            lamps = new GameObject("Faint yellow headlamps");
            lamps.transform.SetParent(game.Car.Visual.Chassis, false);
            for (int side = -1; side <= 1; side += 2)
            {
                AddLamp(side);
            }
        }

        internal Transform FittedLamps => lamps.transform;

        void AddLamp(int side)
        {
            var lamp = new GameObject(side < 0 ? "Left fitted headlamp" : "Right fitted headlamp");
            lamp.transform.SetParent(lamps.transform, false);
            var renderer = lamp.AddComponent<SpriteRenderer>();
            renderer.sprite = glowSprite;
            int lampIndex = side < 0 ? 0 : 1;
            headlamps[lampIndex] = new Material(lampMaterial);
            renderer.sharedMaterial = headlamps[lampIndex];
            renderer.sortingOrder = 12;
        }

        // Right lens centre and strip size, measured relative to each sprite's alpha crop.
        static Vector4 LensFit(VehicleSpec spec)
        {
            Vector4 fit = spec.Index == 1 ? new Vector4(.315f, .409f, .143f, .085f)
                : spec.Index == 2 ? new Vector4(.310f, .408f, .164f, .105f)
                : spec.Index == 3 ? new Vector4(.322f, .402f, .165f, .093f)
                : new Vector4(.285f, .420f, .187f, .106f);
            return new Vector4(fit.x * spec.Width, fit.y * spec.Length, fit.z * spec.Width, fit.w * spec.Length);
        }

        void FitLamps()
        {
            if (fittedVehicle == game.Car.Spec) return;
            fittedVehicle = game.Car.Spec;
            Vector4 fit = LensFit(fittedVehicle);
            RightLensLocalPosition = new Vector2(fit.x, fit.y);
            for (int i = 0; i < 2; i++)
            {
                Transform lens = lamps.transform.GetChild(i);
                lens.localPosition = new Vector3(i == 0 ? -fit.x : fit.x, fit.y, -.125f);
                // The shared unlit shader uses the object transform for mirroring.
                lens.localScale = new Vector3(i == 0 ? fit.z : -fit.z, fit.w, 1);
            }
        }

        public void SetEnabled(bool value)
        {
            IsEnabled = value;
            Shader.SetGlobalFloat(NightId, value ? 1 : 0);
            bool griefer = value && game.Track.IsGriefer;
            bool teal = value && game.Track.IsLevelThree;
            Shader.SetGlobalFloat(GrieferId, griefer ? 1 : 0);
            // The supplied swatch is sRGB. Redline's URP project shades in linear space.
            Shader.SetGlobalVector(TealId, teal ? (Vector4)ReferenceTeal.linear : Vector4.zero);
            Shader.SetGlobalFloat(HairpinRevealId, 0);
            flashStart = LightningStrength = 0;
            Shader.SetGlobalVector(LightningId, Vector4.zero);
            if (lamps)
            {
                FitLamps();
                lamps.SetActive(value);
                lampTint = game.Track.IsVoid ? Color.white : teal ? new Color(.72f, 1, .96f, .90f)
                    : griefer ? new Color(1, .035f, .018f, .88f) : new Color(1, .97f, .81f, .78f);
                SetLampPower(Vector2.one);
            }
            if (carRenderers != null)
                for (int i = 0; i < carRenderers.Length; i++)
                    if (carRenderers[i]) carRenderers[i].sharedMaterial = value
                        ? (carRenderers[i] == game.Car.Visual.Body ? bodyMaterial : lampMaterial)
                        : originalCarMaterials[i];
            if (game && game.View)
                game.View.backgroundColor = game.Track.IsVoid ? Color.black : teal ? ReferenceTeal : griefer ? new Color(.085f, .022f, .029f)
                    : value ? new Color(.045f, .059f, .075f) : new Color(.19f, .24f, .16f);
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
                0, game.Track.IsGriefer && game.Rally ? game.Rally.Elapsed : Time.time));
        }

        void LateUpdate()
        {
            if (!IsEnabled || !game || !game.Car) return;
            FitLamps();
            Vector2 position = game.Car.RenderPosition;
            HeadlightForward = game.Car.RenderRotation * Vector3.up;
            HeadlightOrigin = position + HeadlightForward * RightLensLocalPosition.y;
            bool grieferRace = game.Track.IsGriefer && game.Started && game.Rally.State == RallyStage.StageState.Racing;
            float strength = game.Intro.LampStrength;
            if (game.Rally.Void) strength *= game.Rally.Void.LampStrength;
            else if (game.Car.AutoDriving && game.Rally.Hazards)
            {
                // The roof occludes the headlights as the nose passes the lintel.
                Vector2 portal = game.Rally.Hazards.TunnelEntrance;
                Vector2 axis = (game.Rally.Hazards.TunnelEnd - portal).normalized;
                strength *= 1 - SmoothRamp(Vector2.Dot(HeadlightOrigin - portal, axis), 0, 7.4f);
            }
            SetLampPower((grieferRace ? EvaluateLampFault(game.Rally.Elapsed) : Vector2.one) * strength);
            if (game.Track.IsGriefer) UpdateLightning(grieferRace && game.Menu.LightningEnabled);
            Shader.SetGlobalVector(HeadlightId, new Vector4(position.x, position.y, HeadlightForward.x, HeadlightForward.y));
            Shader.SetGlobalFloat(HairpinRevealId, game.HairpinReveal);
            UpdateFog();
        }

        void UpdateLightning(bool active)
        {
            // Stage time stops on pause. Keep the storm independent of gameplay randomness.
            float elapsed = game.Rally.Elapsed;
            if (!active) flashStart = 0;
            else if (flashStart == 0 || elapsed >= flashStart + flashDuration)
            {
                float roll = (float)storm.NextDouble();
                flashStart = elapsed + (flashStart == 0 ? 3.5f + 3 * roll : 7 + 9 * roll);
                flashDuration = .38f + .26f * (float)storm.NextDouble();
                flashPeak = .62f + .38f * (float)storm.NextDouble();
                float angle = (float)storm.NextDouble() * 2 * Mathf.PI;
                flashDirection = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                // Preserve the existing full headlight blackout, including its fades.
                float phase = Mathf.Repeat(flashStart, FaultCycle);
                if (phase + flashDuration >= BlackoutStart && phase <= BlackoutEnd)
                    flashStart += BlackoutEnd - phase + .6f;
            }

            float age = elapsed - flashStart;
            float strength = active && age > 0
                ? flashPeak * SmoothRamp(age, 0, .07f) * (1 - SmoothRamp(age, .07f, flashDuration))
                : 0;
            // Longer sheet flashes sometimes fork inside the same cloud. Keep
            // the second stroke inside the blackout-safe window chosen above.
            if (strength > 0 && flashDuration > .49f)
            {
                float phase = age / flashDuration;
                float fork = SmoothRamp(phase, .44f, .54f) * (1 - SmoothRamp(phase, .54f, .93f));
                strength = Mathf.Max(strength * (1 - .72f * SmoothRamp(phase, .24f, .42f)), flashPeak * .72f * fork);
            }
            if (strength == LightningStrength) return;
            LightningStrength = strength;
            Shader.SetGlobalVector(LightningId, new Vector4(strength, flashDirection.x, flashDirection.y, 0));
        }

        void SetLampPower(Vector2 power)
        {
            LampPower = power;
            Shader.SetGlobalVector(LampPowerId, new Vector4(power.x, power.y, RightLensLocalPosition.x, RightLensLocalPosition.y));
            for (int i = 0; i < headlamps.Length; i++)
            {
                if (!headlamps[i]) continue;
                Color tint = lampTint;
                tint.a *= power[i];
                headlamps[i].SetColor("_Color", tint);
            }
        }

        static Vector2 EvaluateLampFault(float elapsed)
        {
            float phase = Mathf.Repeat(elapsed, FaultCycle);
            if (phase >= 14 && phase < 15.5f)
            {
                float left = 1 - .91f * Mathf.Max(
                    SoftDip(phase, 14.23f, .23f), SoftDip(phase, 14.94f, .27f));
                return new Vector2(left, 1);
            }
            if (phase >= 26 && phase < 28.2f)
            {
                float fadeOut = 1 - SmoothRamp(phase, 26, 26.15f);
                float returnRight = SmoothRamp(phase, 27.55f, 28.2f);
                float dimLeft = .42f * SmoothRamp(phase, 26, 26.3f) * (1 - returnRight);
                return new Vector2(1 - dimLeft, Mathf.Max(fadeOut, returnRight));
            }
            if (phase >= BlackoutStart && phase < 41.2f)
            {
                float loss = 1 - SmoothRamp(phase, BlackoutStart, 41.2f);
                return new Vector2(loss * (1 - .7f * SoftDip(phase, 40.88f, .07f)), loss);
            }
            // The full blackout stays rare, with 1.25 seconds of darkness before the lamps return.
            if (phase >= 41.2f && phase < 42.45f)
                return Vector2.zero;
            if (phase >= 42.45f && phase < BlackoutEnd)
                return new Vector2(SmoothRamp(phase, 42.45f, 42.83f), SmoothRamp(phase, 42.62f, BlackoutEnd));

            for (int i = 0; i < BriefFaultStarts.Length; i++)
            {
                float eventTime = phase - BriefFaultStarts[i];
                if (eventTime < 0 || eventTime >= 1) continue;

                // Two dips with an uneven gap are easier to read than a continuous strobe.
                float firstDip = SoftDip(eventTime, .18f, .14f);
                float secondDip = SoftDip(eventTime, .52f + .105f * (i % 3), .19f);
                float failingLamp = 1 - Mathf.Max(.73f * firstDip, .91f * secondDip);
                float steadyLamp = 1 - .17f * SoftDip(eventTime, .35f, .23f);
                return (i & 1) == 0
                    ? new Vector2(failingLamp, steadyLamp)
                    : new Vector2(steadyLamp, failingLamp);
            }
            return Vector2.one;
        }

        static float SmoothRamp(float time, float start, float end) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, time));

        static float SoftDip(float time, float center, float halfWidth)
            => 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01(Mathf.Abs(time - center) / halfWidth));

        /// <summary>Matches the shader's cone falloff at full lamp power.</summary>
        public static float EvaluateHeadlight(Vector2 point, Vector2 carPosition, Vector2 forward, VehicleSpec spec = null)
        {
            forward.Normalize();
            Vector4 fit = LensFit(spec ?? VehicleSpec.All[0]);
            Vector2 right = new Vector2(forward.y, -forward.x);
            float light = 0;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 delta = point - (carPosition + forward * fit.y + right * (fit.x * side));
                float along = Vector2.Dot(delta, forward), across = Mathf.Abs(Vector2.Dot(delta, right));
                float ahead = Mathf.Max(along,0);
                float width = .48f + ahead * .34f;
                float spread = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.54f, 1, across / width));
                float attenuation = 1 / (1 + .00115f * ahead * ahead);
                float far = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(37, 62, along));
                float near = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.20f, 1.6f, along));
                light += spread * attenuation * far * near;
            }
            return Mathf.Clamp01(light * .67f);
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(NightId, 0);
            Shader.SetGlobalFloat(GrieferId, 0);
            Shader.SetGlobalVector(LightningId, Vector4.zero);
            Shader.SetGlobalVector(TealId, Vector4.zero);
            Shader.SetGlobalFloat(HairpinRevealId, 0);
            Shader.SetGlobalVector(FogId, Vector4.zero);
            if (lamps) Destroy(lamps);
            if (bodyMaterial) Destroy(bodyMaterial);
            if (lampMaterial) Destroy(lampMaterial);
            foreach (var lamp in headlamps) if (lamp) Destroy(lamp);
            if (glowSprite) Destroy(glowSprite);
            if (glowTexture) Destroy(glowTexture);
        }
    }
}
