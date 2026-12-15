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
            public int hazards, oilSpills, rocks, fences;
            public bool waitsForGas, startsOnGas, pauseFreezesChase, oilAffectsCar, rockAffectsCar;
            public bool originalCircuitAvailable, tunnelTakesControl, tunnelCompletes;
            public bool homeInfo, pauseInfo, originalLevelTwo;
            public bool fogCatchesStoppedCar, hairpinInstructionSeen, hazardInstructionSeen;
            public bool largerRoad, largerHazards, obstacleWarningVisible;
            public bool restrictedCountdownStarts, restrictedCountdownPauses, restrictedReturnResets, restrictedExpiryCrashes;
            public int turnGroups;
            public float roadWidth, longestStraightMeters, minimumRockWidth, minimumOilWidth, minimumFenceWidth;
            public float restrictedAtStart, restrictedAfterPause, restrictedAtExpiry;
            public string obstacleWarning;
            public float stationaryElapsed, stationaryFogDelta, launchElapsed, launchSpeedMph;
            public float oilGripMultiplier, oilDrag, rockImpact, maximumTurnWithin60MetersDegrees;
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
            game.Menu.ShowInfo();
            Require(game.Menu.ShowingInfo && !game.Started, "Opening Info started a run.");
            yield return new WaitForEndOfFrame();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--capture-world") < 0) Capture("info.png");
            yield return null;
            game.Menu.CloseInfo();
            report.homeInfo = !game.Started && !game.Menu.ShowingInfo && !game.Menu.ShowingStages && !game.Menu.ShowingSettings;
            Require(report.homeInfo, "Info did not return to the home menu.");
            CheckSettings();
            Require(!game.Menu.Noclip, "Noclip must start off.");
            game.Menu.ToggleNoclip();
            game.Menu.StartLevelThree();
            game.Car.ExternalInput = true;
            game.Car.TestInput = Vector3.right;
            game.Car.Teleport(game.Rally.Hazards.HazardPositions[0], 0);
            yield return new WaitForSecondsRealtime(.20f);
            Require(game.Rally.State == RallyStage.StageState.Racing && game.Car.LastHazardImpact == 0,
                "Noclip must allow driving through a rock.");
            var rail = game.Track.GetAtDistance(96);
            game.Car.Teleport(rail.point, Heading(rail.tangent));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Require(game.Rally.GatesCleared == 1 && game.Rally.State == RallyStage.StageState.Racing,
                "Noclip must bypass missed gates.");
            game.ReturnToMenu();
            game.Menu.ToggleNoclip();
            // The old circuit remains a selectable, independent driving location.
            game.Menu.StartCircuit();
            report.originalCircuitAvailable = !game.IsRally && !game.Track.IsRally
                && game.Track.Length > 1500 && game.Track.Length < 1800 && !game.Atmosphere.IsEnabled;
            Require(report.originalCircuitAvailable, "The original daytime circuit must remain available.");
            game.TogglePause();
            game.Menu.ShowInfo();
            Require(game.Paused && game.Menu.ShowingInfo, "Circuit pause is missing Info.");
            game.Rally.ReturnToMenu();
            Require(!game.Menu.ShowingInfo && !game.Paused, "Info leaked through the return to the menu.");
            game.Menu.ShowLevels();
            Require(game.Menu.ShowingStages && !game.Started, "Start must first show level selection.");
            Require(!game.Menu.GrieferEnabled, "Griefer must be off on launch.");
            yield return new WaitForEndOfFrame(); Capture("level-select.png"); yield return null;
            bool joeyBefore = MainMenu.JoeyEnabled;
            Require(game.Menu.Admin && !game.Menu.OriginalLevelTwo, "The road comparison should default to off.");
            game.Menu.ToggleOriginalLevelTwo();
            game.Menu.StartGriefer();
            report.originalLevelTwo = game.Track.IsGriefer && game.Track.OriginalLevelTwo && !game.Track.ForwardGriefer;
            Require(report.originalLevelTwo, "The original Level 2 option did not load the previous road.");
            game.Rally.ReturnToMenu();
            game.Menu.EndAdmin();
            Require(!game.Menu.OriginalLevelTwo, "The comparison leaked out of admin.");
            game.Menu.ToggleOriginalLevelTwo();
            Require(!game.Menu.OriginalLevelTwo, "Comparison enabled without admin.");
            game.Menu.StartGriefer();
            Require(game.Started && game.Track.ForwardGriefer && game.Rally.Traffic && !game.Rally.ChaseEnabled,
                "Level 2 must keep traffic and start without the pursuer.");
            game.TogglePause();
            game.Rally.ToggleChase();
            Require(game.Rally.ChaseEnabled && game.GetComponent<RoadEntity>().IsGrieferActive
                && game.Rally.FogGap > 50, "Enabling Griefer must put it safely behind the car.");
            game.Rally.ToggleChase();
            Require(!game.Rally.ChaseEnabled && float.IsPositiveInfinity(game.Rally.FogGap)
                && MainMenu.JoeyEnabled == joeyBefore, "Turning Griefer off must leave Joey unchanged.");
            game.Rally.ReturnToMenu();
            game.Menu.ShowLevels();
            game.Menu.StartLevelThree();
            Require(game.Track.IsLevelThree && !game.Rally.ChaseEnabled && game.Rally.Traffic,
                "Level 3 must have traffic and no pursuer.");
            game.Rally.ToggleChase();
            Require(!game.Rally.ChaseEnabled && MainMenu.JoeyEnabled == joeyBefore && !game.Menu.GrieferEnabled,
                "Level 3 must ignore chase toggles without changing either preference.");
            var course = game.Rally.Hazards;
            Require(game.Car.Hazards == course, "Disabling noclip must restore hazards.");
            Require(course.HazardCount == 90 && course.GateCount == 30 && course.MinimumClearWidth >= 3f,
                "Level 3 must include 30 gates and 60 obstacles.");
            for (int i = 0; i < course.GateCount; i++)
            {
                float d = course.GateDistance(i);
                var road = game.Track.GetAtDistance(d);
                Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
                Vector2 center = road.point + right * course.SafeLateralOffsetAt(d);
                Require(course.InGate(i, center) && course.Sample(center).Impact == 0,
                    "The center of each opening must be clear.");
                float margin = i < 10 ? 1.41f : i < 20 ? 1.16f : .91f;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 skim = center + right * (side * (margin - .02f));
                    Vector2 hit = center + right * (side * (margin + .02f));
                    Require(course.InGate(i, skim) && course.Sample(skim).Impact == 0,
                        $"Gate {i+1} rejected a glancing pass.");
                    Require(!course.InGate(i, hit) && course.Sample(hit).Impact > 0,
                        $"Gate {i+1} failed to stop a rail strike.");
                    Require(course.Sample(hit + road.tangent * 1.4f).Impact == 0,
                        $"Gate {i+1} clipped an angled exit.");
                }
                Require(course.Sample(center + right * 2.5f).Impact > 0 && course.Sample(center - right * 2.5f).Impact > 0,
                    "Both gate rails must register impacts.");
            }
            game.Rally.Restart();
            Require(game.Track.IsLevelThree && !game.Rally.ChaseEnabled && game.Rally.GatesCleared == 0
                && game.Rally.TimeLeft == RallyStage.LevelThreeLimit, "Retry must reset the Level 3 clock and gates.");
            yield return new WaitForEndOfFrame(); Capture("level-3-start.png"); yield return null;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--capture-world") >= 0)
            {
                var view = game.View;
                Vector3 position = view.transform.position;
                float size = view.orthographicSize;
                view.orthographicSize = 9;
                foreach (string kind in new[] { "ROCKS", "FENCE", "FALLEN TREE", "OIL SPILL" })
                {
                    int index = Array.FindIndex(course.HazardLabels, s => s.StartsWith(kind));
                    Require(index >= 0, "Missing obstacle " + kind);
                    view.transform.position = (Vector3)course.HazardPositions[index] + Vector3.back * 10;
                    Capture(kind.ToLowerInvariant().Replace(' ', '-') + ".png");
                }
                view.transform.position = position;
                view.orthographicSize = size;
            }
            if (MainMenu.ShadowEnabled)
            {
                var approachRoad = game.Track.GetAtDistance(30);
                game.Car.Teleport(approachRoad.point, Heading(approachRoad.tangent));
                game.Car.ExternalInput = true;
                game.Car.TestInput = Vector3.right;
                yield return new WaitForSecondsRealtime(.16f);
                game.Car.TestInput = Vector3.zero;
                yield return new WaitForSecondsRealtime(1.5f);
                game.TogglePause();
                var flight = Shader.GetGlobalVector("_OverheadFlight");
                var sound = game.Track.transform.Find("Overhead passage").GetComponent<AudioSource>();
                yield return new WaitForSecondsRealtime(.15f);
                Require(flight.x > 0 && Shader.GetGlobalVector("_OverheadFlight") == flight && !sound.isPlaying,
                    "Pausing must freeze both the shadow and its sound.");
                game.TogglePause();
                yield return new WaitForSecondsRealtime(.12f);
                Require(Shader.GetGlobalVector("_OverheadFlight").z > flight.z && sound.isPlaying,
                    "Resuming must continue the crossing.");
                game.Rally.Restart();
                Require(Shader.GetGlobalVector("_OverheadFlight").x == 0 && !sound.isPlaying,
                    "Restarting must clear the crossing.");
            }
            game.Rally.ReturnToMenu();
            game.Menu.ShowLevels();
            game.Menu.StartRace();
            Require(!game.Track.IsGriefer && game.Rally.ChaseEnabled == joeyBefore, "Level 1 must use Joey's own setting.");
            // Exercise the pursuit even if it is disabled in the player's save.
            if (!joeyBefore)
            {
                MainMenu.JoeyEnabled = true;
                game.Rally.Restart();
            }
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
            report.oilSpills = hazards.OilCount;
            report.rocks = hazards.RockCount;
            report.fences = hazards.FenceCount;
            Require(report.hazards >= 6 && report.oilSpills > 0 && report.rocks > 0 && report.fences > 0,
                "The road must contain sparse oil, rock and fence hazards.");
            report.minimumRockWidth=report.minimumOilWidth=report.minimumFenceWidth=float.MaxValue;
            for(int i=0;i<hazards.HazardCount;i++)
            {
                float width=hazards.HazardSizes[i].x;
                if(hazards.HazardKinds[i]==0) report.minimumRockWidth=Mathf.Min(report.minimumRockWidth,width);
                else if(hazards.HazardKinds[i]==1) report.minimumOilWidth=Mathf.Min(report.minimumOilWidth,width);
                else report.minimumFenceWidth=Mathf.Min(report.minimumFenceWidth,width);
            }
            report.largerHazards=report.minimumRockWidth>=3.5f && report.minimumOilWidth>=7 && report.minimumFenceWidth>=6;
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
            game.Menu.ShowInfo();
            Require(!game.Menu.ShowingInfo, "Info opened during active driving.");
            game.TogglePause();
            float pausedTime = game.Rally.Elapsed, pausedFog = game.Rally.FogDistance;
            Vector3 pausedPosition = game.Car.transform.position;
            game.Menu.ShowInfo();
            Require(game.Menu.ShowingInfo && game.Paused, "Pause menu did not open Info.");
            yield return new WaitForSecondsRealtime(.2f);
            report.pauseFreezesChase = Mathf.Abs(game.Rally.Elapsed - pausedTime) < .001f
                && Mathf.Abs(game.Rally.FogDistance - pausedFog) < .001f;
            Require(report.pauseFreezesChase, "Pause must freeze stage time and the fog chase.");
            game.TogglePause();
            report.pauseInfo = game.Paused && game.Car.Paused && !game.Menu.ShowingInfo && game.Car.transform.position == pausedPosition;
            Require(report.pauseInfo, "Closing Info must return to pause without moving the car.");
            game.TogglePause();
            Require(!game.Paused && !game.Car.Paused, "The run did not resume after reading Info.");

            // Leaving the shoulder starts a two-second countdown.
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
            report.restrictedCountdownStarts=game.Rally.RestrictedActive && report.restrictedAtStart>1 && report.restrictedAtStart<2;
            Require(report.restrictedCountdownStarts,"Restricted zone must begin a two-second return-to-road countdown.");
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
            report.restrictedReturnResets=!game.Rally.RestrictedActive && Mathf.Abs(game.Rally.RestrictedSecondsRemaining - 2f)<.001f;
            Require(report.restrictedReturnResets,"Returning to the road must clear and reset the warning.");
            // A fresh run gives the driver the full two seconds before Joey could catch up.
            game.Rally.Restart();
            game.Car.ExternalInput = true;
            game.Car.TestInput = new Vector3(1,0,0);
            for (int i=0; i<60 && !game.Rally.HasStarted; i++) yield return new WaitForFixedUpdate();
            Require(game.Rally.HasStarted,"Expiry check must begin in a running stage.");
            game.Car.TestInput = Vector3.zero;
            game.Car.Teleport(offRoad,Heading(restrictedRoad.tangent));
            float offRoadStart = game.Rally.Elapsed;
            for (int i=0; i<210 && game.Rally.State==RallyStage.StageState.Racing; i++)
                yield return new WaitForFixedUpdate();
            report.restrictedAtExpiry = game.Rally.RestrictedSecondsRemaining;
            report.restrictedExpiryCrashes = game.Rally.State == RallyStage.StageState.Crashed
                && report.restrictedAtExpiry == 0 && Mathf.Abs(game.Rally.Elapsed - offRoadStart - 2f) < .02f;
            Require(report.restrictedExpiryCrashes,"Staying off road for two seconds must explode the car.");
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

            Vector2 oilPosition = Vector2.zero, rockPosition = Vector2.zero;
            bool foundOil = false, foundRock = false;
            foreach (Vector2 position in hazards.HazardPositions)
            {
                var sample = hazards.Sample(position);
                if (!foundOil && sample.IsOil)
                {
                    oilPosition = position; foundOil = true;
                    report.oilGripMultiplier = sample.GripMultiplier; report.oilDrag = sample.Drag;
                }
                if (!foundRock && sample.Impact > 0)
                {
                    rockPosition = position; foundRock = true; report.rockImpact = sample.Impact;
                }
            }
            Require(foundOil && foundRock && report.oilGripMultiplier < 1 && report.oilDrag > 0,
                "Oil must lower grip and add drag; solid hazards must apply an impact.");
            var oilRoad = game.Track.GetNearest(oilPosition);
            game.Car.Teleport(oilPosition, Heading(oilRoad.tangent));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            report.oilAffectsCar = game.Car.IsOil;
            Require(report.oilAffectsCar, "Driving on the oil spill must select slippery physics.");
            game.View.transform.position=(Vector3)oilPosition+new Vector3(0,0,-10);
            yield return new WaitForEndOfFrame();
            Capture("oil-hazard.png");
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
            var burst = FindFirstObjectByType<CrashBurst>();
            Require(burst.ImageLoaded,"Crash must display the supplied explosion image.");
            var impact = burst.GetComponent<AudioSource>();
            float master = game.Master, engine = game.EngineVolume, crash = game.CrashVolume;
            try
            {
                game.Master = .5f;
                game.CrashVolume = .4f;
                game.EngineVolume = 0;
                yield return new WaitForEndOfFrame();
                Require(Mathf.Approximately(impact.volume, .17f) && game.Car.Engine.EngineVolume == 0,
                    "Crash must follow master and crash volume independently of the engine.");
                game.CrashVolume = 0;
                game.EngineVolume = .75f;
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(impact.volume == 0 && game.Car.Engine.EngineVolume == .75f,
                    "Silencing the crash must leave the engine level intact.");
            }
            finally
            {
                game.Master = master;
                game.CrashVolume = crash;
                game.EngineVolume = engine;
            }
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
                report.hazardInstructionSeen |= game.Rally.CurrentNote.Contains("OIL") || game.Rally.CurrentNote.Contains("ROCKS") || game.Rally.CurrentNote.Contains("FENCE");
                if (distance > game.Track.Length * .48f && distance < game.Track.Length * .48f + 70)
                {
                    game.View.transform.position = (Vector3)point.point + new Vector3(0, 0, -10);
                    yield return new WaitForEndOfFrame();
                    Capture("night-rally-road.png");
                    yield return null;
                }
            }
            var approach = game.Track.GetAtDistance(game.Track.Length - 55);
            // Approach slowly, off-centre and angled away from the entrance.
            Vector2 outside = new Vector2(approach.tangent.y, -approach.tangent.x);
            game.Car.Teleport(approach.point + outside * 5, Heading(approach.tangent) - 8);
            yield return new WaitForFixedUpdate();
            yield return null;
            report.tunnelTakesControl = game.Rally.State.ToString() == "Tunnel";
            Require(report.tunnelTakesControl, "Approaching the tunnel entrance must hand control to the finish drive.");
            game.View.transform.position = game.Car.RenderPosition + new Vector3(0, 0, -10);
            yield return new WaitForEndOfFrame();
            Capture("tunnel-auto-drive.png");
            yield return null;
            float tunnelStart = Time.realtimeSinceStartup;
            bool steeredIn = false;
            while (game.Rally.State.ToString() == "Tunnel" && Time.realtimeSinceStartup - tunnelStart < 8)
            {
                steeredIn |= game.Car.Steering < -.1f;
                yield return null;
            }
            report.finishState = game.Rally.State.ToString();
            report.tunnelCompletes = report.finishState == "Finished";
            Require(report.tunnelCompletes, "The car must drive into the tunnel automatically and end the level.");
            Require(steeredIn && game.Track.GetNearest(game.Car.transform.position).distance < 1,
                "The off-centre entry must steer back onto the tunnel centreline.");
            Require(game.Atmosphere.LampPower == Vector2.zero, "Light escaped through the tunnel roof.");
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

        void CheckSettings()
        {
            var menu = game.Menu;
            menu.PressSettings(0);
            for (int i = 1; i <= 4; i++) menu.PressSettings(i * .55);
            Require(!menu.ShowingSettings, "An expired input must not open settings.");
            menu.PressSettings(2.4);
            Require(menu.ShowingSettings && !game.Started, "The rolling input window failed.");
            bool original = MainMenu.ShadowEnabled;
            const string key = "Redline.ShadowEnabled";
            bool saved = PlayerPrefs.HasKey(key);
            try
            {
                menu.ActivateSelected();
                Require(MainMenu.ShadowEnabled != original, "Shadow preference did not change.");
                menu.StartLevelThree();
                Require((game.Track.transform.Find("Overhead passage") != null) == MainMenu.ShadowEnabled,
                    "Level 3 must honor the shadow setting at load.");
            }
            finally
            {
                if (saved) PlayerPrefs.SetInt(key, original ? 1 : 0);
                else PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
                if (game.Started) game.ReturnToMenu();
                menu.ShowHome();
            }
            menu.PressSettings(2.5);
            Require(!menu.ShowingSettings && MainMenu.ShadowEnabled == original, "Settings must reset on exit.");
            menu.ShowHome();
        }

        static float Heading(Vector2 tangent) => Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg - 90;
        static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        void Capture(string file)
        {
            CaptureFrame(game.View, Path.Combine(directory, file));
            report.screenshots.Add(file);
        }

        // Hidden Windows players may have no back buffer. Render the world directly
        // for lighting checks in that case. Normal captures still include the UI.
        internal static void CaptureFrame(Camera view, string path)
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--capture-world") < 0)
            {
                ScreenCapture.CaptureScreenshot(path);
                return;
            }
            var active = RenderTexture.active;
            var target = view.targetTexture;
            var frame = RenderTexture.GetTemporary(1280, 720, 24);
            var image = new Texture2D(frame.width, frame.height, TextureFormat.RGB24, false);
            try
            {
                view.targetTexture = frame;
                view.Render();
                RenderTexture.active = frame;
                image.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                view.targetTexture = target;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(frame);
                Destroy(image);
            }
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
