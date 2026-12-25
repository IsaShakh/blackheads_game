using System;
using System.IO;
using System.Globalization;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face.Editor
{
    // Disposable scene. Inject screen-space input at a fixed simulation step.
    public sealed class DenseReview : IDisposable
    {
        const string Dir = "Logs/A23/";
        readonly LoopView loop;
        readonly GestureRouter router;
        readonly TissueView cloth;
        readonly MeshCollider skin;
        readonly Camera cam;
        readonly RenderTexture rt;
        readonly Texture2D image;
        readonly int fps;
        int frame;
        double TimeNow => (double)frame/fps;
        Vector2 Screen(Vector3 local) => cam.WorldToScreenPoint(loop.transform.TransformPoint(local));
        Vector3 Pos(int id) => loop.Pore(id).Target.Position;
        void Send(Phase phase, Vector2 point) => router.Handle(-1,phase,point,TimeNow);

        DenseReview(bool dense = true, bool merge = true, int rate = 60, int w = 720, int h = 1080, string table = null)
        {
            if (!Application.isBatchMode) throw new InvalidOperationException();
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Directory.CreateDirectory(Dir);
            fps = rate;
            EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            loop = Object.FindFirstObjectByType<LoopView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            cloth = loop.GetComponent<TissueView>();
            skin = loop.GetComponentInChildren<MeshCollider>();
            cam = loop.Camera;
            rt = RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            image = new Texture2D(w,h,TextureFormat.RGB24,false);
            cam.targetTexture = rt;
            cam.aspect = (float)w/h;
            Physics.SyncTransforms();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            loop.Initialize(dense,table,merge);
            loop.Connect();
            cloth.Initialize();
            ShaderUtil.allowAsyncCompilation = false;
            var render = loop.transform.Find("Nose • local refinement").GetComponent<MeshFilter>().sharedMesh;
            Debug.Log($"A23 {loop.Count} targets, setup {timer.Elapsed.TotalMilliseconds:F3} ms {render.vertexCount} vertices, {render.GetIndexCount(0)/3} triangles");
        }

        public void Dispose()
        {
            geometry?.Dispose();
            guides?.Dispose();
            trace?.Dispose();
            cloth.DisposeCopies();
            loop.Disconnect();
            loop.DisposeCopies();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(image);
        }

        void Tick()
        {
            loop.Tick(1f/fps);
            cloth.Tick(1f/fps);
            frame++;
            if (trace != null) Capture();
        }

        void Shot(string name)
        {
            loop.Submit();
            cam.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);
            File.WriteAllBytes(Dir+name+".png",image.EncodeToPNG());
        }

        StreamWriter trace;
        string movie;
        int startFrame;
        int first, second;
        void Record(string name, int a, int b)
        {
            trace?.Dispose();
            movie = name;
            if (name == "play") GeometryStart();
            if (name == "switch") guides = File.CreateText(Dir+"guides.txt");
            first = a;
            second = b;
            startFrame = frame;
            Directory.CreateDirectory(Dir+name);
            trace = File.CreateText(Dir+name+".csv");
            trace.WriteLine("frame,id,progress,phase,selected,score,remaining,lifts,pickups,tracked,blend,preGap,carried,visible,caps,bodies,width,rootX,rootY,rootZ");
        }

        void Capture()
        {
            loop.Submit();
            cam.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);
            int k = frame-startFrame-1;
            NosePreview.WriteCapture($"{Dir}{movie}/frame-{k:D4}.tga",image.GetPixels32(),rt.width,rt.height);
            if (geometry != null) GeometryFrame(k);
            if (guides != null) GuideFrame(k);
            Log(first);
            Log(second);

            void Log(int id)
            {
                var p = loop.Pore(id);
                var s = loop.Session;
                var point = p.Rigid.position+p.Rigid.rotation*p.ClearRoot;
                var t = cloth.Transfer;
                trace.WriteLine($"{k},{id},{p.Progress:F6},{p.Phase:F6},{loop.SelectedId},{s.Score},{s.RemainingCount},"+
                    $"{s.LooseCount},{s.CollectedCount},{s.TryGetLoosePosition(id,out _)},{t.Blend(id):F5},"+
                    $"{t.ClearanceMm(id):F6},{p.Carried},{p.Visible},{loop.Dense.Caps},{loop.Dense.Bodies},{loop.Width:R},"+
                    $"{point.x:R},{point.y:R},{point.z:R}");
            }
        }

        void Wait(float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(fps*seconds); i++) Tick();
        }

        void Press(int id)
        {
            var point = Screen(Pos(id));
            Send(Phase.Began,point);
            Check(loop.SelectedId == id,$"Missed {id} -> {loop.SelectedId}");
            for (int i = 0; i < fps*2 && !loop.Pore(id).Detached; ++i) Tick();
            Check(loop.Pore(id).Detached,$"No detachment {id}");
            Send(Phase.Ended,point);
            Wait(.77f);
        }

        void Zoom(float width, float seconds)
        {
            router.SetMode(GestureMode.Camera);
            var a = new Vector2(rt.width*.08f,rt.height*.35f);
            float ratio = loop.Width/width;
            float start = rt.width*.81f/Mathf.Max(1,ratio);
            router.Handle(1,Phase.Began,a,TimeNow);
            router.Handle(2,Phase.Began,a+Vector2.right*start,TimeNow);
            for (int i = 1; i <= Mathf.RoundToInt(fps*seconds); i++)
            {
                float t = Mathf.SmoothStep(0,1,i/(fps*seconds));
                router.Handle(2,Phase.Moved,a+Vector2.right*(start*Mathf.Pow(ratio,t)),TimeNow);
                Tick();
            }
            router.Handle(2,Phase.Ended,a,TimeNow);
            router.Handle(1,Phase.Ended,a,TimeNow);
        }

        void Drag(Vector2 delta, float seconds)
        {
            router.SetMode(GestureMode.Camera);
            var a = new Vector2(rt.width,rt.height)*.5f;
            Send(Phase.Began,a);
            for (int i = 1; i <= Mathf.RoundToInt(fps*seconds); ++i)
            {
                Send(Phase.Moved,a+delta*Mathf.SmoothStep(0,1,i/(fps*seconds)));
                Tick();
            }
            Send(Phase.Ended,a+delta);
        }

        public static void Movie()
        {
            using var r = new DenseReview(w:900,h:1200);
            r.MainTake();
        }

        void MainTake(bool compare = false)
        {
            const int a = 381, b = 244;
            if (!compare) Record("play",a,b);
            var focus = new Vector2(rt.width,rt.height)*.5f;
            for (int i = 0; i < 2; i++)
            {
                Send(Phase.Began,focus);
                Wait(.033f);
                Send(Phase.Ended,focus);
                Wait(.067f);
            }
            Wait(.8f);
            Zoom(.012f,1.35f);
            Drag(new Vector2(.064f,.25f)*rt.width,.88f);
            Zoom(LoopView.CloseWidth,.58f);
            Wait(.54f);
            if (!compare) Shot("before");
            router.SetMode(GestureMode.Tool);
            Press(a);
            Press(b);
            Wait(.4f);
            Zoom(.043f,1.08f);
            router.SelectTool(ToolKind.Tissue);
            router.SetMode(GestureMode.Tool);
            var mid = (Screen(loop.Pore(a).Flight.Support)+Screen(loop.Pore(b).Flight.Support))*.5f;
            var from = mid+new Vector2(-.15f,.065f)*rt.width;
            var to = mid+new Vector2(.18f,-.11f)*rt.width;
            Send(Phase.Began,from);
            Wait(.4f);
            for (int i = 1; i <= 108; i++)
            {
                Send(Phase.Moved,Vector2.Lerp(from,to,Mathf.SmoothStep(0,1,i/108f)));
                Tick();
            }
            Send(Phase.Ended,to);
            if (compare)
            {
                Wait(2.5f);
                var at = cloth.SheetOrigin;
                foreach (int mm in new[] {43,38,34,30})
                {
                    loop.InspectTissue(at,1,mm*.001f);
                    Shot($"flip{rt.height}-{mm}");
                    loop.InspectTissue(at,1,mm*.001f,true);
                    Shot($"adjust{rt.height}-{mm}");
                }
                return;
            }
            Wait(5.9f);
            Check(loop.Session.CollectedCount == 2 && loop.Pore(a).Carried && loop.Pore(b).Carried,"Incomplete wipe");
            Zoom(LoopView.CloseWidth,1.25f);
            Shot("after");
            Wait(1);
            Drag(new Vector2(.18f,-.049f)*rt.width,.94f);
            Wait(.65f);
            Debug.Log($"A23 {movie} {frame} frames, {loop.Session.Score} detached, {loop.Session.CollectedCount} collected");
        }

        public static void Reference416()
        {
            Variant02Check.Recheck();
            const string dir = "../experiments/nose/face/unity/reference/";
            Directory.CreateDirectory(dir);
            foreach (bool dense in new[] { false, true })
            {
                using var r = new DenseReview(dense, false, 60, 900, 1600);
                string name = dense ? "430" : "3";
                Save("start");
                r.loop.Frame(r.Pos(dense ? 183 : 2), 0, LoopView.CloseWidth);
                Save("tip");

                void Save(string key)
                {
                    r.Shot("a416-" + name + key);
                    File.Copy(Dir + "a416-" + name + key + ".png", dir + name + "-" + key + ".png", true);
                }
            }
        }

        public static void Views()
        {
            using (var control = new DenseReview(false))
                control.Shot("control");
            using var r = new DenseReview(w:1080,h:1920);
            r.Shot("wide");
            foreach (var (id,angle,key) in new[] { (377,0,"bridge"), (183,0,"tip"), (193,45,"side"),
                (294,60,"wing"), (86,60,"fold"), (53,60,"closest"), (307,45,"group"),
                (183,45,"tip45"), (183,60,"tip60"), (352,0,"cluster") })
            {
                r.loop.Frame(r.Pos(id),angle,LoopView.CloseWidth);
                r.Shot(key);
            }
            r.loop.Frame(r.Pos(183),0,.022f);
            r.Shot("medium");
        }

        public static void Neighbours()
        {
            foreach (var (id,b,angle,key) in new[] { (53,425,60,"switch"), (307,58,45,"density"),
                (294,130,60,"profile"), (86,92,60,"crease") })
            {
                using var r = new DenseReview(w:720,h:960);
                r.Record(key,id,b);
                r.loop.Frame(r.Pos(id),angle,LoopView.CloseWidth);
                r.router.SetMode(GestureMode.Tool);
                r.Wait(.5f);
                if (id == 53)
                {
                    r.Send(Phase.Began,r.Screen(r.Pos(id)));
                    r.Wait(.49f);
                    r.Send(Phase.Moved,r.Screen(r.Pos(b)));
                    r.Wait(.46f);
                    r.Send(Phase.Canceled,r.Screen(r.Pos(b)));
                    r.Wait(.54f);
                }
                r.Press(id);
                r.Wait(.85f);
            }
        }

        public static void Extras()
        {
            using (var r = new DenseReview(w:900,h:1200)) r.Densities();
            var table = JsonUtility.FromJson<NoseLayout.Table>(File.ReadAllText("Assets/Blackheads/Input/NoseLayout.json"));
            Array.Resize(ref table.entries,1);
            using (var r = new DenseReview(w:720,h:960,table:JsonUtility.ToJson(table)))
            {
                r.loop.Frame(r.Pos(4),0,LoopView.CloseWidth);
                r.Record("last",4,4);
                r.Wait(.6f);
                r.router.SetMode(GestureMode.Tool);
                r.Press(4);
                Check(r.loop.Session.IsComplete,"Last event missing");
                r.Wait(1.7f);
                // Outside Play mode Unity does not dispatch TissueInput.OnDestroy.
                // Recreate the disposable Tools fixture so the old router and
                // its callback are gone before the new session binds.
                r.loop.Disconnect();
                r.cloth.DisposeCopies();
                var input = Object.FindFirstObjectByType<GestureInput>();
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
                Object.DestroyImmediate(input.gameObject);
                var fresh = Object.Instantiate(prefab).GetComponent<GestureInput>();
                foreach (var target in new Object[] { r.loop,r.cloth })
                {
                    var serialized = new SerializedObject(target);
                    serialized.FindProperty("input").objectReferenceValue = fresh;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                r.loop.Connect();
                r.loop.RestartSession();
                r.Wait(1.4f);
                Check(r.loop.Session.RemainingCount == 1,"Stale session");
            }
        }

        void Densities()
        {
            router.SetMode(GestureMode.Tool);
            using var log = File.CreateText(Dir+"remaining.csv");
            log.WriteLine("remaining,score,collected,visible,stackMm");
            int previous = 0;
            foreach (int remaining in new[] {430,420,380,330,300,100,10,0})
            {
                int stop = loop.Count-remaining;
                for (int i = previous; i < stop; ++i)
                    loop.Session.Step(loop.At(i).Target.Id,1,1,false);
                Tick();
                loop.Advance(.30f);
                cloth.Tick(1f/fps);
                for (int i = previous; i < stop; ++i)
                {
                    var p = loop.At(i);
                    if (!loop.Session.TryGetLoosePosition(p.Target.Id,out _)) continue;
                    router.SelectTool(ToolKind.Tissue);
                    var point = Screen(p.Flight.Support);
                    Send(Phase.Began,point);
                    Send(Phase.Ended,point);
                    router.SelectTool(ToolKind.Loop);
                    Tick();
                }
                loop.Advance(2.4f);
                Shot("left"+remaining);
                Check(loop.Session.RemainingCount == remaining && loop.Session.CollectedCount == stop &&
                    loop.Dense.Bodies == 0 && loop.Dense.Caps == remaining,"Diagnostic density mismatch");
                log.WriteLine($"{remaining},{stop},{loop.Session.CollectedCount},{loop.Dense.Caps},{cloth.Transfer.MaxDepth:F5}");
                previous = stop;
            }
        }

        public static void Contour()
        {
            using var csv = File.CreateText(Dir+"drape.csv");
            csv.WriteLine("rate,yaw,frame,maxVertexErrorMm");
            foreach (int rate in new[] {30,60})
            foreach (int angle in new[] {0,45,60})
            {
                Vector3[] landmarks = new Vector3[3];
                var vertices = new Vector3[6*rate][];
                using (var control = new DenseReview(false,rate:rate))
                {
                    for (int i = 0; i < 3; i++) landmarks[i] = control.Pos(i+1);
                    control.Wipe(angle,landmarks,vertices,csv);
                }
                using var dense = new DenseReview(rate:rate);
                if (rate == 60 && angle == 0) dense.Record("contour",381,244);
                dense.Wipe(angle,landmarks,vertices,csv);
            }
        }

        void Wipe(int yaw, Vector3[] landmarks, Vector3[][] reference, StreamWriter csv)
        {
            loop.Frame(new Vector3(.003f,.006f,-.015f),yaw,.050f);
            var bridge = Screen(landmarks[0]);
            var tip = Screen(landmarks[1]);
            var wing = Screen(landmarks[2]);
            var fold = Screen(landmarks[2]+new Vector3(.004f,.002f,.003f));
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Tissue);
            for (int k = 0; k < fps*6; k++)
            {
                float t = (float)k/fps;
                float Ramp(float a,float b) => Mathf.SmoothStep(0,1,(t-a)/(b-a));
                var location = bridge + (tip-bridge)*Ramp(.55f,1.6f)
                    + (wing-tip)*(Ramp(1.6f,2.7f)-Ramp(3.9f,4.85f))
                    + (fold-wing)*(Ramp(2.7f,3.2f)-Ramp(3.35f,3.8f));
                if (k <= 5*fps)
                    Send(k == 0 ? Phase.Began : k == 5*fps ? Phase.Ended : Phase.Moved,location);
                Tick();
                Check(cloth.Visible,"Lost contact");
                var v = cloth.Sheet.Mesh.vertices;
                if (loop.Layout == null) { reference[k] = v; continue; }
                float error = 0;
                for (int i = 0; i < v.Length; ++i)
                    error = Mathf.Max(error,(v[i]-reference[k][i]).magnitude*1000);
                csv.WriteLine($"{fps},{yaw},{k},{error:R}");
                Check(error < .00001f,"Drape changed");
            }
        }

        // Diagnostic saturation only. Every pass deliberately uses the same
        // centre, without asking the input system to move its first offset.
        public static void Occupancy()
        {
            using var r = new DenseReview(w:720,h:960);
            using var log = File.CreateText(Dir+"occupancy.csv");
            log.WriteLine("count,step,depthMm,milliseconds,bytes");
            r.router.SetMode(GestureMode.Tool);
            int start = 0;
            var timer = new System.Diagnostics.Stopwatch();
            foreach (int count in new[] {1,10,26,50,100,430})
            {
                for (int i = start; i < count; ++i)
                    r.loop.Session.Step(r.loop.At(i).Target.Id,1,1,false);
                r.Tick();
                r.loop.Advance(.30f);
                r.cloth.Tick(1f/r.fps);
                for (int i = start; i < count; ++i)
                {
                    var p = r.loop.At(i);
                    if (!r.loop.Session.TryGetLoosePosition(p.Target.Id,out _)) continue;
                    r.router.SelectTool(ToolKind.Tissue);
                    var point = r.Screen(p.Flight.Support);
                    r.Send(Phase.Began,point);
                    r.Send(Phase.Ended,point);
                    r.router.SelectTool(ToolKind.Loop);
                    r.Tick();
                }
                Check(r.loop.Session.CollectedCount == count,"Unreachable support");
                r.router.SelectTool(ToolKind.Tissue);
                var centre = r.Pos(183);
                r.Send(Phase.Began,r.Screen(centre));
                for (int i = -48; i < 240; ++i)
                {
                    var pos = r.Screen(centre+Vector3.right*(.004f*Mathf.Sin(.05f*i)));
                    r.Send(Phase.Moved,pos);
                    long gc = GC.GetAllocatedBytesForCurrentThread();
                    timer.Restart();
                    r.Tick();
                    r.loop.Dense.Refresh();
                    timer.Stop();
                    long bytes = GC.GetAllocatedBytesForCurrentThread()-gc;
                    if (i >= 0)
                        log.WriteLine($"{count},{i},{r.cloth.Transfer.MaxDepth:F5},{timer.Elapsed.TotalMilliseconds:F5},{bytes}");
                }
                r.Send(Phase.Ended,r.Screen(centre));
                if (count == 10)
                {
                    r.Wait(2.42f);
                    r.Shot("pile");
                }
                r.router.SelectTool(ToolKind.Loop);
                r.Tick();
                start = count;
                Debug.Log($"A23 {count} on cloth");
            }
        }

        public static void Stress()
        {
            Inspect();
            Occupancy();
        }

        public static void Inspect()
        {
            foreach (var (w,h) in new[] { (900,1200),(720,1600) })
            {
                using var r = new DenseReview(w:w,h:h);
                r.MainTake(true);
            }
        }

        public static void Framing()
        {
            foreach (var (w,h) in new[] { (1080,2400),(1080,1920),(900,1200) })
            {
                using var r = new DenseReview(w:w,h:h);
                foreach (int mm in new[] {52,44,41,39})
                {
                    r.loop.Frame(new Vector3(0,.007f,-.011f),0,mm*.001f);
                    int inside = 0;
                    for (int i = 0; i < r.loop.Count; ++i)
                    {
                        var point = r.Screen(r.loop.At(i).Target.Position);
                        if (point.x >= 0 && point.x < w && point.y >= 0 && point.y < h) inside++;
                    }
                    Debug.Log($"A23 frame {w}x{h} {mm} mm, {inside} in frame");
                    r.Shot($"start{h}-{mm}");
                }
            }
        }

        public static void Portrait()
        {
            using var log = File.CreateText(Dir+"portrait.csv");
            log.WriteLine("width,height,id,yaw,initialDiameterPx,macroDiameterPx,edgeId,edgeDistancePx,lodSamples,changed,maxChannel");
            foreach (var (w,h) in new[] { (1206,2622),(1179,2556),(1080,2400) })
            {
                using var r = new DenseReview(w:w,h:h);
                string name = $"portrait{w}";
                r.Shot(name);
                r.router.SetMode(GestureMode.Tool);
                var initial = r.loop.Camera.transform.right;
                float Diameter(PoreMotion p, Vector3 right)
                {
                    var offset = r.loop.transform.InverseTransformDirection(right)*(.001f*p.RadiusMm);
                    return Vector2.Distance(r.Screen(p.Target.Position-offset),r.Screen(p.Target.Position+offset));
                }
                var diameter = new float[r.loop.Count];
                for (int i = 0; i < diameter.Length; ++i) diameter[i] = Diameter(r.loop.At(i),initial);
                foreach (var (id,yaw) in new[] { (183,0),(307,45),(53,60),(86,60),(294,60) })
                {
                    r.loop.Frame(r.Pos(id),yaw,LoopView.CloseWidth);
                    var centre = r.Screen(r.Pos(id));
                    float size = Diameter(r.loop.Pore(id),r.cam.transform.right);
                    int radius = Mathf.FloorToInt(size*.34f);
                    int x = Mathf.RoundToInt(centre.x)-radius, y = Mathf.RoundToInt(centre.y)-radius;
                    Color32[] Crop()
                    {
                        r.loop.Submit();
                        r.cam.Render();
                        RenderTexture.active = r.rt;
                        r.image.ReadPixels(new Rect(x,y,2*radius,2*radius),0,0,false);
                        var pixels = r.image.GetPixels(0,0,2*radius,2*radius);
                        return Array.ConvertAll(pixels,c => (Color32)c);
                    }
                    var before = Crop();
                    float shift = Mathf.Min(h*.11f,UnityEngine.Screen.dpi > 0 ? UnityEngine.Screen.dpi*.34f : w*.16f);
                    void Finger(int expected)
                    {
                        var point = r.Screen(r.Pos(expected))-Vector2.up*shift;
                        r.router.Handle(3,Phase.Began,point,r.TimeNow);
                        Check(r.loop.SelectedId == expected,$"Finger {expected} -> {r.loop.SelectedId}");
                        r.Tick();
                        r.loop.Dense.Refresh();
                        Check(r.loop.Dense.Bodies == 1 && r.loop.Dense.Caps == r.loop.Count-1,"Detail count");
                    }
                    Finger(id);
                    var detailed = Crop();
                    int diff = 0, peak = 0;
                    for (int k = 0; k < before.Length; ++k)
                    {
                        var a = before[k];
                        var b = detailed[k];
                        int d = Mathf.Max(Mathf.Abs(a.r-b.r),Mathf.Max(Mathf.Abs(a.g-b.g),Mathf.Abs(a.b-b.b)));
                        if (d > 0) ++diff;
                        peak = Mathf.Max(peak,d);
                    }
                    r.router.Reset();
                    r.Wait(.2f);
                    float edge = w;
                    int close = 0;
                    for (int i = 0; i < r.loop.Count; ++i)
                    {
                        var target = r.loop.Layout[i];
                        var point = r.Screen(target.Position);
                        float away = Mathf.Min(point.x,w-point.x);
                        if (away <= 0 || away >= edge || point.y < shift || point.y > h) continue;
                        if (!r.loop.Layout.TryPick(r.skin,r.cam.ScreenPointToRay(point),.00125f,out var chosen) ||
                            chosen.Id != target.Id) continue;
                        close = target.Id;
                        edge = away;
                    }
                    Finger(close);
                    r.router.Reset();
                    r.Wait(.2f);
                    r.loop.Dense.Refresh();
                    Check(r.loop.Session.Score == 0 && r.loop.Dense.Bodies == 0,"Cancellation");
                    log.WriteLine($"{w},{h},{id},{yaw},{diameter[r.loop.Slot(id)]:F2},{size:F2},{close},{edge:F2},{before.Length},{diff},{peak}");
                }
            }
        }

        // Separate state-upload costs from rendering and from the solver.
        public static void Costs()
        {
            using var log = File.CreateText(Dir+"costs.csv");
            log.WriteLine("id,solveMs,solveGC,hideMs,hideGC,showMs,showGC");
            using var r = new DenseReview();
            var timer = new System.Diagnostics.Stopwatch();
            var pores = new PoreMotion[r.loop.Count];
            for (int i = 0; i < pores.Length; i++) pores[i] = r.loop.At(i);
            var solver = new Landing(r.skin,pores);
            for (int i = -10; i < r.loop.Count; ++i)
            {
                var p = r.loop.At(Mathf.Max(0,i));
                long begin = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                solver.Solve(p);
                timer.Stop();
                long allocated = GC.GetAllocatedBytesForCurrentThread()-begin;
                double solve = timer.Elapsed.TotalMilliseconds;
                (double,long) Toggle(bool show)
                {
                    long start = GC.GetAllocatedBytesForCurrentThread();
                    timer.Restart();
                    p.Show(show);
                    r.loop.Dense.Refresh();
                    timer.Stop();
                    return (timer.Elapsed.TotalMilliseconds,GC.GetAllocatedBytesForCurrentThread()-start);
                }
                var (hide,hgc) = Toggle(false);
                var (show,sgc) = Toggle(true);
                if (i >= 0) log.WriteLine($"{p.Target.Id},{solve:F6},{allocated},{hide:F6},{hgc},{show:F6},{sgc}");
            }
        }

        public static void ExtraChecks()
        {
            Views();
            Framing();
            Portrait();
            Costs();
            Survey();
        }

        public static void Pack()
        {
            Views();
            Preview();
            Neighbours();
            Finish();
        }

        public static void Finish()
        {
            Extras();
            Contour();
            Movie();
        }

        BinaryWriter geometry;
        StreamWriter guides;
        void GeometryStart()
        {
            geometry = new BinaryWriter(File.Create(Dir+movie+".bin"));
            void MeshData(Mesh mesh)
            {
                var v = mesh.vertices;
                geometry.Write(v.Length);
                Write(v);
                var t = mesh.triangles;
                geometry.Write(t.Length);
                foreach (int i in t) geometry.Write(i);
            }
            MeshData(skin.sharedMesh);
            MeshData(cloth.Sheet.Mesh);
            MeshData(loop.transform.Find("Plug_Tip").GetComponent<MeshFilter>().sharedMesh);
        }

        void Write(Vector3[] points) => geometry.BaseStream.Write(
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(points.AsSpan()));

        void GeometryFrame(int k)
        {
            geometry.Write(k);
            geometry.Write(cloth.Visible);
            if (cloth.Visible) Write(cloth.Sheet.Mesh.vertices);
            foreach (int id in new[] { first,second })
            {
                var p = loop.Pore(id);
                bool present = p.SinceDetach >= PlugFlight.Clear && p.Visible;
                geometry.Write(present);
                if (!present) continue;
                geometry.Write(p.RootIndexDense);
                var vertices = new Vector3[p.VertexCount];
                for (int j = 0; j < vertices.Length; ++j)
                    vertices[j] = p.Rigid.position+p.Rigid.rotation*p.Point(j);
                Write(vertices);
            }
        }

        void GuideFrame(int k)
        {
            foreach (var g in loop.Guides(first))
            {
                Color32 c = g.color;
                guides.Write($"{k}|{c.b:X2}{c.g:X2}{c.r:X2}|{g.label}|");
                foreach (var v in g.points)
                {
                    var q = cam.WorldToScreenPoint(v);
                    guides.Write($"{q.x:F0} {rt.height-q.y:F0} ");
                }
                guides.WriteLine();
            }
        }

        public static void Survey()
        {
            foreach (int rate in new[] {60,30})
            {
                using var review = new DenseReview(rate:rate,w:rate == 60 ? 720 : 810,h:rate == 60 ? 1280 : 1080);
                review.All();
            }
        }

        void All()
        {
            using var file = File.CreateText(Dir+$"survey-{fps}.csv");
            file.WriteLine("id,step,seconds,progress,phase,remaining,tracked,otherProgress,headMm,tailMm,supportMm,tilt,stepMm");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var session = loop.Session;
            int events = 0, detached = 0;
            session.Completed += _ => ++events;
            session.Stepped += r => { if (r.DetachedThisStep) detached++; };
            router.SetMode(GestureMode.Tool);
            for (int i = 0; i < loop.Count; ++i)
            {
                var p = loop.At(i);
                int id = p.Target.Id;
                var point = Screen(Pos(id));
                Send(Phase.Began,point);
                Check(loop.SelectedId == id,$"Wrong centre {id} -> {loop.SelectedId}");
                int release = -1;
                var last = p.Rigid;
                int step = 0;
                for (; step < fps*2; ++step)
                {
                    Tick();
                    if (p.Detached && release < 0)
                    {
                        release = step;
                        Send(Phase.Ended,point);
                    }
                    int offset = release < 0 ? -1 : (step-release)*60/fps;
                    float head = 100, tail = 100, closest = 100, jump = 0;
                    var n = p.Target.Normal;
                    if (offset >= 2)
                    {
                        for (int k = 0; k < p.VertexCount; ++k)
                        {
                            var v = p.Point(k);
                            var a = p.Rigid.position+p.Rigid.rotation*v;
                            jump = Mathf.Max(jump,(a-last.position-last.rotation*v).magnitude*1000);
                            var ray = new Ray(skin.transform.TransformPoint(a+.004f*n),skin.transform.TransformDirection(-n));
                            if (!skin.Raycast(ray,out var hit,.010f)) continue;
                            float gap = (hit.distance-.004f)*1000;
                            if ((v-p.ClearRoot).magnitude < p.LengthMm*.00043f) tail = Mathf.Min(tail,gap);
                            else head = Mathf.Min(head,gap);
                        }
                    }
                    var tracked = session.TryGetLoosePosition(id,out _);
                    if (tracked)
                    {
                        cloth.Transfer.Project(p.Flight.Support,n,out var onSkin,out _);
                        closest = (onSkin-p.Flight.Support).magnitude*1000;
                    }
                    float other = 0;
                    for (int j = i+1; j < loop.Count; ++j) other += loop.At(j).Progress;
                    Check(other == 0 && tracked == (offset >= 14),$"Bad state {id} +{offset} {tracked}");
                    file.WriteLine($"{id},{offset},{(step+1f)/fps:F6},{p.Progress:F6},{p.Phase:F6},{session.RemainingCount},{(tracked?1:0)},{other},{head:F6},{tail:F6},{closest:F7},{Quaternion.Angle(last.rotation,p.Rigid.rotation):F4},{jump:F6}");
                    last = p.Rigid;
                    if (tracked) break;
                }
                Check(step < fps*2 && session.Score == i+1 && detached == session.Score,$"No landing {id}");
            }
            Check(events == 1 && session.IsComplete,"Missing completion");
            Debug.Log($"A23 {fps} Hz {session.Score} detachments in {clock.Elapsed.TotalSeconds:F2}s");
            router.SelectTool(ToolKind.Tissue);
            using var pickups = File.CreateText(Dir+$"collect-{fps}.csv");
            pickups.WriteLine("id,collected,score,remaining");
            for (int i = 0; i < loop.Count; ++i)
            {
                var p = loop.At(i);
                if (!session.TryGetLoosePosition(p.Target.Id,out _)) continue;
                var point = Screen(p.Flight.Support);
                Send(Phase.Began,point);
                Send(Phase.Ended,point);
                pickups.WriteLine($"{p.Target.Id},{session.CollectedCount},{session.Score},{session.RemainingCount}");
                frame++;
            }
            Debug.Log($"A23 {fps} Hz {session.CollectedCount} pickups before animation");
            Check(session.CollectedCount == loop.Count,"Unreachable support");
        }

        static void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        public static void Preview()
        {
            bool instanced = Array.IndexOf(Environment.GetCommandLineArgs(),"-instances") >= 0;
            using var r = new DenseReview(true,!instanced);
            r.Shot(instanced ? "instances" : "overview");
            Debug.Log($"A23 geometry {r.loop.Dense.Vertices} {r.loop.Dense.Triangles}");
            if (instanced) return;
            using var file = File.CreateText(Dir+"points.csv");
            file.WriteLine("id,x,y,z,nx,ny,nz,radius,screenX,screenY");
            for (int i = 0; i < r.loop.Count; ++i)
            {
                var p = r.loop.At(i);
                var a = p.Target.Position*1000;
                var n = p.Target.Normal;
                var s = r.Screen(p.Target.Position);
                file.WriteLine($"{p.Target.Id},{a.x:R},{a.y:R},{a.z:R},{n.x:R},{n.y:R},{n.z:R},{p.RadiusMm:R},{s.x:R},{s.y:R}");
            }
            int id = r.loop.At(0).Target.Id;
            r.loop.Frame(r.Pos(id),0,LoopView.CloseWidth);
            r.Shot("macro");
            r.router.SetMode(GestureMode.Tool);
            r.Send(Phase.Began,r.Screen(r.Pos(id)));
            for (int i = 1; i <= 105; i++)
            {
                r.Tick();
                if (i == 56) r.Send(Phase.Ended,r.Screen(r.Pos(id)));
                if (i == 1 || i == 40 || i == 55 || i == 62 || i == 105) r.Shot("m"+i);
            }
            Debug.Log($"A23 first {id} score {r.loop.Session.Score} landed {r.loop.Pore(id).Landed}");
        }
    }
}
