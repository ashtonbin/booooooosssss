using UnityEngine;

namespace Redline
{
    // Use actual route position so reversing through either portal restores the right mix.
    internal static class StormProfile
    {
        internal const float TunnelStart = .45f, TunnelEnd = .60f;

        internal static float Progress(RedlineBootstrap game) =>
            Mathf.Clamp01((game.Car.AutoDriving ? game.Car.GuidedDistance : game.Rally.RouteDistance) / game.Track.Length);

        internal static float Intensity(float progress) =>
            .12f + .16f * Ramp(0, .2f, progress) + .38f * Ramp(.2f, TunnelStart, progress)
            + .16f * Ramp(TunnelStart, TunnelEnd, progress) + .10f * Ramp(TunnelEnd, .8f, progress)
            + .08f * Ramp(.8f, .97f, progress);

        internal static float Shelter(float progress) =>
            Ramp(TunnelStart - .005f, TunnelStart + .009f, progress) *
            Ramp(TunnelEnd + .005f, TunnelEnd - .009f, progress);

        static float Ramp(float from, float to, float value) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, value));
    }
}
