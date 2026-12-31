using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.Profiling;

[assembly: InternalsVisibleTo("Blackheads.Tests.EditMode")]
[assembly: InternalsVisibleTo("Blackheads.Tests.PlayMode")]

namespace Blackheads.Gestures
{
    // A run belongs to one session. Keep all slow intervals, but only two
    // comparison windows of ordinary frames. No file IO while measuring.
    internal sealed class PerformanceRun
    {
        [Serializable]
        private class Settings
        {
            public int targetFps = 0;
            public string gitSha = "";
        }

        private sealed class Window
        {
            private readonly List<double> intervals = new(3600);
            private int slow, cpuCount, gpuCount;
            private double total, cpu, gpu;

            private int overBudget;

            public void Add(double ms, bool over, bool isLong, double cpuMs, double gpuMs)
            {
                intervals.Add(ms);
                total += ms;
                if (isLong) slow++;
                if (over) overBudget++;
                if (cpuMs > 0 && double.IsFinite(cpuMs)) { cpu += cpuMs; cpuCount++; }
                if (gpuMs > 0 && double.IsFinite(gpuMs)) { gpu += gpuMs; gpuCount++; }
            }

            public string Row(string name, string shared)
            {
                int n = intervals.Count;
                if (n == 0) return name + ",0,NA,NA,NA,NA,NA,NA" + shared + ",NA,NA,NA";
                intervals.Sort();
                double Rank(double fraction) => intervals[(int)Math.Ceiling(n * fraction) - 1];
                return FormattableString.Invariant($"{name},{n},{1000 * n / total:F3},{Rank(.95):F3},{slow},{intervals[n-1]:F3},") +
                    Average(cpu, cpuCount) + "," + Average(gpu, gpuCount) + shared +
                    FormattableString.Invariant($",{Rank(.50):F3},{Rank(.99):F3},{overBudget}");
            }

            private static string Average(double sum, int count) =>
                count > 0 ? (sum / count).ToString("F3", CultureInfo.InvariantCulture) : "NA";
        }

        private readonly LoopSession session;
        internal readonly struct Marker
        {
            public readonly string Name, Zone;
            public readonly ToolKind? Tool;
            public readonly PhaseKind? Phase;
            public Marker(string name, string zone, ToolKind? tool, PhaseKind? phase) =>
                (Name,Zone,Tool,Phase)=(name,zone,tool,phase);
        }

        // The short run needs a complete timeline even when every frame is fast.
        // The long run retains only exceptions outside the two summary windows.
        private readonly List<(int frame,long elapsed,long duration,Marker marker,double cpu,double gpu)> trace = new();
        private string layout;
        private Marker previousMarker;
        private int frame;
        private long LongLimit => 3*Second/(2*targetFps);
        private long Budget => (Second+targetFps-1)/targetFps;
        private const int Warmup = 90, Samples = 240;
        private readonly bool shortWindow;
        private readonly Window first = new(), last = new();
        private readonly FrameTiming[] timing = new FrameTiming[1];
        private readonly int previousFps, targetFps;
        private readonly string metadata;
        private ulong lastTiming;
        private const long Second = 1_000_000_000;
        private long start = -1, previous;
        private long initial, peak;
        private bool stopped;
        public string FilePath { get; }
        public string IntervalsPath { get; }
        public string FramesPath { get; }

        public static PerformanceRun Start(LoopSession session, string config, string directory, bool shortWindow = false)
        {
            if (string.IsNullOrEmpty(config)) return null;
            var settings = JsonUtility.FromJson<Settings>(config);
            if (settings.targetFps != 30 && settings.targetFps != 60) return null;
            return new PerformanceRun(session, settings, directory, shortWindow);
        }

        private PerformanceRun(LoopSession session, Settings settings, string directory, bool shortWindow)
        {
            this.session = session;
            this.shortWindow = shortWindow;
            string id = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.csv";
            FilePath = Path.Combine(directory, (shortWindow ? "window-" : "performance-") + id);
            IntervalsPath = Path.Combine(directory, $"intervals-{id}");
            if (shortWindow)
            {
                FramesPath = Path.Combine(directory, $"frames-{id}");
                trace.Capacity = Samples;
            }
            targetFps = settings.targetFps;
            var quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
            metadata = string.Join(",", string.IsNullOrEmpty(settings.gitSha) ? "NA" : settings.gitSha,
                Quote(Application.version), Quote(SystemInfo.deviceModel), Quote(SystemInfo.operatingSystem),
                $"{Screen.width}x{Screen.height}", Quote(quality), Quote(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name));
            previousFps = Application.targetFrameRate;
            Application.targetFrameRate = targetFps;
        }

