using System;
using System.IO;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face.Editor
{
    // Disposable scene. Drive the same router, pose and render meshes as the game.
    public static class TissueReview
    {
        const string Output = "Logs/A21/";
        static readonly int[] Angles = { 0, 45, 60 };

        public static void BuildProbe()
        {
            if (!Application.isBatchMode || EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Run the Windows probe in batch mode.");
            var report = BuildPipeline.BuildPlayer(new[] { NoseSceneBuilder.ScenePath },
                "Builds/A21/Nose.exe",BuildTarget.StandaloneWindows64,BuildOptions.Development);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Nose development player failed");
            Debug.Log($"A2.1 development player {report.summary.totalSize} bytes");
        }

        public static void Render()
        {
            if (!Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Run in batch mode with graphics.");
            Directory.CreateDirectory(Output);
            EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            var view = Object.FindFirstObjectByType<TissueView>();
            var loop = view.GetComponent<LoopView>();
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            var camera = loop.Camera;
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(800,800,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var image = new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            var args = Environment.GetCommandLineArgs();
            bool movie = Array.IndexOf(args,"-tissueMovie") >= 0;
            bool full = Array.IndexOf(args,"-tissueFull") >= 0;
            var skin = loop.GetComponentInChildren<MeshCollider>();
            try
            {
                camera.targetTexture = rt;
                camera.aspect = 1;
                Physics.SyncTransforms();
                loop.Initialize();
                loop.Connect();
                loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
                view.Initialize();
                var tissue = Object.FindFirstObjectByType<TissueInput>();
                var mesh = view.Sheet.Mesh;
                using (var stream = new BinaryWriter(File.Create(Output+"nose.bin")))
                {
                    stream.Write(skin.sharedMesh.vertexCount);
                    foreach (var p in skin.sharedMesh.vertices) Write(stream,p);
                    foreach (var index in skin.sharedMesh.triangles) stream.Write(index);
                }
                router.SetMode(GestureMode.Tool);
                view.ShowRegistration = true;
                if (Array.IndexOf(args,"-tissueSwitch") >= 0)
                {
                    SwitchTools();
                    if (!movie && !full) return;
                }
                foreach (int fps in new[] {60,30})
                foreach (int angle in Angles)
                for (int id = 1; id <= 4; id++)
                {
                    if (!full && (fps != 60 || angle != 0 && id != 4)) continue;
                    bool route = id == 4;
                    bool record = movie && fps == 60 && angle == 0 && route;
                    int first = route ? 1 : id;
                    Vector3 centre = loop.Pore(first).Target.Position;
                    loop.Frame(route ? new Vector3(.005f,.006f,-.015f) : centre,angle,route ? .053f : .039f);
                    Vector2 Screen(Vector3 local) => camera.WorldToScreenPoint(loop.transform.TransformPoint(local));
                    var start = Screen(centre);
                    var tip = Screen(loop.Pore(2).Target.Position);
                    var wing = Screen(loop.Pore(3).Target.Position);
                    var delta = Screen(centre + camera.transform.right*.001f)-start;
                    var fold = Screen(loop.Pore(3).Target.Position + new Vector3(.004f,.002f,.003f));
                    string key = $"{id}-{angle:D2}-{fps}";
                    using var stream = new BinaryWriter(File.Create(Output+key+".bin"));
                    int number = 0;
                    if (record)
                    {
                        router.SelectTool(ToolKind.Loop);
                        for (int k = 0; k < 42; ++k)
                        {
                            if (k == 6) router.Handle(-1,Phase.Began,start,k/60d);
                            if (k == 33) router.Handle(-1,Phase.Ended,start,k/60d);
                            Step();
                            Take(++number,0);
                        }
                    }
                    router.SelectTool(ToolKind.Tissue);
                    float end = route ? 3.8f : 1.8f;
                    Vector2 point = start;
                    for (int k = 0; k < (end+5.75f)*fps; ++k)
                    {
                        float t = (float)k/fps;
                        float Ramp(float a, float b) => Mathf.SmoothStep(0,1,(t-a)/(b-a));
                        if (t <= end)
                        {
                            if (route)
                                point = start + (tip-start)*Ramp(.55f,1.6f) + (wing-tip)*Ramp(1.6f,2.7f)
                                    + (fold-wing)*(Ramp(2.7f,3.2f)-Ramp(3.35f,3.8f));
                            else
                                point = start + delta*(1.55f*Ramp(.6f,.87f)-2.4f*Ramp(1.22f,1.52f));
                            router.Handle(-1,k == 0 ? Phase.Began : t >= end ? Phase.Ended : Phase.Moved,point,t);
                        }
                        Step();
                        if (!view.Visible)
                        {
                            if (t < end+5.1f) throw new InvalidDataException($"Lost tissue {key} {k} pose={tissue.Pose.HasValue}");
                            break;
                        }
                        Vector3 focus = tissue.Pose?.Center ?? default;
                        stream.Write(k);
                        Write(stream,focus);
                        Write(stream,view.Resolve(view.Registration,out _));
                        foreach (var p in mesh.vertices) Write(stream,p);
                        if (record) Take(++number,t);
                        if (fps != 60) continue;
                        if (k == 31 && !route)
                        {
                            Shoot($"contact-{id}-{angle:D2}");
                            Section($"section-{id}-{angle:D2}",focus,false);
                        }
                        if (movie && angle == 0 && id == 3 && k < 174)
                        {
                            var n = loop.Pore(3).Target.Normal;
                            var eye = Vector3.ProjectOnPlane(Vector3.down,n).normalized;
                            Inspect($"profile-{k+1:D4}",centre+.002f*n,(eye+.12f*n).normalized,n,.037f);
                        }
                        if (angle == 0 && route)
                        {
                            if (k == 12 || k == 148 || k == 238 || k == 312 || k == 375 || k == 492)
                            {
                                Shoot($"phase-{k}");
                                Underside($"ink-{k}");
                            }
                            if (k == 165 || k == 186) Section($"fold-{k}",focus,true);
                        }
                    }
                    router.SelectTool(ToolKind.Loop);
                    Step();
                    Debug.Log($"A2.1 {key} OK, movie frames {number}");

                    // Pull back just the recording lens to keep the travelling
                    // corner in frame. The gameplay ray path stays unchanged.
                    void Take(int index,float time)
                    {
                        float fov = camera.fieldOfView;
                        float extra = Mathf.SmoothStep(0,1,(time-1.6f)/1.2f)
                            * (1-Mathf.SmoothStep(0,1,(time-5.3f)/.8f));
                        camera.fieldOfView *= 1+.29f*extra;
                        Shoot($"take-{index:D4}");
                        camera.fieldOfView = fov;
                    }

                    void Step()
                    {
                        loop.Tick(1f/fps);
                        view.Tick(1f/fps);
                    }
                }
                Comparison();
                Debug.Log($"A2.1 captures complete, {mesh.vertexCount} vertices, {SystemInfo.graphicsDeviceName}");

                void SwitchTools()
                {
                    var p = loop.Pore(2).Target.Position;
                    loop.Frame(p,0,.048f);
                    var start = camera.WorldToScreenPoint(loop.transform.TransformPoint(p));
                    var end = camera.WorldToScreenPoint(loop.transform.TransformPoint(p+Vector3.right*.006f));
                    for (int k = 0; k < 150; ++k)
                    {
                        if (k == 0 || k == 75 || k == 125) router.SelectTool(ToolKind.Loop);
                        if (k == 23 || k == 98) router.SelectTool(ToolKind.Tissue);
                        if (k == 121) router.SetMode(GestureMode.Camera);
                        if (k == 125) router.SetMode(GestureMode.Tool);
                        if (k == 23 || k == 75 || k == 98 || k == 121 || k == 147)
                            router.Handle(-1,Phase.Ended,start,k/30d);
                        if (k == 10 || k == 26 || k == 85 || k == 101 || k == 135)
                            router.Handle(-1,Phase.Began,start,k/30d);
                        if (k >= 42 && k < 75)
                            router.Handle(-1,Phase.Moved,Vector3.Lerp(start,end,Mathf.SmoothStep(0,1,(k-42)/30f)),k/30d);
                        loop.Tick(1/30f);
                        view.Tick(1/30f);
                        if (view.Visible && loop.LoopVisible) throw new InvalidDataException("Overlapping tools");
                        Shoot($"switch-{k+1:D4}");
                    }
                    Debug.Log("A2.1 switch frames 150");
                }

                void Section(string name,Vector3 centre,bool exterior)
                {
                    Vector3 n = view.Axis;
                    Vector3 up = view.Up;
                    Vector3 eye = (-up + n*(exterior ? .26f : .18f)).normalized;
                    Inspect(name,centre+.0015f*n,eye,n,exterior ? .047f : .036f);
                }

                void Underside(string name)
                {
                    var r = view.GetComponentsInChildren<MeshRenderer>();
                    var enabled = Array.ConvertAll(r,v => v.enabled);
                    foreach (var v in r) v.enabled = v.name == mesh.name;
                    Vector3 axis = view.Resolve(view.Registration,out var normal);
                    Inspect(name,axis,normal,Vector3.up,.016f);
                    for (int i = 0; i < r.Length; ++i) r[i].enabled = enabled[i];
                }

                void Inspect(string name,Vector3 focus,Vector3 eye,Vector3 up,float span)
                {
                    var pos = camera.transform.position;
                    var rotation = camera.transform.rotation;
                    float fov = camera.fieldOfView, near = camera.nearClipPlane;
                    camera.transform.SetPositionAndRotation(focus+eye*.1f,Quaternion.LookRotation(-eye,up));
                    camera.nearClipPlane = .001f;
                    camera.fieldOfView = Camera.FocalLengthToFieldOfView(.1f,span);
                    Shoot(name);
                    camera.transform.SetPositionAndRotation(pos,rotation);
                    camera.fieldOfView = fov;
                    camera.nearClipPlane = near;
                }

                void Comparison()
                {
                    var cloth = loop.transform.Find(mesh.name).GetComponent<MeshRenderer>();
                    foreach (var r in loop.GetComponentsInChildren<MeshRenderer>()) r.enabled = r == cloth;
                    cloth.sharedMaterial.SetFloat("_Studio",1);
                    cloth.sharedMaterial.SetVector("_Ink",Vector4.zero);
                    camera.backgroundColor = new Color(.32f,.39f,.46f);
                    camera.nearClipPlane = .001f;
                    var vertices = new Vector3[mesh.vertexCount];
                    var rest = new System.Collections.Generic.List<Vector4>();
                    mesh.GetUVs(0,rest);
                    for (int i = 0; i < vertices.Length; ++i)
                        vertices[i] = new Vector3(rest[i].x,rest[i].z,rest[i].y)*.001f;
                    mesh.vertices = vertices;
                    var triangles = mesh.triangles;
                    Array.Reverse(triangles);
                    mesh.triangles = triangles;
                    mesh.RecalculateNormals();
                    foreach (int angle in Angles)
                    {
                        float a = angle*Mathf.Deg2Rad, b = 64*Mathf.Deg2Rad;
                        var eye = new Vector3(Mathf.Sin(a)*Mathf.Cos(b),Mathf.Sin(a)*Mathf.Sin(b),-Mathf.Cos(a));
                        camera.transform.position = new Vector3(.0002f,.00015f,.0041f)+eye*.098f;
                        camera.transform.rotation = Quaternion.LookRotation(-eye,Vector3.up);
                        camera.fieldOfView = Camera.FocalLengthToFieldOfView(90,36);
                        var matrix = camera.projectionMatrix;
                        matrix.m02 = .17f*Mathf.Sin(a);
                        matrix.m12 = .05f*Mathf.Sin(a);
                        camera.projectionMatrix = matrix;
                        Shoot($"unity-{angle:D2}");
                        camera.ResetProjectionMatrix();
                    }
                }
            }
            finally
            {
                view.DisposeCopies();
                loop.Disconnect();
                loop.DisposeCopies();
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(image);
            }

            void Shoot(string name)
            {
                camera.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false);
                if (name.StartsWith("take-") || name.StartsWith("profile-") || name.StartsWith("switch-"))
                    NosePreview.WriteCapture(Output+name+".tga",image.GetPixels32(),rt.width,rt.height);
                else File.WriteAllBytes(Output+name+".png",image.EncodeToPNG());
            }
        }

        static void Write(BinaryWriter writer, Vector3 p)
        {
            writer.Write(p.x); writer.Write(p.y); writer.Write(p.z);
        }
    }
}
