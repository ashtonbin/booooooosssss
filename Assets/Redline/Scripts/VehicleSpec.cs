namespace Redline
{
    /// <summary>Shared arcade tuning. Distances are in metres and acceleration limits in m/s².</summary>
    public sealed class VehicleSpec
    {
        static readonly VehicleSpec Viper = new VehicleSpec(2, "DodgeViper", "Dodge Viper", 92, 12.5f, 18f, 1.2f, 1.24f, .06f, 4.53f, 2.12f, launchAudioSeconds: 2f);
        public static readonly VehicleSpec[] All =
        {
            new VehicleSpec(0, "LexusIS500", "Lexus IS 500", 80, 10.7f, 15f, 1f, 1f, .10f, 4.82f, 2.08f, true),
            new VehicleSpec(1, "AMGC63S", "Mercedes-AMG C 63 S", 86, 11.6f, 16.5f, 1.1f, 1.12f, .08f, 4.77f, 2.06f, launchAudioSeconds: 2.2f),
            Viper,
            new VehicleSpec(3, "Revuelto", "Lamborghini Revuelto", 132, 21.5f, 31f, Viper.Response, 2.15f, .028f, 4.95f, 2.20f,
                hasLimiter: true, launchAudioSeconds: 1.58f, limiterGain: 1.55f, steeringTopMph: Viper.TopMph)
        };

        public readonly int Index;
        public readonly string Key, Name;
        public readonly float TopMph, Acceleration, Braking, Response, Stability, ShiftSeconds, Length, Width;
        public readonly bool HasLimiter;
        // Time to the first audible limiter. Zero follows the physical gearbox.
        public readonly float LaunchAudioSeconds, LimiterGain;
        public float TopMps => TopMph / 2.236936f;
        public readonly float SteeringTopMph;
        public string AudioFolder => "EngineAudio/" + Key;

        VehicleSpec(int index, string key, string name, float topMph, float acceleration, float braking,
            float response, float stability, float shiftSeconds, float length, float width, bool hasLimiter = false,
            float launchAudioSeconds = 0, float limiterGain = 1, float steeringTopMph = 0)
        {
            Index = index;
            Key = key;
            Name = name;
            TopMph = topMph;
            SteeringTopMph = steeringTopMph > 0 ? steeringTopMph : topMph;
            Acceleration = acceleration;
            Braking = braking;
            Response = response;
            Stability = stability;
            ShiftSeconds = shiftSeconds;
            Length = length;
            Width = width;
            HasLimiter = hasLimiter;
            LaunchAudioSeconds = launchAudioSeconds;
            LimiterGain = limiterGain;
        }
    }
}
