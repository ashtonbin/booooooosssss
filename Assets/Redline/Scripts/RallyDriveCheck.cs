using System;
using System.IO;
using System.Globalization;
using UnityEngine;

namespace Redline
{
    /// <summary>Opt-in full route check using the same throttle, brake and steering as a player.</summary>
    [DefaultExecutionOrder(-90)]
    public sealed class RallyDriveCheck : MonoBehaviour
    {
        [Serializable] sealed class Report
        {
            public bool passed;
            public string state, error, vehicle;
            public int layoutSeed;
            public float elapsed, progress, maximumRoadOffset, secondsOffRoad;
            public int fixedSteps;
            public int oncomingCarsPassed, overtakingCarsPassed, gatesCleared;
            public float maxTrafficSpeed, maxTrafficAcceleration, maxLaneSpeed, maxTrafficTurn, maxWorldSpeed;
            public bool nightmare;
            public bool machineryPlayed, relayPlayed, gateLockPlayed;
            public int shadowCrossings;
            public bool overheadPlayed;
            public int warningPasses, escalationPasses, tunnelPasses, catastrophePasses, surgePasses;
            public float escalationSlip, surgeSlip, maxPanicBraking;
            public bool hornLoaded, headlightBlackoutSeen, headlightsRecovered;
            public float drivenTime, minimumLoadedDrivingRpm = 10000, averageLoadedDrivingRpm;
            public int loadedSamples, telemetrySamples;
            public float worstOffsetAtDistance, finalWorldX, finalWorldY, finalRoadDistance;
            public float finalSpeed, finalRouteDistance;
        }
        string directory;
        RedlineBootstrap game;
        Report report = new Report();
        float began;
        bool finished;
        StreamWriter telemetry;
        float telemetryClock;
        double loadedRpmSum;
        bool storm, levelThree;
        bool capturedSurge, capturedLightning, capturedTunnel;
        bool capturedTraffic;
        bool samplingTraffic;
        float lastTrafficSpeed, lastLaneOffset, lastHeading;
        Vector2 lastTrafficPosition;
        bool capturedShelter;
        int gateCapture;
        int shadowCapture;
        bool shadowInView, expectShadow;
        AudioSource overflight;
        AudioSource[] passAudio;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i=0;i<args.Length-1;i++)
            {
                // Keep existing QA scripts working under the former route name.
                bool stormRoute = args[i] == "--storm-drive-check" || args[i] == "--griefer-drive-check";
                if (!stormRoute && args[i] != "--rally-drive-check" && args[i] != "--level3-drive-check") continue;
                var check = new GameObject("Opt-in complete rally driving check").AddComponent<RallyDriveCheck>();
                check.storm = stormRoute;
                check.levelThree = args[i] == "--level3-drive-check";
                check.directory=Path.GetFullPath(args[i+1]); Directory.CreateDirectory(check.directory);
                check.began=Time.realtimeSinceStartup; Application.runInBackground=true; return;
            }
        }

        void Start()
        {
            game=FindFirstObjectByType<RedlineBootstrap>();
            var args = Environment.GetCommandLineArgs();
            report.nightmare = Array.IndexOf(args, "--test-nightmare") >= 0;
            bool original = storm && Array.IndexOf(args, "--test-original") >= 0;
            if (report.nightmare || original)
            {
                for (int i = 0; i < 5; i++) game.Menu.PressSettings(i * .2);
                if (report.nightmare) game.Menu.SetNightmare(true);
                if (original) game.Menu.ToggleOriginalLevelTwo();
            }
            if (levelThree) game.Menu.StartLevelThree();
            else if (storm) game.Menu.StartGriefer();
            else game.Menu.StartRace();
            game.Car.ExternalInput=true;
            if (game.Track.Layout != (levelThree ? Course.Level3 : storm ? Course.Level2 : Course.Level1)
                || game.Track.OriginalLevelTwo != original || !game.Rally.Traffic)
            { Finish(false, "Wrong route or missing traffic."); return; }
            if (game.Track.Nightmare != report.nightmare) { Finish(false, "Difficulty mismatch."); return; }
            int option = Array.IndexOf(args, "--test-vehicle");
            if (option >= 0 && option + 1 < args.Length && int.TryParse(args[option + 1], out int index)
                && index >= 0 && index < VehicleSpec.All.Length)
                game.Car.ConfigureVehicle(VehicleSpec.All[index]);
            report.vehicle = game.Car.Spec.Name;
            report.layoutSeed = game.Rally.Hazards.LayoutSeed;
            if (levelThree)
            {
                passAudio = game.Track.GetComponents<AudioSource>();
                expectShadow = MainMenu.ShadowEnabled;
                var source = game.Track.transform.Find("Overhead passage");
                if (source) overflight = source.GetComponent<AudioSource>();
            }
            Time.timeScale=levelThree ? 1 : 3;
            // Keep one control sample per physics tick even while saving a large PNG.
            if (Array.IndexOf(args, "--capture-world") >= 0)
            {
                Time.timeScale = 1;
                Time.captureDeltaTime = Time.fixedDeltaTime;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }
            telemetry=new StreamWriter(Path.Combine(directory,"engine-drive-telemetry.csv"));
            telemetry.WriteLine("elapsed_s,engine_rpm,gear,throttle,speed_mps,forward_speed_mps,stage");
        }

        void CheckStormTraffic(GrieferTraffic traffic)
        {
            float progress = StormProfile.Progress(game);
            bool newPass = traffic.PassedCount > report.warningPasses + report.escalationPasses
                + report.tunnelPasses + report.catastrophePasses + report.surgePasses;
            if (newPass)
            {
                if (progress < .20f) report.warningPasses++;
                else if (progress < StormProfile.TunnelStart) report.escalationPasses++;
                else if (progress < StormProfile.TunnelEnd) report.tunnelPasses++;
                else if (progress < .80f) report.catastrophePasses++;
                else report.surgePasses++;
            }
            float slip = Mathf.Abs(traffic.SlipDegrees);
            if (StormProfile.Shelter(progress) > .98f && (traffic.BrakeDemand > .01f || slip > .1f))
                Finish(false, "Storm manoeuvre continued inside the emergency tunnel.");
            if (progress >= .20f && progress < StormProfile.TunnelStart)
                report.escalationSlip = Mathf.Max(report.escalationSlip, slip);
            if (progress >= .80f) report.surgeSlip = Mathf.Max(report.surgeSlip, slip);
            if (traffic.BrakeDemand > 0 && samplingTraffic)
                report.maxPanicBraking = Mathf.Max(report.maxPanicBraking, (lastTrafficSpeed - traffic.Speed) / Time.fixedDeltaTime);
        }

        void FixedUpdate()
        {
            if (!game || finished) return;
            var car=game.Car; var stage=game.Rally;
            var traffic = stage.Traffic;
            if (traffic && traffic.Active)
            {
                if (storm) CheckStormTraffic(traffic);
                if (finished) return;
                float dt = Time.fixedDeltaTime;
                report.maxTrafficSpeed = Mathf.Max(report.maxTrafficSpeed, traffic.Speed);
                if (samplingTraffic)
                {
                    report.maxTrafficAcceleration = Mathf.Max(report.maxTrafficAcceleration, Mathf.Abs(traffic.Speed - lastTrafficSpeed) / dt);
                    report.maxLaneSpeed = Mathf.Max(report.maxLaneSpeed, Mathf.Abs(traffic.Lateral - lastLaneOffset) / dt);
                    report.maxTrafficTurn = Mathf.Max(report.maxTrafficTurn, Mathf.Abs(Mathf.DeltaAngle(lastHeading, traffic.Heading)) / dt);
                    report.maxWorldSpeed = Mathf.Max(report.maxWorldSpeed, Vector2.Distance(traffic.Position, lastTrafficPosition) / dt);
                    if (report.maxTrafficAcceleration > 6.51f || report.maxLaneSpeed > 7.51f || report.maxTrafficTurn > 82.1f)
                    { Finish(false, "Traffic exceeded its control limits."); return; }
                }
                lastTrafficSpeed = traffic.Speed;
                lastLaneOffset = traffic.Lateral;
                lastHeading = traffic.Heading;
                lastTrafficPosition = traffic.Position;
                samplingTraffic = true;
            }
            else samplingTraffic = false;
            report.fixedSteps++; report.state=stage.State.ToString();
            report.elapsed=stage.Elapsed; report.progress=stage.ProgressDistance;
            if (stage.State==RallyStage.StageState.Racing) report.drivenTime+=Time.fixedDeltaTime;
            telemetryClock+=Time.fixedDeltaTime;
            if (telemetryClock>=.1f)
            {
                telemetryClock-=.1f;
                telemetry.WriteLine(string.Format(CultureInfo.InvariantCulture,"{0:F3},{1:F2},{2},{3:F4},{4:F4},{5:F4},{6}",
                    stage.Elapsed,car.Rpm,car.Gear,car.Throttle,car.Velocity.magnitude,car.ForwardSpeed,stage.State));
                report.telemetrySamples++;
                if (stage.Elapsed>10 && stage.State==RallyStage.StageState.Racing && car.Throttle>.5f && car.Velocity.magnitude>10)
                {
                    report.loadedSamples++;
                    report.minimumLoadedDrivingRpm=Mathf.Min(report.minimumLoadedDrivingRpm,car.Rpm);
                    loadedRpmSum+=car.Rpm;
                    report.averageLoadedDrivingRpm=(float)(loadedRpmSum/report.loadedSamples);
                    if (car.Rpm<1700) { Finish(false,"Loaded road-speed engine RPM fell into the idle range."); return; }
                }
            }
            if (stage.State==RallyStage.StageState.Finished) { Finish(true,""); return; }
            if (stage.State==RallyStage.StageState.Crashed) { Finish(false,"The driver struck a road obstacle."); return; }
            if (stage.State==RallyStage.StageState.Tunnel) return;
            var road=game.Track.GetNearest(car.transform.position);
            if(road.distance>report.maximumRoadOffset)
            {
                report.maximumRoadOffset=road.distance;
                report.worstOffsetAtDistance=road.progress*game.Track.Length;
            }
            if (road.distance>game.Track.roadHalfWidth) report.secondsOffRoad+=Time.fixedDeltaTime;
            float along=road.progress*game.Track.Length;
            float speed=car.Velocity.magnitude;
            float targetSpeed = levelThree ? 27f : storm ? 56f : 31f;
            // Exercise full pulls and lifts in the much faster reward car.
            // The usual constant 27 m/s target barely uses its throttle.
            if (levelThree && car.Spec.Index == 3)
                targetSpeed = stage.Elapsed % 6f < 3f ? 30f : 25.5f;
            for (float look=5;look<145;look+=10)
            {
                Vector2 a=game.Track.GetAtDistance(along+look-8).tangent;
                Vector2 b=game.Track.GetAtDistance(along+look+8).tangent;
                float curvature=Mathf.Abs(Vector2.SignedAngle(a,b))*Mathf.Deg2Rad/16;
                float cornerSpeed=Mathf.Sqrt((levelThree ? 14f : storm ? 4f : 30f)/Mathf.Max(curvature,.001f));
                targetSpeed=Mathf.Min(targetSpeed,Mathf.Sqrt(cornerSpeed*cornerSpeed+(levelThree ? 16f : 12f)*Mathf.Max(0,look-8)));
            }
            if(storm && stage.Hazards)
                foreach(float hazardDistance in stage.Hazards.HazardDistances)
                {
                    float ahead=hazardDistance-along;
                    if(ahead>=-15 && ahead<145)
                        targetSpeed=Mathf.Min(targetSpeed,Mathf.Sqrt(14*14+2*5*Mathf.Max(0,ahead-50)));
                }
            float aim = levelThree ? 7f : storm ? Mathf.Clamp(speed*.55f+6,9,29) : 11f;
            var targetRoad=game.Track.GetAtDistance(along+aim);
            float lateral=stage.Hazards?stage.Hazards.SafeLateralOffsetAt(along+aim):0;
            if (stage.Traffic) lateral = stage.Traffic.GuideOffset(along + aim, lateral);
            Vector2 target=targetRoad.point+new Vector2(targetRoad.tangent.y,-targetRoad.tangent.x)*lateral;
            Vector2 delta=target-(Vector2)car.transform.position;
            float curve=2*Vector2.Dot(delta,car.transform.right)/Mathf.Max(delta.sqrMagnitude,1);
            float lockDegrees = RedeyeCar.SteeringLockDegrees(speed * RedeyeCar.TopSpeedMph / car.Spec.SteeringTopMph);
            float steer=Mathf.Clamp(Mathf.Atan(curve*RedeyeCar.ArcadeWheelbase)*Mathf.Rad2Deg/lockDegrees,-1,1);
            float gas=speed<targetSpeed ? Mathf.Clamp01((targetSpeed-speed)*.35f+.25f):0;
            // Exercise keyboard throttle on Levels 1 and 3. Coast briefly between pulls.
            if (!storm) gas = speed < targetSpeed - (car.Throttle > .5f ? 0 : .8f) ? 1 : 0;
            float brake=speed>targetSpeed+.7f ? Mathf.Clamp01((speed-targetSpeed)*.25f):0;
            car.TestInput=new Vector3(gas,brake,steer);
        }

        void Update()
        {
            if (levelThree && game && !finished)
            {
                Vector4 flight = Shader.GetGlobalVector("_OverheadFlight");
                if (flight.x > 0 && !shadowInView)
                {
                    report.shadowCrossings++;
                    shadowCapture = 0;
                }
                shadowInView = flight.x > 0;
                if (overflight && overflight.isPlaying && overflight.volume > 0) report.overheadPlayed = true;
                if (shadowInView && shadowCapture < 5 && flight.z >= .36f + shadowCapture * .07f)
                {
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory,
                        $"crossing-{report.shadowCrossings}-{++shadowCapture}.png"));
                }
            }
            if (passAudio != null)
                foreach (var voice in passAudio)
                {
                    if (!voice.isPlaying || !voice.clip || voice.mute || voice.volume <= 0) continue;
                    if (voice.loop) report.machineryPlayed = true;
                    else if (voice.clip.length < .5f) report.relayPlayed = true;
                    else report.gateLockPlayed = true;
                }
            if (levelThree && game && game.Track.IsLevelThree && gateCapture < 3)
            {
                int index = gateCapture * 14;
                if (game.Rally.ProgressDistance > game.Rally.Hazards.GateDistance(index) - 20)
                {
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, $"gate-{index+1}.png"));
                    gateCapture++;
                }
            }
            if (levelThree && !capturedShelter && game && game.Rally.State == RallyStage.StageState.Tunnel)
            {
                capturedShelter = true;
                RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "pass-tunnel.png"));
            }
            if (storm && game && game.Atmosphere)
            {
                float progress = StormProfile.Progress(game);
                if (!capturedTunnel && progress >= .50f)
                {
                    capturedTunnel = true;
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "emergency-tunnel.png"));
                }
                if (!capturedSurge && progress >= .80f && game.Rally.Traffic && Mathf.Abs(game.Rally.Traffic.SlipDegrees) > 5)
                {
                    capturedSurge = true;
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "storm-surge.png"));
                }
                Vector2 lampPower = game.Atmosphere.LampPower;
                if (!capturedLightning && game.Atmosphere.LightningStrength > .7f)
                {
                    capturedLightning = true;
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "lightning.png"));
                }
                if (!report.headlightBlackoutSeen && lampPower == Vector2.zero)
                {
                    report.headlightBlackoutSeen = true;
                    RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "headlight-blackout.png"));
                }
                if (report.headlightBlackoutSeen && lampPower == Vector2.one)
                    report.headlightsRecovered = true;
            }
            if (storm && !capturedShelter && game && game.Rally.State == RallyStage.StageState.Tunnel
                && game.Car.GuidedDistance > game.Track.Length - 48)
            {
                capturedShelter = true;
                RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "tunnel-shelter.png"));
            }
            if (storm && !capturedTraffic && game && game.Rally.Traffic && game.Rally.Traffic.Gap < 28)
            {
                capturedTraffic = true;
                RallyPlayerCheck.CaptureFrame(game.View, Path.Combine(directory, "oncoming.png"));
            }
            if (!finished && Time.realtimeSinceStartup-began>190) Finish(false,"Full route driving exceeded the deadline.");
        }
        void Finish(bool passed,string error)
        {
            if (finished) return; finished=true; Time.timeScale=1;
            if (passed && !storm && (report.drivenTime < (levelThree ? 90 : 60) || report.loadedSamples<100))
            { passed=false; error="The drive did not contain enough sustained loaded engine samples."; }
            if(game && game.Car && game.Track)
            {
                report.oncomingCarsPassed = game.Rally.Traffic ? game.Rally.Traffic.OncomingCount : 0;
                report.overtakingCarsPassed = game.Rally.Traffic ? game.Rally.Traffic.OvertakingCount : 0;
                report.gatesCleared = game.Rally.GatesCleared;
                report.hornLoaded = game.Rally.Traffic && game.Rally.Traffic.HornLoaded;
                if (passed && levelThree && (game.Rally.GatesCleared != 30 || game.Rally.Elapsed > RallyStage.LevelThreeLimit))
                { passed = false; error = "The driver must clear all 30 gates before the countdown ends."; }
                if (passed && levelThree && (report.shadowCrossings != (expectShadow ? 3 : 0) || shadowInView))
                { passed = false; error = "Wrong overhead encounter count or shadow left in tunnel."; }
                if (passed && storm && (!report.hornLoaded || !report.headlightBlackoutSeen || !report.headlightsRecovered))
                { passed = false; error = "Missing traffic horn, headlight blackout or headlight recovery."; }
                if (passed && (report.oncomingCarsPassed < 1 || report.overtakingCarsPassed < 1 || !report.hornLoaded))
                { passed = false; error = "Traffic wave or horn missing."; }
                if (passed && storm && (report.warningPasses < 1 || report.escalationPasses < 1 || report.tunnelPasses != 1
                    || report.catastrophePasses < 1 || report.surgePasses < 2))
                { passed = false; error = "Traffic did not cover the storm phases or the tunnel crossing."; }
                if (passed && storm && (report.maxPanicBraking < 3 || report.escalationSlip < 2 || report.surgeSlip <= report.escalationSlip))
                { passed = false; error = "Expected bounded panic braking and more severe skids in the final surge."; }
                Vector2 position=game.Car.transform.position;
                var nearest=game.Track.GetNearest(position);
                report.finalWorldX=position.x; report.finalWorldY=position.y;
                report.finalRoadDistance=nearest.distance; report.finalSpeed=game.Car.Velocity.magnitude;
                report.finalRouteDistance=nearest.progress*game.Track.Length;
            }
            if (telemetry!=null) { telemetry.Flush(); telemetry.Dispose(); telemetry=null; }
            report.passed=passed; report.error=error;
            File.WriteAllText(Path.Combine(directory,"report.json"),JsonUtility.ToJson(report,true));
            Debug.Log("Complete rally driving check "+(passed?"PASS":"FAIL")+": "+error);
            Application.Quit(passed?0:2);
        }
        void OnDestroy() { if (telemetry!=null) telemetry.Dispose(); }
    }
}
