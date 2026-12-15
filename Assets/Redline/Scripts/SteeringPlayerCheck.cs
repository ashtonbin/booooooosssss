using System;
using System.IO;
using UnityEngine;

namespace Redline
{
    // Opt-in player check. Sample the completed car tick, then set the next tick's input.
    public sealed class SteeringPlayerCheck : MonoBehaviour
    {
        [Serializable] sealed class Report
        {
            public bool passed;
            public string error;
            public float tapMph, steer30ms, steer60ms, tapDegrees, quarterStick, peakMph;
            public int lockMs, reverseMs, yawReverseMs, releaseMs;
        }
        readonly Report report = new Report();
        RedeyeCar car;
        string directory;
        int tick = -1, steps;
        bool atCap;
        float initialHeading, previousHeading;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            int flag = Array.IndexOf(args, "--steering-check");
            if (flag < 0 || flag + 1 >= args.Length) return;
            var check = new GameObject("Steering response check").AddComponent<SteeringPlayerCheck>();
            check.directory = Directory.CreateDirectory(args[flag + 1]).FullName;
            Application.runInBackground = true;
        }

        void Start()
        {
            var game = FindFirstObjectByType<RedlineBootstrap>();
            game.Menu.StartCircuit();
            car = game.Car;
            var args = Environment.GetCommandLineArgs();
            int option = Array.IndexOf(args, "--test-vehicle");
            if (option >= 0 && option + 1 < args.Length && int.TryParse(args[option + 1], out int index)
                && index >= 0 && index < VehicleSpec.All.Length)
                car.ConfigureVehicle(VehicleSpec.All[index]);
            atCap = Array.IndexOf(args, "--test-at-cap") >= 0;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            if (Mathf.Abs(Time.fixedDeltaTime - .01f) > .00001f) { Finish("Expected 100 Hz simulation."); return; }
            LaunchStraight();
        }

        void LaunchStraight()
        {
            car.ResetToStart();
            car.Teleport(car.Track.Points[0], -90);
            car.ExternalInput = true;
            car.TestInput = Vector3.right;
        }

        void FixedUpdate()
        {
            if (++steps > 1500) { Finish("Steering check timed out."); return; }
            if (car.IsGrass) { Finish("Test left the paved straight."); return; }
            if (tick < 0 && car.SpeedMph < (atCap ? car.Spec.TopMph - .1f : 60)) return;
            tick++;
            if (tick > 110)
            {
                report.peakMph = Mathf.Max(report.peakMph, car.SpeedMph);
                if (tick == 760 || (car.Spec.Index > 0 && report.peakMph >= car.Spec.TopMph - .1f)) Validate();
                return;
            }
            float heading = car.transform.eulerAngles.z;
            if (tick == 0) { initialHeading = heading; report.tapMph = car.SpeedMph; }
            if (tick == 3) report.steer30ms = car.Steering;
            if (tick == 6) report.steer60ms = car.Steering;
            if (tick == 24) report.tapDegrees = Mathf.DeltaAngle(heading, initialHeading);
            if (tick == 34) report.quarterStick = -car.Steering;
            if (tick > 50 && tick <= 70 && report.lockMs == 0 && car.Steering >= .99f)
                report.lockMs = (tick - 50) * 10;
            if (tick > 70 && tick <= 95)
            {
                if (report.reverseMs == 0 && car.Steering < 0) report.reverseMs = (tick - 70) * 10;
                if (report.yawReverseMs == 0 && Mathf.DeltaAngle(previousHeading, heading) > .001f)
                    report.yawReverseMs = (tick - 70) * 10;
                if (tick == 95 && car.Steering > -.99f) { Finish("Countersteering never reached lock."); return; }
            }
            if (tick > 95 && report.releaseMs == 0 && Mathf.Abs(car.Steering) < .001f)
                report.releaseMs = (tick - 95) * 10;
            previousHeading = heading;
            if (tick == 110) { LaunchStraight(); return; }
            float input = tick < 6 ? 1 : tick < 24 ? 0 : tick < 34 ? -.25f : tick < 50 ? 0
                : tick < 70 ? 1 : tick < 95 ? -1 : 0;
            car.TestInput = new Vector3(.25f, 0, input);
        }

        void Validate()
        {
            if (report.steer30ms <= 0 || report.steer60ms <= report.steer30ms * 2)
                Finish("Steering should respond immediately and gain speed during the tap.");
            else if (report.tapDegrees < .4f || report.tapDegrees > 8) Finish("Tap is too weak or too abrupt.");
            else if (report.quarterStick < .06f || report.quarterStick > .31f) Finish("Partial stick lost precision.");
            else if (report.lockMs < 70 || report.lockMs > 200) Finish("Unexpected time to lock.");
            else if (report.reverseMs <= 0 || report.reverseMs > 100 || report.yawReverseMs <= 0 || report.yawReverseMs > 150)
                Finish("Slow or missing turn reversal.");
            else if (report.releaseMs <= 0 || report.releaseMs > 100) Finish("Steering did not recenter promptly.");
            else if (report.peakMph < car.Spec.TopMph - 1 || report.peakMph > car.Spec.TopMph + .01f)
                Finish("Expected the selected vehicle's speed cap.");
            else Finish("");
        }

        void Finish(string error)
        {
            enabled = false;
            report.passed = error.Length == 0;
            report.error = error;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.passed ? 0 : 2);
        }
    }
}
