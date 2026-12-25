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
    // Deterministic offscreen replay of the saved scene. Only screen gestures drive tools.
    public sealed partial class FaceReview : IDisposable
    {
        const string Dir = "../experiments/nose/face/unity/";
        const string Work = "Logs/A416/";
        const int Fps = 30;
        readonly LoopView loop;
        readonly GestureRouter router;
        readonly TissueView cloth;
        readonly Camera cam;
        readonly RenderTexture buffer;
        readonly Texture2D pixels;
        readonly bool full;
        int frame;
        string clip;
        StreamWriter trace;
        readonly int w,h;

        FaceReview(int width=900,int height=1600,bool reference=false)
        {
            if (!Application.isBatchMode || Application.isPlaying) throw new InvalidOperationException();
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            ShaderUtil.allowAsyncCompilation = false;
            w = width;
            h = height;
            full = reference;
            EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            loop = Object.FindFirstObjectByType<LoopView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            cloth = loop.GetComponent<TissueView>();
            cam = loop.Camera;
            buffer = RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            pixels = new Texture2D(w,h,TextureFormat.RGB24,false);
            cam.targetTexture = buffer;
            cam.aspect = (float)w/h;
            Physics.SyncTransforms();
            loop.Initialize(useFace:true, reference:reference);
            loop.Connect();
            cloth.Initialize();
            Debug.Log($"A416 {w}x{h} reference={full} {loop.Display.vertexCount} vertices, {loop.Display.GetIndexCount(0)/3} triangles");
        }

        public void Dispose()
        {
            trace?.Dispose();
            cloth.DisposeCopies();
            loop.Disconnect();
            loop.DisposeCopies();
            cam.targetTexture = null;
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(buffer);
            Object.DestroyImmediate(pixels);
        }

        void Read(bool show=true)
        {
            if (!show && loop.Skin.GetFloat("_Diagnostic") == 0) loop.Skin.SetFloat("_Diagnostic",-1);
            if (show) loop.Submit();
            cam.Render();
            if (loop.Skin.GetFloat("_Diagnostic") < 0) loop.Skin.SetFloat("_Diagnostic",0);
            RenderTexture.active = buffer;
            pixels.ReadPixels(new Rect(0,0,w,h),0,0,false);
        }

        void Save(string key, bool show=true)
        {
            Read(show);
            string file = Dir + key + ".png";
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file,pixels.EncodeToPNG());
        }

        Vector3 Pos(int id) => loop.Pore(id).Target.Position;
        void Aim(int id,float mm=7.6f) => loop.Navigate(Pos(id),mm*.001f,true);
        Vector2 Screen(Vector3 local) => cam.WorldToScreenPoint(loop.transform.TransformPoint(local));
        void Send(Phase phase,Vector3 local) => router.Handle(-1,phase,Screen(local),(double)frame/Fps);

        void Tick(int count=1)
        {
            for (int i=0; i<count; i++)
            {
                loop.Tick(1f/Fps);
                cloth.Tick(1f/Fps);
                if (clip!=null)
                {
                    Read();
                    File.WriteAllBytes($"{Work}{clip}/{frame:D4}.tga",pixels.EncodeToTGA());
                    var p = cam.transform.position;
                    var s = loop.Session;
                    trace.WriteLine($"{frame},{p.x:R},{p.y:R},{p.z:R},{loop.Width:R},{loop.SelectedId},{loop.LoopVisible},{loop.Indentation:R},{s.Score},{s.CollectedCount},{cloth.Visible}");
                }
                frame++;
            }
        }

        void Record(string name)
        {
            trace?.Dispose();
            frame = 0;
            clip = name;
            Directory.CreateDirectory(Work+clip);
            trace = File.CreateText(Dir+"reports/"+clip+".csv");
            trace.WriteLine("frame,x,y,z,width,selected,rim,indentation,score,collected,cloth");
        }

        public static void Preview()
        {
            using var r = new FaceReview();
            r.Save("views/start");
            foreach (var (id,key) in new[] {(4,"tip"),(6,"wingL"),(12,"cheekL"),(22,"cheekR"),
                (15,"edgeL"),(25,"edgeR"),(9,"passL"),(13,"malarL")})
            {
                r.Aim(id);
                r.Save("views/"+key,false);
            }
            r.Action(4,"tip",true);
            r.Action(12,"left",true);
            r.Action(22,"right",true);
        }

        void Action(int id,string name,bool stills)
        {
            var p = Pos(id);
            var s = loop.Session;
            int score = s.Score, collected = s.CollectedCount;
            Aim(id,9);
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Loop);
            Tick(10);
            Snap("rest");
            Send(Phase.Began,p);
            Tick(17);
            Require(loop.SelectedId == id && loop.Pore(id).Progress > 0 && s.Score == score,"Partial "+id);
            Snap("press");
            Send(Phase.Ended,p);
            Tick(12);
            Snap("partial");
            Send(Phase.Began,p);
            int steps = 0;
            while (s.Score == score && steps++ < 60) Tick();
            Require(s.Score == score+1 && s.LastDetachedId == id,"Extraction "+id);
            Tick(3);
            Send(Phase.Ended,p);
            Tick(4);
            Snap("pocket");
            Tick(22);
            Snap("loose");
            Require(s.TryGetLoosePosition(id,out var support),"Landing "+id);
            var centre = new Vector3(support.X,support.Y,support.Z);
            var right = loop.transform.InverseTransformDirection(cam.transform.right);
            router.SelectTool(ToolKind.Tissue);
            Send(Phase.Began,centre-.003f*right);
            Tick(13);
            for (int k=1; k<=21; k++)
            {
                Send(Phase.Moved,centre+(.006f*k/21-.003f)*right);
                Tick();
                if (k==11) Snap("wipe");
            }
            Send(Phase.Ended,centre+.003f*right);
            Require(s.CollectedCount == collected+1 && s.LastCollectedId == id,"Pickup "+id);
            Tick(128);
            Snap("cloth");
            Tick(60);
            Require(!cloth.Visible,"Cloth still visible");
            Snap("clean");
            Debug.Log($"A416 {name} detached={s.Score} collected={s.CollectedCount} cloth={cloth.Visible}");
            void Snap(string state) { if (stills) Save("actions/"+name+"-"+state); }
        }

        static void Require(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }
    }
}
