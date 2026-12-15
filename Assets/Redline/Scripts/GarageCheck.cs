using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Redline
{
    /// <summary>Player-only opt-in regression check. Run with --garage-check &lt;directory&gt;.</summary>
    public sealed class GarageCheck : MonoBehaviour
    {
        const string Prefix = "Redline.GarageTest.";
        static readonly Course[] Stages = { Course.Level1, Course.Level2, Course.Level3 };

        [Serializable]
        sealed class Report
        {
            public bool passed;
            public string error = "";
            public int[] recordedLoops = new int[VehicleSpec.All.Length], layoutSeeds = new int[3];
            public bool[] recordedLimiters = new bool[VehicleSpec.All.Length];
            public float[] peakLightning = new float[3];
        }

        readonly Report report = new Report();
        RedlineBootstrap game;
        string directory;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--garage-check");
            if (i < 0) return;
            if (i + 1 == args.Length) { Application.Quit(2); return; }
            var runner = new GameObject("Opt-in garage verification").AddComponent<GarageCheck>();
            runner.directory = Directory.CreateDirectory(args[i + 1]).FullName;
            Application.runInBackground = true;
        }

        static void ClearTestKeys()
        {
            PlayerPrefs.DeleteKey(Prefix + "Vehicle");
            foreach (var car in VehicleSpec.All)
            {
                PlayerPrefs.DeleteKey(Prefix + "Unlock." + car.Key);
                for (Course level = Course.Level1; level <= Course.Level4; level++)
                {
                    PlayerPrefs.DeleteKey(Prefix + "PB." + level + "." + car.Key);
                    PlayerPrefs.DeleteKey(Prefix + "NightmarePB." + level + "." + car.Key);
                }
            }
            PlayerPrefs.Save();
        }

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        IEnumerator Start()
        {
            ClearTestKeys();
            var check = Run();
            double deadline = Time.realtimeSinceStartupAsDouble + 60;
            Application.logMessageReceived += CaptureError;
            while (report.error.Length == 0)
            {
                try
                {
                    Require(Time.realtimeSinceStartupAsDouble < deadline, "Garage check timed out.");
                    if (!check.MoveNext()) break;
                }
                catch (Exception e) { report.error = e.ToString(); break; }
                yield return check.Current;
            }
            Application.logMessageReceived -= CaptureError;
            ClearTestKeys();
            report.passed = report.error.Length == 0;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.passed ? 0 : 2);
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                report.error = message + "\n" + stack;
        }

        void CheckVehicle(VehicleSpec spec)
        {
            game.Menu.OpenVehicles();
            var visual = game.Car.Visual;
            Require(game.Menu.ShowingVehicles && game.Menu.VehicleImageLoaded && game.Car.Spec == spec &&
                visual.UsesDetailedTexture && visual.Body.sprite.texture == Resources.Load<Texture2D>(spec.Key),
                "Missing preview or incorrect player sprite for " + spec.Name);
            var engine = game.Car.Engine;
            int clips = 0;
            foreach (var clip in Resources.LoadAll<AudioClip>(spec.AudioFolder))
                if (clip.name.StartsWith("rpm_", StringComparison.Ordinal)) clips++;
            report.recordedLoops[spec.Index] = engine.RecordedLoopCount;
            report.recordedLimiters[spec.Index] = engine.HasRecordedLimiter;
            bool limiter = spec.HasLimiter && Resources.Load<AudioClip>(spec.AudioFolder + "/limiter");
            Require(clips >= 4 && limiter == spec.HasLimiter && engine.RecordedLoopCount == clips && engine.UsesRecording &&
                engine.HasRecordedLimiter == limiter, "Wrong recordings for " + spec.Name);
            game.Menu.ShowHome();
        }

        IEnumerator Run()
        {
            game = FindFirstObjectByType<RedlineBootstrap>();
            Require(game && game.Menu && !game.Started && !game.Menu.Admin && !game.Menu.Noclip, "Unexpected startup state.");
            var menu = game.Menu;
            var history = menu.Progress = new RallyProgress(Prefix);
            menu.RestoreVehicle();
            var cars = VehicleSpec.All;
            Require(cars.Length == 4 && menu.GarageSize == 3 && !menu.SetNightmare(true) &&
                cars[0].Key == "LexusIS500" && !menu.ChooseVehicle(1) && !menu.ChooseVehicle(2) && !menu.ChooseVehicle(3),
                "New profiles must start with only the Lexus.");
            CheckVehicle(cars[0]);
            for (int i = 1; i < cars.Length; i++)
            {
                var a = cars[i - 1];
                var b = cars[i];
                Require(a.TopMph < b.TopMph && a.Acceleration < b.Acceleration && a.Braking < b.Braking &&
                    (i == 3 ? a.Response == b.Response && a.SteeringTopMph == b.SteeringTopMph : a.Response < b.Response) &&
                    a.Stability < b.Stability && a.ShiftSeconds > b.ShiftSeconds,
                    "Performance did not improve for " + b.Name);
            }
            for (int i = 0; i < 5; i++) menu.PressSettings(i * .55);
            Require(!menu.Admin, "An expired click counted toward admin.");
            menu.PressSettings(2.4);
            Require(menu.Admin && menu.GuardSettings && menu.GarageSize == 4 && menu.SetNightmare(true)
                && menu.ChooseVehicle(1) && menu.ChooseVehicle(2) && menu.ChooseVehicle(3), "Admin selection failed.");
            menu.ToggleNoclip();
            history.Finish(Course.Level2, cars[0], 72, true);
            history.Finish(Course.Level3, cars[2], 90, true);
            menu.EndAdmin();
            Require(!menu.Admin && !menu.Nightmare && menu.GarageSize == 3 && !menu.Noclip && game.Car.Spec == cars[0] && !history.Unlocked(cars[1]) &&
                !history.Unlocked(cars[2]) && history.Best(Course.Level2, cars[0]) == 0 &&
                history.Best(Course.Level3, cars[2]) == 0, "Admin state or results leaked.");

            foreach (Course level in Stages)
                Require(RallyProgress.Medal(level, 0) == "" && RallyProgress.Medal(level, RallyProgress.Gold(level)) == "Gold" &&
                    RallyProgress.Medal(level, RallyProgress.Silver(level)) == "Silver" &&
                    RallyProgress.Medal(level, RallyProgress.Silver(level) + 1) == "Bronze", "Medal thresholds for " + level);
            history.Finish(Course.Level2, cars[0], 95, false);
            history.Finish(Course.Level2, cars[0], 88, false);
            history.Finish(Course.Level2, cars[0], 97, false);
            Require(menu.ChooseVehicle(1) && !menu.ChooseVehicle(2), "Level 2 must unlock only the AMG.");
            CheckVehicle(cars[1]);
            history.Finish(Course.Level2, cars[1], 85, false);
            history.Finish(Course.Level3, cars[1], 108, false);
            Require(menu.ChooseVehicle(2), "Level 3 did not unlock the Viper.");
            CheckVehicle(cars[2]);
            var saved = new RallyProgress(Prefix);
            Require(saved.SavedVehicle() == cars[2] && saved.Unlocked(cars[1]) && saved.Best(Course.Level2, cars[0]) == 88 &&
                saved.Best(Course.Level2, cars[1]) == 85 && saved.Best(Course.Level3, cars[1]) == 108 &&
                saved.Best(Course.Level3, cars[0]) == 0, "Selected car, unlocks or personal bests failed to persist independently.");

            history.Finish(Course.Level4, cars[2], 162, true);
            Require(menu.GarageSize == 3 && !menu.ChooseVehicle(3), "Assisted finish revealed the reward.");
            history.Finish(Course.Level4, cars[2], 195, false);
            Require(menu.GarageSize == 4 && menu.ChooseVehicle(3) && !menu.SetNightmare(true), "Incorrect reward gate.");
            CheckVehicle(cars[3]);
            history.Finish(Course.Level1, cars[0], 80, false);
            Require(menu.SetNightmare(true), "Missing difficulty after four finishes.");
            history.Finish(Course.Level4, cars[2], 160, false, true);
            history.Finish(Course.Level4, cars[2], 140, true, true);
            var reload = new RallyProgress(Prefix);
            Require(reload.NightmareUnlocked && reload.SavedVehicle() == cars[3] &&
                reload.Best(Course.Level4, cars[2]) == 195 && reload.Best(Course.Level4, cars[2], true) == 160,
                "Difficulty records, reward or selection did not persist.");
            menu.SetNightmare(false);
            // Only change in-memory settings. Keep the car near the start, safe from pursuit.
            for (int i = 0; i < 5; i++) menu.PressSettings(5 + i * .2);
            menu.ToggleNoclip();
            menu.ShowHome();
            menu.LightningEnabled = menu.RandomLayout = true;
            Time.timeScale = 3;
            Time.maximumDeltaTime = .1f;
            for (int i = 0; i < Stages.Length; i++)
            {
                Course level = Stages[i];
                game.StartLevel(level);
                var hazards = game.Rally.Hazards;
                report.layoutSeeds[i] = hazards.LayoutSeed;
                game.Rally.Restart();
                Require(game.Rally.Hazards == hazards && hazards.MinimumClearWidth >= 3 && hazards.HazardCount > 0,
                    "Retry changed layout or blocked the route on " + level);
                game.Car.ExternalInput = true;
                game.Car.TestInput = new Vector3(.12f, 0, 0);
                while (game.Rally.Elapsed < 7.2f)
                {
                    yield return null;
                    if (game.Rally.HasStarted) game.Car.TestInput = Vector3.zero;
                    float power = game.Atmosphere.LightningStrength;
                    Require(Mathf.Approximately(power, Shader.GetGlobalVector("_GrieferLightning").x), "Lightning shader mismatch.");
                    report.peakLightning[i] = Mathf.Max(report.peakLightning[i], power);
                }
                Require((report.peakLightning[i] > 0) == (level == Course.Level2), "Unexpected lightning on " + level);
            }
        }
    }
}
