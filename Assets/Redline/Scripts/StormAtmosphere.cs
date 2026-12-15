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
        readonly RedlineBootstrap game;
        readonly StormSound sound;
        Vector4 inlet, outlet, finish;
        float clock, travel;
        bool active;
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
            clock = travel = 0;
            active = true;
            if (game.Menu.RainEnabled) sound.Begin();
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
            float intensity = game.Menu.RainEnabled ? .56f : 0;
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
        }

        internal void Stop()
        {
            if (!active) return;
            active = false;
            Shelter = 0;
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
