using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Redline
{
    /// <summary>Run a player with --test-intros --lights-check &lt;directory&gt; [--capture-world].</summary>
    public sealed class LightsCheck : MonoBehaviour
    {
        [Serializable] sealed class Report
        {
            public bool passed;
            public string error = "";
            public int[] introFrames = new int[VehicleSpec.All.Length];
            public int cameraReturns, retries, brakeCycles;
            public int roadSamples, alignedHazards;
            public float maxCameraDegreesPerSecond, maxRoadAngle, minCarY = 1, maxCarY;
        }

        readonly Report report = new Report();
        string directory;
        bool capture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--lights-check");
            if (i < 0) return;
            if (i + 1 == args.Length) { Application.Quit(2); return; }
            var check = new GameObject("Opt-in introduction and lamp check").AddComponent<LightsCheck>();
            check.directory = Directory.CreateDirectory(args[i + 1]).FullName;
            check.capture = Array.IndexOf(args, "--capture-world") >= 0;
            Application.runInBackground = true;
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                report.error = message + "\n" + stack;
        }

        IEnumerator Start()
        {
            Time.captureDeltaTime = .04f;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Application.logMessageReceived += CaptureError;
            var run = Run();
            while (report.error.Length == 0)
            {
                try { if (!run.MoveNext()) break; }
                catch (Exception e) { report.error = e.ToString(); break; }
                yield return run.Current;
            }
            Application.logMessageReceived -= CaptureError;
            report.passed = report.error.Length == 0;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.passed ? 0 : 2);
        }

        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        IEnumerator Run()
        {
            var game = FindFirstObjectByType<RedlineBootstrap>();
            var view = game.View;
            var stage = game.Rally;
            var car = game.Car;
            car.ExternalInput = true;
            var tint = new MaterialPropertyBlock();
            foreach (var spec in VehicleSpec.All)
            {
                // Exercise the secret car in a lit scene without requiring a real save.
                var level = spec.Index == 3 ? Course.Level1 : (Course)(spec.Index + 1);
                car.ConfigureVehicle(spec);
                car.TestInput = new Vector3(1, 0, 1);
                game.StartLevel(level);
                // Avoid ReturnToMenu, which saves the player's mix. Subsequent level
                // changes in one run count as retries, so start their fresh shot here.
                if (spec.Index > 0) game.Intro.Begin(game, false);
                Require(game.Intro.Active && game.Track.Layout == level, $"{level} did not start. Use --test-intros.");
                Vector3 grid = car.transform.position;
                float initialSize = view.orthographicSize;
                double deadline = Time.realtimeSinceStartupAsDouble + 60;
                while (game.Intro.Active)
                {
                    int frame = ++report.introFrames[spec.Index];
                    Require(Time.realtimeSinceStartupAsDouble < deadline, $"{level} intro stuck.");
                    if (capture && frame == 24)
                        RallyPlayerCheck.CaptureFrame(view, Path.Combine(directory, level + "-intro.png"));
                    yield return null;
                    Require(!stage.HasStarted && stage.Elapsed == 0 && car.transform.position == grid &&
                        car.Throttle == 0 && car.Steering == 0 && car.SpeedMph == 0, $"{level} intro leaked input or time.");
                }
                Vector3 gridCamera = grid - Vector3.forward * 10;
                if (game.Track.ForwardGriefer) gridCamera += Vector3.up * 5.2f;
                Require(report.introFrames[spec.Index] > 24 && initialSize != view.orthographicSize &&
                    Mathf.Approximately(view.orthographicSize, 26) && view.transform.position == gridCamera &&
                    Quaternion.Angle(view.transform.rotation, Quaternion.identity) < .01f, $"{level} camera did not return to grid.");
                report.cameraReturns++;

                var lens = car.Visual.Chassis.Find("Fitted brake lenses").GetComponent<SpriteRenderer>();
                Require(lens.sprite && !lens.enabled && lens.sharedMaterial.GetFloat("_NightEmission") > .8f,
                    $"{spec.Key} missing or illuminated at rest.");
                car.TestInput = Vector3.right * .45f;
                for (int frame = 0; frame < 5; frame++) yield return null;
                Require(stage.Elapsed > 0 && car.SpeedMph > 0, $"{level} failed to hand back control.");
                foreach (bool pressed in new[] { true, false })
                {
                    car.TestInput = pressed ? Vector3.up : Vector3.zero;
                    for (int frame = 0; frame < 4; frame++) yield return null;
                    lens.GetPropertyBlock(tint);
                    Require(lens.enabled == pressed && Mathf.Approximately(tint.GetColor("_Color").a, pressed ? 1 : 0),
                        $"{spec.Key} lamp state incorrect with brake pressed = {pressed}.");
                    if (capture) Closeup(view, car, pressed);
                }
                report.brakeCycles++;
                stage.Restart();
                Require(!game.Intro.Active && !stage.HasStarted && stage.Elapsed == 0 && car.Running,
                    $"{level} retry repeated the intro or failed to reset.");
                report.retries++;
            }
            // Sweep the camera along the actual road at the fastest car's pace.
            // Noclip isolates framing here. The rally driving check handles collisions.
            for (int i = 0; i < 5; i++) game.Menu.PressSettings(i * .2);
            game.Menu.ToggleNoclip();
            if (!game.Menu.GrieferEnabled) game.Menu.ToggleGriefer();
            game.StartLevel(Course.Level2);
            var track = game.Track;
            Require(track.ForwardGriefer && Mathf.Abs(track.Length - 1860) < .2f, "Wrong Level 2 road.");
            var hazards = stage.Hazards;
            for (int i = 0; i < hazards.HazardCount; i++)
            {
                var p = hazards.HazardPositions[i];
                var hit = hazards.Sample(p);
                var nearest = track.GetNearest(p);
                Require((hit.Impact > 0 || hit.IsOil) && Mathf.Abs(nearest.distance - Mathf.Abs(hazards.HazardLateral(i))) < .02f
                    && Mathf.Abs(nearest.progress * track.Length - hazards.HazardDistances[i]) < .15f,
                    "Obstacle and collision footprint disagree on the bend.");
                report.alignedHazards++;
            }
            Vector2 previous = view.transform.up;
            car.TestInput = Vector3.right;
            var entity = game.GetComponent<RoadEntity>();
            bool bendShot = false;
            var presented = new WaitForEndOfFrame();
            for (float s = 5; s < track.Length - 90; s += car.Spec.TopMps * Time.captureDeltaTime)
            {
                car.RollingStart(track.GetAtDistance(s), car.Spec.TopMps);
                // The fog is advanced in physics and the sprite in LateUpdate.
                // Compare their positions only after the same frame is presented.
                yield return presented;
                Vector2 up = view.transform.up;
                float turn = Vector2.Angle(previous, up) / Time.deltaTime;
                previous = up;
                if (s < 75) continue;
                Vector2 player = car.RenderPosition;
                Vector2 lamp = Shader.GetGlobalVector("_RallyHeadlightPose");
                Require((lamp - player).sqrMagnitude < .001f, "Headlight origin detached from car.");
                float y = view.WorldToViewportPoint(player).y;
                report.maxCameraDegreesPerSecond = Mathf.Max(report.maxCameraDegreesPerSecond, turn);
                report.maxRoadAngle = Mathf.Max(report.maxRoadAngle, Vector2.Angle(up, track.GetNearest(player).tangent));
                report.minCarY = Mathf.Min(report.minCarY, y);
                report.maxCarY = Mathf.Max(report.maxCarY, y);
                report.roadSamples++;
                Require((entity.WorldPosition - game.Atmosphere.FogWorldPosition).sqrMagnitude < .001f &&
                    Vector2.Dot(player - entity.WorldPosition, up) > 0, "Griefer or his light left the pursuit.");
                if (capture && !bendShot && s > 587)
                {
                    RallyPlayerCheck.CaptureFrame(view, Path.Combine(directory, "sweeping-bend.png"));
                    bendShot = true;
                }
            }
            Require(report.roadSamples > 600 && report.maxCameraDegreesPerSecond < 40 && report.maxRoadAngle < 15
                && report.minCarY > .24f && report.maxCarY < .49f, "Unstable road framing.");
            game.StartLevel(Course.Level1);
            Require(Quaternion.Angle(view.transform.rotation, Quaternion.identity) < .01f, "Road camera leaked into Level 1.");
        }

        void Closeup(Camera view, RedeyeCar car, bool pressed)
        {
            var pose = view.transform;
            Vector3 position = pose.position;
            Quaternion rotation = pose.rotation;
            float size = view.orthographicSize;
            try
            {
                pose.SetPositionAndRotation(car.RenderPosition - Vector3.forward * 10, car.RenderRotation);
                view.orthographicSize = car.Spec.Length * .58f;
                RallyPlayerCheck.CaptureFrame(view, Path.Combine(directory, car.Spec.Key + (pressed ? "-on.png" : "-off.png")));
            }
            finally
            {
                pose.SetPositionAndRotation(position, rotation);
                view.orthographicSize = size;
            }
        }
    }
}
