using UnityEngine;

namespace Redline
{
    // The listener fade in VoidStage silences both loops during blackouts.
    sealed class VoidSound : System.IDisposable
    {
        const int Rate = 16000;
        const float Tau = 2 * Mathf.PI;
        readonly RedlineBootstrap game;
        readonly GameObject room;
        readonly AudioSource air, chainsmoker, impact;
        readonly AudioSource[] voices;
        readonly AudioClip[] clips = new AudioClip[3];
        readonly System.Random random = new System.Random();
        float weight;
        bool held, active;

        public VoidSound(RedlineBootstrap owner, Transform road)
        {
            game = owner;
            // Keep these sources separate from the low-pass on the traffic horn.
            room = new GameObject("Void acoustics");
            room.transform.SetParent(road, false);
            air = Voice(0, "Still air", 17);
            chainsmoker = Voice(1, "Intake", 14);
            // Unity also lowers the frequency of the original 75–90 Hz source.
            chainsmoker.pitch = .65f;
            impact = room.AddComponent<AudioSource>();
            impact.playOnAwake = false;
            impact.loop = false;
            impact.clip = clips[2] = MakeImpact();
            voices = new[] { air, chainsmoker, impact };
        }

        public void Begin()
        {
            active = true;
            game.Car.Engine.VoidMuffled = true;
            weight = 0;
            foreach (var voice in voices)
            {
                voice.volume = 0;
                if (!voice.loop) continue;
                voice.timeSamples = random.Next(voice.clip.samples);
                voice.Play();
            }
        }

        public void Tick(float time, float approach, float proximity, float surge = 0, float fade = 1)
        {
            if (!active) return;
            if (game.Paused != held)
            {
                held = game.Paused;
                foreach (var voice in voices)
                    if (held) voice.Pause(); else voice.UnPause();
            }
            if (held) return;

            float master = game.Muted ? 0 : game.Master * Mathf.SmoothStep(0, 1, time * .5f) * fade;
            // The first breath precedes the hands. Follow the real gap, easing
            // out behind the retreating lip even if the driver brakes.
            float pressure = approach * (.28f + .72f * proximity);
            weight = Mathf.Lerp(weight, pressure, 1 - Mathf.Exp(-Time.deltaTime * 2.4f));
            air.volume = master * .045f * (1 - .82f * weight);
            // Retain the -12 dB chase ceiling except for the brief catch accent.
            float intensity = weight * (.62f + .38f * weight);
            chainsmoker.volume = master * (.251f + .086f * surge) * (intensity > .0001f ? intensity : 0);
            impact.volume = master;
        }

        public void Land(int side, float strength)
        {
            if (!active || held || game.Muted) return;
            impact.pitch = .94f + .11f * (float)random.NextDouble();
            impact.panStereo = side * .10f;
            float gain = .27f + .035f * (float)random.NextDouble();
            impact.PlayOneShot(impact.clip, gain * strength);
        }

        public void Stop()
        {
            if (!active) return;
            active = held = false;
            if (game && game.Car && game.Car.Engine) game.Car.Engine.VoidMuffled = false;
            foreach (var voice in voices)
                if (voice) { voice.Stop(); voice.volume = 0; }
        }

        public void Dispose()
        {
            Stop();
            foreach (var clip in clips) if (clip) Object.Destroy(clip);
            if (room) Object.Destroy(room);
        }

        AudioSource Voice(int index, string title, int seconds)
        {
            var source = room.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            int frames = Rate * seconds;
            var clip = clips[index] = AudioClip.Create(title, frames, 2, Rate, false);
            clip.SetData(Render(index, frames), 0);
            source.clip = clip;
            return source;
        }

        // Damped resonators driven by noise rather than a sequence of notes.
        struct Mode
        {
            readonly float step, damping;
            float low, band;
            public Mode(float hz, float loss)
            {
                step = 2 * Mathf.Sin(Mathf.PI * hz / Rate);
                damping = loss;
                low = band = 0;
            }
            public float Push(float force, float bend = 1)
            {
                float k = step * bend;
                low += k * band;
                band += k * (force - low - damping * band);
                return band;
            }
        }

        // A short pressure wave, rounded at both ends. The falling fundamental
        // carries the weight, with a little low, filtered turbulence above it.
        static AudioClip MakeImpact()
        {
            var pcm = new float[Rate * 43 / 100];
            var clip = AudioClip.Create("Chainsmoker impact", pcm.Length, 1, Rate, false);
            var rng = new System.Random(4481);
            var pressure = new Mode(104, .72f);
            for (int i = 0; i < pcm.Length; ++i)
            {
                float t = i / (float)Rate;
                float phase = Tau * (33*t + 2.4f * (1 - Mathf.Exp(-19*t)));
                float envelope = Mathf.SmoothStep(0, 1, t / .016f) * Mathf.Exp(-8*t)
                    * Mathf.SmoothStep(0, 1, (.43f - t) / .09f);
                float air = pressure.Push((float)rng.NextDouble() - .5f);
                float body = Mathf.Sin(phase) + .29f * Mathf.Sin(2.03f*phase) + 1.35f*air;
                pcm[i] = envelope * body / Mathf.Sqrt(1 + body * body);
            }
            clip.SetData(pcm, 0);
            return clip;
        }

