using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Redline
{
    /// <summary>Opt in with --void-check &lt;directory&gt; [--test-intros] [--test-catch] [--test-viper] [--test-nightmare] [--capture-world].</summary>
    [DefaultExecutionOrder(-90)]
    public sealed class VoidCheck : MonoBehaviour
    {
        const string Prefix = "Redline.VoidTest.";
        static readonly int[] Frames = { 4, 14, 27, 39, 50, 58, 62, 66, 74, 82, 88, 95 };
        static readonly string[] Mix = { "Redline.Master", "Redline.Rumble", "Redline.Whine",
            "Redline.EngineVolume", "Redline.CrashVolume" };

        [Serializable] sealed class Report
        {
            public bool passed, fall, silenceExit, audioRestored, blackHold, restoredLevelOne;
            public bool caughtAtRest, mirror, retryRecordBlocked, engulfed, nightmare;
            public float earlyMirror, chaseMirror, departure, catchGain;
            public float mirrorSpacingChange, mirrorAngleChange, mirrorOffsetStep;
            public int retries;
            public float peakChase, minimumGap = VoidStage.Length, chaseMph;
            public float leadGain, chaseGain, finalGain;
            public float exitSpeed, exitSpeedError;
            public bool pauseHeld;
            public string error = "";
            public int introFrames;
            public int leftPlants, rightPlants;
            public int layouts, strikes, finalStrikes;
            public string vehicle;
            public float peakImpact;
            public float elapsed, progress, silenceSeconds, distortion, falseEnding, blackSeconds;
        }

        readonly Report report = new Report();
        RedlineBootstrap game;
        string directory;
        bool intros, capture, drive, testCatch, braking;
        int vehicle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "--void-check");
            if (i < 0) return;
            if (i + 1 == args.Length) { Application.Quit(2); return; }
            var runner = new GameObject("Opt-in Void verification").AddComponent<VoidCheck>();
            runner.directory = Directory.CreateDirectory(args[i + 1]).FullName;
            runner.intros = Array.IndexOf(args, "--test-intros") >= 0;
            runner.testCatch = Array.IndexOf(args, "--test-catch") >= 0;
            runner.report.nightmare = Array.IndexOf(args, "--test-nightmare") >= 0;
            if (Array.IndexOf(args, "--test-viper") >= 0) runner.vehicle = 2;
            int option = Array.IndexOf(args, "--test-vehicle");
            if (option >= 0 && option + 1 < args.Length && int.TryParse(args[option + 1], out int index)
                && index >= 0 && index < VehicleSpec.All.Length) runner.vehicle = index;
            runner.capture = Array.IndexOf(args, "--capture-world") >= 0;
            Application.runInBackground = true;
        }

        static void ClearTestKeys()
        {
            PlayerPrefs.DeleteKey(Prefix + "Vehicle");
            foreach (var car in VehicleSpec.All)
            {
                PlayerPrefs.DeleteKey(Prefix + "Unlock." + car.Key);
                PlayerPrefs.DeleteKey(Prefix + "PB.Level1." + car.Key);
                PlayerPrefs.DeleteKey(Prefix + "NightmarePB.Level4." + car.Key);
                PlayerPrefs.DeleteKey(Prefix + "PB.Level2." + car.Key);
                PlayerPrefs.DeleteKey(Prefix + "PB.Level3." + car.Key);
                PlayerPrefs.DeleteKey(Prefix + "PB.Level4." + car.Key);
            }
        }

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                report.error = message + "\n" + stack;
        }

        IEnumerator Start()
        {
            // ReturnToMenu saves the current mix. Restore even the absence of a setting.
            float[] mix = Array.ConvertAll(Mix, key => PlayerPrefs.GetFloat(key, float.NaN));
            ClearTestKeys();
            Time.captureDeltaTime = .04f;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            double deadline = Time.realtimeSinceStartupAsDouble + 240;
            Application.logMessageReceived += CaptureError;
            var check = Run();
            while (report.error.Length == 0)
            {
                try
                {
                    Require(Time.realtimeSinceStartupAsDouble < deadline, "Void check timed out.");
                    if (!check.MoveNext()) break;
                }
                catch (Exception e) { report.error = e.ToString(); break; }
                yield return check.Current;
            }
            Application.logMessageReceived -= CaptureError;
            drive = false;
            ClearTestKeys();
            for (int i = 0; i < Mix.Length; ++i)
                if (float.IsNaN(mix[i])) PlayerPrefs.DeleteKey(Mix[i]);
                else PlayerPrefs.SetFloat(Mix[i], mix[i]);
            PlayerPrefs.Save();
            report.passed = report.error.Length == 0;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.passed ? 0 : 2);
        }

        void CheckRoads()
        {
            var layout = new VoidRoad();
            for (int seed = 0; seed < 128; seed++)
            {
                layout.Roll(new System.Random(seed), report.nightmare);
                float previous = 0;
                int shards = 0, holes = 0;
                for (float s = 0; s <= VoidStage.Length; s += .5f)
                {
                    var row = layout.At(s);
                    Require(Mathf.Abs(row.lane - previous) < .18f, "Abrupt route change.");
                    previous = row.lane;
                    for (int j = -2; j <= 2; j++)
                        Require(!row.Blocked(row.lane + j, VoidStage.Length), "Safe passage obstructed.");
                    if (s > 5040) Require(row.cut.z == 0, "Fracture after release.");
                    if (s < 3060 && Mathf.Abs(s - row.cut.y) < .25f && row.cut.z != 0)
                    {
                        if (row.cut.z < 0) shards++; else holes++;
                        Require(row.Blocked(row.cut.x, -200), "Missing opening hazard collision.");
                    }
                }
                Require(shards > 0 && holes > 0 && shards + holes >= (report.nightmare ? 18 : 13), "Missing opening hazards.");
                report.layouts++;
            }
        }

        IEnumerator Run()
        {
            CheckRoads();
            game = FindFirstObjectByType<RedlineBootstrap>();
            var saved = game.Menu.Progress = new RallyProgress(Prefix);
            game.Menu.RestoreVehicle();
            var car = game.Car;
            var stage = game.Rally;
            float volume = AudioListener.volume;
            saved.Finish(Course.Level4, car.Spec, 190, false);
            Require(saved.Best(Course.Level4, car.Spec) == 0, "Locked route accepted a record.");
            saved.Finish(Course.Level3, car.Spec, 110, true);
            game.StartLevel(Course.Level4);
            Require(!saved.VoidUnlocked && !game.Started, "Assisted finish unlocked the route.");
            for (int i = 0; i < 5; i++) game.Menu.PressSettings(i * .2);
            game.Menu.ShowLevels();
            game.StartLevel(Course.Level4);
            Require(game.Menu.Admin && game.Started && game.Track.IsVoid, "Admin preview blocked.");
            stage.Restart();
            game.ReturnToMenu();
            game.Menu.EndAdmin();
            game.StartLevel(Course.Level4);
            Require(!game.Started && !saved.VoidUnlocked && saved.Best(Course.Level4, car.Spec) == 0,
                "Admin preview leaked access or progress.");
            saved.Finish(Course.Level2, car.Spec, 100, false);
            saved.Finish(Course.Level3, car.Spec, 110, false);
            Require(new RallyProgress(Prefix).VoidUnlocked, "Clean unlock did not persist.");
            if (report.nightmare || vehicle == 3)
            {
                saved.Finish(Course.Level1, car.Spec, 99, false);
                saved.Finish(Course.Level4, car.Spec, 225, false);
            }
            if (report.nightmare) Require(game.Menu.SetNightmare(true), "Unable to select unlocked Nightmare mode.");
            Require(game.Menu.ChooseVehicle(vehicle), "Test vehicle was not unlocked.");
            game.StartLevel(Course.Level4);
            Require(game.Started && game.Track.IsVoid && game.Intro.Active == intros, "Incorrect route or introduction.");
            car.ExternalInput = true;
            car.TestInput = Vector3.right;
            Vector3 grid = car.transform.position;
            while (game.Intro.Active)
            {
                report.introFrames++;
                yield return null;
                Require(!stage.HasStarted && stage.Elapsed == 0 && car.transform.position == grid, "Moved during intro.");
                if (capture && report.introFrames == 26)
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "intro-Level4.png"));
            }
            Require(stage.Void != null && !stage.ChaseEnabled && car.Engine.VoidMuffled, "Incorrect Void setup.");
            var voices = game.Track.transform.Find("Void acoustics").GetComponents<AudioSource>();
            Require(voices.Length == 3 && Array.TrueForAll(voices, v => v.clip) &&
                Array.FindAll(voices, v => v.loop).Length == 2, "Missing Void loops or hand impact.");
            var chainsmoker = Array.Find(voices, v => v.clip.name == "Intake");
            Require(chainsmoker && chainsmoker.volume == 0 && chainsmoker.pitch > .59f && chainsmoker.pitch < .71f,
                "Unexpected initial chainsmoker mix.");
            while (!stage.HasStarted) yield return null;
            var edge = game.Track.GetAtDistance(80);
            car.Teleport(edge.point + new Vector2(edge.tangent.y, -edge.tangent.x) * 18, game.Track.StartHeadingDegrees);
            yield return null;
            Require(stage.State == RallyStage.StageState.Crashed, "Driving off the edge did not kill the player.");
            report.fall = true;
            stage.Restart();
            Require(!game.Intro.Active && !stage.HasStarted && car.Running && car.Visual.gameObject.activeSelf,
                "Retry did not reset the stage or skip the intro.");

            if (testCatch)
            {
                // Stay centered on the asphalt and let the rear edge overtake the car.
                car.ExternalInput = drive = true;
                while (stage.ProgressDistance < 3490 && stage.State != RallyStage.StageState.Crashed) yield return null;
                Require(stage.Void.Chase > .9f && stage.Void.Front > 0, "Pursuit never started.");
                braking = true;
                float start = stage.Elapsed;
                while (stage.State == RallyStage.StageState.Racing && stage.Elapsed - start < 10) yield return null;
                report.caughtAtRest = stage.State == RallyStage.StageState.Crashed && car.Velocity.magnitude < .3f &&
                    stage.Void.Front >= stage.ProgressDistance - .2f && stage.Void.Engulfed;
                Require(report.caughtAtRest, "Rear edge failed to catch a stopped player.");
                Require(car.Visual.gameObject.activeSelf, "Car hidden before the plume arrived.");
                float death = Time.time;
                while (stage.Void.Darkness < 1 && Time.time - death < .82f)
                {
                    report.catchGain = Mathf.Max(report.catchGain, chainsmoker.volume);
                    if (!report.engulfed && stage.Void.ImpactPulse > 1 && car.Visual.gameObject.activeSelf)
                    {
                        report.engulfed = true;
                        if (capture) RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-catch.png"));
                    }
                    yield return null;
                }
                Require(report.engulfed && stage.Void.Darkness == 1 && !car.Visual.gameObject.activeSelf &&
                    !car.Engine.VoidMuffled, "Catch failed to engulf and fade.");
                Require(Array.TrueForAll(voices, v => !v.isPlaying && v.volume == 0), "Pursuit audio leaked after death.");
                braking = false;
                float checkpoint = stage.Void.Checkpoint;
                var fork = stage.Void.Road.At(3700);
                for (int retry = 0; retry < 2; retry++)
                {
                    car.ExternalInput = false;
                    stage.Restart();
                    Require(checkpoint > 3230 && checkpoint < 3360 && stage.ProgressDistance == checkpoint &&
                        stage.State == RallyStage.StageState.Racing && stage.Void.Chase > 0 &&
                        checkpoint - stage.Void.Front >= 50 && car.ForwardSpeed > 25 && !car.HoldForThrottle &&
                        stage.Void.Darkness == 0 && stage.Void.LampStrength == 1 && car.Engine.VoidMuffled &&
                        stage.Void.Road.At(3700).edges == fork.edges && stage.Void.Road.At(3700).cut == fork.cut &&
                        game.Track.transform.Find("Chainsmoker").gameObject.activeSelf, "Checkpoint restoration failed.");
                    report.retries++;
                    if (retry == 1)
                    {
                        // Leave external input OFF so only the checkpoint can
                        // disqualify this finish. Advance to the normal exit.
                        drive = false;
                        while (stage.State == RallyStage.StageState.Racing)
                        {
                            float s = Mathf.Min(stage.ProgressDistance + 100, VoidStage.Length - 98);
                            var road = game.Track.GetAtDistance(s);
                            car.Teleport(road.point + new Vector2(road.tangent.y, -road.tangent.x) * stage.Void.Road.At(s).lane,
                                Vector2.SignedAngle(Vector2.up, road.tangent));
                            yield return null;
                        }
                        Require(stage.State == RallyStage.StageState.Tunnel, "Checkpoint finish missed the exit.");
                        while (game.Started) yield return null;
                        report.retryRecordBlocked = stage.State == RallyStage.StageState.Finished &&
                            saved.Best(Course.Level4, car.Spec, report.nightmare) == 0;
                        Require(report.retryRecordBlocked, "Checkpoint finish wrote a record.");
                        break;
                    }
                    car.ExternalInput = true;
                    while (stage.ProgressDistance < 3400 && stage.State == RallyStage.StageState.Racing)
                    {
                        yield return null;
                        Require(!stage.Traffic && stage.Void.Darkness == 0, "Replayed opening on retry.");
                    }
                    Require(stage.State == RallyStage.StageState.Racing, "Checkpoint unsafe.");
                    var outside = game.Track.GetAtDistance(3400);
                    car.Teleport(outside.point + new Vector2(outside.tangent.y, -outside.tangent.x) * 18, 90);
                    yield return null;
                    Require(stage.State == RallyStage.StageState.Crashed, "Missing repeat death.");
                }
                game.StartLevel(Course.Level4);
                Require(stage.Void.Checkpoint == 0 && !stage.HasStarted, "Checkpoint leaked to another run.");
            }

            // Exit mid-silence, then drive all the way without teleporting.
            int frame = 0, armFrame = 0;
            bool capturedShard = false, capturedWarning = false;
            float nextArm = 0;
            AudioSource impact = null;
            int lastPlant = -1;
            float lastPulse = 0;
            float previousFront = -200;
            Vector2 previousOffset = Vector2.zero;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt == 1)
                {
                    game.StartLevel(Course.Level4);
                    report.vehicle = car.Spec.Key;
                    Require(car.Spec == VehicleSpec.All[vehicle], "Selected vehicle changed.");
                    // Random layouts may have recreated the track on menu exit.
                    voices = game.Track.transform.Find("Void acoustics").GetComponents<AudioSource>();
                    chainsmoker = Array.Find(voices, v => v.clip.name == "Intake");
                    impact = Array.Find(voices, v => !v.loop);
                }
                car.ExternalInput = drive = true;
                while (game.Started)
                {
                    yield return null;
                    if (!game.Started) break;
                    report.elapsed = stage.Elapsed;
                    report.progress = car.AutoDriving ? car.GuidedDistance : stage.ProgressDistance;
                    if (!car.AutoDriving) report.exitSpeed = car.ForwardSpeed;
                    else report.exitSpeedError = Mathf.Max(report.exitSpeedError, Mathf.Abs(car.ForwardSpeed - report.exitSpeed));
                    Require(stage.State != RallyStage.StageState.Crashed && stage.State != RallyStage.StageState.Caught,
                        "Driver lost on the route.");
                    Require(!stage.ChaseEnabled && game.Atmosphere.LightningStrength == 0 && car.Engine.VoidMuffled,
                        "Unexpected conventional chase, lightning or unfiltered engine.");
                    if (attempt == 0)
                    {
                        Require(stage.CompletionPercent < 55, "Never went silent.");
                        if (stage.CompletionPercent < 33 || AudioListener.volume > .0001f) continue;
                        drive = false;
                        game.ReturnToMenu();
                        Require(Mathf.Approximately(AudioListener.volume, volume) && !car.Engine.VoidMuffled,
                            "Audio effects leaked into the menu.");
                        report.silenceExit = true;
                        break;
                    }
                    int percent = stage.CompletionPercent;
                    float echo = Shader.GetGlobalVector("_VoidFlow").z;
                    Require(!stage.Traffic && game.Track.Nightmare == report.nightmare, "Unexpected traffic or difficulty.");
                    if (echo > .99f && (report.progress < 1300 || stage.Void.Chase > 0))
                    {
                        // Both headlight poses come from the same completed LateUpdate.
                        // The car's parent has already advanced again by this coroutine.
                        Vector4 pose = Shader.GetGlobalVector("_VoidEcho");
                        Vector4 player = Shader.GetGlobalVector("_RallyHeadlightPose");
                        Vector2 offset = new Vector2(pose.x - player.x, pose.y - player.y);
                        report.mirrorSpacingChange = Mathf.Max(report.mirrorSpacingChange, Mathf.Abs(offset.magnitude - 3.65f));
                        report.mirrorAngleChange = Mathf.Max(report.mirrorAngleChange,
                            Vector2.Angle(new Vector2(pose.z, pose.w), new Vector2(player.z, player.w)));
                        if (previousOffset != Vector2.zero)
                            report.mirrorOffsetStep = Mathf.Max(report.mirrorOffsetStep, (offset - previousOffset).magnitude);
                        previousOffset = offset;
                        Require(report.mirrorSpacingChange < 1.21f && report.mirrorAngleChange < 12.1f &&
                            report.mirrorOffsetStep < 1.25f, "Mirror snapped or left the player's side.");
                    }
                    else previousOffset = Vector2.zero;
                    if (echo > 0 && percent < 60)
                    {
                        report.earlyMirror += Time.deltaTime;
                        Vector2 other = Shader.GetGlobalVector("_VoidEcho");
                        float lead = Vector2.Dot(other - (Vector2)car.RenderPosition, car.RenderRotation * Vector3.up);
                        if (capture && report.departure < 22 && lead >= 22)
                            RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-departure.png"));
                        report.departure = Mathf.Max(report.departure, lead);
                    }
                    if (echo > 0 && stage.Void.Chase > 0) report.chaseMirror += Time.deltaTime;
                    if (echo == 1 && !report.mirror && stage.Void.Chase > 0)
                    {
                        report.mirror = true;
                        Require(Shader.GetGlobalVector("_VoidEcho").sqrMagnitude > 1, "Missing mirror headlights.");
                        if (capture) RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-mirror.png"));
                    }
                    if (capture && !capturedShard && stage.Void.Road.At(report.progress + 17).cut.z < 0)
                    {
                        RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-debris.png"));
                        capturedShard = true;
                    }
                    if (capture && !capturedWarning && stage.Void.Front > 172 * VoidRoad.HalfStride - 6)
                    {
                        RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-warning.png"));
                        capturedWarning = true;
                    }
                    int plant = stage.Void.Chase > .001f ? Mathf.FloorToInt(2 * (stage.Void.Front / 55f)) : -1;
                    bool landed = lastPlant >= 0 && plant > lastPlant;
                    float pulse = stage.Void.ImpactPulse;
                    Require((pulse > lastPulse) == landed, "Impact out of sync with the hand plant.");
                    if (landed)
                    {
                        bool left = (plant & 1) == 0;
                        if (left) report.leftPlants++; else report.rightPlants++;
                        Require(game.Muted || (impact.pitch >= .93f && impact.pitch <= 1.06f &&
                            (left ? impact.panStereo < 0 : impact.panStereo > 0)), "Wrong hand impact.");
                        report.peakImpact = Mathf.Max(pulse, report.peakImpact);
                        if (stage.Void.Road.Strike(plant, out float target))
                        {
                            float front = plant * VoidRoad.HalfStride;
                            var row = stage.Void.Road.At(front + VoidRoad.Reach);
                            Require(!row.Blocked(target, front - .01f) && row.Blocked(target, stage.Void.Front),
                                "Asphalt did not give way with the hand.");
                            report.strikes++;
                            if (row.station >= .85f * VoidStage.Length) report.finalStrikes++;
                            if (capture && report.finalStrikes == 1)
                                RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-strike.png"));
                        }
                    }
                    lastPlant = plant;
                    lastPulse = pulse;
                    if (percent < 60) report.leadGain = Mathf.Max(report.leadGain, chainsmoker.volume);
                    else if (percent < 90) report.chaseGain = Mathf.Max(report.chaseGain, chainsmoker.volume);
                    else if (percent >= 95) report.finalGain = Mathf.Max(report.finalGain, chainsmoker.volume);
                    if (capture && frame < Frames.Length && percent >= Frames[frame])
                        RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-" + Frames[frame++] + ".png"));
                    if (capture && percent >= 82 && armFrame < 5 && stage.Elapsed >= nextArm)
                    {
                        var grip = game.Track.transform.Find("Chainsmoker");
                        Require(grip && grip.gameObject.activeInHierarchy &&
                            grip.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0 &&
                            (grip.position - game.Car.RenderPosition).sqrMagnitude < 2500, "Missing pursuit geometry.");
                        var mask = grip.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_Arms");
                        Require(mask && mask.filterMode == FilterMode.Point, "Chainsmoker silhouette lost point filtering.");
                        if (armFrame > 0)
                            RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-arm-" + armFrame + ".png"));
                        nextArm = stage.Elapsed + .24f;
                        armFrame++;
                    }
                    if (percent >= 33 && percent < 50 && AudioListener.volume <= .0001f)
                        report.silenceSeconds += Time.deltaTime;
                    if (percent >= 50 && percent < 65 && Mathf.Approximately(AudioListener.volume, volume))
                        report.audioRestored = true;
                    report.distortion = Mathf.Max(report.distortion, stage.Void.Distortion);
                    if (percent >= 54 && percent < 60)
                        report.falseEnding = Mathf.Max(report.falseEnding, stage.Void.Darkness);
                    if (percent >= 60 && percent < 90)
                    {
                        if (!report.pauseHeld && percent >= 70)
                        {
                            float front = stage.Void.Front;
                            game.TogglePause();
                            yield return null;
                            yield return null;
                            Require(game.Paused && front == stage.Void.Front, "Pursuit advanced during pause.");
                            game.TogglePause();
                            report.pauseHeld = true;
                        }
                        report.chaseMph = Mathf.Max(report.chaseMph, car.SpeedMph);
                        report.peakChase = Mathf.Max(report.peakChase, stage.Void.Chase);
                        if (stage.Void.Front >= 0)
                            report.minimumGap = Mathf.Min(report.minimumGap, report.progress - stage.Void.Front);
                    }
                    if (percent < 60 || percent >= 95)
                        Require(stage.Void.Chase == 0 && stage.Void.Front < 0, "Pursuit outside its window.");
                    if (stage.Void.Front > 0 && report.progress < 4990)
                    {
                        Require(stage.Void.Front > previousFront, "Pursuit stalled or reversed.");
                        previousFront = stage.Void.Front;
                    }
                    if (stage.State == RallyStage.StageState.Tunnel && stage.Void.Darkness >= .999f && AudioListener.volume <= .0001f)
                    {
                        report.blackSeconds += Time.deltaTime;
                        if (capture && !report.blackHold)
                            RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "void-black.png"));
                        report.blackHold = true;
                    }
                }
            }
            Require(report.silenceExit && report.silenceSeconds > .2f && report.audioRestored &&
                report.distortion > .5f && report.falseEnding > .5f && report.earlyMirror > 10 &&
                report.chaseMirror > 6 && report.departure > 25, "Missed an anomaly.");
            Require(report.leftPlants > 25 && report.rightPlants > 25 && report.peakImpact > .7f,
                "Missing alternating impacts or proximity response.");
            Require(report.mirror && report.strikes >= 8 && report.finalStrikes == 4, "Missing mirror or hand strikes.");
            Require(report.mirrorSpacingChange > .1f && report.mirrorAngleChange > .2f,
                "Mirror copied the player without a delayed steering or lateral response.");
            Require(report.pauseHeld && report.peakChase > .95f && report.minimumGap > 0 && report.minimumGap < 30,
                "Rear edge did not follow the moving car.");
            if (!game.Muted && game.Master > .001f)
                Require(report.leadGain > 0 && report.chaseGain > report.leadGain && report.finalGain < .001f,
                    "Chainsmoker onset, approach or retreat missing.");
            Require(report.blackSeconds > .25f && stage.State == RallyStage.StageState.Finished &&
                Mathf.Approximately(AudioListener.volume, volume), "Final hold or menu reset failed.");
            Require(report.exitSpeed > 20 && report.exitSpeedError < 1, "Speed discontinuity on entering the final blackout.");
            Require(saved.Best(Course.Level4, car.Spec, report.nightmare) == 0, "External input wrote a record.");
            saved.Finish(Course.Level4, car.Spec, 200, false, report.nightmare);
            Require(new RallyProgress(Prefix).Best(Course.Level4, car.Spec, report.nightmare) == 200, "Clean record did not persist.");
            drive = false;
            game.StartLevel(Course.Level1);
            yield return null;
            report.restoredLevelOne = stage.Void == null && stage.Hazards && !stage.HasStarted && !car.Engine.VoidMuffled &&
                Shader.GetGlobalVector("_VoidState") == Vector4.zero && Shader.GetGlobalFloat("_VoidNightmare") == 0 &&
                car.Engine.PlaybackRate == 1 &&
                Mathf.Approximately(AudioListener.volume, volume) && game.View.backgroundColor != Color.black;
            Require(report.restoredLevelOne, "Void state leaked into Level 1.");
        }

        void FixedUpdate()
        {
            if (!drive || !game.Started || game.Intro.Active) return;
            var car = game.Car;
            var stage = game.Rally;
            float speed = car.Velocity.magnitude;
            float aim = stage.ProgressDistance + 12;
            var road = game.Track.GetAtDistance(aim);
            float lane = stage.Void.Road.At(aim).lane;
            Vector2 delta = road.point + new Vector2(road.tangent.y, -road.tangent.x) * lane - (Vector2)car.transform.position;
            float curve = 2 * Vector2.Dot(delta, car.transform.right) / Mathf.Max(delta.sqrMagnitude, 1);
            float angle = RedeyeCar.SteeringLockDegrees(speed * RedeyeCar.TopSpeedMph / car.Spec.SteeringTopMph);
            float steer = Mathf.Atan(curve * RedeyeCar.ArcadeWheelbase) * Mathf.Rad2Deg / angle;
            // Brake becomes reverse if held once stopped.
            float gas = !testCatch && stage.ProgressDistance > 3100 ? 1 : Mathf.Clamp01((28 - speed) * .35f + .25f);
            car.TestInput = braking ? new Vector3(0, speed > .3f ? 1 : 0, steer) : new Vector3(gas, 0, steer);
        }
    }
}
