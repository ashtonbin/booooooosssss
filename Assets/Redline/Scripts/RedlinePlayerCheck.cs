using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Redline
{
    /// <summary>
    /// Opt-in built-player smoke check. A normal game launch never creates this component.
    /// Usage: Redeye.exe --redline-check C:\path\to\results
    /// </summary>
    public sealed class RedlinePlayerCheck : MonoBehaviour
    {
        [Serializable]
        sealed class CheckReport
        {
            public bool passed;
            public string unityVersion;
            public string graphicsDevice;
            public int screenWidth, screenHeight;
            public float durationSeconds;
            public float idleRpm;
            public long renderedAudioFrames;
            public float idleAudioPeak;
            public int recordedAudioLoops;
            public int separatedBlowerLoops;
            public float zeroToSixtySeconds = -1;
            public float pullSpeedMph;
            public int pullGear;
            public float reverseSpeedMph;
            public float pausedPositionDelta;
            public bool grassDetected;
            public float grassSpeedMph;
            public int checkedRenderers;
            public int carTextureWidth, carTextureHeight;
            public float logoBelowSixty, logoAboveSixty, highSpeedMph;
            public int smoothMotionFrames, zeroMotionFrames;
            public string antialiasing;
            public float idleCameraViewportX, idleCameraViewportY;
            public int idleSmokeParticles, launchSmokeParticles;
            public float launchWheelspin, smokeAtRoadSpeed;
            public bool startsOnMenu, vehicleMenuOpened, backReturnsHome;
            public bool whineControlPersists, whinePropertyRoutes, mutePreservesMaster;
            public List<string> screenshots = new List<string>();
            public List<string> errors = new List<string>();
        }

        string outputDirectory;
        float began;
        bool finished;
        CheckReport report;
        RedlineBootstrap game;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void LaunchWhenRequested()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] != "--redline-check") continue;
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    Debug.LogError("--redline-check requires an output directory.");
                    Application.Quit(2);
                    return;
                }
                try
                {
                    string directory = Path.GetFullPath(args[i + 1]);
                    Directory.CreateDirectory(directory);
                    var runner = new GameObject("Redline opt-in player verification").AddComponent<RedlinePlayerCheck>();
                    runner.outputDirectory = directory;
                    runner.began = Time.realtimeSinceStartup;
                    runner.report = new CheckReport
                    {
                        unityVersion = Application.unityVersion,
                        graphicsDevice = SystemInfo.graphicsDeviceType + " / " + SystemInfo.graphicsDeviceName,
                        screenWidth = Screen.width,
                        screenHeight = Screen.height
                    };
                    Application.runInBackground = true;
                    Application.logMessageReceived += runner.CaptureError;
                    runner.StartCoroutine(runner.RunSafely(runner.CheckSequence()));
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    Application.Quit(2);
                }
                return;
            }
        }

        void CaptureError(string message, string stack, LogType type)
        {
            if (finished || report == null) return;
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                report.errors.Add(type + ": " + message + (string.IsNullOrEmpty(stack) ? "" : "\n" + stack));
        }

        void Update()
        {
            if (!finished && report != null && Time.realtimeSinceStartup - began > 20f)
            {
                report.errors.Add("Player verification exceeded its 20-second deadline.");
                Finish();
            }
        }

        // Advancing the iterator here catches exceptions from the complete test sequence.
        IEnumerator RunSafely(IEnumerator sequence)
        {
            while (!finished)
            {
                bool next = false;
                object wait = null;
                Exception failure = null;
                try
                {
                    next = sequence.MoveNext();
                    if (next) wait = sequence.Current;
                }
                catch (Exception exception) { failure = exception; }
                if (failure != null)
                {
                    report.errors.Add(failure.ToString());
                    Finish();
                    yield break;
                }
                if (!next)
                {
                    Finish();
                    yield break;
                }
                yield return wait;
            }
        }

        IEnumerator CheckSequence()
        {
            // Bootstrap and this initializer can be called in either order.
            yield return null;
            game = FindFirstObjectByType<RedlineBootstrap>();
            Require(game && game.Car && game.Track && game.View, "Bootstrap, car, track and camera must exist.");
            Require(game.View.orthographic, "The game camera must be top-down orthographic.");
            Require(SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null, "Run the player with a graphics device to verify rendering.");
            Require(Screen.width > 0 && Screen.height > 0, "The player must have a drawable window.");
            Require(game.Car.Visual && game.Car.Visual.Body && game.Car.Visual.Body.sprite, "The Charger sprite must be present.");
            Require(game.Car.Visual.UsesDetailedTexture, "The reference-based Charger artwork must load.");
            var carTexture = game.Car.Visual.Body.sprite.texture;
            report.carTextureWidth = carTexture.width;
            report.carTextureHeight = carTexture.height;
            Require(carTexture.width >= 512 && carTexture.height >= 1024, "The detailed Charger texture must replace the pixel sprite.");
            Require(carTexture.filterMode != FilterMode.Point, "The detailed car must use smooth texture filtering.");
            Require(carTexture.GetPixel(0, 0).a < .05f, "The Charger sprite must have a transparent background.");
            report.startsOnMenu = !game.Started && !game.Car.Running && game.Menu;
            Require(report.startsOnMenu, "The game must open on the simple main menu.");
            var cameraData = game.View.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            Require(cameraData && cameraData.antialiasing != UnityEngine.Rendering.Universal.AntialiasingMode.None,
                "Camera edge anti-aliasing must be enabled.");
            report.antialiasing = cameraData.antialiasing.ToString();

            Renderer[] renderers = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            report.checkedRenderers = renderers.Length;
            Require(renderers.Length >= 5, "The circuit and car must create renderers.");
            foreach (Renderer renderer in renderers)
            {
                foreach (Material material in renderer.sharedMaterials)
                {
                    Require(material && material.shader, "Renderer has a missing material or shader: " + renderer.name);
                    Require(material.shader.isSupported && material.shader.name != "Hidden/InternalErrorShader",
                        "Unsupported shader on " + renderer.name + ": " + material.shader.name);
                }
            }
            Require(game.Car.Engine && game.Car.Engine.GetComponent<AudioSource>().isPlaying,
                "The engine's procedural audio carrier must be playing.");

            // Exercise both control entry points across Update frames without saving
            // test values to PlayerPrefs or changing the player's mix afterward.
            float originalWhine = game.Whine;
            float originalMaster = game.Master;
            bool originalMuted = game.Muted;
            try
            {
                game.Car.Engine.WhineVolume = .07f;
                yield return null;
                yield return null;
                report.whineControlPersists = Mathf.Approximately(game.Car.Engine.WhineVolume, .07f)
                    && Mathf.Approximately(game.Whine, .07f);
                Require(report.whineControlPersists, "The engine's whine control must survive game Update frames.");
                game.Whine = .79f;
                yield return null;
                report.whinePropertyRoutes = Mathf.Approximately(game.Car.Engine.WhineVolume, .79f);
                Require(report.whinePropertyRoutes, "The game's whine setting must change the live engine mix.");
                game.Master = .43f;
                game.Muted = true;
                yield return null;
                yield return null;
                report.mutePreservesMaster = game.Car.Engine.Muted
                    && Mathf.Approximately(game.Car.Engine.MasterVolume, .43f);
                Require(report.mutePreservesMaster, "Muting must preserve the chosen master volume.");
            }
            finally
            {
                game.Whine = originalWhine;
                game.Master = originalMaster;
                game.Muted = originalMuted;
                game.Car.Engine.Muted = originalMuted;
            }

            yield return new WaitForEndOfFrame();
            Capture("main-menu.png");
            yield return null;
            yield return null;

            game.Menu.OpenVehicles();
            report.vehicleMenuOpened = game.Menu.ShowingVehicles;
            Require(report.vehicleMenuOpened && !game.Started, "Vehicles must open without starting the car.");
            yield return new WaitForEndOfFrame();
            Require(game.Menu.VehicleImageLoaded, "The Hellcat PNG must appear on the Vehicles page.");
            Capture("vehicles.png");
            yield return null;
            yield return null;
            game.Menu.ShowHome();
            report.backReturnsHome = !game.Menu.ShowingVehicles;
            Require(report.backReturnsHome, "Back must return to the main menu.");

            game.Menu.StartCircuit();
            Require(game.Started && game.Car.Running, "Start must enter the circuit and enable driving.");
            game.Car.ExternalInput = true;
            game.Car.TestInput = Vector3.zero;
            yield return new WaitForSecondsRealtime(1f);
            report.idleRpm = game.Car.Rpm;
            Require(game.Car.Smoke, "The two rear-tire smoke emitters must exist.");
            report.idleSmokeParticles = game.Car.Smoke.LiveParticleCount;
            Require(report.idleSmokeParticles == 0, "The tires must not smoke at idle.");
            Vector3 carViewport = game.View.WorldToViewportPoint(game.Car.RenderPosition);
            report.idleCameraViewportX = carViewport.x;
            report.idleCameraViewportY = carViewport.y;
            var hud = game.GetComponent<RedlineHud>();
            Require(hud.EmblemLoaded, "The transparent Hellcat emblem must load.");
            report.logoBelowSixty = hud.LogoOpacity;
            Require(report.logoBelowSixty < .001f, "The Hellcat emblem must remain hidden below60MPH.");
            report.renderedAudioFrames = game.Car.Engine.RenderedFrames;
            report.idleAudioPeak = game.Car.Engine.LastBlockPeak;
            report.recordedAudioLoops = game.Car.Engine.RecordedLoopCount;
            report.separatedBlowerLoops = game.Car.Engine.SeparatedBlowerLoopCount;
            Require(game.Car.Engine.UsesRecording && report.recordedAudioLoops >= 3,
                "The supplied recording must load as a bank of RPM loops.");
            Require(report.separatedBlowerLoops == report.recordedAudioLoops,
                "Every recorded RPM loop must load its phase-aligned blower stem.");
            Require(report.renderedAudioFrames > 1000 && report.idleAudioPeak > .005f,
                "The Unity audio callback must generate nonzero engine audio.");
            Require(report.idleRpm >= 750 && report.idleRpm <= 1000, "Idle RPM must remain stable.");
            yield return new WaitForEndOfFrame();
            Capture("idle.png");
            yield return null;
            yield return null;

            game.Recover();
            game.Car.TestInput = new Vector3(1, 0, 0);
            float accelerationStart = Time.fixedUnscaledTime;
            bool launchSmokeCaptured = false;
            while (game.Car.SpeedMph < 60 && Time.fixedUnscaledTime - accelerationStart < 4.5f)
            {
                yield return new WaitForFixedUpdate();
                if (!launchSmokeCaptured && Time.fixedUnscaledTime - accelerationStart > .70f)
                {
                    report.launchSmokeParticles = game.Car.Smoke.LiveParticleCount;
                    report.launchWheelspin = game.Car.Wheelspin;
                    Require(report.launchSmokeParticles > 3 && report.launchWheelspin > .1f,
                        "Hard launches must produce visible rear-tire smoke.");
                    yield return new WaitForEndOfFrame();
                    Capture("launch-smoke.png");
                    launchSmokeCaptured = true;
                }
            }
            report.zeroToSixtySeconds = Time.fixedUnscaledTime - accelerationStart;
            report.pullSpeedMph = game.Car.SpeedMph;
            report.pullGear = game.Car.Gear;
            Require(report.pullSpeedMph >= 60, "Full throttle did not reach 60 MPH within 4.5 seconds.");
            Require(report.zeroToSixtySeconds >= 3f && report.zeroToSixtySeconds <= 4.5f,
                "0-60 must remain close to the Redeye reference.");
            Require(report.pullGear >= 2, "The automatic gearbox must upshift under acceleration.");
            yield return new WaitForEndOfFrame();
            Capture("pulling.png");
            yield return null;
            yield return null;

            Vector3 lastRender = game.Car.RenderPosition;
            float highStart = Time.unscaledTime;
            while (game.Car.SpeedMph < 85 && Time.unscaledTime - highStart < 2.4f)
            {
                yield return new WaitForEndOfFrame();
                float movement = Vector3.Distance(lastRender, game.Car.RenderPosition);
                if (Time.unscaledDeltaTime > .001f)
                {
                    report.smoothMotionFrames++;
                    if (movement < .001f) report.zeroMotionFrames++;
                }
                lastRender = game.Car.RenderPosition;
            }
            report.highSpeedMph = game.Car.SpeedMph;
            report.smokeAtRoadSpeed = game.Car.Smoke.EmittingStrength;
            Require(game.Car.Wheelspin < .001f && report.smokeAtRoadSpeed < .02f,
                "Launch smoke must stop as the tires hook up at road speed.");
            report.logoAboveSixty = hud.LogoOpacity;
            Require(report.highSpeedMph > 70 && report.logoAboveSixty > .01f && report.logoAboveSixty <= .131f,
                "The Hellcat emblem must fade in faintly above60MPH.");
            Require(report.smoothMotionFrames > 10 && report.zeroMotionFrames == 0,
                "Car presentation must move on every rendered frame during a sustained pull.");
            yield return new WaitForEndOfFrame();
            Capture("high-speed-dash.png");
            yield return null;
            yield return null;

            game.Car.TestInput = new Vector3(0, 1, 0);
            float brakeStart = Time.fixedUnscaledTime;
            while (Time.fixedUnscaledTime - brakeStart < 4.3f) yield return new WaitForFixedUpdate();
            report.reverseSpeedMph = game.Car.ForwardSpeed * 2.236936f;
            Require(game.Car.ForwardSpeed < -1, "Holding the brake must stop the car and transition into reverse.");

            game.Car.TestInput = Vector3.zero;
            game.TogglePause();
            Require(game.Paused && game.Car.Paused, "The menu must pause the car.");
            Vector3 pausedPosition = game.Car.transform.position;
            yield return new WaitForSecondsRealtime(.15f);
            report.pausedPositionDelta = Vector3.Distance(pausedPosition, game.Car.transform.position);
            Require(report.pausedPositionDelta < .001f, "The car moved while paused.");
            yield return new WaitForEndOfFrame();
            Capture("mixer.png");
            yield return null;
            yield return null;

            game.TogglePause();
            game.Recover();
            CircuitTrack.Surface start = game.Track.GetNearest(game.Car.transform.position);
            Vector2 normal = new Vector2(-start.tangent.y, start.tangent.x);
            game.Car.Teleport(start.point + normal * (game.Track.roadHalfWidth + game.Track.sidewalkWidth + 8), game.Car.transform.eulerAngles.z);
            game.Car.TestInput = new Vector3(1, 0, 0);
            yield return new WaitForSecondsRealtime(.35f);
            report.grassDetected = game.Car.IsGrass;
            Require(game.Car.Wheelspin < .001f && game.Car.Smoke.LiveParticleCount == 0,
                "Road-tire smoke must not be emitted on grass.");
            report.grassSpeedMph = game.Car.SpeedMph;
            Require(report.grassDetected, "Leaving the sidewalk must select the grass surface.");
            Require(report.grassSpeedMph < 4, "Grass must reduce traction and acceleration.");
            Require(!float.IsNaN(game.Car.Rpm) && !float.IsNaN(game.Car.SpeedMph), "Car state must remain finite.");
            game.Car.TestInput = Vector3.zero;
            game.Recover();
            Require(game.Car.SpeedMph < .01f, "Reset must return the car to rest.");
            yield return new WaitForEndOfFrame();
            Capture("reset.png");
            yield return null;
            yield return null;
            // A close camera view verifies the silhouette and high-resolution paint texture.
            game.enabled = false;
            game.View.orthographicSize = 5.8f;
            game.View.transform.position = game.Car.transform.position + new Vector3(0, 0, -10);
            yield return new WaitForEndOfFrame();
            Capture("car-detail.png");
            yield return null;
            yield return null;
            game.enabled = true;
            // CaptureScreenshot writes asynchronously; allow the final PNG to flush.
            yield return new WaitForSecondsRealtime(.35f);
        }

        void Capture(string fileName)
        {
            ScreenCapture.CaptureScreenshot(Path.Combine(outputDirectory, fileName));
            report.screenshots.Add(fileName);
        }

        static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= CaptureError;
            report.durationSeconds = Time.realtimeSinceStartup - began;
            foreach (string screenshot in report.screenshots)
            {
                string file = Path.Combine(outputDirectory, screenshot);
                if (!File.Exists(file) || new FileInfo(file).Length < 1024)
                    report.errors.Add("Screenshot was not written correctly: " + screenshot);
            }
            report.passed = report.errors.Count == 0;
            try
            {
                File.WriteAllText(Path.Combine(outputDirectory, "report.json"), JsonUtility.ToJson(report, true));
                Debug.Log("Redline player verification " + (report.passed ? "PASS" : "FAIL") + ": " + outputDirectory);
            }
            catch (Exception exception)
            {
                report.passed = false;
                Debug.LogException(exception);
            }
            if (report.passed && game && game.Menu) game.Menu.QuitGame();
            else Application.Quit(1);
        }

        void OnDestroy() { Application.logMessageReceived -= CaptureError; }
    }
}
