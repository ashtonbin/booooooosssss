using System.Threading;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Redline
{
    /// <summary>
    /// Plays only the current vehicle's recorded RPM bank. A missing bank is silent.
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
        internal volatile float PlaybackRate = 1f;
        internal volatile bool VoidMuffled;
        float voidLow, voidLow2, voidPole;
        volatile bool paused;
        int shiftSerial;
        VehicleSpec loadedSpec;
        volatile SampledEngineDsp sampled;
        SampledEngineDsp rendering;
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
        public bool HasRecordedLimiter { get; private set; }

        void Awake()
        {
            int rate = AudioSettings.outputSampleRate;
            if (rate <= 0) rate = 48000;
            earlyDelay = (int)(rate * .044f);
            sideDelay = (int)(rate * .087f);
            lateDelay = (int)(rate * .153f);
            tunnelDelay = new float[lateDelay + 1];
            roomSlew = 1 - (float)System.Math.Exp(-1.0 / (.065 * rate));
            roomLowPass = 1 - (float)System.Math.Exp(-2 * System.Math.PI * 790 / rate);
            voidPole = 1 - (float)System.Math.Exp(-2 * System.Math.PI * 435 / rate);
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.priority = 0;
            source.volume = 1f;
            source.loop = true;
            // A looping silent carrier keeps OnAudioFilterRead running on every platform.
            carrier = AudioClip.Create("Engine playback carrier", 2048, 2, rate, false);
            source.clip = carrier;
            source.Play();
        }

        public void ConfigureVehicle(VehicleSpec spec)
        {
            if (loadedSpec == spec) return;
            string folder = spec.AudioFolder;
            var loops = new List<EngineSampleLoop>();
            int blowerCount = 0;
            EngineSampleLoop limiter = null;
            foreach (AudioClip clip in Resources.LoadAll<AudioClip>(folder))
            {
                try
                {
                    if (spec.HasLimiter && clip.name == "limiter")
                    {
                        limiter = new EngineSampleLoop(ReadMono(clip), clip.frequency, RedeyeCar.RedlineRpm, spec.LimiterGain, 0f);
                        continue;
                    }
                    if (!clip.name.StartsWith("rpm_", System.StringComparison.Ordinal)) continue;
                    string suffix = clip.name.Substring(4);
                    if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int referenceRpm)
                        || loops.Exists(loop => loop.ReferenceRpm == referenceRpm)) continue;
                    AudioClip blowerClip = Resources.Load<AudioClip>(folder + "/blower_" + suffix);
                    float[] blower = null;
                    if (blowerClip != null && blowerClip.samples == clip.samples && blowerClip.frequency == clip.frequency)
                        blower = ReadMono(blowerClip);
                    // These recordings already have phase-matched loop seams.
                    loops.Add(new EngineSampleLoop(ReadMono(clip), clip.frequency, referenceRpm, 1f, 0f, blower));
                    if (blower != null) blowerCount++;
                }
                catch (System.ArgumentException error)
                {
                    Debug.LogWarning($"Skipping {folder}/{clip.name}. {error.Message}", clip);
                }
            }
            RecordedLoopCount = loops.Count;
            SeparatedBlowerLoopCount = blowerCount;
            HasRecordedLimiter = limiter != null;
            int rate = AudioSettings.outputSampleRate;
            sampled = loops.Count == 0 ? null : new SampledEngineDsp(rate > 0 ? rate : 48000,
                loops.ToArray(), spec.ShiftSeconds, limiter, spec.TopMps, spec.LaunchAudioSeconds);
            loadedSpec = spec;
        }

        static float[] ReadMono(AudioClip clip)
        {
            if (clip.loadType != AudioClipLoadType.DecompressOnLoad)
                throw new System.ArgumentException("Set the audio import mode to Decompress On Load.");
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
        internal float TunnelAcoustics => targetTunnelRoom;

        void OnAudioFilterRead(float[] data, int channels)
        {
            // Never access Unity objects, allocate, log, or acquire locks on the audio thread.
            SampledEngineDsp recording = sampled;
            if (recording != rendering)
            {
                // Do not carry tunnel reflections across vehicle changes.
                System.Array.Clear(tunnelDelay, 0, tunnelDelay.Length);
                tunnelMix = roomLow = 0;
                voidLow = voidLow2 = 0;
                rendering = recording;
            }
            if (recording == null)
            {
                System.Array.Clear(data, 0, data.Length);
                lastBlockPeak = 0;
                return;
            }
            recording.Render(data, channels, targetRpm, targetThrottle, targetLoad, targetSpeed,
                targetSlip, Muted ? 0f : MasterVolume, RumbleVolume, WhineVolume, paused, Volatile.Read(ref shiftSerial), PlaybackRate);
            float peak = 0;
            float engineVolume = EngineVolume;
            // The recorded engine is mono at this point. Filter once per frame,
            // downstream of the gearbox and sample cursors, only on the fourth stage.
            if (VoidMuffled && channels > 0)
            {
                engineVolume *= .32f;
                for (int i = 0; i <= data.Length - channels; i += channels)
                {
                    voidLow += (data[i] - voidLow) * voidPole;
                    voidLow2 += (voidLow - voidLow2) * voidPole;
                    for (int c = 0; c < channels; c++) data[i + c] = voidLow2;
                }
            }
            else voidLow = voidLow2 = 0;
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
            // The filter runs on the recording before the engine volume control.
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
