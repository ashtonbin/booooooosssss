using System;

namespace Redline
{
    /// <summary>
    /// An immutable mono recording of a reasonably steady engine speed. Construct on
    /// the main/loading thread. Arrays are copied, DC is removed, and each recording
    /// is balanced to the same RMS so changing RPM bands does not change loudness.
    /// </summary>
    public sealed class EngineSampleLoop
    {
        readonly float[] samples, blower;
        readonly int overlap;
        internal readonly double NormalizationGain;
        public int SampleRate { get; }
        public float ReferenceRpm { get; }
        public int SampleCount => samples.Length;
        public int PlaybackLength => samples.Length - overlap;

        public EngineSampleLoop(float[] mono, int sampleRate, float referenceRpm,
            float gain = 1f, float seamMilliseconds = 10f, float[] blowerMono = null)
        {
            if (mono == null || mono.Length < 128)
                throw new ArgumentException("An engine loop needs at least 128 mono samples.", nameof(mono));
            if (sampleRate < 8000 || sampleRate > 192000)
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            if (float.IsNaN(referenceRpm) || float.IsInfinity(referenceRpm) || referenceRpm < 300 || referenceRpm > 12000)
                throw new ArgumentOutOfRangeException(nameof(referenceRpm));
            if (float.IsNaN(gain) || float.IsInfinity(gain) || gain <= 0 || gain > 8)
                throw new ArgumentOutOfRangeException(nameof(gain));
            if (float.IsNaN(seamMilliseconds) || float.IsInfinity(seamMilliseconds) || seamMilliseconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seamMilliseconds));
            if (blowerMono != null && blowerMono.Length != mono.Length)
                throw new ArgumentException("Blower and engine recordings must have matching lengths.", nameof(blowerMono));

            samples = new float[mono.Length];
            double mean = 0;
            for (int i = 0; i < mono.Length; i++)
            {
                if (float.IsNaN(mono[i]) || float.IsInfinity(mono[i]))
                    throw new ArgumentException("Engine samples must be finite.", nameof(mono));
                mean += mono[i];
            }
            mean /= mono.Length;
            double energy = 0;
            for (int i = 0; i < mono.Length; i++)
            {
                double value = mono[i] - mean;
                samples[i] = (float)value;
                energy += value * value;
            }
            double rms = Math.Sqrt(energy / mono.Length);
            if (rms < 0.00001)
                throw new ArgumentException("An engine loop cannot be silent or constant DC.", nameof(mono));

