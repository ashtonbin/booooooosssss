using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Redline
{
    /// <summary>Opt-in verification of the nighttime point-to-point stage in a built player.</summary>
    public sealed class RallyPlayerCheck : MonoBehaviour
    {
        [Serializable]
        sealed class Report
        {
            public bool passed;
            public string unityVersion, graphicsDevice;
            public float durationSeconds, trackLength, endpointSeparation, headlightReach;
            public int hazards, mudPatches, rocks, fences;
            public bool waitsForGas, startsOnGas, pauseFreezesChase, mudAffectsCar, rockAffectsCar;
            public bool originalCircuitAvailable, tunnelTakesControl, tunnelCompletes;
            public bool fogCatchesStoppedCar, hairpinInstructionSeen, hazardInstructionSeen;
            public bool largerRoad, largerHazards, obstacleWarningVisible;
            public bool restrictedCountdownStarts, restrictedCountdownPauses, restrictedReturnResets, restrictedExpiryRecovers;
            public int turnGroups;
            public float roadWidth, longestStraightMeters, minimumRockWidth, minimumMudWidth, minimumFenceWidth;
            public float restrictedAtStart, restrictedAfterPause, restrictedAfterRecovery;
            public string obstacleWarning;
            public float stationaryElapsed, stationaryFogDelta, launchElapsed, launchSpeedMph;
            public float mudGripMultiplier, mudDrag, rockImpact, maximumTurnWithin60MetersDegrees;
            public string firstPaceNote, finishState;
            public List<string> screenshots = new List<string>();
            public List<string> errors = new List<string>();
        }

        Report report;
        RedlineBootstrap game;
        string directory;
        float began;
        bool finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void LaunchWhenRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] != "--rally-check") continue;
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    Debug.LogError("--rally-check requires an output directory.");
                    Application.Quit(2);
                    return;
                }
                string path = Path.GetFullPath(args[i + 1]);
                Directory.CreateDirectory(path);
                var runner = new GameObject("Opt-in rally player verification").AddComponent<RallyPlayerCheck>();
                runner.directory = path;
                runner.began = Time.realtimeSinceStartup;
                runner.report = new Report { unityVersion = Application.unityVersion,
                    graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName };
                Application.runInBackground = true;
                Application.logMessageReceived += runner.CaptureError;
                runner.StartCoroutine(runner.RunSafely(runner.Sequence()));
                return;
            }
        }

        void Update()
        {
            if (!finished && report != null && Time.realtimeSinceStartup - began > 70)
            {
                report.errors.Add("Rally verification exceeded its 70-second deadline.");
                Finish();
            }
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if (!finished && report != null && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                report.errors.Add(type + ": " + message + "\n" + stack);
        }

        IEnumerator RunSafely(IEnumerator sequence)
        {
            while (!finished)
            {
                bool next = false;
                object wait = null;
                Exception failure = null;
                try { next = sequence.MoveNext(); wait = next ? sequence.Current : null; }
                catch (Exception exception) { failure = exception; }
                if (failure != null) { report.errors.Add(failure.ToString()); Finish(); yield break; }
                if (!next) { Finish(); yield break; }
                yield return wait;
            }
        }

        IEnumerator Sequence()
        {
            yield return null;
            game = FindFirstObjectByType<RedlineBootstrap>();
            Require(game && game.Car && game.Track && game.Menu && game.Rally && game.Atmosphere,
                "Rally bootstrap, car, track, menu and atmosphere must exist.");
            Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "Run this check with a graphics device.");
            Require(!game.Started, "The game must still open on the plain main menu.");
            // The old circuit remains a selectable, independent driving location.
            game.Menu.StartCircuit();
            report.originalCircuitAvailable = !game.IsRally && !game.Track.IsRally
                && game.Track.Length > 1500 && game.Track.Length < 1800 && !game.Atmosphere.IsEnabled;
            Require(report.originalCircuitAvailable, "The original daytime circuit must remain available.");
            game.Rally.ReturnToMenu();
            game.Menu.StartRace();
            Require(game.Menu.ShowingDifficulty && !game.Started,"The difficulty warning must require Continue.");
            yield return new WaitForEndOfFrame(); Capture("difficulty-warning.png"); yield return null;
            game.Menu.ContinueRally();
            Require(game.GetComponent<RoadEntity>().ArtworkLoaded,"The supplied entity faces must load.");
            game.Car.ExternalInput = true;
            game.Car.TestInput = Vector3.zero;
            Require(game.IsRally && game.Track.IsRally && game.Atmosphere.IsEnabled,
                "Start must enter the nighttime rally stage.");
            report.trackLength = game.Track.Length;
            report.endpointSeparation = Vector2.Distance(game.Track.GetAtDistance(0).point,
                game.Track.GetAtDistance(game.Track.Length).point);
            report.headlightReach = game.Atmosphere.HeadlightReach;
            report.roadWidth = game.Track.roadHalfWidth*2;
            report.largerRoad = Mathf.Abs(game.Track.roadHalfWidth-7)<.01f;
            Require(report.largerRoad,"The rally road must be slightly wider at14metres.");
            Require(report.trackLength > 2300 && report.trackLength < 2450 && report.endpointSeparation > 100,
                "The new rally must be a longer open road, separate from the closed circuit.");
            Require(report.headlightReach >= 40, "Warm headlights must illuminate the road ahead.");
            for (float distance = 30; distance < game.Track.Length - 30; distance += 10)
            {
                float angle = Mathf.Abs(Vector2.SignedAngle(game.Track.GetAtDistance(distance - 30).tangent,
                    game.Track.GetAtDistance(distance + 30).tangent));
                report.maximumTurnWithin60MetersDegrees = Mathf.Max(report.maximumTurnWithin60MetersDegrees, angle);
            }
            Require(report.maximumTurnWithin60MetersDegrees > 90, "The rally must include a tight change of direction.");
            float straightLength=0, lastTurn=-100;
            int turnSign=0;
            for(float distance=10;distance<game.Track.Length-80;distance+=10)
            {
                float angle=Vector2.SignedAngle(game.Track.GetAtDistance(distance-10).tangent,
                    game.Track.GetAtDistance(distance).tangent);
                if(Mathf.Abs(angle)>2.5f)
                {
                    int direction=angle>0?1:-1;
                    if(distance-lastTurn>30 || direction!=turnSign) report.turnGroups++;
                    turnSign=direction; lastTurn=distance;
                    report.longestStraightMeters=Mathf.Max(report.longestStraightMeters,straightLength);
                    straightLength=0;
                }
                else straightLength+=10;
            }
            report.longestStraightMeters=Mathf.Max(report.longestStraightMeters,straightLength);
            Require(report.turnGroups>=16,"The revised rally needs frequent turns and complications.");
            Require(report.longestStraightMeters<=160,"The rally must not retain the long straight sections.");
            var hazards = game.Rally.Hazards;
            Require(hazards, "The rally must create road hazards and the tunnel.");
            report.hazards = hazards.HazardCount;
            report.mudPatches = hazards.MudCount;
            report.rocks = hazards.RockCount;
            report.fences = hazards.FenceCount;
            Require(report.hazards >= 6 && report.mudPatches > 0 && report.rocks > 0 && report.fences > 0,
                "The road must contain sparse mud, rock and fence hazards.");
            report.minimumRockWidth=report.minimumMudWidth=report.minimumFenceWidth=float.MaxValue;
            for(int i=0;i<hazards.HazardCount;i++)
            {
                float width=hazards.HazardSizes[i].x;
                if(hazards.HazardKinds[i]==0) report.minimumRockWidth=Mathf.Min(report.minimumRockWidth,width);
                else if(hazards.HazardKinds[i]==1) report.minimumMudWidth=Mathf.Min(report.minimumMudWidth,width);
                else report.minimumFenceWidth=Mathf.Min(report.minimumFenceWidth,width);
            }
            report.largerHazards=report.minimumRockWidth>=3.5f && report.minimumMudWidth>=7 && report.minimumFenceWidth>=6;
            Require(report.hazards>=18 && report.largerHazards,"Road hazards must be larger and require meaningful line choices.");

            float fogBefore = game.Rally.FogDistance;
            yield return new WaitForSecondsRealtime(.65f);
            report.stationaryElapsed = game.Rally.Elapsed;
            report.stationaryFogDelta = Mathf.Abs(game.Rally.FogDistance - fogBefore);
            report.waitsForGas = !game.Rally.HasStarted && game.Rally.State.ToString() == "WaitingForThrottle"
                && report.stationaryElapsed < .001f && report.stationaryFogDelta < .001f && game.Car.SpeedMph < .01f;
            Require(report.waitsForGas, "Stage time, chasing fog and car must wait for the first gas input.");
            yield return new WaitForEndOfFrame();
            Capture("night-waiting-for-gas.png");
            yield return null;

            game.Car.TestInput = new Vector3(1, 0, 0);
            yield return new WaitForSecondsRealtime(.85f);
            report.launchElapsed = game.Rally.Elapsed;
            report.launchSpeedMph = game.Car.SpeedMph;
            report.startsOnGas = game.Rally.HasStarted && report.launchElapsed > .5f
                && game.Rally.FogDistance > fogBefore && report.launchSpeedMph > 5;
            Require(report.startsOnGas, "Gas must start driving, stage time and the pursuing fog together.");
            report.firstPaceNote = game.Rally.CurrentNote;
            var presenceSource=game.GetComponent<AudioSource>();
            Require(presenceSource && presenceSource.clip && presenceSource.loop && presenceSource.isPlaying,
                "The entity presence must be a continuous playing loop.");
            Require(presenceSource.volume<=.321f,"The presence sound must remain below its restrained volume cap.");
            Require(!string.IsNullOrWhiteSpace(report.firstPaceNote), "The co-driver text must announce the next road instruction.");
            yield return new WaitForEndOfFrame();
            Capture("night-launch.png");
            yield return null;

            game.Car.TestInput = Vector3.zero;
            game.TogglePause();
            float pausedTime = game.Rally.Elapsed, pausedFog = game.Rally.FogDistance;
            yield return new WaitForSecondsRealtime(.2f);
            report.pauseFreezesChase = Mathf.Abs(game.Rally.Elapsed - pausedTime) < .001f
                && Mathf.Abs(game.Rally.FogDistance - pausedFog) < .001f;
            Require(report.pauseFreezesChase, "Pause must freeze stage time and the fog chase.");
            game.TogglePause();

            // Leaving the road triggers a visible, pausable10second return window.
            game.Car.ResetToStart();
            game.Car.TestInput=Vector3.zero;
            var restrictedRoad=game.Track.GetAtDistance(20);
            Vector2 restrictedRight=new Vector2(restrictedRoad.tangent.y,-restrictedRoad.tangent.x);
            Vector2 offRoad=restrictedRoad.point+restrictedRight*45;
            if(game.Track.GetNearest(offRoad).distance<game.Track.roadHalfWidth+15)
                offRoad=restrictedRoad.point-restrictedRight*45;
            Require(game.Track.GetNearest(offRoad).distance>game.Track.roadHalfWidth+12,
                "The restriction test must stand sufficiently far outside every road segment.");
            game.Car.Teleport(offRoad,Heading(restrictedRoad.tangent));
            yield return new WaitForSecondsRealtime(.25f);
            report.restrictedAtStart=game.Rally.RestrictedSecondsRemaining;
            report.restrictedCountdownStarts=game.Rally.RestrictedActive && report.restrictedAtStart>9 && report.restrictedAtStart<10;
            Require(report.restrictedCountdownStarts,"Restricted zone must begin a10second return-to-road countdown.");
            game.View.transform.position=(Vector3)offRoad+new Vector3(0,0,-10);
            yield return new WaitForEndOfFrame(); Capture("restricted-zone-countdown.png"); yield return null;
            game.TogglePause();
            float restrictedPaused=game.Rally.RestrictedSecondsRemaining;
            yield return new WaitForSecondsRealtime(.25f);
            report.restrictedAfterPause=game.Rally.RestrictedSecondsRemaining;
            report.restrictedCountdownPauses=Mathf.Abs(report.restrictedAfterPause-restrictedPaused)<.001f;
            Require(report.restrictedCountdownPauses,"Pausing must freeze the restricted-zone countdown.");
            game.TogglePause();
            game.Car.Teleport(restrictedRoad.point,Heading(restrictedRoad.tangent));
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            report.restrictedReturnResets=!game.Rally.RestrictedActive && game.Rally.RestrictedSecondsRemaining>=9.99f;
            Require(report.restrictedReturnResets,"Returning to the road must clear and reset the warning.");
            // The faster entity can catch a stationary driver before the recovery timer expires.
            // Restore chase margin for independent obstacle and finish verification.
            game.Rally.Restart(); game.Car.ExternalInput=true;
            game.Car.TestInput=new Vector3(1,0,0);
            yield return new WaitForSecondsRealtime(.55f);
            game.Car.TestInput=Vector3.zero;
            float warningApproach=Mathf.Max(0,hazards.HazardDistances[0]-28);
            for(float distance=60;distance<warningApproach;distance+=60)
            {
                var point=game.Track.GetAtDistance(distance);
                game.Car.Teleport(point.point,Heading(point.tangent));
                yield return new WaitForFixedUpdate();
            }
            var warningPoint=game.Track.GetAtDistance(warningApproach);
            game.Car.Teleport(warningPoint.point,Heading(warningPoint.tangent));
            yield return new WaitForFixedUpdate(); yield return null;
            report.obstacleWarning=game.Rally.HazardWarningText;
            report.obstacleWarningVisible=game.Rally.HazardWarningActive
                && !string.IsNullOrWhiteSpace(report.obstacleWarning)
                && game.Rally.HazardWarningDistance>=0 && game.Rally.HazardWarningDistance<60;
            Require(report.obstacleWarningVisible,"The co-driver overlay must prominently identify the approaching road obstacle.");
            game.View.transform.position=(Vector3)(warningPoint.point+warningPoint.tangent*12)+new Vector3(0,0,-10);
            yield return new WaitForEndOfFrame(); Capture("large-obstacle-warning.png"); yield return null;

            Vector2 mudPosition = Vector2.zero, rockPosition = Vector2.zero;
            bool foundMud = false, foundRock = false;
            foreach (Vector2 position in hazards.HazardPositions)
            {
                var sample = hazards.Sample(position);
                if (!foundMud && sample.IsMud)
                {
                    mudPosition = position; foundMud = true;
                    report.mudGripMultiplier = sample.GripMultiplier; report.mudDrag = sample.Drag;
                }
                if (!foundRock && sample.Impact > 0)
                {
                    rockPosition = position; foundRock = true; report.rockImpact = sample.Impact;
                }
            }
            Require(foundMud && foundRock && report.mudGripMultiplier < 1 && report.mudDrag > 0,
                "Mud must lower grip and add drag; solid hazards must apply an impact.");
            var mudRoad = game.Track.GetNearest(mudPosition);
            game.Car.Teleport(mudPosition, Heading(mudRoad.tangent));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            report.mudAffectsCar = game.Car.IsMud;
            Require(report.mudAffectsCar, "Driving on the mud patch must select slippery physics.");
            game.View.transform.position=(Vector3)mudPosition+new Vector3(0,0,-10);
            yield return new WaitForEndOfFrame();
            Capture("mud-hazard.png");
            yield return null;

            var rockRoad = game.Track.GetNearest(rockPosition);
            game.Car.Teleport(rockPosition, Heading(rockRoad.tangent));
            yield return new WaitForFixedUpdate();
            report.rockAffectsCar = game.Car.LastHazardImpact > 0;
            Require(report.rockAffectsCar, "Contacting a rock or fence must affect the moving car.");
            yield return new WaitForFixedUpdate();
            Require(game.Rally.State==RallyStage.StageState.Crashed,"A solid obstacle collision must explode the car.");
            game.View.transform.position=game.Car.RenderPosition+new Vector3(0,0,-10);
            yield return new WaitForSecondsRealtime(.12f);
            yield return new WaitForEndOfFrame(); Capture("crash-explosion.png"); yield return null;
            yield return new WaitForSecondsRealtime(.38f);
            Require(FindFirstObjectByType<CrashBurst>().ImageLoaded,"Crash must display the supplied explosion image.");
            yield return new WaitForEndOfFrame(); Capture("crash-secondary-blast.png"); yield return null;

            // Advance only in valid short route increments. This exercises production
            // progress/pace-note logic without adding test-only gameplay shortcuts.
            game.Rally.Restart(); game.Car.ExternalInput=true;
            game.Car.TestInput=new Vector3(1,0,0);
            yield return new WaitForSecondsRealtime(.2f);
            game.Car.TestInput = Vector3.zero;
            for (float distance = 70; distance < game.Track.Length - 55; distance += 70)
            {
                var point = game.Track.GetAtDistance(distance);
                game.Car.Teleport(point.point, Heading(point.tangent));
                yield return new WaitForFixedUpdate();
                report.hairpinInstructionSeen |= game.Rally.CurrentNote.Contains("HAIRPIN");
                report.hazardInstructionSeen |= game.Rally.CurrentNote.Contains("MUD") || game.Rally.CurrentNote.Contains("ROCKS") || game.Rally.CurrentNote.Contains("FENCE");
                if (distance > game.Track.Length * .48f && distance < game.Track.Length * .48f + 70)
                {
                    game.View.transform.position = (Vector3)point.point + new Vector3(0, 0, -10);
                    yield return new WaitForEndOfFrame();
                    Capture("night-rally-road.png");
                    yield return null;
                }
            }
            var approach = game.Track.GetAtDistance(game.Track.Length - 55);
            game.Car.Teleport(approach.point, Heading(approach.tangent));
            yield return new WaitForFixedUpdate();
            yield return null;
            report.tunnelTakesControl = game.Rally.State.ToString() == "Tunnel";
            Require(report.tunnelTakesControl, "Approaching the tunnel entrance must hand control to the finish drive.");
            game.View.transform.position = game.Car.RenderPosition + new Vector3(0, 0, -10);
            yield return new WaitForEndOfFrame();
            Capture("tunnel-auto-drive.png");
            yield return null;
            float tunnelStart = Time.realtimeSinceStartup;
            while (game.Rally.State.ToString() == "Tunnel" && Time.realtimeSinceStartup - tunnelStart < 8)
                yield return null;
            report.finishState = game.Rally.State.ToString();
            report.tunnelCompletes = report.finishState == "Finished";
            Require(report.tunnelCompletes, "The car must drive into the tunnel automatically and end the level.");
            Require(report.hairpinInstructionSeen && report.hazardInstructionSeen, "Pace notes must warn about actual hairpins and road hazards.");
            yield return new WaitForEndOfFrame();
            Capture("stage-complete.png");
            yield return null;
            yield return new WaitForSecondsRealtime(.35f);
            game.Rally.Restart();
            game.Car.ExternalInput = true;
            game.Car.TestInput = new Vector3(1,0,0);
            yield return new WaitForSecondsRealtime(.2f);
            game.Car.TestInput = new Vector3(0,1,0);
            yield return new WaitForSecondsRealtime(.4f);
            game.Car.TestInput = Vector3.zero;
            bool fogCaptured = false;
            float fogWait = Time.realtimeSinceStartup;
            while (game.Rally.State.ToString() == "Racing" && Time.realtimeSinceStartup-fogWait < 27)
            {
                if (!fogCaptured && game.Rally.FogGap < 30)
                {
                    yield return new WaitForEndOfFrame(); Capture("fog-closing.png"); yield return null;
                    fogCaptured = true;
                }
                yield return null;
            }
            report.fogCatchesStoppedCar = game.Rally.State.ToString() == "Caught";
            Require(report.fogCatchesStoppedCar, "The following fog must eventually catch a stopped driver.");
        }

        static float Heading(Vector2 tangent) => Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg - 90;
        static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        void Capture(string file)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, file));
            report.screenshots.Add(file);
        }
        void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= CaptureError;
            report.durationSeconds = Time.realtimeSinceStartup - began;
            foreach (string screenshot in report.screenshots)
            {
                string path = Path.Combine(directory, screenshot);
                if (!File.Exists(path) || new FileInfo(path).Length < 1024) report.errors.Add("Screenshot missing: " + screenshot);
            }
            report.passed = report.errors.Count == 0;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Debug.Log("Rally player verification " + (report.passed ? "PASS" : "FAIL") + ": " + directory);
            Application.Quit(report.passed ? 0 : 2);
        }
        void OnDestroy() { Application.logMessageReceived -= CaptureError; }
    }
}
