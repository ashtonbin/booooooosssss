using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    // The pass has no pursuer. Its lights and machinery follow the stage clock.
    public sealed class LevelThreeAtmosphere : MonoBehaviour
    {
        public static readonly Color LampColor = new Color(.55f, 1, .93f);
        static readonly int Pressure = Shader.PropertyToID("_PassPressure");
        readonly List<Material> lamps = new List<Material>();
        RedlineBootstrap game;
        OverheadShadow shadow;
        AudioSource drone, clock, latch;
        int cleared, lastBeat;
        float crossedAt;
        const int Rate = 24000;
        const float Tau = Mathf.PI * 2;

        public void Initialize(RedlineBootstrap owner)
        {
            game = owner;
            drone = Voice("Pass machinery", 8, Motor, true);
            clock = Voice("Countdown relay", .40f, Relay);
            latch = Voice("Gate lock", 1.35f, Lock);
        }

        public void RegisterGate(Material lamp) => lamps.Add(lamp);

        public void ResetPass()
        {
            if (MainMenu.ShadowEnabled)
            {
                shadow ??= new OverheadShadow(game);
                shadow.Reset();
            }
            else if (shadow != null)
            {
                shadow.Stop();
                shadow.Dispose();
                shadow = null;
            }
            foreach (var lamp in lamps) lamp.color = LampColor;
            cleared = lastBeat = 0;
            drone.Stop();
            clock.Stop();
            latch.Stop();
            Shader.SetGlobalVector(Pressure, Vector4.zero);
        }

        void LateUpdate()
        {
            if (!game.Started)
            {
                if (drone.isPlaying || clock.isPlaying || latch.isPlaying)
                {
                    drone.Stop();
                    clock.Stop();
                    latch.Stop();
                    shadow?.Stop();
                    Shader.SetGlobalVector(Pressure, Vector4.zero);
                }
                return;
            }
            var stage = game.Rally;
            bool race = stage.State == RallyStage.StageState.Racing;
            bool muted = game.Paused || game.Muted || !race;
            drone.mute = clock.mute = latch.mute = muted;
            if (!race)
            {
                Shader.SetGlobalVector(Pressure, Vector4.zero);
                shadow?.Stop();
                if (drone.isPlaying) drone.Stop();
                return;
            }
            float overhead = shadow?.Advance() ?? 0;
            if (game.Paused) return;

            float now = stage.Elapsed;
            float tension = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, 29, stage.GatesCleared));
            float urgent = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(28, 5, stage.TimeLeft));
            float release = Mathf.InverseLerp(game.Track.Length - 60, game.Track.Length - 150, stage.ProgressDistance);
            drone.volume = game.Master * (.085f + .065f * tension + .045f * urgent) * release * (1 - .85f * overhead);
            clock.volume = game.Master * (.045f + .055f * tension + .09f * urgent) * release;
            if (!drone.isPlaying) drone.Play();

            // Keep the second hand audible. Subdivide only the last fifteen seconds.
            float beats = now + Mathf.Max(0, 15 - stage.TimeLeft);
            int beat = Mathf.FloorToInt(beats);
            if (beat > lastBeat)
            {
                lastBeat = beat;
                clock.Play();
            }
            if (stage.GatesCleared > cleared)
            {
                cleared = stage.GatesCleared;
                crossedAt = now;
                latch.volume = game.Master * (.15f + .055f * tension);
                latch.pitch = .97f - .017f * (cleared % 4) - .09f * tension;
                latch.Play();
            }
            float pulse = Mathf.Exp(-6 * (beats - beat));
            if (cleared < lamps.Count)
                lamps[cleared].color = Color.Lerp(LampColor, Color.white, pulse * .8f);
            float age = now - crossedAt;
            if (cleared > 0 && age < 1)
            {
                float power = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.06f, .34f, age));
                lamps[cleared - 1].color = new Color(.35f, .85f, 1, power);
            }
            // Let the last stretch fall quiet and open back up at the tunnel.
            Shader.SetGlobalVector(Pressure, new Vector4(now, tension * release, pulse * release, urgent * release));
        }

        AudioSource Voice(string title, float seconds, System.Func<float, float> sample, bool loop = false)
        {
            var data = new float[Mathf.RoundToInt(seconds * Rate)];
            for (int i = 0; i < data.Length; i++) data[i] = sample(i / (float)Rate);
            var voice = gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.loop = loop;
            voice.clip = AudioClip.Create(title, data.Length, 1, Rate, false);
            voice.clip.SetData(data, 0);
            return voice;
        }

        // Whole cycles over eight seconds give a seamless, slowly beating pair of motors.
        static float Motor(float t)
        {
            float phase = Tau * t;
            float sway = Mathf.Sin(phase * .25f);
            return .25f * Mathf.Sin(phase * 43 + sway) + .19f * Mathf.Sin(phase * 43.625f)
                + .11f * Mathf.Sin(phase * 86.125f - sway)
                + .065f * Mathf.Sin(phase * 129.5f + 2 * sway) + .032f * Mathf.Sin(phase * 184.25f);
        }

        static float Relay(float t) =>
            .53f * Mathf.Sin(Tau * 78 * t) * Mathf.Exp(-17 * t)
            + .24f * Mathf.Sin(Tau * 955 * t) * Mathf.Exp(-110 * t);

        static float Lock(float t)
        {
            float knock = Mathf.Max(0, t - .075f);
            float ring = .13f * Mathf.Sin(Tau * 392 * t) + .09f * Mathf.Sin(Tau * 619 * t)
                + .07f * Mathf.Sin(Tau * 1031 * t);
            return ring * Mathf.Exp(-8 * t) + .16f * Mathf.Sin(Tau * 145 * t) * Mathf.Exp(-28 * t)
                + .49f * Mathf.Sin(Tau * 49 * knock + 6 * (1 - Mathf.Exp(-44 * knock))) * Mathf.Exp(-6 * knock)
                + .14f * Mathf.Sin(Tau * 99 * knock) * Mathf.Exp(-5 * knock);
        }

        void OnDisable()
        {
            shadow?.Stop();
            Shader.SetGlobalVector(Pressure, Vector4.zero);
        }

        void OnDestroy()
        {
            shadow?.Dispose();
            if (drone) Destroy(drone.clip);
            if (clock) Destroy(clock.clip);
            if (latch) Destroy(latch.clip);
        }
    }
}
