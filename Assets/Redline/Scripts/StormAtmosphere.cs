using UnityEngine;

namespace Redline
{
    // Weather owns its own clock and RNG. Neither a lightning roll nor the frame
    // rate can change the layout or the traffic simulation.
    sealed class StormAtmosphere : System.IDisposable
    {
        static readonly int StateId = Shader.PropertyToID("_StormState");
        static readonly int RoofId = Shader.PropertyToID("_StormRoof");
        static readonly int LightningId = Shader.PropertyToID("_GrieferLightning");
        static readonly int StrikeId = Shader.PropertyToID("_StormStrike");
        readonly System.Random random = new System.Random();
        readonly RedlineBootstrap game;
        readonly StormSound sound;
        Vector4 inlet, outlet, finish;
        Vector2 flashDirection;
        float clock, travel, nextFlash, flashStart, duration, peak;
        float thunderAt, thunderPower, thunderPan;
        bool active, nearStrike;
        internal float LightningStrength { get; private set; }
        internal float Shelter { get; private set; }

        internal StormAtmosphere(RedlineBootstrap owner)
        {
            game = owner;
            sound = new StormSound(owner.transform);
        }

        void Begin()
        {
            var track = game.Track;
            var entry = track.GetAtDistance(StormProfile.TunnelStart * track.Length);
            var exit = track.GetAtDistance(StormProfile.TunnelEnd * track.Length);
            inlet = RoofPlane(entry.point, entry.tangent);
            outlet = RoofPlane(exit.point, -exit.tangent);
            var hazards = game.Rally.Hazards;
            finish = RoofPlane(hazards.TunnelEntrance, (hazards.TunnelEnd - hazards.TunnelEntrance).normalized);
            clock = travel = duration = 0;
            thunderAt = float.PositiveInfinity;
            nextFlash = Range(3.5f, 6.3f);
            active = true;
            sound.Begin();
        }

        // Positive signed distance points under the roof. Pick just the nearby
        // portal so old return bends cannot cast rain shadows onto another leg.
        static Vector4 RoofPlane(Vector2 position, Vector2 inward) =>
            new Vector4(inward.x, inward.y, -Vector2.Dot(position, inward), 0);

        Vector4 RoofAt(float progress)
        {
            if (Mathf.Abs(progress - StormProfile.TunnelStart) < .055f) return inlet;
            if (Mathf.Abs(progress - StormProfile.TunnelEnd) < .055f) return outlet;
            if (progress > .93f) return finish;
            return new Vector4(0, 0, Shelter > .5f ? 1 : -4, 0);
        }

        internal void Tick()
        {
            var state = game.Rally.State;
            if (!game.Started || state == RallyStage.StageState.Crashed || state == RallyStage.StageState.Finished)
            {
                Stop();
                return;
            }
            if (!active) Begin();
            sound.SetPaused(game.Paused);
            if (game.Paused) return;
            float progress = StormProfile.Progress(game);
            float intensity = StormProfile.Intensity(progress);
            Shelter = StormProfile.Shelter(progress);
            if (game.Car.AutoDriving)
            {
                Vector2 p = game.Car.RenderPosition;
                float depth = p.x * finish.x + p.y * finish.y + finish.z;
                Shelter = Mathf.SmoothStep(0, 1, depth / 8);
            }
            game.Car.Engine.SetTunnelAcoustics(Shelter * (game.Car.AutoDriving ? 1 : .67f));
            clock += Time.deltaTime;
            float gust = Mathf.PerlinNoise(clock * .53f, 17.31f);
            // Integrate travel instead of multiplying time by a changing speed.
            travel += Time.deltaTime * (13 + intensity * (10 + 9 * gust));
            Shader.SetGlobalVector(StateId, new Vector4(clock, intensity, gust, travel));
            Shader.SetGlobalVector(RoofId, RoofAt(progress));
            sound.Mix(game.Muted ? 0 : game.Master, intensity, gust, Shelter);
            if (state == RallyStage.StageState.Racing && game.Menu.LightningEnabled)
            {
                if (Shelter > .9f)
                    nextFlash = Mathf.Min(nextFlash, game.Rally.Elapsed + .96f);
                if (game.Rally.Elapsed >= nextFlash && Shelter < .15f)
                {
                    float angle = Range(0, 2 * Mathf.PI);
                    Flash(intensity, new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), Vector4.zero);
                }
            }
            if (clock >= thunderAt)
            {
                sound.Thunder(thunderPan, thunderPower, nearStrike, Range(.88f, 1.09f));
                thunderAt = float.PositiveInfinity;
            }
            float phase = duration > 0 ? (clock - flashStart) / duration : 1;
            float strength = phase < 1 ? peak * Mathf.SmoothStep(0, 1, phase / .12f)
                * Mathf.SmoothStep(1, 0, (phase - .12f) / .88f) : 0;
            if (strength == LightningStrength) return;
            LightningStrength = strength;
            Shader.SetGlobalVector(LightningId, new Vector4(strength, flashDirection.x, flashDirection.y,
                nearStrike ? Mathf.SmoothStep(1, 0, phase * 2) : 0));
        }

        internal void Strike(Vector2 location)
        {
            if (!active || !game.Menu.LightningEnabled) return;
            Vector2 direction = (location - (Vector2)game.Car.RenderPosition).normalized;
            var view = game.View.transform;
            float side = Vector2.Dot(location - (Vector2)view.position, view.right) < 0 ? -1 : 1;
            Vector2 branch = (view.right * side + view.up * .72f).normalized;
            Flash(StormProfile.Intensity(StormProfile.Progress(game)), direction,
                new Vector4(location.x, location.y, branch.x, branch.y));
        }

        void Flash(float intensity, Vector2 direction, Vector4 location)
        {
            nearStrike = location != Vector4.zero;
            flashDirection = direction;
            flashStart = clock;
            duration = Range(.36f, .53f);
            peak = nearStrike ? .95f : (.39f + .49f * intensity) * Range(.74f, 1);
            nextFlash = game.Rally.Elapsed + Range(7.4f, 11) * (1 - .64f * intensity);
            thunderAt = clock + (nearStrike ? .11f : Range(.75f, 1.8f) * (1 - .52f * intensity));
            thunderPan = Vector2.Dot(direction, game.View.transform.right);
            thunderPower = nearStrike ? .51f : .15f + .23f * intensity;
            Shader.SetGlobalVector(StrikeId, location);
        }

        float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

        internal void Stop()
        {
            if (!active) return;
            active = false;
            Shelter = LightningStrength = 0;
            sound.Stop();
            if (game && game.Car && game.Car.Engine) game.Car.Engine.SetTunnelAcoustics(0);
            Shader.SetGlobalVector(LightningId, Vector4.zero);
            Shader.SetGlobalVector(StrikeId, Vector4.zero);
            Shader.SetGlobalVector(StateId, Vector4.zero);
            Shader.SetGlobalVector(RoofId, Vector4.zero);
        }

        public void Dispose()
        {
            Stop();
            sound.Dispose();
        }
    }
}
