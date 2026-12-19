using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    // Import inspection only. No scene, material or project settings are saved.
    public static class NosePreview
    {
        const string Folder = "Assets/Blackheads/Face/";
        internal const int Size = 1024;

        [MenuItem("Blackheads/Render imported nose")]
        public static void Render()
        {
            var output = Environment.GetEnvironmentVariable("BLACKHEADS_PREVIEW_DIR")
                ?? Path.Combine(Application.dataPath, "../Logs/A05");
            RenderViews(output, null);
        }

        internal static void RenderViews(string output, BindingPreview bindings)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Run the preview with graphics enabled");
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("URP Lit is unavailable");
            Directory.CreateDirectory(output);
            var scene = EditorSceneManager.NewPreviewScene();
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var image = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            var skin = new Material(shader);
            var cap = new Material(shader);
            Texture2D previewMap = null;
            try
            {
                previewMap = PreviewMap(Load<Texture2D>("Maps/Surface.png"));
                skin.SetTexture("_BaseMap", Load<Texture2D>("Maps/Albedo.png"));
                skin.SetTexture("_MetallicGlossMap", previewMap);
                skin.SetTexture("_OcclusionMap", previewMap);
                skin.EnableKeyword("_METALLICSPECGLOSSMAP");
                skin.EnableKeyword("_OCCLUSIONMAP");
                skin.SetFloat("_Smoothness", .83f);
                skin.SetTexture("_BumpMap", Load<Texture2D>("Maps/Normal.png"));
                skin.EnableKeyword("_NORMALMAP");
                cap.SetColor("_BaseColor", new Color(.046f, .021f, .011f).gamma);
                cap.SetFloat("_Smoothness", .5f);
                var nose = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>("Nose.fbx"), scene);
                foreach (var renderer in nose.GetComponentsInChildren<MeshRenderer>())
                    renderer.sharedMaterial = renderer.name == "Nose_Game" ? skin : cap;

                var focus = new Vector3(0, .007f, -.011f);
                var camera = Create<Camera>(scene, "Review");
                camera.enabled = false;
                camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.23f, .23f, .23f);
                camera.nearClipPlane = .001f;
                camera.farClipPlane = .24f;
                camera.fieldOfView = Camera.FocalLengthToFieldOfView(90, 36);
                camera.aspect = 1;
                camera.targetTexture = target;
                var light = Create<Light>(scene, "Studio");
                light.type = LightType.Directional;
                light.intensity = 3.7f;
                light.color = new Color(.92f, .98f, 1);
                light.shadows = LightShadows.Hard;
                light.shadowNearPlane = .01f;
                var sum = new Color[Size * Size];
                var pixels = new Color32[sum.Length];

                var angles = new[] { 0, 45, 60 };
                int details = bindings?.Count ?? 0;
                for (int view = 0; view < angles.Length + details; ++view)
                {
                    int detail = view < angles.Length ? 0 : view - angles.Length + 1;
                    int angle = detail == 0 ? angles[view] : bindings.DetailAngle(detail);
                    var centre = detail == 0 ? focus : bindings.Position(detail);
                    if (detail != 0) camera.fieldOfView = Camera.FocalLengthToFieldOfView(146, 3.2f);
                    float az = angle * Mathf.Deg2Rad;
                    var direction = new Vector3(Mathf.Sin(az), -.11f, -Mathf.Cos(az)).normalized;
                    camera.transform.position = centre + direction * .146f;
                    camera.transform.LookAt(centre);
                    Array.Clear(sum, 0, sum.Length);
                    int count = 0;
                    // Only the main light casts shadows in the mobile profile.
                    // Sample the four Blender light disks in turn for this still.
                    Disk(new Vector3(-82, 105, -70), 42, 32);
                    Disk(new Vector3(102, 50, -70), 44, 16);
                    Disk(new Vector3(0, -65, -66), 57.5f, 3);
                    Disk(new Vector3(70, 80, 32), 35, 13);
                    for (int i = 0; i < pixels.Length; ++i) pixels[i] = (sum[i] / count).gamma;
                    var name = detail == 0 ? $"unity-{angle:00}" : $"detail-{detail}";
                    var path = Path.Combine(output, name + ".tga");
                    WriteCapture(path, pixels);
                    if (bindings != null)
                    {
                        bindings.Mark(camera, pixels, detail, angle);
                        WriteCapture(Path.Combine(output, name + "-marked.tga"), pixels);
                    }
                    Debug.Log($"Nose import preview {Path.GetFullPath(path)}");

                    void Disk(Vector3 centerMm, float radiusMm, int samples)
                    {
                        var rotation = Quaternion.LookRotation(focus - centerMm * .001f);
                        for (int s = 0; s < samples; ++s)
                        {
                            float phi = 2.399963f * s; // Golden angle, repeatable spiral.
                            float radius = radiusMm * Mathf.Sqrt((s + .5f) / samples);
                            var offset = new Vector3(Mathf.Cos(phi), Mathf.Sin(phi), 0) * radius;
                            light.transform.position = (centerMm + rotation * offset) * .001f;
                            light.transform.LookAt(focus);
                            camera.Render();
                            RenderTexture.active = target;
                            image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                            var frame = image.GetPixelData<Color>(0);
                            for (int i = 0; i < sum.Length; ++i) sum[i] += frame[i];
                            count++;
                        }
                    }
                }
            }
            finally
            {
                RenderTexture.active = active;
                EditorSceneManager.ClosePreviewScene(scene);
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(skin);
                Object.DestroyImmediate(cap);
                if (previewMap != null) Object.DestroyImmediate(previewMap);
            }
        }

        // Adapt Surface to Lit in memory. R = non-metal, G = occlusion, A = smoothness.
        static Texture2D PreviewMap(Texture2D surface)
        {
            int w = surface.width, h = surface.height;
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var map = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Clamp };
            try
            {
                Graphics.Blit(surface, target);
                RenderTexture.active = target;
                map.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                var data = map.GetPixelData<Color32>(0);
                for (int i = 0; i < data.Length; ++i)
                {
                    var c = data[i];
                    // Reduce the default environment light in the preview scene.
                    data[i] = new Color32(0, (byte)(c.r * .3f), 0, (byte)(255 - c.g));
                }
                map.Apply(true, true);
                return map;
            }
            catch
            {
                Object.DestroyImmediate(map);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        // The project omits Unity's image conversion module. Uncompressed TGA
        // stores rows bottom-up, exactly like Texture2D.GetPixels32().
        internal static void WriteCapture(string path, Color32[] pixels, int width = Size, int height = Size)
        {
            if (pixels.Length != width * height) throw new ArgumentException("Capture dimensions");
            var bytes = new byte[18 + pixels.Length * 3];
            bytes[2] = 2; // True color, no palette.
            bytes[12] = (byte)(width & 255);
            bytes[13] = (byte)(width >> 8);
            bytes[14] = (byte)(height & 255);
            bytes[15] = (byte)(height >> 8);
            bytes[16] = 24;
            int offset = 18;
            int low = 255, high = 0, magenta = 0;
            foreach (var p in pixels)
            {
                bytes[offset++] = p.b;
                bytes[offset++] = p.g;
                bytes[offset++] = p.r;
                low = Math.Min(low, p.r);
                high = Math.Max(high, p.r);
                if (p.r > 240 && p.b > 240 && p.g < 15) magenta++;
            }
            if (high - low < 20 || magenta > pixels.Length / 100)
                throw new InvalidOperationException($"Empty or invalid URP capture for {path}");
            File.WriteAllBytes(path, bytes);
        }

        static T Create<T>(Scene scene, string name) where T : Component
        {
            var obj = new GameObject(name);
            SceneManager.MoveGameObjectToScene(obj, scene);
            return obj.AddComponent<T>();
        }

        static T Load<T>(string file) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Folder + file);
            if (asset == null) throw new FileNotFoundException(Folder + file);
            return asset;
        }
    }
}
