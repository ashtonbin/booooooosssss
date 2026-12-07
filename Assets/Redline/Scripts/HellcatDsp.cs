using System;

namespace Redline
{
    /// <summary>
    /// Allocation-free, engine-order sound synthesis. Pure .NET for offline audio checks.
    /// Eight combustion events over two crank revolutions feed unequal cross-plane banks.
    /// Exhaust is always the dominant layer; blower level is capped relative to it.
    /// </summary>
    public sealed class HellcatDsp
    {
        const double Tau = Math.PI * 2.0;
        // 1-8-4-3-6-5-7-2 firing order, odd/even cylinder banks.
        static readonly bool[] LeftBank = { true, false, false, true, false, true, true, false };
        readonly double sampleRate;
        readonly double stateSlew;
        readonly double rpmSlew;
        readonly double volumeSlew;
        readonly double pulseDecay;
        double rpm = 850, throttle, load, volume;
        double cycle, blowerPhase;
        double pulseLeft, pulseRight, resonanceLeft, resonanceRight;
        double resonatorVelocityLeft, resonatorVelocityRight;
        double exhaustLowLeft, exhaustLowRight, bassLeft, bassRight;
        double pink, pinkSlow, roadLow, previousThrottle;
        double dcLeft, dcRight, pop, shiftCut;
        double combustionVariation = 1.0;
        int nextEvent;
        int lastShiftSerial;
        uint random = 0x6D2B79F5;

        public HellcatDsp(int sampleRate)
        {
            this.sampleRate = Math.Max(8000, sampleRate);
            stateSlew = 1.0 - Math.Exp(-1.0 / (this.sampleRate * 0.035));
            rpmSlew = 1.0 - Math.Exp(-1.0 / (this.sampleRate * 0.022));
            volumeSlew = 1.0 - Math.Exp(-1.0 / (this.sampleRate * 0.025));
            pulseDecay = Math.Exp(-1.0 / (this.sampleRate * 0.0038));
        }

        static double Clamp(double n, double min, double max) { return n < min ? min : n > max ? max : n; }
        static double Saturate(double x) { return x / (1.0 + Math.Abs(x)); }

        double Noise()
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            return (random / 2147483648.0) - 1.0;
        }

