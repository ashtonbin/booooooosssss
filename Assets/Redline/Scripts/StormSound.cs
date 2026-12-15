using UnityEngine;

namespace Redline
{
    // Render these short textures once on first entry. The fixed set of voices
    // is reused across retries and never shares filters with the car or horn.
    sealed class StormSound : System.IDisposable
    {
        const int Rate = 22050;
        readonly GameObject room;
        readonly AudioClip spray, windLoop, thunder;
        readonly AudioSource rain, wind, distant, close;
        readonly AudioSource[] voices;
        readonly AudioLowPassFilter roof;
        bool paused;
        float fade;

        internal StormSound(Transform parent)
        {
            room = new GameObject("Storm acoustics");
            room.transform.SetParent(parent, false);
            spray = Rain();
            windLoop = Wind();
            thunder = ThunderRoll();
            rain = Voice("Rain", spray, true);
            wind = Voice("Crosswind", windLoop, true);
            distant = Voice("Distant roll", thunder);
            close = Voice("Ground strike", thunder);
            voices = new[] { rain, wind, distant, close };
            // Separate the near crack from the much darker, delayed cloud roll.
            distant.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 460;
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
            wind.Play();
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
            wind.volume = gain * (.022f + .14f * intensity) * (.5f + .79f * gust) * (.19f + .81f * outdoor);
            wind.panStereo = (gust - .5f) * .85f;
            distant.volume = gain * (.23f + .77f * outdoor);
            close.volume = gain * (.05f + .95f * outdoor);
        }

        internal void Thunder(float pan, float power, bool strike, float pitch)
        {
            var voice = strike ? close : distant;
            voice.pitch = strike ? pitch : .82f * pitch;
            voice.panStereo = pan * .57f;
            voice.PlayOneShot(voice.clip, power);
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
            Object.Destroy(windLoop);
            Object.Destroy(thunder);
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

        static AudioClip Wind()
        {
            var pcm = new float[Rate * 5];
            var noise = new System.Random(314);
            float rush = 0, air = 0, bass = 0;
            // Overlap the tail with the first 46 ms to avoid a periodic dip.
            const int overlap = 1024;
            for (int i = 0; i < pcm.Length + overlap; i++)
            {
                rush += .13f * ((float)noise.NextDouble() * 2 - 1 - rush);
                air += .051f * (rush - air);
                bass += .013f * (air - bass);
                float sample = (air - bass) * 2.8f;
                int offset = i - pcm.Length;
                if (offset < 0) pcm[i] = sample;
                else pcm[offset] = Mathf.Lerp(sample, pcm[offset], offset / (float)overlap);
            }
            return Clip("Wind shear", pcm);
        }

        static AudioClip ThunderRoll()
        {
            var pcm = new float[Rate * 4];
            var noise = new System.Random(923);
            float crack = 0, mid = 0, low = 0, sub = 0, burst = 0;
            for (int i = 0; i < pcm.Length; i++)
            {
                float t = i / (float)Rate;
                float n = (float)noise.NextDouble() * 2 - 1;
                crack += .42f * (n - crack);
                mid += .082f * (crack - mid);
                low += .024f * (mid - low);
                sub += .008f * (low - sub);
                // A few reflections at uneven distances, then the rolling tail.
                if (i == 0 || i == 2870 || i == 7410 || i == 18940 || i == 27820) burst = 1;
                burst *= .99915f;
                float body = (low - sub) * (8 + 5 * burst);
                float snap = (mid * 2 + crack * .68f) * burst / (1 + t * 9);
                float envelope = Mathf.Clamp01(t * 120) * Mathf.Clamp01(1 - t * .25f);
                float wave = (body + snap) * envelope * envelope;
                pcm[i] = wave / Mathf.Sqrt(1 + wave * wave);
            }
            return Clip("Rolling thunder", pcm);
        }
    }
}
