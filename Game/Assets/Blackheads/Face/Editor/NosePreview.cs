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
        const int Size = 1024;

        [MenuItem("Blackheads/Render imported nose")]
        public static void Render()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new InvalidOperationException("Run the preview with graphics enabled");
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || !shader.isSupported)
                throw new InvalidOperationException("URP Lit is unavailable");
            var output = Environment.GetEnvironmentVariable("BLACKHEADS_PREVIEW_DIR")
                ?? Path.Combine(Application.dataPath, "../Logs/A05");
            Directory.CreateDirectory(output);
            var scene = EditorSceneManager.NewPreviewScene();
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(Size, Size, TextureFormat.RGB24, false);
            var skin = new Material(shader);
            var cap = new Material(shader);
            try
            {
                skin.SetTexture("_BaseMap", Load<Texture2D>("Maps/Albedo.png"));
                skin.SetTexture("_BumpMap", Load<Texture2D>("Maps/Normal.png"));
                skin.EnableKeyword("_NORMALMAP");
                skin.SetFloat("_Smoothness", .43f);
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
                camera.farClipPlane = 1;
                camera.fieldOfView = Camera.FocalLengthToFieldOfView(90, 36);
                camera.aspect = 1;
                camera.targetTexture = target;
                LightAt("Key", new Vector3(-82, 105, -70), 2.5f);
                LightAt("Fill", new Vector3(102, 50, -70), .85f);
                LightAt("Bounce", new Vector3(0, -65, -66), .2f);
                LightAt("Rim", new Vector3(70, 80, 32), 1.3f);

                foreach (var angle in new[] { 0, 45, 60 })
                {
                    float az = angle * Mathf.Deg2Rad;
                    var direction = new Vector3(Mathf.Sin(az), -.11f, -Mathf.Cos(az)).normalized;
                    camera.transform.position = focus + direction * .146f;
                    camera.transform.LookAt(focus);
                    camera.Render();
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                    image.Apply();
                    var path = Path.Combine(output, $"unity-{angle:00}.tga");
                    WriteCapture(path, image.GetPixels32());
                    Debug.Log($"Nose import preview {Path.GetFullPath(path)}");
                }

                void LightAt(string name, Vector3 positionMm, float intensity)
                {
                    var light = Create<Light>(scene, name);
                    light.type = LightType.Directional;
                    light.intensity = intensity;
                    light.transform.position = positionMm * .001f;
                    light.transform.LookAt(focus);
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
            }
        }

        // The project omits Unity's image conversion module. Uncompressed TGA
        // stores rows bottom-up, exactly like Texture2D.GetPixels32().
        static void WriteCapture(string path, Color32[] pixels)
        {
            var bytes = new byte[18 + pixels.Length * 3];
            bytes[2] = 2; // True color, no palette.
            bytes[12] = bytes[14] = (byte)(Size & 255);
            bytes[13] = bytes[15] = (byte)(Size >> 8);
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
