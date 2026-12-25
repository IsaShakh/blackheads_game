#if DEVELOPMENT_BUILD && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Collections;
using System.Globalization;
using Blackheads.Gestures;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using Clock = System.Diagnostics.Stopwatch;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face
{
    // Opt-in Win64 Development Player probe. Synthetic setup is outside the
    // measurement window. Same camera, poses and time steps for both paths.
    internal sealed class DenseProbe : MonoBehaviour
    {
        LoopView loop;
        TissueView tissue;
        GestureRouter router;
        Camera cam;
        RenderTexture target;
        string path;
        static readonly Clock startup = new Clock();
        static bool Has(string key) => Array.IndexOf(Environment.GetCommandLineArgs(),key) >= 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Begin()
        {
            if (Has("-faceBench"))
            {
                Application.runInBackground = true;
                Application.logMessageReceived += (_, _, type) =>
                {
                    if (type == LogType.Exception) Application.Quit(2);
                };
            }
            startup.Restart();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            if (Has("-denseBench") || Has("-faceBench"))
                FindFirstObjectByType<LoopView>().gameObject.AddComponent<DenseProbe>();
        }

        IEnumerator Start()
        {
            yield return null;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            loop = GetComponent<LoopView>();
            tissue = GetComponent<TissueView>();
            router = FindFirstObjectByType<GestureInput>().Router;
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            path = loop.Dense == null ? "controls" : loop.Dense.Combined ? "combined" : "instances";
            Debug.Log($"A23 {path} load {startup.Elapsed.TotalMilliseconds:F3} ms {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName}");
            target = RenderTexture.GetTemporary(720,1280,24);
            cam = loop.Camera;
            cam.enabled = false;
            cam.targetTexture = target;
            cam.aspect = 720f/1280;
            // Manual update and render in the same frame so instancing and
            // combined renderers are sampled after the identical state upload.
            loop.enabled = tissue.enabled = false;
            loop.Connect();
            if (Has("-faceBench"))
            {
                yield return Compare();
                loop.Disconnect();
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Application.Quit();
                yield break;
            }
            var centre = new Vector3(0,.001f,-.0228f);
            var s = loop.Session;
            int id = loop.Dense == null ? 2 : 183;
            var at = loop.Pore(id).Target.Position;
            loop.Frame(centre,0,.043f);
            yield return Measure("rest");
            yield return Measure("orbit");
            loop.Frame(centre,0,LoopView.CloseWidth);
            yield return Measure("macro");
            router.SetMode(GestureMode.Tool);
            Send(Phase.Began,at);
            yield return Measure("press");
            Send(Phase.Canceled,at);
            if (loop.Dense != null)
            {
                for (int i = 0; i < 10; i++) s.Step(loop.At(i).Target.Id,1,.48f,false);
                yield return Measure("partial10");
            }
            s.Step(id,1,1,false);
            Tick(.016f);
            Tick(.28f);
            loop.Frame(centre,0,.043f);
            yield return Measure("loose1");
            router.SelectTool(ToolKind.Tissue);
            var support = loop.Pore(id).Flight.Support;
            Send(Phase.Began,support);
            for (int i = 0; i < 40; ++i) Tick(1f/60);
            yield return Measure("wipe1");
            Send(Phase.Ended,support);
            router.SelectTool(ToolKind.Loop);
            Tick(.016f);
            if (loop.Dense != null)
            {
                for (int i = 0; i < 25; ++i) s.Step(loop.At(i).Target.Id,1,1,false);
                Tick(.016f);
                Tick(.28f);
                yield return Measure("loose25");
                // Collect through TissueInput. Hide between individual passes
                // to prepare a high-occupancy cloth without waiting for flips.
                for (int i = 0; i < 25; ++i)
                {
                    var p = loop.At(i);
                    if (!s.TryGetLoosePosition(p.Target.Id,out _)) continue;
                    router.SelectTool(ToolKind.Tissue);
                    Send(Phase.Began,p.Flight.Support);
                    Send(Phase.Ended,p.Flight.Support);
                    router.SelectTool(ToolKind.Loop);
                    Tick(.016f);
                }
                router.SelectTool(ToolKind.Tissue);
                Send(Phase.Began,at);
                yield return Measure("wipeMany");
                Send(Phase.Ended,at);
                router.SelectTool(ToolKind.Loop);
                Tick(.016f);
                for (int i = 0; i < loop.Count-10; ++i) s.Step(loop.At(i).Target.Id,1,1,false);
                Tick(.016f);
                Tick(.28f);
                Tick(2.4f);
                yield return Measure("last10");
                loop.Disconnect();
                loop.enabled = tissue.enabled = true;
                var clock = Clock.StartNew();
                loop.RestartSession();
                yield return null;
                yield return null;
                Debug.Log($"A23 {path} restart {clock.Elapsed.TotalMilliseconds:F3} ms incl two frames");
                loop.enabled = tissue.enabled = false;
                loop.Connect();
                if (Has("-endurance")) yield return Measure("long",30000);
            }
            loop.Disconnect();
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            Application.Quit();
        }

        IEnumerator Compare()
        {
            path = Has("-legacy") ? "legacy" : Has("-reference") ? "reference" : "local";
            int id = loop.Character == null ? 183 : 4;
            var at = loop.Pore(id).Target.Position;
            var centre = new Vector3(0,.001f,-.0228f);
            var load = startup.Elapsed.TotalMilliseconds;
            var mesh = loop.Display;
            Debug.Log($"A416 {path} loadMs={load:F3} " +
                $"allocated={Profiler.GetTotalAllocatedMemoryLong()} display={Profiler.GetRuntimeMemorySizeLong(mesh)} " +
                $"vertices={mesh.vertexCount} triangles={mesh.GetIndexCount(0)/3} resident={Texture.currentTextureMemory} " +
                $"rest={Profiler.GetRuntimeMemorySizeLong(loop.Rest.sharedMesh)} gpuTiming={FrameTimingManager.IsFeatureEnabled()}");
            void Pose(float span)
            {
                loop.Frame(centre,0,span);
                var rotation = Quaternion.Euler(-3,0,0);
                cam.transform.SetPositionAndRotation(centre-rotation*Vector3.forward*.116f,rotation);
                cam.fieldOfView = Camera.FocalLengthToFieldOfView(.116f,span/cam.aspect);
            }
            Pose(.018f);
            yield return Measure("rest");
            Pose(LoopView.CloseWidth);
            yield return Measure("macro");
            router.SetMode(GestureMode.Tool);
            Send(Phase.Began,at);
            yield return Measure("press");
            if (loop.SelectedId != id || loop.Session.Score != 0 || loop.Pore(id).Progress <= 0)
                throw new InvalidDataException("Expected partial press on the selected target");
            Send(Phase.Ended,at);
            Send(Phase.Began,at);
            yield return Measure("extract");
            if (loop.Session.Score != 1 || loop.Session.LastDetachedId != id)
                throw new InvalidDataException("Expected one extraction on the same target");
            Send(Phase.Ended,at);
            Tick(.25f);
            Tick(.35f);
            if (!loop.Session.TryGetLoosePosition(id,out var support))
                throw new InvalidDataException("Missing extracted target");
            router.SelectTool(ToolKind.Tissue);
            var start = new Vector3(support.X,support.Y,support.Z);
            Send(Phase.Began,start);
            yield return Measure("wipe1");
            Send(Phase.Ended,start);
            Debug.Log($"A416 {path} collected={loop.Session.CollectedCount} complete");
        }

        void Tick(float dt)
        {
            loop.Tick(dt);
            tissue.Tick(dt);
        }

        void Send(Phase phase,Vector3 position) =>
            router.Handle(-1,phase,cam.WorldToScreenPoint(loop.transform.TransformPoint(position)),Time.realtimeSinceStartupAsDouble);

        // Optional Windows 3D-engine counters. Pause outside the sample
        // window and drain the queue before the external process reads it.
        void EngineMarker(string key)
        {
            if (!Has("-engineMarkers")) return;
            var fence = UnityEngine.Rendering.AsyncGPUReadback.Request(target,0);
            fence.WaitForCompletion();
            string marker = path+"-"+key+".request";
            File.WriteAllText(marker,"ready");
            var clock = Clock.StartNew();
            while (!File.Exists(marker+".done") && clock.ElapsedMilliseconds < 5000)
                System.Threading.Thread.Sleep(5);
        }

        IEnumerator Measure(string key,int count = 240)
        {
            var centre = new Vector3(0,.001f,-.0228f);
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            using var passes = ProfilerRecorder.StartNew(ProfilerCategory.Render,"SetPass Calls Count");
            using var batches = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Batches Count");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            using var cpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
            using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            using var gfx = ProfilerRecorder.StartNew(ProfilerCategory.Memory,"Gfx Used Memory");
            var timing = new FrameTiming[1];
            bool compare = Has("-faceBench");
            var rows = new double[count,compare ? 15 : 13];
            var timer = new Clock();
            for (int i = -90; i < count; ++i)
            {
                if (compare && i == -20) EngineMarker(key+"-start");
                if (key == "orbit") loop.Frame(centre,50*Mathf.Sin(.052f*i),.043f);
                if (key.StartsWith("wipe",StringComparison.Ordinal))
                    Send(Phase.Moved,centre+Vector3.right*(.006f*Mathf.Sin(.06f*i)));
                long start = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                Tick(key == "press" ? (compare ? .0017f : .002f) : key == "extract" ? .0035f : 1f/60);
                loop.Submit();
                timer.Stop();
                long allocated = GC.GetAllocatedBytesForCurrentThread()-start;
                cam.Render();
                if (compare) FrameTimingManager.CaptureFrameTimings();
                if (i == (compare ? -30 : -3) && key == "rest")
                {
                    RenderTexture.active = target;
                    var image = new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                    File.WriteAllBytes($"{path}.rgb",image.GetRawTextureData());
                    RenderTexture.active = null;
                    Destroy(image);
                }
                yield return null;
                if (i < 0) continue;
                rows[i,0] = Time.unscaledDeltaTime*1000;
                rows[i,1] = cpu.LastValue/1e6;
                rows[i,2] = gpu.Valid ? gpu.LastValue/1e6 : -1;
                rows[i,3] = timer.Elapsed.TotalMilliseconds;
                rows[i,4] = calls.LastValue;
                rows[i,5] = tris.LastValue;
                rows[i,6] = passes.LastValue;
                rows[i,7] = batches.LastValue;
                rows[i,8] = allocated;
                rows[i,9] = gc.LastValue;
                rows[i,10] = Profiler.GetTotalAllocatedMemoryLong();
                rows[i,11] = gfx.Valid ? gfx.LastValue : -1;
                rows[i,12] = loop.Dense?.Bytes ?? 0;
                if (compare && FrameTimingManager.GetLatestTimings(1,timing)>0)
                {
                    rows[i,13] = timing[0].gpuFrameTime;
                    rows[i,14] = timing[0].cpuFrameTime;
                }
            }
            if (compare) EngineMarker(key+"-end");
            using var file = File.CreateText($"{path}-{key}.csv");
            file.WriteLine("frameMs,cpuMs,gpuMs,updateMs,draws,tris,passes,batches,updateGC,frameGC,allocated,gfx,denseBytes"+
                (compare ? ",timingGpuMs,timingCpuMs" : ""));
            for (int i = 0; i < count; ++i)
            {
                for (int k = 0; k < rows.GetLength(1); k++)
                {
                    if (k > 0) file.Write(',');
                    file.Write(rows[i,k]);
                }
                file.WriteLine();
            }
            Debug.Log($"A23 {path} {key} {loop.Session.RemainingCount} remaining {loop.Session.CollectedCount} cloth " +
                $"{loop.GetComponentsInChildren<Transform>(true).Length} nodes {loop.GetComponentsInChildren<Renderer>(true).Length} renderers " +
                $"{loop.Dense?.Vertices} vertices {loop.Dense?.Triangles} faces");
        }
    }
}
#endif
