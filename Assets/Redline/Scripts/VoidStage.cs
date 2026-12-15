using UnityEngine;

namespace Redline
{
    // Lives on the road, never on the persistent car or the menu.
    public sealed class VoidStage : MonoBehaviour
    {
        public const float Length = 5600;
        public float Darkness { get; private set; }
        public float Distortion { get; private set; }
        public float LampStrength { get; private set; } = 1;
        static readonly int StateId = Shader.PropertyToID("_VoidState");
        static readonly int FlowId = Shader.PropertyToID("_VoidFlow");
        static readonly int EchoId = Shader.PropertyToID("_VoidEcho");
        static readonly int NightmareId = Shader.PropertyToID("_VoidNightmare");
        RedlineBootstrap game;
        VoidSound sound;
        VoidDepth depth;
        readonly System.Random random = new System.Random();
        static readonly int ThreatId = Shader.PropertyToID("_VoidThreat");
        static readonly int ShadowId = Shader.PropertyToID("_VoidShadow");
        static readonly int GlimpseId = Shader.PropertyToID("_VoidGlimpse");
        const float ChaseStart = Length * .60f, ChaseEnd = Length * .90f;
        public float Chase { get; private set; }
        public float Proximity => proximity;
        internal float ImpactPulse { get; private set; }
        public float Front { get; private set; } = -200;
        internal bool Engulfed { get; private set; }
        internal bool CanRetry => active && fallen && Checkpoint > 0;
        internal float Checkpoint { get; private set; }
        internal float CheckpointElapsed { get; private set; }
        float checkpointTime, checkpointDrift;
        bool resumed, nightmare;
        float tension, proximity, release, pass, flick, passLength, flickLength;
        Vector4 shadow, glimpse;
        float priorVolume, silence, paintLoss, time, drift, falseReturn, collapse;
        bool active, fallen;
        ChargerVisual echo;
        MaterialPropertyBlock echoTint;
        float echoAlpha, echoSide, departureTime;
        const float MirrorGain = 1.15f;
        // Road-relative lateral position, heading in degrees and steering input.
        Vector3 previousResponse, mirrorResponse;
        SpriteRenderer[] echoLamps;
        CircuitTrack.Surface mirrorRoad;

        // Keep a quiet, straight run under both blackouts.
        public static Vector2[] Route()
        {
            float[] x = { 0, 0, 12, 63, 128, 129, 105, 108, 130, 200, 258, 228,
                151, 112, 96, 32, -62, -86, -70, -69, -133, -238, -309, -283,
                -210, -216, -258, -260, -251, -180, -100, -76, -76, -76, -90,
                -90, -90, -123, -210, -250, -248, -217, -145, -93, -96, -141,
                -173, -153, -106, -98, -98, -98 };
            var knots = new Vector2[x.Length];
            for (int i = 0; i < knots.Length; i++) knots[i] = new Vector2(x[i], 100 * i);
            return knots;
        }