        public void CaptureFrame(GestureRouter router)
        {
            if (stopped) return;
            double now = Time.realtimeSinceStartupAsDouble;
            double cpu = 0, gpu = 0;
            if (FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].frameStartTimestamp != lastTiming)
                {
                    lastTiming = timing[0].frameStartTimestamp;
                    cpu = timing[0].cpuFrameTime;
                    gpu = timing[0].gpuFrameTime;
                }
            }
            var driver=router.Driver;
            if (start < 0 && driver) layout = driver.Prepared?.CaseId;
            var pose=driver ? driver.LastPose : null;
            bool camera=router.Mode==GestureMode.Camera;
            bool contact=!camera && pose is { Valid:true } && pose.Value.Tool==ToolDriver.Code(router.SelectedTool);
            PhaseKind? phase=contact && pose.Value.Key is PartKey key && session.TryRead(key,out var part)
                ? part.Phase : null;
            var marker=new Marker(camera ? "camera" : contact ? "contact" : "idle",
                driver ? driver.Character?.ActiveZoneId : null,router.SelectedTool,phase);
            Sample(now, Profiler.GetTotalAllocatedMemoryLong(), cpu, gpu,marker);
        }

        public void Sample(double now, long bytes, double cpuMs = 0, double gpuMs = 0, Marker marker = default)
        {
            if (stopped) return;
            // Round timestamps before subtracting. A fractional origin must not move a
            // boundary frame into the previous minute or put 25 ms just over the limit.
            long timestamp = (long)Math.Round(now * Second);
            peak = Math.Max(peak, bytes);
            if (start < 0)
            {
                initial = bytes;
                start = previous = timestamp;
                previousMarker = marker;
                return;
            }
            if (timestamp <= previous) return;
            // Count complete intervals. The boundary sample ends the warmup and
            // supplies the start marker and memory baseline of the first measurement.
            if (shortWindow && frame < Warmup)
            {
                frame++;
                initial = peak = bytes;
                previous = timestamp;
                previousMarker = marker;
                return;
            }
            // Assign each whole frame once, according to its start time.
            long elapsed = previous - start;
            Window window = shortWindow || elapsed < 60 * Second ? first : elapsed >= 540 * Second ? last : null;
            long duration = timestamp - previous;
            // An ideal 1/30 or 1/60 alternates between two adjacent integer
            // nanosecond durations. Accept both representations of the limit.
            bool over = duration > Budget;
            window?.Add(duration/1_000_000d, over, duration>LongLimit, cpuMs, gpuMs);
            if (over || shortWindow) trace.Add((frame,elapsed,duration,previousMarker,cpuMs,gpuMs));
            frame++;
            previousMarker = marker;
            previous = timestamp;
            if (shortWindow ? frame < Warmup + Samples : timestamp - start < 600 * Second) return;

            Stop();
            string seed = session.LayoutSeed?.ToString(CultureInfo.InvariantCulture) ?? "NA";
            string shared = $",{Bytes(initial)},{Bytes(peak)},{Bytes(bytes)},{targetFps},{session.InitialCount}," +
                $"{seed},{session.Score},{session.CollectedCount},{metadata}," +
                $"{session.Current.Run},{session.Current.Parts.Count},{Quote(layout)},{(shortWindow ? Warmup : 0)}";
            const string header = "minute,frames,avg_fps,p95_ms,long_frames,max_ms,cpu_avg_ms,gpu_avg_ms," +
                "unity_start_bytes,unity_peak_bytes,unity_end_bytes,target_fps,targets,seed,detached,collected," +
                "git_sha,version,device,os,resolution,quality,scene,run,parts,layout,warmup_frames,p50_ms,p99_ms,over_budget";
            try
            {
                File.WriteAllLines(IntervalsPath,Intervals());
                if (shortWindow) File.WriteAllLines(FramesPath,Intervals(includeFast:true));
                File.WriteAllLines(FilePath, shortWindow
                    ? new[] { header, first.Row("sample",shared) }
                    : new[] { header, first.Row("first",shared), last.Row("last",shared) });
                Debug.Log("[Performance] " + FilePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[Performance] {FilePath}: {e.Message}");
            }
        }

        IEnumerable<string> Intervals(bool includeFast=false)
        {
            yield return "run,target_fps,frame,start_ns,duration_ns,over_budget,long_frame,marker,zone,tool,phase,cpu_latest_ms,gpu_latest_ms";
            string Metric(double value) => value>0 && double.IsFinite(value) ?
                value.ToString("R",CultureInfo.InvariantCulture) : "NA";
            foreach(var item in trace)
            {
                if (!includeFast && item.duration<=Budget) continue;
                var m=item.marker;
                yield return FormattableString.Invariant(
                    $"{session.Current.Run},{targetFps},{item.frame},{item.elapsed},{item.duration},{(item.duration>Budget ? 1 : 0)},{(item.duration>LongLimit ? 1 : 0)},") +
                    string.Join(",",Quote(m.Name),Quote(m.Zone),m.Tool?.ToString() ?? "NA",m.Phase?.ToString() ?? "NA",
                        Metric(item.cpu),Metric(item.gpu));
            }
        }

        public void Stop()
        {
            if (stopped) return;
            stopped = true;
            Application.targetFrameRate = previousFps;
        }

        private static string Bytes(long value) => value > 0 ? value.ToString(CultureInfo.InvariantCulture) : "NA";
        private static string Quote(string value) =>
            string.IsNullOrEmpty(value) ? "NA" : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
