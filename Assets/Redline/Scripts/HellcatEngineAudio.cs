using System.Threading;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Redline
{
    /// <summary>
    /// Seamless RPM/load-driven playback of the supplied engine recording.
    /// Procedural synthesis remains available when the sample bank is absent.
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(AudioSource))]
    public sealed class HellcatEngineAudio : MonoBehaviour
    {
        [Range(0f, 1f)] public float MasterVolume = 0.85f;
        [Range(0f, 1f)] public float RumbleVolume = 1f;
        [Range(0f, 1f), Tooltip("Recorded supercharger level. Zero removes the separated blower; one restores its full level.")]
        public float WhineVolume = 0.22f;
        public volatile float EngineVolume = .3f;
        [HideInInspector] public bool Muted;

        volatile float targetRpm = 850f;
        volatile float targetThrottle;
        volatile float targetLoad;
        volatile float targetSpeed;
        volatile float targetSlip;
        volatile float targetTunnelRoom;
        volatile bool paused;
        int shiftSerial;
        HellcatDsp synth;
        SampledEngineDsp sampled;
        AudioSource source;
        AudioClip carrier;
        long renderedFrames;
        float[] tunnelDelay;
        int tunnelWrite, earlyDelay, sideDelay, lateDelay;
        float tunnelMix, roomLow, roomSlew, roomLowPass;
        volatile float lastBlockPeak;
        public long RenderedFrames => Interlocked.Read(ref renderedFrames);
        public float LastBlockPeak => lastBlockPeak;
        public bool UsesRecording => sampled != null;
        public int RecordedLoopCount { get; private set; }
        public int SeparatedBlowerLoopCount { get; private set; }

        void Awake()
        {
            int rate = AudioSettings.outputSampleRate;
            if (rate <= 0) rate = 48000;
            synth = new HellcatDsp(rate);
            LoadRecording(rate);
            earlyDelay = (int)(rate * .044f);
            sideDelay = (int)(rate * .087f);
            lateDelay = (int)(rate * .153f);
            tunnelDelay = new float[lateDelay + 1];
            roomSlew = 1 - (float)System.Math.Exp(-1.0 / (.065 * rate));
            roomLowPass = 1 - (float)System.Math.Exp(-2 * System.Math.PI * 790 / rate);
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.priority = 0;
            source.volume = 1f;
            source.loop = true;
            // A looping silent carrier keeps OnAudioFilterRead running on every platform.
            carrier = AudioClip.Create("V8 procedural audio carrier", 2048, 2, rate, false);
            source.clip = carrier;
            source.Play();
        }

        void LoadRecording(int outputRate)
        {
            var loops = new List<EngineSampleLoop>();
            foreach (AudioClip clip in Resources.LoadAll<AudioClip>("EngineAudio"))
            {
                if (!clip.name.StartsWith("rpm_")) continue;
                if (!float.TryParse(clip.name.Substring(4), NumberStyles.Float, CultureInfo.InvariantCulture, out float referenceRpm)) continue;
                float[] mono = ReadMono(clip);
                if (mono == null) continue;
                AudioClip blowerClip = Resources.Load<AudioClip>("EngineAudio/blower_" + clip.name.Substring(4));
                float[] blower = null;
                if (blowerClip != null && blowerClip.samples == clip.samples && blowerClip.frequency == clip.frequency)
                    blower = ReadMono(blowerClip);
                if (blower != null) SeparatedBlowerLoopCount++;
                // Extraction already matches phase and crossfades the splice.
                // Both stems use the full recording's normalization and playback phase.
                loops.Add(new EngineSampleLoop(mono, clip.frequency, referenceRpm, 1f, 0f, blower));
            }
            RecordedLoopCount = loops.Count;
            if (loops.Count > 0) sampled = new SampledEngineDsp(outputRate, loops.ToArray());
        }

        static float[] ReadMono(AudioClip clip)
        {
            var raw = new float[clip.samples * clip.channels];
            if (!clip.GetData(raw, 0)) return null;
            var mono = new float[clip.samples];
            for (int frame = 0; frame < mono.Length; frame++)
            {
                float sum = 0;
                for (int channel = 0; channel < clip.channels; channel++) sum += raw[frame * clip.channels + channel];
                mono[frame] = sum / clip.channels;
            }
            return mono;
        }

        public void SetState(float rpm, float throttle, float load, float speedMetersPerSecond, float slip)
        {
            targetRpm = Mathf.Clamp(rpm, 650f, 6900f);
            targetThrottle = Mathf.Clamp01(throttle);
            targetLoad = Mathf.Clamp01(load);
            targetSpeed = Mathf.Abs(speedMetersPerSecond);
            targetSlip = Mathf.Clamp01(slip);
        }

        public void TriggerShift() { Interlocked.Increment(ref shiftSerial); }
        public void SetPaused(bool value) { paused = value; }
        public void SetTunnelAcoustics(float amount) { targetTunnelRoom = Mathf.Clamp01(amount); }

        void OnAudioFilterRead(float[] data, int channels)
        {
            // Never access Unity objects, allocate, log, or acquire locks on the audio thread.
            HellcatDsp engine = synth;
            if (engine == null) return;
            SampledEngineDsp recording = sampled;
            float master = Muted ? 0f : MasterVolume;
            if (recording != null)
                recording.Render(data, channels, targetRpm, targetThrottle, targetLoad, targetSpeed,
                    targetSlip, master, RumbleVolume, WhineVolume, paused, Volatile.Read(ref shiftSerial));
            else
                engine.Render(data, channels, targetRpm, targetThrottle, targetLoad, targetSpeed,
                    targetSlip, master, RumbleVolume, WhineVolume, paused, Volatile.Read(ref shiftSerial));
            float peak = 0;
            float engineVolume = EngineVolume;
            float roomGoal = paused || Muted ? 0 : targetTunnelRoom;
            if (channels > 0 && (roomGoal > 0 || tunnelMix > .0001f))
            {
                peak = ApplyTunnelRoom(data, channels, engineVolume, roomGoal);
            }
            else
            {
                for (int i = 0; i < data.Length; i++)
                {
                    data[i] *= engineVolume;
                    peak = System.Math.Max(peak, System.Math.Abs(data[i]));
                }
            }
            lastBlockPeak = peak;
            if (channels > 0) Interlocked.Add(ref renderedFrames, data.Length / channels);
        }

        float ApplyTunnelRoom(float[] data, int channels, float engineVolume, float roomGoal)
        {
            // Short, damped reflections off each wall and the longer tunnel behind the car.
            // The filter runs on the existing engine signal before the Hellcat volume control.
            float peak = 0;
            int frames = data.Length / channels;
            for (int frame = 0; frame < frames; frame++)
            {
                int index = frame * channels;
                float dry = 0;
                for (int channel = 0; channel < channels; channel++) dry += data[index + channel];
                dry /= channels;
                tunnelMix += (roomGoal - tunnelMix) * roomSlew;
                roomLow += (dry - roomLow) * roomLowPass;
                float early = ReadTunnelDelay(earlyDelay);
                float side = ReadTunnelDelay(sideDelay);
                float late = ReadTunnelDelay(lateDelay);
                tunnelDelay[tunnelWrite] = roomLow * tunnelMix + late * .23f;
                if (++tunnelWrite == tunnelDelay.Length) tunnelWrite = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    float reflection = channels == 1 ? .20f * (early + side)
                        : channel % 2 == 0 ? .27f * early + .13f * side : .13f * early + .27f * side;
                    float sample = data[index + channel] * (1 - .22f * tunnelMix)
                        + (reflection + .17f * late) * tunnelMix;
                    sample = System.Math.Max(-1f, System.Math.Min(1f, sample)) * engineVolume;
                    data[index + channel] = sample;
                    peak = System.Math.Max(peak, System.Math.Abs(sample));
                }
            }
            return peak;
        }

        float ReadTunnelDelay(int delay)
        {
            int tap = tunnelWrite - delay;
            return tunnelDelay[tap >= 0 ? tap : tap + tunnelDelay.Length];
        }

        void OnDestroy()
        {
            if (source != null) source.Stop();
            if (carrier != null) Destroy(carrier);
        }
    }
}
