#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Redline.Editor
{
    // Small local bridge for repeatable checks in the already-open Unity editor.
    [InitializeOnLoad]
    public static class RedlineEditorTools
    {
        const string ScenePath = "Assets/Scenes/RedeyeCircuit.unity";
        static double nextPoll, testStarted;
        static int testStage;
        static float hit60;
        static readonly List<string> errors = new List<string>();
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string CommandFile => Path.Combine(Root, "Temp", "RedlineEditorCommand.txt");
        static string ReportFile => Path.Combine(Root, "Temp", "RedlineEditorReport.json");

        static RedlineEditorTools()
        {
            EditorApplication.update += Tick;
            Application.logMessageReceived += OnLog;
            EditorApplication.delayCall += () =>
            {
                if (!File.Exists(Path.Combine(Root, ScenePath)) && !EditorApplication.isPlayingOrWillChangePlaymode &&
                    !EditorSceneManager.GetActiveScene().isDirty && EditorSceneManager.GetActiveScene().name == "SampleScene")
                    SetupScene();
                Report("ready", "Scripts imported. Redline menu is available.");
            };
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (testStage > 0 && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                errors.Add(message);
        }

        [MenuItem("Redline/Open Redeye Circuit")]
        public static void SetupScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!AssetDatabase.LoadAssetAtPath<Material>("Assets/Redline/Resources/RedlineSprite.mat"))
            {
                var spriteMaterial = new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default"));
                AssetDatabase.CreateAsset(spriteMaterial, "Assets/Redline/Resources/RedlineSprite.mat");
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraObject = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            cameraObject.tag = "MainCamera";
            var cam = cameraObject.GetComponent<Camera>(); cam.orthographic = true; cam.orthographicSize = 32;
            cam.transform.position = new Vector3(-130, -150, -10);
            cam.backgroundColor = new Color(.18f, .23f, .15f); cam.clearFlags = CameraClearFlags.SolidColor;
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            PlayerSettings.companyName = "Blacktop";
            PlayerSettings.productName = "Redeye - Blacktop Circuit";
            PlayerSettings.defaultScreenWidth = 1600; PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.runInBackground = true;
            AssetDatabase.SaveAssets();
            Report("scene-ready", ScenePath);
        }

        static void Tick()
        {
            if (testStage > 0) TestTick();
            if (EditorApplication.timeSinceStartup < nextPoll || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            nextPoll = EditorApplication.timeSinceStartup + .4;
            if (!File.Exists(CommandFile)) return;
            string command = File.ReadAllText(CommandFile).Trim(); File.Delete(CommandFile);
            try
            {
                switch (command)
                {
                    case "setup": SetupScene(); break;
                    case "play": EditorApplication.isPlaying = true; Report("playing", "Entering play mode"); break;
                    case "stop": testStage = 0; EditorApplication.isPlaying = false; Report("stopped", "Exited play mode"); break;
                    case "smoke": BeginTest(); break;
                    case "build": BuildPlayer(); break;
                    case "capture": Capture("manual"); break;
                    default: Report("unknown-command", command); break;
                }
            }
            catch (Exception ex) { Report("error", ex.ToString()); Debug.LogException(ex); }
        }

        static void BeginTest()
        {
            if (!EditorApplication.isPlaying) { Report("error", "Smoke test needs play mode."); return; }
            errors.Clear(); hit60 = 0;
            var game = UnityEngine.Object.FindFirstObjectByType<RedlineBootstrap>();
            if (!game || !game.Car) { Report("error", "Runtime world failed to initialize."); return; }
            game.Recover(); game.StartEngine(); game.Car.ExternalInput = true;
            game.Car.TestInput = Vector3.zero;
            testStarted = EditorApplication.timeSinceStartup; testStage = 1;
            Report("testing", "Checking idle, acceleration, brake/reverse, grip, and pause.");
        }

        static void TestTick()
        {
            var game = UnityEngine.Object.FindFirstObjectByType<RedlineBootstrap>();
            if (!EditorApplication.isPlaying || !game) { testStage = 0; return; }
            double elapsed = EditorApplication.timeSinceStartup - testStarted;
            switch (testStage)
            {
                case 1:
                    if (elapsed < 1) return;
                    Capture("idle");
                    game.Car.TestInput = new Vector3(1, 0, 0);
                    testStage = 2; testStarted = EditorApplication.timeSinceStartup;
                    break;
                case 2:
                    if (game.Car.SpeedMph >= 60 && hit60 == 0) hit60 = (float)elapsed;
                    if (elapsed < 4.2) return;
                    Capture("acceleration");
                    if (hit60 < 3 || hit60 > 4.1f) errors.Add("0-60 mph outside reference window: " + hit60);
                    game.Car.TestInput = new Vector3(0, 1, 0);
                    testStage = 3; testStarted = EditorApplication.timeSinceStartup;
                    break;
                case 3:
                    if (elapsed < 4.3) return;
                    if (game.Car.ForwardSpeed > -1) errors.Add("Brake/reverse transition failed: " + game.Car.ForwardSpeed);
                    game.Car.TestInput = Vector3.zero;
                    game.Car.transform.position = game.Track.StartPosition + Vector2.up * 45;
                    testStage = 4; testStarted = EditorApplication.timeSinceStartup;
                    break;
                case 4:
                    if (elapsed < .2) return;
                    if (!game.Car.IsGrass) errors.Add("Grass surface detection failed.");
                    game.TogglePause();
                    testStage = 5; testStarted = EditorApplication.timeSinceStartup;
                    break;
                case 5:
                    if (elapsed < .3) return;
                    Capture("mixer"); game.TogglePause();
                    foreach (var renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                        foreach (var material in renderer.sharedMaterials)
                            if (material && (!material.shader || !material.shader.isSupported)) errors.Add("Unsupported shader: " + material.name);
                    game.Car.ExternalInput = false; game.Recover();
                    float time = hit60; testStage = 0;
                    File.WriteAllText(ReportFile, JsonUtility.ToJson(new SmokeReport {
                        status = errors.Count == 0 ? "passed" : "failed", zeroToSixtySeconds = time,
                        trackLengthMetres = game.Track.Length, roadWidthMetres = game.Track.roadHalfWidth * 2,
                        errors = errors.ToArray(), message = "Idle/acceleration/mixer captures saved under Temp/RedlineQA."
                    }, true));
                    break;
            }
        }

        static void Capture(string name)
        {
            string directory = Path.Combine(Root, "Temp", "RedlineQA"); Directory.CreateDirectory(directory);
            ScreenCapture.CaptureScreenshot(Path.Combine(directory, name + ".png"));
        }

        [MenuItem("Redline/Build Windows Player")]
        public static void BuildPlayer()
        {
            if (EditorApplication.isPlaying) { Report("error", "Stop play mode before building."); return; }
            if (!File.Exists(Path.Combine(Root, ScenePath))) SetupScene();
            string output = Path.Combine(Root, "Builds", "RedeyeCircuit", "RedeyeCircuit.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { ScenePath }, locationPathName = output, target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            Report(report.summary.result == BuildResult.Succeeded ? "build-succeeded" : "build-failed",
                report.summary.result + " | " + report.summary.totalErrors + " errors | " + output);
        }

        public static void BatchBuild()
        {
            try
            {
                SetupScene();
                BuildPlayer();
                EditorApplication.Exit(File.ReadAllText(ReportFile).Contains("build-succeeded") ? 0 : 1);
            }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        static void Report(string status, string message)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportFile));
            File.WriteAllText(ReportFile, JsonUtility.ToJson(new SmokeReport { status = status, message = message }, true));
        }

        [Serializable]
        sealed class SmokeReport
        {
            public string status, message;
            public float zeroToSixtySeconds, trackLengthMetres, roadWidthMetres;
            public string[] errors;
        }
    }
}
#endif
