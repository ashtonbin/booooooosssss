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
            public string state, error;
            public float elapsed, progress, minimumFogGap = 10000, maximumRoadOffset, secondsOffRoad;
            public int fixedSteps;
            public int oncomingCarsPassed;
            public float maximumBodyRoll;
            public bool hairpinRevealSeen;
            public bool hornLoaded, headlightBlackoutSeen, headlightsRecovered;
            public float drivenTime, minimumLoadedDrivingRpm = 10000, averageLoadedDrivingRpm;
            public int loadedSamples, telemetrySamples;
            public float worstOffsetAtDistance, finalWorldX, finalWorldY, finalRoadDistance;
            public float finalSpeed, finalFogGap, finalRouteDistance;
        }
        string directory;
        RedlineBootstrap game;
        Report report = new Report();
        float began;
        bool finished;
        StreamWriter telemetry;
        float telemetryClock;
        double loadedRpmSum;
        bool griefer;
        bool capturedChase;
        bool capturedTraffic;
        bool capturedShelter;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i=0;i<args.Length-1;i++) if (args[i]=="--rally-drive-check" || args[i]=="--griefer-drive-check")
            {
                var check = new GameObject("Opt-in complete rally driving check").AddComponent<RallyDriveCheck>();
                check.griefer = args[i] == "--griefer-drive-check";
                check.directory=Path.GetFullPath(args[i+1]); Directory.CreateDirectory(check.directory);
                check.began=Time.realtimeSinceStartup; Application.runInBackground=true; return;
            }
        }

        void Start()
        {
            game=FindFirstObjectByType<RedlineBootstrap>();
            if (griefer) game.Menu.StartGriefer(); else game.Menu.StartRace();
            game.Menu.ContinueRally();
            game.Car.ExternalInput=true; Time.timeScale=3;
            telemetry=new StreamWriter(Path.Combine(directory,"engine-drive-telemetry.csv"));
            telemetry.WriteLine("elapsed_s,engine_rpm,gear,throttle,speed_mps,forward_speed_mps,stage");
        }

        void FixedUpdate()
        {
            if (!game || finished) return;
            var car=game.Car; var stage=game.Rally;
            report.fixedSteps++; report.state=stage.State.ToString();
            report.elapsed=stage.Elapsed; report.progress=stage.ProgressDistance;
            report.minimumFogGap=Mathf.Min(report.minimumFogGap,stage.FogGap);
            report.maximumBodyRoll = Mathf.Max(report.maximumBodyRoll, Mathf.Abs(car.BodyRoll));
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
            if (stage.State==RallyStage.StageState.Caught) { Finish(false,"The road-following driver was caught by the fog."); return; }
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
            float targetSpeed=56;
            for (float look=5;look<145;look+=10)
            {
                Vector2 a=game.Track.GetAtDistance(along+look-8).tangent;
                Vector2 b=game.Track.GetAtDistance(along+look+8).tangent;
                float curvature=Mathf.Abs(Vector2.SignedAngle(a,b))*Mathf.Deg2Rad/16;
                float cornerSpeed=Mathf.Sqrt(4.0f/Mathf.Max(curvature,.001f));
                targetSpeed=Mathf.Min(targetSpeed,Mathf.Sqrt(cornerSpeed*cornerSpeed+2*6*Mathf.Max(0,look-8)));
            }
            if(stage.Hazards)
                foreach(float hazardDistance in stage.Hazards.HazardDistances)
                {
                    float ahead=hazardDistance-along;
                    if(ahead>=-15 && ahead<145)
                        targetSpeed=Mathf.Min(targetSpeed,Mathf.Sqrt(14*14+2*5*Mathf.Max(0,ahead-50)));
                }
            float aim=Mathf.Clamp(speed*.55f+6,9,29);
            var targetRoad=game.Track.GetAtDistance(along+aim);
            float lateral=stage.Hazards?stage.Hazards.SafeLateralOffsetAt(along+aim):0;
            if (stage.Traffic && stage.Traffic.Gap < 90 && stage.Traffic.Gap > -20)
            {
                float approach = Mathf.InverseLerp(90, 40, stage.Traffic.Gap);
                float release = Mathf.InverseLerp(-20, -5, stage.Traffic.Gap);
                float escapeOffset = stage.Traffic.EscapeSide == "left" ? -4.1f : 4.1f;
                lateral = Mathf.Lerp(lateral, escapeOffset, approach * release);
            }
            Vector2 target=targetRoad.point+new Vector2(targetRoad.tangent.y,-targetRoad.tangent.x)*lateral;
            Vector2 delta=target-(Vector2)car.transform.position;
            float curve=2*Vector2.Dot(delta,car.transform.right)/Mathf.Max(delta.sqrMagnitude,1);
            float lockDegrees = RedeyeCar.SteeringLockDegrees(speed);
            float steer=Mathf.Clamp(Mathf.Atan(curve*3.05f)*Mathf.Rad2Deg/lockDegrees,-1,1);
            float gas=speed<targetSpeed ? Mathf.Clamp01((targetSpeed-speed)*.35f+.25f):0;
            float brake=speed>targetSpeed+.7f ? Mathf.Clamp01((speed-targetSpeed)*.25f):0;
            car.TestInput=new Vector3(gas,brake,steer);
        }

        void Update()
        {
            if (griefer && game && game.Atmosphere)
            {
                Vector2 lampPower = game.Atmosphere.LampPower;
                if (!report.headlightBlackoutSeen && lampPower == Vector2.zero)
                {
                    report.headlightBlackoutSeen = true;
                    ScreenCapture.CaptureScreenshot(Path.Combine(directory, "headlight-blackout.png"));
                }
                if (report.headlightBlackoutSeen && lampPower == Vector2.one)
                    report.headlightsRecovered = true;
            }
            if (griefer && !report.hairpinRevealSeen && game && game.HairpinReveal > .92f)
            {
                report.hairpinRevealSeen = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(directory, "hairpin-reveal.png"));
            }
            if (griefer && !capturedShelter && game && game.Rally.State == RallyStage.StageState.Tunnel
                && game.Car.GuidedDistance > game.Track.Length - 48)
            {
                capturedShelter = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(directory, "tunnel-shelter.png"));
            }
            if (griefer && !capturedTraffic && game && game.Rally.Traffic && game.Rally.Traffic.Gap < 28)
            {
                capturedTraffic = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(directory, "oncoming.png"));
            }
            if (griefer && !capturedChase && game && game.Rally.Elapsed > 3 && game.Rally.FogGap < 31)
            {
                capturedChase = true;
                ScreenCapture.CaptureScreenshot(Path.Combine(directory, "griefer-chase.png"));
            }
            if (!finished && Time.realtimeSinceStartup-began>190) Finish(false,"Full route driving exceeded the deadline.");
        }
        void Finish(bool passed,string error)
        {
            if (finished) return; finished=true; Time.timeScale=1;
            if (passed && !griefer && (report.drivenTime<90 || report.loadedSamples<100))
            { passed=false; error="The drive did not contain enough sustained loaded engine samples."; }
            if(game && game.Car && game.Track)
            {
                report.oncomingCarsPassed = game.Rally.Traffic ? game.Rally.Traffic.PassedCount : 0;
                report.hornLoaded = game.Rally.Traffic && game.Rally.Traffic.HornLoaded;
                if (passed && griefer && (!report.hornLoaded || !report.headlightBlackoutSeen || !report.headlightsRecovered))
                { passed = false; error = "Missing traffic horn, headlight blackout or headlight recovery."; }
                if (passed && griefer && report.oncomingCarsPassed < 8)
                { passed = false; error = "The Griefer run missed an oncoming encounter."; }
                if (passed && griefer && !report.hairpinRevealSeen)
                { passed = false; error = "The Griefer run missed the hairpin reveal."; }
                if (passed && griefer && report.maximumBodyRoll < 4)
                { passed = false; error = "The Charger did not visibly load its suspension during the run."; }
                Vector2 position=game.Car.transform.position;
                var nearest=game.Track.GetNearest(position);
                report.finalWorldX=position.x; report.finalWorldY=position.y;
                report.finalRoadDistance=nearest.distance; report.finalSpeed=game.Car.Velocity.magnitude;
                report.finalFogGap=game.Rally.FogGap; report.finalRouteDistance=nearest.progress*game.Track.Length;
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
