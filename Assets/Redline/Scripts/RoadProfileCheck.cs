using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace Redline
{
    /// <summary>Opt-in player check: --road-profile-check &lt;directory&gt;. Enable frame timing stats in the test build for GPU timings.</summary>
    public sealed class RoadProfileCheck : MonoBehaviour
    {
        [Serializable] sealed class Sample
        {
            public string level;
            public int queries, frames, cpuFrames, gpuFrames, collections;
            public double scanMs, indexedMs, wallMsPerFrame, cpuMs, gpuMs, drawCallsPerFrame;
            public long queryAllocBytes, mainThreadAllocBytes, unityAllocatedBytes, managedUsedBytes;
        }

        [Serializable] sealed class Report
        {
            public bool passed, frameTimingEnabled;
            public string error = "", renderer;
            public int width, height, retries, releasedTracks;
            public Sample[] samples = new Sample[4];
        }

        readonly Report report = new Report();
        string directory;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--road-profile-check");
            if (index < 0) return;
            if (++index >= args.Length) { Application.Quit(2); return; }
            var check = new GameObject("Road profiling check").AddComponent<RoadProfileCheck>();
            check.directory = Directory.CreateDirectory(args[index]).FullName;
            Application.runInBackground = true;
        }

        void OnLog(string message, string trace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                report.error = message + "\n" + trace;
        }

        IEnumerator Start()
        {
            Time.captureDeltaTime = 1f / 60;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            Application.logMessageReceived += OnLog;
            var view = FindFirstObjectByType<RedlineBootstrap>().View;
            // A minimized Windows player can skip its backbuffer. Explicitly
            // submit one camera frame per iteration, also in unattended runs.
            var previous = view.targetTexture;
            var frame = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
            view.targetTexture = frame;
            view.enabled = false;
            var run = Run();
            while (report.error.Length == 0)
            {
                try { if (!run.MoveNext()) break; view.Render(); }
                catch (Exception e) { report.error = e.ToString(); break; }
                yield return run.Current;
            }
            (run as IDisposable)?.Dispose();
            view.enabled = true;
            view.targetTexture = previous;
            RenderTexture.ReleaseTemporary(frame);
            Application.logMessageReceived -= OnLog;
            report.passed = report.error.Length == 0;
            File.WriteAllText(Path.Combine(directory, "report.json"), JsonUtility.ToJson(report, true));
            Application.Quit(report.passed ? 0 : 2);
        }

        IEnumerator Run()
        {
            var game = FindFirstObjectByType<RedlineBootstrap>();
            report.renderer = SystemInfo.graphicsDeviceName;
            report.width = Screen.width;
            report.height = Screen.height;
            report.frameTimingEnabled = FrameTimingManager.IsFeatureEnabled();
            var timing = new FrameTiming[1];
            for (int i = 0; i < 5; ++i) game.Menu.PressSettings(i * .2);
            game.Menu.ToggleNoclip();
            game.Menu.ShowHome();
            game.Car.ExternalInput = true;
            game.Car.TestInput = Vector3.right;
            using var draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
            for (int pass = 0; pass < 2; pass++)
            for (int index = 0; index < 4; index++)
            {
                var course = (Course)(index + 1);
                game.StartLevel(course);
                var track = game.Track;
                if (track.Layout != course) throw new InvalidOperationException($"Could not start {course}");
                if (pass == 0)
                {
                    var sample = report.samples[index] = new Sample { level = course.ToString() };
                    Benchmark(track, sample);

                    // Advance in small enough steps for regular route tracking. Warm up
                    // the camera, weather and render counters before measuring wall time.
                    float s = 5, start = track.Length * .69f;
                    while (s < start)
                    {
                        s = Mathf.Min(start, s + 80);
                        game.Car.RollingStart(track.GetAtDistance(s), 32);
                        yield return null;
                    }
                    for (int i = 0; i < 40; i++)
                    {
                        game.Car.RollingStart(track.GetAtDistance(s += 32 * Time.captureDeltaTime), 32);
                        if (report.frameTimingEnabled) FrameTimingManager.CaptureFrameTimings();
                        yield return null;
                    }
                    int collections = GC.CollectionCount(0);
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    double begin = Time.realtimeSinceStartupAsDouble;
                    for (int i = 0; i < 150; i++)
                    {
                        game.Car.RollingStart(track.GetAtDistance(s += 32 * Time.captureDeltaTime), 32);
                        if (report.frameTimingEnabled) FrameTimingManager.CaptureFrameTimings();
                        yield return null;
                        sample.frames++;
                        if (draws.Valid) sample.drawCallsPerFrame += draws.LastValue;
                        if (!report.frameTimingEnabled || FrameTimingManager.GetLatestTimings(1, timing) == 0) continue;
                        if (timing[0].cpuFrameTime > 0) { sample.cpuMs += timing[0].cpuFrameTime; sample.cpuFrames++; }
                        if (timing[0].gpuFrameTime > 0) { sample.gpuMs += timing[0].gpuFrameTime; sample.gpuFrames++; }
                    }
                    sample.wallMsPerFrame = (Time.realtimeSinceStartupAsDouble - begin) * 1000 / sample.frames;
                    sample.mainThreadAllocBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                    sample.collections = GC.CollectionCount(0) - collections;
                    sample.drawCallsPerFrame /= sample.frames;
                    if (sample.cpuFrames > 0) sample.cpuMs /= sample.cpuFrames;
                    if (sample.gpuFrames > 0) sample.gpuMs /= sample.gpuFrames;
                    sample.unityAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
                    sample.managedUsedBytes = Profiler.GetMonoUsedSizeLong();
                    if (game.Rally.ProgressDistance < start) throw new InvalidOperationException($"Route stalled on {course}");
                }

                game.Rally.Restart();
                report.retries++;
                if (game.Track != track || game.Rally.HasStarted || !game.Car.Running)
                    throw new InvalidOperationException($"Retry failed on {course}");
                var asphalt = track.transform.Find("Asphalt");
                var mesh = asphalt.GetComponent<MeshFilter>().sharedMesh;
                var material = asphalt.GetComponent<MeshRenderer>().sharedMaterial;
                var texture = material.mainTexture;
                game.StartLevel((Course)((index + 1) % 4 + 1));
                yield return null;
                yield return null;
                if (track || mesh || material || texture)
                    throw new InvalidOperationException($"Previous road retained after leaving {course}");
                report.releasedTracks++;
            }
        }

        static void Benchmark(CircuitTrack track, Sample sample)
        {
            var p = track.Points;
            var cumulative = new float[p.Length];
            for (int i = 1; i < p.Length; ++i)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(p[i - 1], p[i]);
            var positions = new Vector2[1024];
            var expected = new CircuitTrack.Surface[positions.Length];
            var actual = new CircuitTrack.Surface[positions.Length];
            var rng = new System.Random(8321);
            for (int i = 0; i < positions.Length; i++)
            {
                int k = rng.Next(p.Length);
                float radius = i % 4 == 0 ? 0 : i % 4 == 1 ? 150 : track.roadHalfWidth;
                positions[i] = p[k] + new Vector2((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1) * radius;
            }
            positions[0] = p[0];
            positions[1] = p[p.Length - 1];
            Scan(p, cumulative, track.Length, p[0]);
            track.GetNearest(p[0]);
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < positions.Length; i++) expected[i] = Scan(p, cumulative, track.Length, positions[i]);
            sample.scanMs = clock.Elapsed.TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            for (int i = 0; i < positions.Length; i++) actual[i] = track.GetNearest(positions[i]);
            sample.indexedMs = clock.Elapsed.TotalMilliseconds;
            sample.queryAllocBytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            for (int i = 0; i < positions.Length; i++)
            {
                var a = actual[i]; var e = expected[i];
                if (a.progress != e.progress || a.distance != e.distance || !a.point.Equals(e.point) || !a.tangent.Equals(e.tangent))
                    throw new InvalidOperationException($"Projection changed on {track.Layout} at {positions[i]}");
                sample.queries++;
            }
        }

        // The original exact, in-order projection over all open-road segments.
        static CircuitTrack.Surface Scan(Vector2[] points, float[] cumulative, float total, Vector2 position)
        {
            CircuitTrack.Surface result = default;
            float best = float.MaxValue;
            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector2 a = points[i], delta = points[(i + 1) % points.Length] - a;
                float len2 = delta.sqrMagnitude;
                float t = len2 > .0001f ? Mathf.Clamp01(Vector2.Dot(position - a, delta) / len2) : 0;
                Vector2 point = a + delta * t;
                float distance2 = (position - point).sqrMagnitude;
                if (distance2 >= best) continue;
                best = distance2;
                float length = Mathf.Sqrt(len2);
                result.point = point;
                result.tangent = length > .0001f ? delta / length : Vector2.up;
                result.progress = (cumulative[i] + length * t) / total;
            }
            result.distance = Mathf.Sqrt(best);
            return result;
        }
    }
}
