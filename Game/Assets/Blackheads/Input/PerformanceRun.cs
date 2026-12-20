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
    // A run belongs to one session. Only the two comparison windows retain frame intervals.
    internal sealed class PerformanceRun
    {
        [Serializable]
        private class Settings
        {
            public int targetFps = 0;
            public string gitSha = "";
        }

        private sealed class Minute
        {
            private readonly List<double> intervals = new(3600);
            private int slow, cpuCount, gpuCount;
            private double total, cpu, gpu;

            public void Add(double ms, double threshold, double cpuMs, double gpuMs)
            {
                intervals.Add(ms);
                total += ms;
                if (ms > threshold) slow++;
                if (cpuMs > 0 && double.IsFinite(cpuMs)) { cpu += cpuMs; cpuCount++; }
                if (gpuMs > 0 && double.IsFinite(gpuMs)) { gpu += gpuMs; gpuCount++; }
            }

            public string Values()
            {
                int n = intervals.Count;
                if (n == 0) return "0,NA,NA,NA,NA,NA,NA";
                intervals.Sort();
                double p95 = intervals[(int)Math.Ceiling(n * .95) - 1];
                return FormattableString.Invariant($"{n},{1000 * n / total:F3},{p95:F3},{slow},{intervals[n - 1]:F3},") +
                    Average(cpu, cpuCount) + "," + Average(gpu, gpuCount);
            }

            private static string Average(double sum, int count) =>
                count > 0 ? (sum / count).ToString("F3", CultureInfo.InvariantCulture) : "NA";
        }

        private readonly LoopSession session;
        private readonly Minute first = new(), last = new();
        private readonly FrameTiming[] timing = new FrameTiming[1];
        private readonly int previousFps, targetFps;
        private readonly string metadata;
        private ulong lastTiming;
        private const long Second = 1_000_000_000;
        private long start = -1, previous;
        private long initial, peak;
        private bool stopped;
        public string FilePath { get; }

        public static PerformanceRun Start(LoopSession session, string config, string directory)
        {
            if (string.IsNullOrEmpty(config)) return null;
            var settings = JsonUtility.FromJson<Settings>(config);
            if (settings.targetFps != 30 && settings.targetFps != 60) return null;
            return new PerformanceRun(session, settings, directory);
        }

        private PerformanceRun(LoopSession session, Settings settings, string directory)
        {
            this.session = session;
            FilePath = Path.Combine(directory, $"performance-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.csv");
            targetFps = settings.targetFps;
            var quality = QualitySettings.names[QualitySettings.GetQualityLevel()];
            metadata = string.Join(",", string.IsNullOrEmpty(settings.gitSha) ? "NA" : settings.gitSha,
                Quote(Application.version), Quote(SystemInfo.deviceModel), Quote(SystemInfo.operatingSystem),
                $"{Screen.width}x{Screen.height}", Quote(quality), Quote(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name));
            previousFps = Application.targetFrameRate;
            Application.targetFrameRate = targetFps;
        }

        public void CaptureFrame()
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
            Sample(now, Profiler.GetTotalAllocatedMemoryLong(), cpu, gpu);
        }

        public void Sample(double now, long bytes, double cpuMs = 0, double gpuMs = 0)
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
                return;
            }
            if (timestamp <= previous) return;
            // Assign each whole frame once, according to its start time.
            long elapsed = previous - start;
            Minute window = elapsed < 60 * Second ? first : elapsed >= 540 * Second ? last : null;
            window?.Add((timestamp - previous) / 1_000_000d, 1500d / targetFps, cpuMs, gpuMs);
            previous = timestamp;
            if (timestamp - start < 600 * Second) return;

            Stop();
            string seed = session.LayoutSeed?.ToString(CultureInfo.InvariantCulture) ?? "NA";
            string shared = $",{Bytes(initial)},{Bytes(peak)},{Bytes(bytes)},{targetFps},{session.InitialCount}," +
                $"{seed},{session.Score},{session.CollectedCount},{metadata}";
            const string header = "minute,frames,avg_fps,p95_ms,long_frames,max_ms,cpu_avg_ms,gpu_avg_ms," +
                "unity_start_bytes,unity_peak_bytes,unity_end_bytes,target_fps,targets,seed,detached,collected," +
                "git_sha,version,device,os,resolution,quality,scene";
            try
            {
                File.WriteAllLines(FilePath, new[] { header, "first," + first.Values() + shared, "last," + last.Values() + shared });
                Debug.Log("[Performance] " + FilePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogError($"[Performance] {FilePath}: {e.Message}");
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
