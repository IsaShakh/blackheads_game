#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Collections;
using Blackheads.Gestures;
using Unity.Profiling;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face
{
    // Opt-in standalone A/B probe. No automatic touches in the game or on devices.
    internal sealed class TissueProbe : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(),"-tissueBench") < 0) return;
            var view = FindFirstObjectByType<TissueView>();
            if (view) view.gameObject.AddComponent<TissueProbe>();
        }

        IEnumerator Start()
        {
            yield return null;
            var router = FindFirstObjectByType<GestureInput>().Router;
            var loop = GetComponent<LoopView>();
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            var centre = loop.Pore(2).Target.Position;
            // Explicit offscreen render also runs with a minimized player.
            var target = RenderTexture.GetTemporary(720,1280,24);
            loop.Camera.enabled = false;
            loop.Camera.targetTexture = target;
            loop.Camera.aspect = 720f/1280;
            loop.Frame(centre,0,.043f);
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Tissue);
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            using var cpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
            var timings = new FrameTiming[1];
            Debug.Log($"A2.1 device {SystemInfo.graphicsDeviceName}, RT {target.width}x{target.height}, " +
                $"frame timing {FrameTimingManager.IsFeatureEnabled()}");
            int rate = Array.IndexOf(Environment.GetCommandLineArgs(),"-tissue60") >= 0 ? 60 :
                Array.IndexOf(Environment.GetCommandLineArgs(),"-tissue30") >= 0 ? 30 : 0;
            const int count = 240;
            var frames = new double[count];
            bool transfer = Array.IndexOf(Environment.GetCommandLineArgs(),"-transferBench") >= 0;
            for (int pass = 0; pass <= (transfer ? 2 : 1); pass++)
            {
                if (pass == 2)
                {
                    Vector2 tip = loop.Camera.WorldToScreenPoint(centre);
                    void Touch(Phase phase) => router.Handle(-1,phase,tip,Time.realtimeSinceStartupAsDouble);
                    Touch(Phase.Ended);
                    router.SelectTool(ToolKind.Loop);
                    yield return null;
                    Touch(Phase.Began);
                    while (!loop.Pore(2).Detached) yield return null;
                    Touch(Phase.Ended);
                    while (!loop.Session.TryGetLoosePosition(2,out _)) yield return null;
                    router.SelectTool(ToolKind.Tissue);
                    tip = loop.Camera.WorldToScreenPoint(loop.Pore(2).Flight.Support);
                    Touch(Phase.Began);
                    while (!loop.Pore(2).Carried) yield return null;
                    Debug.Log($"A22 carried score {loop.Session.Score}, pickups {loop.Session.CollectedCount}");
                }
                double draws = 0, tris = 0, gpuNs = 0, cpuNs = 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Debug.Log($"A2.1 start pass {pass}");
                for (int i = -90; i < count; ++i)
                {
                    if (pass > 0)
                    {
                        var point = centre + Vector3.right*(.006f*Mathf.Sin(.06f*i));
                        router.Handle(-1,i == -90 ? Phase.Began : Phase.Moved,
                            loop.Camera.WorldToScreenPoint(point),Time.realtimeSinceStartupAsDouble);
                    }
                    loop.Camera.Render();
                    if (FrameTimingManager.IsFeatureEnabled()) FrameTimingManager.CaptureFrameTimings();
                    if (rate > 0)
                    {
                        // Pace offscreen submissions for OS GPU counters only.
                        int sleep = (int)(1000d*(i+91)/rate-clock.Elapsed.TotalMilliseconds);
                        if (sleep > 0) System.Threading.Thread.Sleep(sleep);
                    }
                    yield return null;
                    if (i < 0) continue;
                    if (calls.Valid) draws += calls.LastValue;
                    if (triangles.Valid) tris += triangles.LastValue;
                    if (cpu.Valid) cpuNs += cpu.LastValue;
                    if (FrameTimingManager.IsFeatureEnabled() && FrameTimingManager.GetLatestTimings(1,timings) > 0)
                        gpuNs += timings[0].gpuFrameTime*1e6;
                    else if (gpu.Valid) gpuNs += gpu.LastValue;
                    frames[i] = Time.unscaledDeltaTime*1000;
                }
                Array.Sort(frames);
                Debug.Log($"A2.1 pass {pass} draws {draws/count:F2} tris {tris/count:F0} " +
                    $"CPU {cpuNs/count/1e6:F4} GPU {gpuNs/count/1e6:F4} ms, " +
                    $"frame median {frames[120]:F3} p95 {frames[227]:F3} worst {frames[239]:F3}");
            }
            loop.Camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            Application.Quit();
        }
    }
}
#endif
