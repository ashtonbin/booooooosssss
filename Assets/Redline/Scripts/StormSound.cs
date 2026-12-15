using UnityEngine;

namespace Redline
{
    // Render these short textures once on first entry. The fixed set of voices
    // is reused across retries and never shares filters with the car or horn.
    sealed class StormSound : System.IDisposable
    {
        const int Rate = 22050;
        readonly GameObject room;
        readonly AudioClip spray;
        readonly AudioSource rain;
        readonly AudioSource[] voices;
        readonly AudioLowPassFilter roof;
        bool paused;
        float fade;

        internal StormSound(Transform parent)
        {
            room = new GameObject("Storm acoustics");
            room.transform.SetParent(parent, false);
            spray = Rain();
            rain = Voice("Rain", spray, true);
            voices = new[] { rain };
            roof = rain.gameObject.AddComponent<AudioLowPassFilter>();
        }

        AudioSource Voice(string name, AudioClip clip, bool loop = false)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(room.transform, false);
            var source = obj.AddComponent<AudioSource>();
            source.clip = clip;
            source.playOnAwake = false;
            source.loop = loop;
            source.volume = 0;
            return source;
        }

        internal void Begin()
        {
            paused = false;
            fade = 0;
            rain.Play();
        }

        internal void SetPaused(bool value)
        {
            if (paused == value) return;
            paused = value;
            foreach (var voice in voices)
                if (paused) voice.Pause(); else voice.UnPause();
        }

        internal void Mix(float master, float intensity, float gust, float shelter)
        {
            fade = Mathf.Min(1, fade + Time.deltaTime * 1.8f);
            float outdoor = 1 - shelter;
            float gain = master * fade;
            roof.cutoffFrequency = 340 + 9600 * outdoor * outdoor;
            rain.volume = gain * (.032f + .069f * intensity) * (.11f + .89f * outdoor);
        }

        internal void Stop()
        {
            foreach (var voice in voices)
                if (voice) { voice.Stop(); voice.volume = 0; }
        }

        public void Dispose()
        {
            Stop();
            Object.Destroy(spray);
            if (room) Object.Destroy(room);
        }

        static AudioClip Clip(string name, float[] pcm, int channels = 1)
        {
            var clip = AudioClip.Create(name, pcm.Length / channels, channels, Rate, false);
            clip.SetData(pcm, 0);
            return clip;
        }

        // Independent left/right patter above a soft bed of filtered spray.
        static AudioClip Rain()
        {
            var pcm = new float[Rate * 3 * 2];
            var noise = new System.Random(716);
            for (int c = 0; c < 2; c++)
            {
                float spray = 0, fall = 0, tap = 0;
                for (int i = c; i < pcm.Length; i += 2)
                {
                    float n = (float)noise.NextDouble() * 2 - 1;
                    spray += .43f * (n - spray);
                    fall += .053f * (spray - fall);
                    tap = Mathf.Abs(n) > .993f ? .6f : tap * .972f;
                    pcm[i] = (spray - fall) * (.38f + tap);
                }
            }
            return Clip("Spray and patter", pcm, 2);
        }

    }
}
