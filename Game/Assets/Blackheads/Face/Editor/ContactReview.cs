using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face.Editor
{
    // Capture the real scene and shader, with no UI in the inspection camera.
    // The CSV starts after hit testing. Establish the hit through Tools first.
    public static class ContactReview
    {
        const string Csv = "Assets/Blackheads/Tests/EditMode/Session/TipHold.csv";
        const string Output = "Logs/A12/";
        static readonly int[] Angles = { 0, 45, 60 };
        static readonly int[] Frames = { 0, 6, 12, 18, 24, 30, 36, 42, 46, 48, 51, 54, 55, 56, 59, 62, 68, 74, 106, 146, 195 };

        public static void Render()
        {
            if (!Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Use batch mode with graphics.");
            Directory.CreateDirectory(Output);
            var samples = File.ReadAllLines(Csv);
            bool video = Environment.GetEnvironmentVariable("BLACKHEADS_MOVIE") == "1";
            for (int id = 1; id <= 3; ++id) Capture(id, samples, video);
            Debug.Log("A1.2.1 rendered three independent contacts");
        }

        static void Capture(int id, string[] samples, bool video)
        {
            var scene = EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            var loop = roots.Select(o => o.GetComponent<LoopView>()).Single(v => v);
            var router = roots.Select(o => o.GetComponent<GestureInput>()).Single(v => v).Router;
            var camera = loop.Camera;
            const int size = 768;
            var rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var image = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                camera.aspect = 1;
                Physics.SyncTransforms();
                loop.Initialize();
                loop.Connect();
                loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
                var target = loop.Pore(id).Target;
                var center = target.Position;
                if (id == 1)
                    foreach (var angle in Angles)
                    {
                        loop.Frame(new Vector3(0,.007f,-.011f), angle, .0584f);
                        Shoot($"nose-{angle:00}");
                    }

                int detached = 0;
                using var poses = new BinaryWriter(File.Create(Output + $"plug-{id}.bin"));
                int movieAngle = id == 1 ? 45 : id == 2 ? 60 : 0;
                router.SetMode(GestureMode.Tool);
                for (int frame = 0; frame <= 195; ++frame)
                {
                    if (frame == 1)
                    {
                        loop.Frame(center, movieAngle, LoopView.CloseWidth);
                        router.Handle(-1, Phase.Began, camera.WorldToScreenPoint(center), 0);
                        if (!loop.LoopVisible || loop.SelectedId != id) throw new InvalidDataException($"No contact on {id}");
                    }
                    if (frame > 0 && frame < samples.Length)
                    {
                        string[] fields = samples[frame].Split(',');
                        if (fields[4] == "1") router.Handle(-1, Phase.Ended, Vector2.zero, frame / 60d);
                        else
                        {
                            float pressure = float.Parse(fields[2], CultureInfo.InvariantCulture);
                            float alignment = float.Parse(fields[3], CultureInfo.InvariantCulture);
                            if (loop.Session.Step(loop.SelectedId, pressure, 1f/60, false, alignment).DetachedThisStep)
                                detached = frame;
                        }
                    }
                    loop.Advance(1f / 60);
                    bool key = Array.IndexOf(Frames, frame) >= 0;
                    if (key)
                    {
                        var pore = loop.Pore(id);
                        Debug.Log($"A1.2.1 {id} frame {frame} phase {pore.Phase:F4} " +
                            $"force {loop.Session.LastStep.Pressure:F4} stroke {loop.Indentation:F4} " +
                            $"wall {pore.WallDepthMm:F4} mm");
                        // Compare the actual display mesh to the evaluated Blender drivers.
                        var points = target.Plug.GetComponent<MeshRenderer>().enabled
                            ? target.Plug.GetComponent<MeshFilter>().sharedMesh.vertices : Array.Empty<Vector3>();
                        poses.Write(frame);
                        poses.Write(pore.Phase);
                        poses.Write(points.Length);
                        foreach (var p in points) { poses.Write(p.x); poses.Write(p.y); poses.Write(p.z); }
                    }
                    foreach (int angle in Angles)
                    {
                        if (!key && (!video || angle != movieAngle)) continue;
                        loop.Frame(center, angle, LoopView.CloseWidth);
                        Shoot($"{id}-{angle:00}-{frame:000}");
                    }
                }
                if (detached != 56 || loop.Session.Score != 1 || loop.Pore(id).Recovery != 1)
                    throw new InvalidDataException($"Replay mismatch, ID {id} detached at {detached}");
            }
            finally
            {
                if (loop.Session != null) loop.Disconnect();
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
                image.ReadPixels(new Rect(0,0,size,size), 0,0,false);
                NosePreview.WriteCapture(Output + name + ".tga", image.GetPixels32(), size, size);
            }
        }
    }
}