        static float[] Render(int index, int frames)
        {
            var pcm = new float[frames * 2];
            if (index == 0)
            {
                // Whole cycles, including the slow drift, meet at both ends.
                for (int i = 0; i < frames; ++i)
                {
                    float p = Tau * i / frames;
                    float a = p * 817 + .76f * Mathf.Sin(p * 3) + .41f * Mathf.Sin(p);
                    float bed = (.19f + .022f * Mathf.Cos(2 * p)) * Mathf.Sin(a);
                    pcm[2*i] = pcm[2*i+1] = bed + .035f * Mathf.Sin(2 * a + .74f * Mathf.Sin(p));
                }
                return pcm;
            }

            // One continuous, air-driven bellow. The unstable low fundamental
            // drives the throat and the aspirated upper resonance together.
            var rng = new System.Random(8634);
            var breath = new Mode(83, .55f);
            var throat = new Mode(294, .28f);
            var howl = new Mode(560, .041f);
            float peak = .01f, phase = 0, low = 0, dark = 0;
            const int blend = Rate;
            for (int i = 0; i < frames + blend; ++i)
            {
                float t = i / (float)Rate;
                float air = (float)rng.NextDouble() - .5f;
                float surge = Mathf.Sin(1.61f*t + 1.4f*Mathf.Sin(2.42f*t) + .67f*Mathf.Sin(.59f*t));
                float chest = breath.Push(air);
                phase += Tau / Rate * (82 + 6*surge + 3*Mathf.Sin(5.1f*t) + 72*chest);
                if (phase > Tau) phase -= Tau;
                float rasp = Mathf.Sin(phase + .38f*Mathf.Sin(2*phase)) + .38f*Mathf.Sin(2*phase);
                float wind = air * (.7f + .38f*rasp);
                float draw = .5f + .5f*Mathf.Sin(2.04f*t + 1.2f*Mathf.Sin(1.25f*t) + .45f*surge);
                float cavity = .78f + .36f*draw + .09f*surge;
                float rush = throat.Push(wind) + (.15f + .66f*draw) * howl.Push(wind, cavity);
                float voice = .51f*rasp + 2.85f*chest + (1.13f + .96f*draw)*rush;
                // Soft saturation followed by two poles, before slowing the clip.
                low += .31f * (voice / (1 + Mathf.Abs(voice)) - low);
                dark += .31f * (low - dark);
                float sample = dark * (.83f + .13f*surge + .04f*Mathf.Sin(39*t + 9*surge));
                int n = (i % frames) * 2;
                float left = sample, right = sample;
                if (i >= 3561)
                {
                    left += .17f * pcm[(n - 2*2453 + pcm.Length) % pcm.Length + 1];
                    right += .19f * pcm[(n - 2*3561 + pcm.Length) % pcm.Length];
                }
                // Continue past the join, folding the extra second into the
                // beginning. The last frame now flows directly into frame zero.
                if (i >= frames)
                {
                    float mix = (i - frames) * (.25f * Tau / blend);
                    left = left * Mathf.Cos(mix) + pcm[n] * Mathf.Sin(mix);
                    right = right * Mathf.Cos(mix) + pcm[n+1] * Mathf.Sin(mix);
                }
                pcm[n] = left;
                pcm[n+1] = right;
                peak = Mathf.Max(peak, Mathf.Max(Mathf.Abs(left), Mathf.Abs(right)));
            }
            float scale = .56f / peak;
            for (int i = 0; i < pcm.Length; i++) pcm[i] *= scale;
            DriveChainsmoker(pcm, frames);
            return pcm;
        }

        // Process the finished loop once. At .65 playback the two drive
        // bands land at 55 Hz and 143 Hz. Prime them from the tail so
        // neither the bass nor the saturation envelope resets at the seam.
        static void DriveChainsmoker(float[] pcm, int frames)
        {
            for (int channel = 0; channel < 2; channel++)
            {
                var bass = new Mode(85, .84f);
                var growl = new Mode(220, .65f);
                float envelope = 0;
                for (int i = -Rate / 4; i < frames; i++)
                {
                    int n = 2 * (i < 0 ? frames + i : i) + channel;
                    float dry = pcm[n];
                    float low = bass.Push(dry);
                    float grit = growl.Push(dry);
                    float force = Mathf.Abs(low);
                    envelope += (force - envelope) * (force > envelope ? .023f : .002f);
                    float drive = (dry + .68f * low + .38f * grit) * (3.6f + 9 * envelope);
                    // Bounded soft clipping keeps the original attack underneath.
                    float wet = drive / Mathf.Sqrt(1 + drive * drive);
                    if (i >= 0) pcm[n] = .34f * dry + .36f * wet;
                }
            }
        }
    }
}
