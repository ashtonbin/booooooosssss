using UnityEngine;

namespace Redline
{
    /// <summary>One passing mass, with a low shared core and a trailing stereo wake.</summary>
    public sealed class OverheadAudio : System.IDisposable
    {
        const int Rate = 16000;
        const int Frames = 7 * Rate;
        const float RadiansPerHz = Mathf.PI * 2 / Rate;
        readonly AudioSource source;
        readonly AudioClip clip;
        bool active, held;
        float previous;

        public OverheadAudio(GameObject owner)
        {
            var child = new GameObject("Overhead passage");
            child.transform.SetParent(owner.transform, false);
            source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            clip = AudioClip.Create("Air displacement", Frames, 2, Rate, false);
            clip.SetData(Render(), 0);
            source.clip = clip;
        }

        public void Update(float phase, float direction, float volume, bool paused)
        {
            if (phase < 0 || phase >= 1)
            {
                if (active) source.Stop();
                active = held = false;
                return;
            }

            source.volume = .27f * Mathf.Clamp01(volume);
            source.panStereo = direction * Mathf.Lerp(-.68f, .68f, Rise(phase, .21f, .79f));
            if (paused)
            {
                if (active && !held) source.Pause();
                held = active;
                return;
            }

            if (!active || phase < previous - .1f)
            {
                source.timeSamples = (int)(phase * Frames);
                source.Play();
                active = true;
            }
            else if (held) source.UnPause();
            held = false;
            previous = phase;
        }

        static float Rise(float t, float start, float end)
        {
            float x = Mathf.Clamp01((t - start) / (end - start));
            return x * x * (3 - 2 * x);
        }

        // Different filter time constants separate the air rush from the low rolling thunder.
        struct Wind
        {
            float fast, slow;
            public float Sample(float noise)
            {
                fast += .31f * (noise - fast);
                slow += .039f * (fast - slow);
                return fast - slow;
            }
        }

        static float Noise(ref uint seed)
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            return (seed & 65535) / 32768f - 1;
        }

        // Bake once at level load. No synthesis or allocations during an encounter.
        static float[] Render()
        {
            var stereo = new float[Frames * 2];
            uint seed = 0x71c588b3;
            Wind left = default, right = default;
            float pressure = 0, drift = 0, phase = 0, howl = 0;
            for (int i = 0; i < Frames; i++)
            {
                float t = i / (float)Frames;
                float approach = Rise(t, 0, .47f);
                float crossing = Rise(t, .425f, .58f);
                float retreat = 1 - Rise(t, .51f, .98f);
                float swell = approach * retreat;
                float gust = Rise(t, .30f, .52f) * (1 - Rise(t, .56f, .87f));
                float shock = Rise(t, .49f, .54f) * (1 - Rise(t, .54f, .66f));

                pressure += .028f * (Noise(ref seed) - pressure);
                drift += .008f * (pressure - drift);
                float rumble = pressure - drift;
                // An approaching harmonic strain pitches down as the shadow overtakes the car.
                phase += RadiansPerHz * (39 + 18 * approach - 23 * crossing + 32 * drift);
                howl += RadiansPerHz * (153 + 32 * approach - 62 * crossing + 75 * drift);
                float body = (.21f + .12f * shock) * Mathf.Sin(phase)
                    + .105f * Mathf.Sin(phase * 2.013f) + .066f * Mathf.Sin(howl)
                    + (1.08f + shock) * rumble;
                float core = body * swell;
                float air = .22f * gust + .08f * swell;
                int n = 2 * i;
                stereo[n] = core + air * left.Sample(Noise(ref seed));
                stereo[n+1] = core + air * right.Sample(Noise(ref seed));
                // Stagger the far reflections so the wake spreads out behind the bass.
                if (i >= 2368)
                {
                    float tail = (1 - Rise(t, .84f, 1)) * (.12f + .24f * crossing);
                    stereo[n] += tail * stereo[n - 2*1729 + 1];
                    stereo[n+1] += tail * stereo[n - 2*2368];
                }
            }
            return stereo;
        }

        public void Dispose()
        {
            if (source) Object.Destroy(source.gameObject);
            if (clip) Object.Destroy(clip);
        }
    }
}
