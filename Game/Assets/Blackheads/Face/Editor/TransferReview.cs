#if UNITY_EDITOR
using System;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face.Editor
{
    // One disposable instance of Nose per take. All actions, including the
    // pinch, go through Tools. Only the diagnostic lens changes during capture.
    public sealed class TransferReview : IDisposable
    {
        const string Dir = "Logs/A22/";
        const string Shots = Dir+"capture/";
        const int W = 720, H = 1080;
        readonly LoopView loop;
        readonly GestureRouter router;
        readonly TissueView cloth;
        readonly TissueInput tissue;
        readonly Camera cam;
        readonly MeshCollider skin;
        readonly RenderTexture rt;
        readonly Texture2D image;
        readonly StreamWriter csv;
        readonly BinaryWriter geometry;
        readonly string key;
        readonly int fps;
        readonly bool movie, diagnostics;
        readonly MeshRenderer display;
        int frame, sounds, pulses, pickups;
        double TimeNow => (double)frame/fps;
        Vector2 Screen(Vector3 local) => cam.WorldToScreenPoint(loop.transform.TransformPoint(local));
        Vector3 Support(int id) => loop.Pore(id).Flight.Support;

        TransferReview(string key, int fps, float radius, bool movie, bool diagnostics, bool measure)
        {
            this.key = key;
            this.fps = fps;
            this.movie = movie;
            this.diagnostics = diagnostics;
            EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            loop = Object.FindFirstObjectByType<LoopView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            cloth = loop.GetComponent<TissueView>();
            skin = loop.GetComponentInChildren<MeshCollider>();
            cam = loop.Camera;
            rt = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            image = new Texture2D(W,H,TextureFormat.RGB24,false);
            cam.targetTexture = rt;
            cam.aspect = (float)W/H;
            Physics.SyncTransforms();
            loop.Initialize();
            loop.Connect();
            cloth.Initialize(radius);
            tissue = Object.FindFirstObjectByType<TissueInput>();
            display = loop.transform.Find("Nose • local refinement").GetComponent<MeshRenderer>();
            router.SetMode(GestureMode.Tool);
            loop.Session.SoundRequested += () => sounds++;
            loop.Session.HapticRequested += () => pulses++;
            tissue.Collected += hits => pickups += hits.Count;
            csv = File.CreateText(Dir+key+".csv");
            csv.WriteLine("frame,id,phase,state,tracked,score,sounds,haptics,pickups,visible,cloth,blend,preGap,dist,u,v,tri,ax,ay,az,nx,ny,nz,qx,qy,qz,qw,skinGap,supportError");
            if (measure)
            {
                geometry = new BinaryWriter(File.Create(Dir+key+".bin"));
                WriteMesh(skin.sharedMesh);
                WriteMesh(cloth.Sheet.Mesh);
                for (int id = 1; id <= 3; id++) WriteMesh(loop.Pore(id).Target.Plug.GetComponent<MeshFilter>().sharedMesh);
            }
            if (movie || diagnostics || (measure && fps == 60 && char.IsDigit(key[0])))
            {
                Directory.CreateDirectory(Shots+key);
                ShaderUtil.allowAsyncCompilation = false;
                for (int i = 0; i < 3; i++) cam.Render();
            }
        }

        void WriteMesh(Mesh mesh)
        {
            geometry.Write(mesh.vertexCount);
            Write(mesh.vertices);
            var triangles = mesh.triangles;
            geometry.Write(triangles.Length);
            foreach (int i in triangles) geometry.Write(i);
        }

        void Write(Vector3[] p) => geometry.BaseStream.Write(MemoryMarshal.AsBytes(p.AsSpan()));

        public void Dispose()
        {
            csv.Dispose();
            geometry?.Dispose();
            cloth.DisposeCopies();
            loop.Disconnect();
            loop.DisposeCopies();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(image);
            Debug.Log($"A22 {key} {frame} frames score={loop.Session.Score} sound={sounds} haptic={pulses} pickups={pickups}");
        }

        void Send(Phase phase, Vector2 position) => router.Handle(-1,phase,position,TimeNow);

        void Tick()
        {
            loop.Tick(1f/fps);
            cloth.Tick(1f/fps);
            if (geometry != null)
            {
                geometry.Write(frame);
                geometry.Write(cloth.Visible);
                if (cloth.Visible) Write(cloth.Sheet.Mesh.vertices);
            }
            for (int id = 1; id <= 3; id++)
            {
                var p = loop.Pore(id);
                var state = loop.Session.GetPlugState(id);
                var tracked = loop.Session.TryGetLoosePosition(id,out var support);
                float error = tracked ? Vector3.Distance(new Vector3(support.X,support.Y,support.Z),p.Flight.Support)*1000 : 0;
                if (error > .01f)
                    throw new InvalidDataException("Support drift");
                if (tracked != (p.Landed && state == Session.PlugState.Loose))
                    throw new InvalidDataException("Tracking outside the landing window");
                var m = cloth.Transfer;
                var anchor = m.Anchor(id);
                var uv = m.Offset(id)*1000;
                var a = cloth.Resolve(anchor,out var n)*1000;
                var q = p.Target.Plug.localRotation;
                float dist = cloth.Visible ? (cloth.Centre-Support(id)).magnitude*1000 : -1;
                csv.WriteLine(FormattableString.Invariant($"{frame},{id},{p.Phase:R},{state},{tracked},{loop.Session.Score},{sounds},{pulses},{pickups},{p.Renderer.enabled},{cloth.Visible},{m.Blend(id):R},{m.ClearanceMm(id):R},{dist:R},{uv.x:R},{uv.y:R},{anchor.Triangle},{a.x:R},{a.y:R},{a.z:R},{n.x:R},{n.y:R},{n.z:R},{q.x:R},{q.y:R},{q.z:R},{q.w:R},{m.SkinGapMm(id):R},{error:R}"));
                if (geometry == null) continue;
                var points = p.Target.Plug.GetComponent<MeshFilter>().sharedMesh.vertices;
                var mat = p.Target.Plug.localToWorldMatrix;
                for (int k = 0; k < points.Length; k++) points[k] = mat.MultiplyPoint3x4(points[k]);
                Write(points);
            }
            if (movie || (geometry != null && fps == 60 && char.IsDigit(key[0]) &&
                (frame == 64 || frame == 85 || frame == 550))) Shoot("game");
            if (diagnostics && cloth.Visible)
            {
                int id = loop.Session.LastDetachedId;
                Vector3 support = Support(id);
                if (loop.Session.LastCollectedId > 0) id = loop.Session.LastCollectedId;
                var anchor = cloth.Transfer.Anchor(id);
                bool attached = cloth.Transfer.Blend(id) > 0;
                if (attached)
                {
                    Vector3 a = cloth.Resolve(anchor,out var n);
                    Vector3 b = cloth.Resolve(cloth.Registration,out _);
                    var tangent = Vector3.ProjectOnPlane(b-a,n).normalized;
                    Inspect("under",a,n,tangent,loop.Session.Score > 1 ? .016f : .0053f,true);
                }
                if (TimeNow < 5.2 && loop.Session.Score == 1)
                {
                    var n = loop.Pore(id).Target.Normal;
                    var eye = Vector3.ProjectOnPlane(Vector3.down,n).normalized;
                    Inspect("profile",support+.00085f*n,(eye+.12f*n).normalized,n,.008f,false,true);
                    Inspect("contact",support,(eye-.46f*n).normalized,n,.006f,true);
                }
            }
            frame++;
        }

        void Inspect(string name, Vector3 focus, Vector3 eye, Vector3 up, float width, bool hide, bool cut = false)
        {
            var pos = cam.transform.position;
            var rotation = cam.transform.rotation;
            float fov = cam.fieldOfView;
            float clip = cam.nearClipPlane;
            if (cut) cam.nearClipPlane = .0783f; // Look inside the fold at 1.7 mm from the support.
            display.enabled = !hide;
            cam.transform.SetPositionAndRotation(focus+eye*.08f,Quaternion.LookRotation(-eye,up));
            cam.fieldOfView = Camera.FocalLengthToFieldOfView(.08f,width/cam.aspect);
            Shoot(name);
            cam.nearClipPlane = clip;
            display.enabled = true;
            cam.transform.SetPositionAndRotation(pos,rotation);
            cam.fieldOfView = fov;
        }

        void Shoot(string name)
        {
            cam.Render();
            RenderTexture.active = rt;
            image.ReadPixels(new Rect(0,0,W,H),0,0,false);
            NosePreview.WriteCapture($"{Shots}{key}/{name}-{frame:D4}.tga",image.GetPixels32(),W,H);
        }

        void Hold(float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds*fps); i++) Tick();
        }

        void Extract(int id)
        {
            var p = Screen(loop.Pore(id).Target.Position);
            Send(Phase.Began,p);
            for (int i = 0; i < fps*2 && !loop.Pore(id).Detached; ++i) Tick();
            if (!loop.Pore(id).Detached) throw new InvalidDataException($"Missed {id} in {key}");
            Send(Phase.Ended,p);
            Hold(.65f);
        }

        void ZoomOut()
        {
            router.SetMode(GestureMode.Camera);
            var a = new Vector2(.5f*W,.5f*H);
            router.Handle(1,Phase.Began,a,TimeNow);
            router.Handle(2,Phase.Began,a+Vector2.right*300,TimeNow);
            for (int k = 1; k <= fps; k++)
            {
                float distance = 300/Mathf.SmoothStep(1,4.35f,(float)k/fps);
                router.Handle(2,Phase.Moved,a+Vector2.right*distance,TimeNow);
                Tick();
            }
            router.Handle(2,Phase.Ended,a,TimeNow);
            router.Handle(1,Phase.Ended,a,TimeNow);
            router.SetMode(GestureMode.Tool);
        }

        void Cycle(int id, int angle)
        {
            var p = loop.Pore(id).Target.Position;
            loop.Frame(Vector3.Lerp(p,Support(id),.35f),angle,.0084f);
            Hold(.25f);
            Extract(id);
            Hold(.3f);
            ZoomOut();
            router.SelectTool(ToolKind.Tissue);
            Hold(.2f);
            var tangent = loop.Pore(id).Right;
            Vector2 Point(float mm)
            {
                var axis = loop.Pore(id).Target.Normal;
                if (!skin.Raycast(new Ray(Support(id)+tangent*(mm*.001f)+axis*.006f,-axis),out var hit,.012f))
                    throw new InvalidDataException("Missed control path");
                return Screen(hit.point);
            }
            var start = Point(4.9f);
            Vector2 point = start;
            Send(Phase.Began,start);
            for (int k = 0; k < fps*2; ++k)
            {
                float t = (float)k/fps;
                point = Point(4.9f-6.4f*Mathf.SmoothStep(0,1,(t-.39f)/.92f)
                    +1.7f*Mathf.SmoothStep(0,1,(t-1.52f)/.47f));
                if (k > 0) Send(Phase.Moved,point);
                Tick();
            }
            Send(Phase.Ended,point);
            Hold(5.85f);
            if (pickups != 1 || cloth.Visible || !loop.Pore(id).Carried)
                throw new InvalidDataException($"Bad cycle {key}");
        }

        // Same stroke for before/after comparison. Profile lines are measured
        // from the recorded mesh and skin, independently of camera lighting.
        public static void Contour()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException();
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var args = Environment.GetCommandLineArgs();
            bool Has(string s) => Array.IndexOf(args,"-"+s) >= 0;
            string path = Has("baseline") ? "contour/before-" : "contour/after-";
            Directory.CreateDirectory(Dir+"contour");
            foreach (int rate in new[] {60,30})
            foreach (int yaw in new[] {0,45,60})
            {
                if (!Has("all") && (rate != 60 || yaw != 0)) continue;
                bool movie = Has("movie") && rate == 60 && yaw == 0;
                using var take = new TransferReview($"{path}{yaw}-{rate}",rate,TissueView.Radius,movie,false,true);
                take.Wipe(yaw);
            }
        }

        void Wipe(int yaw)
        {
            loop.Frame(new Vector3(.003f,.006f,-.015f),yaw,.050f);
            var bridge = Screen(loop.Pore(1).Target.Position);
            var tip = Screen(loop.Pore(2).Target.Position);
            var wing = Screen(loop.Pore(3).Target.Position);
            var fold = Screen(loop.Pore(3).Target.Position+new Vector3(.004f,.002f,.003f));
            router.SelectTool(ToolKind.Tissue);
            for (int k = 0; k < fps*6; k++)
            {
                float t = (float)k/fps;
                float Ramp(float a, float b) => Mathf.SmoothStep(0,1,(t-a)/(b-a));
                var location = bridge + (tip-bridge)*Ramp(.55f,1.6f)
                    + (wing-tip)*(Ramp(1.6f,2.7f)-Ramp(3.9f,4.85f))
                    + (fold-wing)*(Ramp(2.7f,3.2f)-Ramp(3.35f,3.8f));
                if (k <= 5*fps)
                    Send(k == 0 ? Phase.Began : k == 5*fps ? Phase.Ended : Phase.Moved,location);
                Tick();
                if (!cloth.Visible) throw new InvalidDataException($"Lost contact at {frame}");
            }
        }

        public static void Calibrate()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException();
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Directory.CreateDirectory(Dir);
            foreach (int fps in new[] { 30,60 })
            foreach (int mm in new[] { 20,35,40,45 })
            foreach (string scenario in new[] {"short","wide","edge","fold","pair"})
            {
                string name = $"cal-{mm}-{scenario}-{fps}";
                using var take = new TransferReview(name,fps,mm*.0001f,false,false,false);
                take.Scenario(scenario);
            }
        }

        public static void Extras()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException();
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Directory.CreateDirectory(Dir);
            bool video = Array.IndexOf(Environment.GetCommandLineArgs(),"-movie") >= 0;
            foreach (int fps in new[] {30,60})
            foreach (string scenario in new[] {"rapid","pair","both","fold","release","cancel","switch","miss","stack"})
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(),"-repeat") >= 0 &&
                    scenario != "rapid" && scenario != "pair") continue;
                bool record = video && fps == 60;
                using var take = new TransferReview($"{scenario}-{fps}",fps,TissueView.Radius,record,
                    record && scenario == "both",true);
                take.Scenario(scenario);
            }
        }

        void Scenario(string kind)
        {
            var tip = loop.Pore(2).Target.Position;
            bool pair = kind == "both" || kind == "pair" || kind == "wide" || kind == "short" || kind == "stack" || kind == "rapid";
            bool wing = kind == "fold";
            int id = wing ? 3 : 2;
            var at = loop.Pore(id).Target.Position;
            loop.Frame(pair ? tip+Vector3.right*.005f : at,wing ? 45 : 0,pair ? .039f : .032f);
            Hold(.15f);
            if (kind == "cancel")
            {
                Send(Phase.Began,Screen(at));
                Hold(.68f);
                Send(Phase.Canceled,Screen(at));
                Hold(.42f);
                if (loop.Session.Score != 0) throw new InvalidDataException("Partial extraction scored");
            }
            Extract(id);
            if (pair) Extract(3);
            router.SelectTool(ToolKind.Tissue);
            var p = Screen(Support(id));
            var end = Screen(Support(3));
            void Swipe(Vector2 from,Vector2 to,float seconds, bool reverse)
            {
                int frames = Mathf.RoundToInt(fps*seconds);
                Send(Phase.Began,from);
                Tick();
                for (int k = 1; k <= frames; k++)
                {
                    Send(k == frames && !reverse ? Phase.Ended : Phase.Moved,Vector2.Lerp(from,to,(float)k/frames));
                    Tick();
                }
                if (!reverse) return;
                Hold(.25f);
                for (int k = 1; k <= frames; k++)
                {
                    Send(k == frames ? Phase.Ended : Phase.Moved,Vector2.Lerp(to,from,(float)k/frames));
                    Tick();
                }
            }

            if (kind == "rapid")
            {
                // Both events before the first draw. Both IDs are delivered
                // in the same Collected call with an already cleared Pose.
                Send(Phase.Began,Screen(tip-Vector3.right*.009f));
                Send(Phase.Ended,Screen(tip+Vector3.right*.009f));
                if (pickups != 2 || tissue.Pose.HasValue) throw new InvalidDataException("Final sample");
            }
            else if (kind == "short" || kind == "wide")
            {
                var a = Screen(tip-Vector3.right*.009f);
                var b = Screen(tip+Vector3.right*(kind == "short" ? .006f : .009f));
                Swipe(a,b,.1f,false);
                Hold(.95f);
                Swipe(b,a,.1f,false);
            }
            else if (kind == "edge")
            {
                // Three true landings, approached from beyond the footprint.
                // Tip first, then a repositioned camera for the other two.
                Edge(2);
                foreach (int target in new[]{1,3})
                {
                    router.SelectTool(ToolKind.Loop);
                    Tick();
                    loop.Frame(loop.Pore(target).Target.Position,45,.034f);
                    Extract(target);
                    router.SelectTool(ToolKind.Tissue);
                    Edge(target);
                }
            }
            else if (kind == "pair")
            {
                var a = Screen(Support(2)-Vector3.up*.0052f);
                Send(Phase.Began,a);
                Hold(.44f);
                for (int k = 1; k <= fps; k++)
                {
                    Send(Phase.Moved,Vector2.Lerp(a,p,Mathf.SmoothStep(0,1,(float)k/fps)));
                    Tick();
                }
                Send(Phase.Ended,p);
                if (pickups != 1) throw new InvalidDataException("First stroke");
                // Record one forward wipe with both IDs in a single stroke
                // in the 'both' take. Here only the second is still loose.
                Hold(.26f);
                Swipe(p,end,1.08f,true);
            }
            else if (kind == "both")
            {
                var a = Screen(Support(2)-Vector3.up*.0052f);
                Send(Phase.Began,a);
                Hold(.4f);
                for (int k = 1; k <= fps; k++)
                {
                    Send(Phase.Moved,Vector2.Lerp(a,p,Mathf.SmoothStep(0,1,(float)k/fps)));
                    Tick();
                }
                for (int k = 1; k <= 3*fps; k++)
                {
                    float t = (float)k/fps;
                    Send(k == 3*fps ? Phase.Ended : Phase.Moved,Vector2.Lerp(p,end,
                        Mathf.SmoothStep(0,1,t/1.35f)-Mathf.SmoothStep(0,1,(t-1.6f)/1.4f)));
                    Tick();
                }
            }
            else if (kind == "release")
                Swipe(Screen(tip-Vector3.right*.008f),Screen(tip+Vector3.right*.008f),1f/fps,false);
            else if (kind == "fold" || kind == "miss")
            {
                Vector3 side = wing ? at+new Vector3(.004f,.002f,.003f) : Support(2)+Vector3.right*.007f;
                Swipe(Screen(side),Screen(side-Vector3.up*.003f),.95f,true);
                if (pickups != 0) throw new InvalidDataException("False pickup");
            }
            else
            {
                Send(Phase.Began,p);
                Hold(kind == "switch" ? .05f : .48f);
                if (kind == "switch") router.SelectTool(ToolKind.Loop);
                Send(kind == "cancel" ? Phase.Canceled : Phase.Ended,p);
                Hold(.45f);
                router.SelectTool(ToolKind.Loop);
                Hold(.3f);
                router.SelectTool(ToolKind.Tissue);
                Send(Phase.Began,kind == "stack" ? end : p);
                Hold(.65f);
                Send(Phase.Ended,kind == "stack" ? end : p);
            }
            // A queued stroke must reach both contacts before the original
            // 136-frame flip timeline starts.
            Hold(kind == "rapid" ? 6.7f : 5.85f);
            if (sounds != loop.Session.Score || pulses != sounds || pickups != loop.Session.CollectedCount
                || cloth.Visible || (pair && kind != "short" && kind != "wide" && pickups != 2))
                throw new InvalidDataException("Score, end of gesture or feedback mismatch");

            void Edge(int target)
            {
                var start = Support(target);
                var x = loop.Pore(target).Right;
                var n = loop.Pore(target).Target.Normal;
                for (int k = 0; k <= 2*fps; k++)
                {
                    float mm = Mathf.Lerp(6.6f,0,Mathf.Clamp01((k/(float)fps-.4f)/1.6f));
                    if (!skin.Raycast(new Ray(start+.006f*n+mm*.001f*x,-n),out var hit,.012f))
                        throw new InvalidDataException("Missing edge sample");
                    Send(k == 0 ? Phase.Began : k == 2*fps ? Phase.Ended : Phase.Moved,Screen(hit.point));
                    Tick();
                }
                Hold(.25f);
            }
        }

        public static void Render()
        {
            if (!Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Run in batch mode with graphics.");
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Directory.CreateDirectory(Dir);
            var args = Environment.GetCommandLineArgs();
            bool Has(string s) => Array.IndexOf(args,"-"+s) >= 0;
            foreach (int fps in new[] {60,30})
            foreach (int angle in new[] {45,0,60})
            foreach (int id in new[] {2,3,1})
            {
                string key = $"{id}-{angle:D2}-{fps}";
                if (!Has("all") && !Has(key)) continue;
                bool movie = Has("movie") && fps == 60 && angle == 45;
                using var take = new TransferReview(key,fps,TissueView.Radius,movie,
                    movie && id != 1,true);
                take.Cycle(id,angle);
            }
        }
    }
}
#endif