        /// <summary>
        /// Overwrites an interleaved buffer. Only call from a single DSP/render thread.
        /// Pausing fades the output instead of cutting an arbitrary waveform sample.
        /// </summary>
        public void Render(float[] data, int channels, float targetRpm, float targetThrottle,
            float targetLoad, float speed, float slip, float masterVolume = 0.85f,
            float rumbleVolume = 1f, float whineVolume = 0.28f, bool paused = false, int shiftSerial = 0)
        {
            if (data == null || channels < 1) return;
            double rpmGoal = Clamp(targetRpm, 650, 6900);
            double throttleGoal = Clamp(targetThrottle, 0, 1);
            double loadGoal = Clamp(targetLoad, 0, 1);
            double masterGoal = paused ? 0 : Clamp(masterVolume, 0, 1);
            double rumbleGain = Clamp(rumbleVolume, 0, 1);
            // Even turning up the blower control cannot make it louder than the exhaust.
            double blowerGain = Clamp(whineVolume, 0, 1) * rumbleGain;
            double roadGain = Clamp(speed / 90.0, 0, 1) * 0.018;
            double tireGain = Clamp(slip, 0, 1) * 0.022;
            if (shiftSerial != lastShiftSerial)
            {
                lastShiftSerial = shiftSerial;
                pop = 0.40;
                shiftCut = 0.065;
            }
            if (previousThrottle > 0.65 && throttleGoal < 0.12 && rpm > 2400)
                pop = Math.Max(pop, 0.27);
            previousThrottle = throttleGoal;

            double dt = 1.0 / sampleRate;
            double subSlew = 1.0 - Math.Exp(-Tau * 170.0 / sampleRate);
            double noiseSlew = 1.0 - Math.Exp(-Tau * 1100.0 / sampleRate);
            double dcSlew = 1.0 - Math.Exp(-Tau * 17.0 / sampleRate);
            double resonatorFreqLeft = Tau * 78.0 / sampleRate;
            double resonatorFreqRight = Tau * 91.0 / sampleRate;

            for (int frame = 0; frame < data.Length; frame += channels)
            {
                rpm += (rpmGoal - rpm) * rpmSlew;
                throttle += (throttleGoal - throttle) * stateSlew;
                load += (loadGoal - load) * stateSlew;
                volume += (masterGoal - volume) * volumeSlew;
                double white = Noise();
                pink += (white - pink) * noiseSlew;
                pinkSlow += (white - pinkSlow) * 0.008;
                roadLow += (white - roadLow) * 0.045;

                // A complete four-stroke cycle is 720 degrees. Each bank's intervals
                // are irregular even though all eight events together are evenly spaced.
                cycle += (rpm / 120.0) * dt * (1.0 + pinkSlow * (0.012 - throttle * 0.008));
                if (cycle >= 1.0) { cycle -= 1.0; nextEvent = 0; }
                if (nextEvent < 8 && cycle >= nextEvent * 0.125)
                {
                    combustionVariation = 0.91 + Noise() * (0.085 - throttle * 0.035);
                    double hit = combustionVariation * (0.62 + 0.60 * load + 0.26 * throttle);
                    if (shiftCut > 0.0) hit *= 0.30;
                    if (LeftBank[nextEvent]) { pulseLeft += hit; resonatorVelocityLeft += hit * 0.035; }
                    else { pulseRight += hit; resonatorVelocityRight += hit * 0.035; }
                    nextEvent++;
                }
                pulseLeft *= pulseDecay;
                pulseRight *= pulseDecay;

                // Low exhaust-pipe resonances add chest weight without pitch-shifting
                // a short sample or replacing the engine's own RPM-dependent harmonics.
                resonatorVelocityLeft -= resonanceLeft * resonatorFreqLeft * resonatorFreqLeft;
                resonatorVelocityRight -= resonanceRight * resonatorFreqRight * resonatorFreqRight;
                resonatorVelocityLeft *= 0.9975;
                resonatorVelocityRight *= 0.9971;
                resonanceLeft += resonatorVelocityLeft;
                resonanceRight += resonatorVelocityRight;

                double angle = cycle * Tau;
                double crankBass = Math.Sin(angle * 2.0) * 0.23 + Math.Sin(angle * 4.0 + 0.4) * 0.24;
                double firingGrowl = Math.Sin(angle * 8.0) * 0.14 + Math.Sin(angle * 16.0 + 0.2) * 0.055;
                double idleLop = 0.88 + 0.12 * Math.Sin(angle + Math.Sin(angle * 3.0) * 0.25);
                double snarl = pink * (0.12 + load * 0.22) * (0.25 + pulseLeft + pulseRight);
                double body = (crankBass + firingGrowl) * (0.70 + 0.60 * load);
                double exhaustA = Saturate((pulseLeft * 2.2 + pulseRight * 0.75 + body + resonanceLeft * 0.10 + snarl) * 2.1);
                double exhaustB = Saturate((pulseRight * 2.2 + pulseLeft * 0.75 + body + resonanceRight * 0.10 + snarl) * 2.1);
                double filter = 1.0 - Math.Exp(-Tau * (620.0 + throttle * 950.0 + load * 300.0) / sampleRate);
                exhaustLowLeft += (exhaustA - exhaustLowLeft) * filter;
                exhaustLowRight += (exhaustB - exhaustLowRight) * filter;
                bassLeft += (exhaustLowLeft - bassLeft) * subSlew;
                bassRight += (exhaustLowRight - bassRight) * subSlew;
                // Pulse envelopes naturally converge toward DC as firing density
                // rises. Compensate that loss so a loaded high-RPM pull gains weight
                // instead of getting quieter than the idle after DC removal.
                double rpmWeight = 0.80 + Clamp((rpm - 850.0) / 4600.0, 0, 1) * 1.65;
                double engineGain = (0.38 + 0.40 * load + 0.12 * throttle) * idleLop * rumbleGain * rpmWeight;
                double left = (exhaustLowLeft * 0.72 + bassLeft * 0.50) * engineGain;
                double right = (exhaustLowRight * 0.72 + bassRight * 0.50) * engineGain;

                // Rotor/lobe tone rises with RPM and boost, with a softer secondary
                // harmonic. It is deliberately a small fraction of exhaust energy.
                blowerPhase += (440.0 + rpm * 0.285) * dt;
                blowerPhase -= Math.Floor(blowerPhase);
                double boost = throttle * (0.20 + load * 0.80) * Clamp((rpm - 1100) / 4000, 0, 1);
                double blower = (Math.Sin(blowerPhase * Tau) + Math.Sin(blowerPhase * Tau * 2.0 + 0.8) * 0.13)
                    * boost * 0.075 * blowerGain;
                double transient = pink * pop * 1.4;
                pop *= 0.9990;
                if (shiftCut > 0.0) shiftCut -= dt;
                double air = (white - roadLow) * (roadGain + tireGain);
                left += blower + transient + air;
                right += blower + transient * 0.92 + air * 0.94;

                // Remove DC from the combustion envelopes and use a soft final
                // limiter. There is no hard clipping, and output retains headroom.
                dcLeft += (left - dcLeft) * dcSlew;
                dcRight += (right - dcRight) * dcSlew;
                float l = (float)(Math.Tanh((left - dcLeft) * 1.65) * volume * 0.82);
                float r = (float)(Math.Tanh((right - dcRight) * 1.65) * volume * 0.82);
                if (channels == 1) data[frame] = (l + r) * 0.5f;
                else
                {
                    data[frame] = l;
                    data[frame + 1] = r;
                    for (int c = 2; c < channels && frame + c < data.Length; c++) data[frame + c] = (l + r) * 0.5f;
                }
            }
        }
    }
}