        static float Ramp(float x, float a, float b) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, x));
        static float Window(float x, float a, float b, float c, float d) => Ramp(x, a, b) * (1 - Ramp(x, c, d));

        internal readonly VoidRoad Road = new VoidRoad();
        Texture2D fragments;

        public bool Fell(CircuitTrack.Surface surface)
        {
            if (Front >= 0 && surface.progress * game.Track.Length <= Front)
            {
                Engulfed = true;
                return true;
            }
            Vector2 delta = (Vector2)game.Car.transform.position - surface.point;
            if (surface.progress <= 0 && Vector2.Dot(delta, surface.tangent) < 0) return true;
            float offset = Vector2.Dot(delta, new Vector2(surface.tangent.y, -surface.tangent.x));
            return Road.At(surface.progress * game.Track.Length).Blocked(offset, Front);
        }

        public void Begin(RedlineBootstrap owner, bool resume)
        {
            if (active) Leave();
            game = owner;
            priorVolume = AudioListener.volume;
            active = true;
            fallen = Engulfed = false;
            resumed = resume;
            nightmare = owner.Track.Nightmare;
            Shader.SetGlobalFloat(NightmareId, nightmare ? 1 : 0);
            ImpactPulse = 0;
            departureTime = echoSide = 0;
            time = drift = collapse = silence = paintLoss = Darkness = Distortion = echoAlpha = 0;
            falseReturn = -1;
            LampStrength = 1;
            Front = -200;
            Chase = tension = proximity = release = 0;
            shadow = glimpse = Vector4.zero;
            pass = -Range(4, 8); flick = -Range(2, 6);
            if (!echo)
            {
                echo = ChargerVisual.Create(transform, game.Car.Spec);
                echoTint = new MaterialPropertyBlock();
                var lamps = Instantiate(game.Atmosphere.FittedLamps, echo.Chassis, false);
                echoLamps = lamps.GetComponentsInChildren<SpriteRenderer>(true);
            }
            echo.SetVehicle(game.Car.Spec);
            echo.Body.sharedMaterial = game.Car.Visual.Body.sharedMaterial;
            echo.BrakeLenses.sharedMaterial = game.Car.Visual.BrakeLenses.sharedMaterial;
            for (int i = 0; i < echoLamps.Length; i++)
            {
                var lens = game.Atmosphere.FittedLamps.GetChild(i);
                echoLamps[i].transform.localPosition = lens.localPosition;
                echoLamps[i].transform.localScale = lens.localScale;
            }
            echo.gameObject.SetActive(false);
            if (!fragments) fragments = VoidDebris.Atlas();
            if (resume)
            {
                // Keep this run's cuts and attack targets. Skip the first mirror.
                falseReturn = 2;
                time = checkpointTime;
                drift = checkpointDrift;
                Pursue(Checkpoint, game.Track.GetAtDistance(Checkpoint), 0);
            }
            else
            {
                Checkpoint = CheckpointElapsed = 0;
                Road.Roll(random, nightmare);
                game.Track.ApplyVoidRoad(Road, fragments);
            }
            depth ??= new VoidDepth(game, transform, Road, fragments);
            depth.Begin();
            sound ??= new VoidSound(game, transform);
            sound.Begin();
            Apply();
        }

        void Mirror(float s, CircuitTrack.Surface surface, float dt)
        {
            bool opening = s >= 695 && s < 1720;
            bool chaseMirror = s >= 3570 && s < 4200;
            if (!opening && !chaseMirror)
            {
                echoAlpha = 0;
                if (echo.gameObject.activeSelf) echo.gameObject.SetActive(false);
                return;
            }

            mirrorRoad = surface;
            var car = game.Car;
            // Accelerate away on its own clock, even if the driver lifts.
            if (opening && s >= 1310)
                departureTime += dt;
            if (chaseMirror) departureTime = 0;
            echoAlpha = opening ? Window(s, 735, 789, 1640, 1720) * (1 - Ramp(departureTime, 2, 3.6f))
                : Window(s, 3610, 3650, 4135, 4200);
            if (echoAlpha <= 0)
            {
                if (echo.gameObject.activeSelf) echo.gameObject.SetActive(false);
                return;
            }
            Vector2 axis = MirrorTangent(surface.progress * game.Track.Length);
            float offset = Vector2.Dot((Vector2)car.transform.position - surface.point, new Vector2(axis.y, -axis.x));
            float heading = Vector2.SignedAngle(axis, car.transform.up);
            if (!echo.gameObject.activeSelf)
            {
                // Choose the open side once. Never swap sides or fall back
                // when the player crosses the centre or an edge collapses.
                Vector2 edges = Road.At(s).edges;
                echoSide = offset > (edges.x + edges.y) * .5f ? -3.65f : 3.65f;
                mirrorResponse = new Vector3(offset, heading, car.Steering);
                echo.gameObject.SetActive(true);
            }
            // Delay only the driver's corrections, never the progress along the
            // road. Unwrap the heading before interpolating over the render frame.
            previousResponse = mirrorResponse;
            float follow = 1 - Mathf.Exp(-dt / .08f);
            mirrorResponse.x = Mathf.Lerp(mirrorResponse.x, offset, follow);
            mirrorResponse.y += Mathf.DeltaAngle(mirrorResponse.y, heading) * follow;
            mirrorResponse.z = Mathf.Lerp(mirrorResponse.z, car.Steering, follow);
            echo.SetBrake(car.Brake * echoAlpha * echoAlpha);
        }

        Vector2 MirrorTangent(float station) =>
            (game.Track.GetAtDistance(station + 6).point - game.Track.GetAtDistance(station - 6).point).normalized;

        static float SoftLimit(float value, float limit) =>
            value / Mathf.Sqrt(1 + value * value / (limit * limit));

        // Use the same interpolated presentation pose as the player's fitted lamps.
        void LateUpdate()
        {
            if (!active || fallen || echoAlpha <= 0) return;
            var car = game.Car;
            float alpha = car.Paused ? 1 : Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / Time.fixedDeltaTime));
            Vector3 response = Vector3.Lerp(previousResponse, mirrorResponse, alpha);
            Vector2 player = car.RenderPosition;
            float station = mirrorRoad.progress * game.Track.Length;
            station += Vector2.Dot(player - mirrorRoad.point, MirrorTangent(station));
            Vector2 axis = MirrorTangent(station);
            Vector2 right = new Vector2(axis.y, -axis.x);
            float offset = Vector2.Dot(player - mirrorRoad.point, right);
            float heading = Vector2.SignedAngle(axis, car.RenderRotation * Vector3.up);
            // Ease into the separation limits on violent swerves. Using the
            // lateral component of the heading avoids flipping at 180 degrees.
            float shift = SoftLimit(response.x * MirrorGain - offset, 1.2f);
            float extra = (MirrorGain - 1) * Mathf.Sin(response.y * Mathf.Deg2Rad) * Mathf.Rad2Deg;
            float yaw = SoftLimit(Mathf.DeltaAngle(heading, response.y) + extra, 12f);
            Vector2 pos = player + right * (echoSide + shift);
            Quaternion angle = car.RenderRotation * Quaternion.Euler(0, 0, yaw);
            if (departureTime > 0)
            {
                float t = Mathf.Max(0, departureTime - (1 - alpha) * Time.fixedDeltaTime);
                float lead = 6 * t * t;
                // Stay alongside until clear, then ease onto the road ahead.
                float merge = Ramp(lead, 6, 48);
                Vector2 ahead = MirrorTangent(station + lead);
                Vector2 local = pos - game.Track.GetAtDistance(station).point;
                pos = game.Track.GetAtDistance(station + lead).point + local * (1 - merge);
                angle = Quaternion.Slerp(angle, Quaternion.Euler(0, 0, Vector2.SignedAngle(Vector2.up, ahead)), merge);
            }
            echo.transform.SetPositionAndRotation(pos, angle);
            echo.SetSteer(response.z * MirrorGain);
            echo.Chassis.localRotation = car.Visual.Chassis.localRotation;
            echo.Chassis.localPosition = car.Visual.Chassis.localPosition;
            echoTint.SetColor("_Color", new Color(1, 1, 1, echoAlpha));
            echo.Body.SetPropertyBlock(echoTint);
            foreach (var lens in echoLamps) lens.SetPropertyBlock(echoTint);
            Vector2 facing = angle * Vector3.up;
            Shader.SetGlobalVector(EchoId, new Vector4(pos.x, pos.y, facing.x, facing.y));
        }

        public void Step(float s, CircuitTrack.Surface road, float dt)
        {
            Mirror(s, road, dt);
            silence = Window(s, 1880, 2030, 2280, 2440);
            Distortion = Window(s, 2580, 2730, 2880, 3020);
            drift += Vector2.Dot(game.Car.Velocity, road.tangent) * dt * Distortion * .88f;
            // Once the lights almost go out, use time for the return. A driver who
            // lifts here must never be stranded in the dark.
            if (falseReturn >= 0) falseReturn += dt;
            else if (s >= 3230) falseReturn = 0;
            float horizon = Ramp(s, 3060, 3230) * (1 - Ramp(falseReturn, .24f, 1.48f));
            paintLoss = Mathf.Max(Ramp(s, 3020, 3170) * (1 - Ramp(falseReturn, .35f, 1.75f)), Ramp(s, 5100, 5420));
            Darkness = horizon * .94f;
            LampStrength = 1 - .97f * horizon;
            if (Checkpoint == 0 && falseReturn >= 1.75f)
            {
                Checkpoint = s;
                CheckpointElapsed = game.Rally.Elapsed;
                checkpointTime = time;
                checkpointDrift = drift;
            }
            Pursue(s, road, dt);
            MinorEvents(dt);
        }

        public void Recover(float distance)
        {
            if (Front >= 0) Front = distance - 55;
            depth.ResetStride();
            ImpactPulse = 0;
        }

        void Pursue(float s, CircuitTrack.Surface road, float dt)
        {
            release = Ramp(s, ChaseEnd - 20, ChaseEnd + 115);
            tension = (.11f + .52f * Ramp(s, 1100, 3200) + .37f * Ramp(s, ChaseStart, 4940)) * (1 - release);
            float onset = Ramp(s, ChaseStart, ChaseStart + 110);
            Chase = (resumed ? Mathf.Lerp(.4f, 1, onset) : onset) * (1 - release);
            if ((!resumed && s < ChaseStart) || release >= 1)
            {
                Front = -200;
                proximity = 0;
                return;
            }
            // The front marches at a minimum pace regardless of separation.
            // Fast cars can pull clear of a close call, but never outrun the
            // reaching hands. Only the release eases off the pursuit.
            float here = road.progress * game.Track.Length;
            if (Front < 0) Front = here - 55;
            float strain = Ramp(s, 3480, 4950);
            float march = (nightmare ? 22 : 18) + 5 * strain;
            float reach = Mathf.Lerp(55, (nightmare ? 18 : 22) - 10 * strain, onset);
            float next = Mathf.Max(Front + march * dt, here - reach);
            Front = Mathf.Lerp(Front, next, 1 - Ramp(s, 4990, ChaseEnd));
            if (game.Menu.Noclip) Front = Mathf.Min(Front, here - 8);
            proximity = Ramp(here - Front, 32, 6) * Chase;
        }

        float Range(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        float Side() => random.Next(2) == 0 ? 1 : -1;

        void MinorEvents(float dt)
        {
            // Independent clocks avoid tying every apparition to the same bend.
            float advance = dt * (1 - .72f * Distortion);
            if (pass < 0 && pass + advance >= 0)
            {
                passLength = Range(2.5f, 5.7f);
                shadow = new Vector4(0, Side(), Range(0, 1), 0);
            }
            pass += advance;
            if (pass >= 0)
            {
                shadow.x = Mathf.Clamp01(pass / passLength);
                shadow.w = Window(shadow.x, 0, .2f, .76f, 1) * (1 - release);
                if (pass >= passLength) pass = -Range(4, 12) * (1 - .63f * tension);
            }
            if (flick < 0 && flick + advance >= 0)
            {
                flickLength = Range(.46f, 1.55f);
                glimpse = new Vector4(0, Side(), Range(-.8f, .8f), 0);
            }
            flick += advance;
            if (flick >= 0)
            {
                glimpse.x = Mathf.Clamp01(flick / flickLength);
                glimpse.w = Window(glimpse.x, 0, .25f, .55f, 1) * (1 - release);
                if (flick >= flickLength) flick = -Range(3, 9) * (1 - .6f * tension);
            }
        }

        public void Ending(float distance)
        {
            paintLoss = 1;
            LampStrength = 1 - Ramp(distance, Length - 102, Length - 15);
            Darkness = Ramp(distance, Length - 86, Length - 3);
        }

        public void Fall()
        {
            fallen = true;
            ImpactPulse = 0;
            echoAlpha = Distortion = silence = 0;
            echo.gameObject.SetActive(false);
            if (!Engulfed)
            {
                proximity = 0;
                sound.Stop();
            }
            game.Car.Engine.PlaybackRate = 1;
            AudioListener.volume = priorVolume;
        }

        void Update()
        {
            if (!active) return;
            if (game.Paused) { if (!fallen) Mix(); return; }
            time += Time.deltaTime * (1 - .89f * Distortion);
            if (Engulfed)
            {
                // Lift the existing plume over the car on contact. All three
                // cues end before the normal retry controls become available.
                collapse += Time.deltaTime;
                float surge = Window(collapse, 0, .13f, .26f, .62f);
                depth.Engulf(Ramp(collapse, 0, .42f));
                LampStrength = 1 - Ramp(collapse, .08f, .31f);
                Darkness = Ramp(collapse, .23f, .72f);
                proximity = 1 - Darkness;
                ImpactPulse = 1.65f * surge;
                if (collapse >= .42f && game.Car.Visual.gameObject.activeSelf)
                    game.Car.Visual.gameObject.SetActive(false);
                if (Darkness < 1) sound.Tick(time, 1, 1, surge, 1 - Darkness);
                else sound.Stop();
            }
            else if (fallen)
            {
                collapse += Time.deltaTime;
                LampStrength = 0;
                Darkness = Ramp(collapse, 0, .52f);
            }
            Apply();
        }

        void Mix()
        {
            float approach = Ramp(game.Rally.ProgressDistance, ChaseStart - 150, ChaseStart + 32);
            sound.Tick(time, approach * (1 - release), proximity);
        }

        void Apply()
        {
            if (!fallen)
            {
                // Fade the mix after DSP. Gears and loop cursors continue through silence.
                AudioListener.volume = priorVolume * (1 - silence) * (1 - Darkness);
                game.Car.Engine.PlaybackRate = 1 - .34f * Distortion;
                Mix();
            }
            Shader.SetGlobalVector(StateId, new Vector4(1, time, Distortion, Darkness));
            Shader.SetGlobalVector(FlowId, new Vector4(drift, paintLoss, echoAlpha, silence));
            Shader.SetGlobalVector(ThreatId, new Vector4(tension, Chase, Front, release));
            Shader.SetGlobalVector(ShadowId, shadow);
            Shader.SetGlobalVector(GlimpseId, glimpse);
            int landing = depth.Draw(time, Front, Engulfed ? 1 : Chase, proximity);
            if (!fallen && landing != 0)
            {
                ImpactPulse = .26f * Chase + .74f * proximity;
                sound.Land(landing, ImpactPulse);
            }
            else if (!Engulfed) ImpactPulse *= Mathf.Exp(-15 * Time.deltaTime);
        }

        public void Leave()
        {
            if (!active) return;
            active = false;
            Engulfed = false;
            ImpactPulse = 0;
            sound?.Stop();
            depth?.Hide();
            if (echo) echo.gameObject.SetActive(false);
            if (game && game.Car) game.Car.Engine.PlaybackRate = 1;
            AudioListener.volume = priorVolume;
            LampStrength = 1;
            Darkness = Distortion = echoAlpha = 0;
            Chase = tension = proximity = release = 0;
            Front = -200;
            Shader.SetGlobalVector(ThreatId, Vector4.zero);
            Shader.SetGlobalVector(ShadowId, Vector4.zero);
            Shader.SetGlobalVector(GlimpseId, Vector4.zero);
            Shader.SetGlobalVector(StateId, Vector4.zero);
            Shader.SetGlobalVector(FlowId, Vector4.zero);
            Shader.SetGlobalVector(EchoId, Vector4.zero);
            Shader.SetGlobalFloat(NightmareId, 0);
        }

        void OnDisable() => Leave();
        void OnDestroy()
        {
            sound?.Dispose();
            depth?.Dispose();
            if (fragments) Destroy(fragments);
        }
    }
}