            SampleRate = sampleRate;
            ReferenceRpm = referenceRpm;
            if (blowerMono != null)
            {
                blower = new float[mono.Length];
                double blowerMean = 0;
                for (int i = 0; i < blower.Length; i++)
                {
                    if (float.IsNaN(blowerMono[i]) || float.IsInfinity(blowerMono[i]))
                        throw new ArgumentException("Blower samples must be finite.", nameof(blowerMono));
                    blowerMean += blowerMono[i];
                }
                blowerMean /= blower.Length;
                for (int i = 0; i < blower.Length; i++) blower[i] = (float)(blowerMono[i] - blowerMean);
                // Normalize the exhaust, not the full microphone recording. Otherwise
                // a strong blower tone makes the V8 disappear when that stem is lowered.
                double exhaustEnergy = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    double exhaust = samples[i] - blower[i];
                    exhaustEnergy += exhaust * exhaust;
                }
                rms = Math.Max(rms * .1, Math.Sqrt(exhaustEnergy / samples.Length));
            }
            NormalizationGain = Math.Min(32, .20 * gain / rms);
            overlap = Math.Min(mono.Length / 8, (int)(sampleRate * seamMilliseconds / 1000f));
            if (overlap < 2) overlap = 0;
        }

        static float Interpolate(float[] source, double position)
        {
            int index = (int)position;
            double fraction = position - index;
            int next = index + 1;
            if (next >= source.Length) next = 0;
            return (float)(source[index] + (source[next] - source[index]) * fraction);
        }

        internal double Read(double position)
        {
            return ReadStem(samples, position);
        }

        internal double ReadBlower(double position)
        {
            return blower == null ? 0 : ReadStem(blower, position);
        }

        double ReadStem(float[] source, double position)
        {
            if (overlap == 0) return Interpolate(source, position) * NormalizationGain;
            // Play from the end of the head overlap through the tail, then blend the
            // tail into that same head. Both sides of the wrap therefore join at the
            // same source position; there is no fade to silence or restart transient.
            int fadeStart = samples.Length - overlap * 2;
            if (position < fadeStart) return Interpolate(source, position + overlap) * NormalizationGain;
            double blend = (position - fadeStart) / overlap;
            blend = blend * blend * (3 - 2 * blend);
            double tail = Interpolate(source, position + overlap);
            double head = Interpolate(source, position - fadeStart);
            return (tail + (head - tail) * blend) * NormalizationGain;
        }
    }

    /// <summary>
    /// Continuous, allocation-free engine playback. Source recordings are resampled
    /// by engine RPM, blended between RPM bands, and shaped by load and throttle.
    /// This renders the recording as an instrument rather than replaying a pull clip.
    /// No Unity objects are used here. Render must have exactly one owning DSP thread.
    /// </summary>
    public sealed class SampledEngineDsp
    {
        const double Tau = Math.PI * 2;
        readonly EngineSampleLoop[] bank;
        readonly double[] positions, gains;
        readonly double outputRate, rpmSlew, controlSlew, volumeSlew, blendSlew;
        double rpm = 850, throttle, load, volume, rumble = 1, whine = .22;
        double low, bass, dc, shiftRemaining, shiftGain = 1;
        int lastShiftSerial;

        public int LoopCount => bank.Length;
        public float MinimumReferenceRpm => bank[0].ReferenceRpm;
        public float MaximumReferenceRpm => bank[bank.Length - 1].ReferenceRpm;
        public float CurrentRpm => (float)rpm;

        public SampledEngineDsp(int outputSampleRate, EngineSampleLoop[] loops)
        {
            if (outputSampleRate < 8000 || outputSampleRate > 192000)
                throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
            if (loops == null || loops.Length == 0)
                throw new ArgumentException("Provide at least one engine recording.", nameof(loops));
            bank = (EngineSampleLoop[])loops.Clone();
            foreach (EngineSampleLoop loop in bank)
                if (loop == null) throw new ArgumentException("Engine bank contains a null loop.", nameof(loops));
            Array.Sort(bank, (a, b) => a.ReferenceRpm.CompareTo(b.ReferenceRpm));
            for (int i = 1; i < bank.Length; i++)
                if (bank[i].ReferenceRpm <= bank[i - 1].ReferenceRpm)
                    throw new ArgumentException("Each engine loop needs a distinct reference RPM.", nameof(loops));

            positions = new double[bank.Length];
            gains = new double[bank.Length];
            gains[0] = 1;
            outputRate = outputSampleRate;
            rpmSlew = Coefficient(.025);
            controlSlew = Coefficient(.035);
            volumeSlew = Coefficient(.025);
            blendSlew = Coefficient(.025);
        }

        double Coefficient(double seconds) => 1 - Math.Exp(-1 / (outputRate * seconds));
        static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value)) return min;
            return value < min ? min : value > max ? max : value;
        }

        /// <summary>
        /// Overwrites a buffer using the same call shape as HellcatDsp. The recording
        /// is split into phase-aligned exhaust and recorded blower stems. WhineVolume
        /// scales only the blower; zero fully removes it without dulling the exhaust.
        /// </summary>
        public void Render(float[] data, int channels, float targetRpm, float targetThrottle,
            float targetLoad, float speed, float slip, float masterVolume = .85f,
            float rumbleVolume = 1f, float whineVolume = .28f, bool paused = false, int shiftSerial = 0)
        {
            if (data == null || channels < 1) return;
            double rpmGoal = Clamp(targetRpm, 650, 6900);
            double throttleGoal = Clamp(targetThrottle, 0, 1);
            double loadGoal = Clamp(targetLoad, 0, 1);
            double volumeGoal = paused ? 0 : Clamp(masterVolume, 0, 1);
            double rumbleGoal = Clamp(rumbleVolume, 0, 1);
            double whineGoal = Clamp(whineVolume, 0, 1);
            double lowSlew = 1 - Math.Exp(-Tau * 1250 / outputRate);
            double bassSlew = 1 - Math.Exp(-Tau * 190 / outputRate);
            double dcSlew = 1 - Math.Exp(-Tau * 19 / outputRate);
            double dt = 1 / outputRate;
            if (shiftSerial != lastShiftSerial)
            {
                lastShiftSerial = shiftSerial;
                shiftRemaining = .070;
            }

            int frames = data.Length / channels;
            for (int frame = 0; frame < frames; frame++)
            {
                rpm += (rpmGoal - rpm) * rpmSlew;
                throttle += (throttleGoal - throttle) * controlSlew;
                load += (loadGoal - load) * controlSlew;
                volume += (volumeGoal - volume) * volumeSlew;
                rumble += (rumbleGoal - rumble) * controlSlew;
                whine += (whineGoal - whine) * controlSlew;

                int upper = 0;
                while (upper < bank.Length - 1 && rpm > bank[upper].ReferenceRpm) upper++;
                int lower = upper > 0 ? upper - 1 : 0;
                if (rpm >= bank[bank.Length - 1].ReferenceRpm) lower = upper = bank.Length - 1;
                double amount = lower == upper ? 0 : Clamp(
                    Math.Log(rpm / bank[lower].ReferenceRpm) /
                    Math.Log(bank[upper].ReferenceRpm / bank[lower].ReferenceRpm), 0, 1);
                double lowerGain = Math.Cos(amount * Math.PI * .5);
                double upperGain = Math.Sin(amount * Math.PI * .5);
                double mixed = 0, blower = 0, gainEnergy = 0;
                for (int i = 0; i < bank.Length; i++)
                {
                    double desired = i == lower ? lowerGain : i == upper ? upperGain : 0;
                    gains[i] += (desired - gains[i]) * blendSlew;
                    gainEnergy += gains[i] * gains[i];
                    if (gains[i] > .000001)
                    {
                        double recordedBlower = bank[i].ReadBlower(positions[i]);
                        mixed += (bank[i].Read(positions[i]) - recordedBlower) * gains[i];
                        blower += recordedBlower * gains[i];
                    }
                    // Inactive loops keep running, so changing bands never starts a new
                    // snippet. Closely spaced bank RPMs keep active pitch shifts modest.
                    double pitch = Clamp(rpm / bank[i].ReferenceRpm, .10, 4);
                    positions[i] += bank[i].SampleRate / outputRate * pitch;
                    if (positions[i] >= bank[i].PlaybackLength)
                        positions[i] %= bank[i].PlaybackLength;
                }
                if (gainEnergy > .00001)
                {
                    double normalization = 1 / Math.Sqrt(gainEnergy);
                    mixed *= normalization;
                    blower *= normalization;
                }

                // The sample remains the voice. EQ adds chest weight and tames the
                // upper band without deleting the exhaust's midrange rasp.
                low += (mixed - low) * lowSlew;
                bass += (mixed - bass) * bassSlew;
                double rev = Clamp((rpm - 1400) / 5000, 0, 1);
                double presence = .04 + .30 * load * rev;
                double upperBand = (mixed - low) * (.32 + .44 * load + .18 * rev);
                double exhaust = low + upperBand + (low - bass) * presence + bass * .12;
                double loadGain = .44 + .46 * load + .12 * throttle + .18 * rev * load;
                double duckGoal = shiftRemaining > 0 ? .47 : 1;
                shiftGain += (duckGoal - shiftGain) * (shiftRemaining > 0 ? controlSlew * 4 : controlSlew * 1.5);
                shiftRemaining = Math.Max(0, shiftRemaining - dt);
                double shaped = exhaust * rumble * loadGain * shiftGain;
                dc += (shaped - dc) * dcSlew;
                // Give exhaust and blower separate headroom. Turning up the blower
                // must never compress away the V8's low-frequency body.
                double engineVoice = Math.Tanh((shaped - dc) * 1.9) * .70;
                double blowerVoice = Math.Tanh(blower * 3.0) * whine * (.35 + .65 * load)
                    * (.55 + .45 * throttle) * shiftGain * .20;
                float sample = (float)((engineVoice + blowerVoice) * volume);
                int index = frame * channels;
                for (int channel = 0; channel < channels; channel++) data[index + channel] = sample;
            }
            // Be safe even if a caller supplies a partially filled interleaved frame.
            for (int i = frames * channels; i < data.Length; i++) data[i] = 0;
        }
    }
}
