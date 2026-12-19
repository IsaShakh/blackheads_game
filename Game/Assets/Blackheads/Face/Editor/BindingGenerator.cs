using System;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    public static class BindingGenerator
    {
        internal const string Folder = "Assets/Blackheads/Face/";
        internal const string Model = Folder + "Nose.fbx";
        internal const string Data = Folder + "Bindings.json";
        internal static string Anchors => File.ReadAllText(Folder + "Anchors.json");

        [MenuItem("Blackheads/Rebuild nose bindings")]
        public static void Rebuild()
        {
            string json = Generate();
            if (!File.Exists(Data) || File.ReadAllText(Data).Replace("\r\n", "\n") != json)
            {
                // Keep the last good table and its GUID until the new one validates.
                string temp = Data + "." + Guid.NewGuid().ToString("N") + "~";
                try
                {
                    File.WriteAllText(temp, json);
                    if (File.Exists(Data)) File.Replace(temp, Data, null);
                    else File.Move(temp, Data);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                AssetDatabase.ImportAsset(Data, ImportAssetOptions.ForceSynchronousImport);
            }
            Debug.Log("Verified Nose_Game bindings: " + Data);
        }

        public static string Generate()
        {
            const string approved = "42426d40f48f55ce1d137ef77ecc5f5176ee94d209599a71b06918d92d55c2a9";
            using (var sha = SHA256.Create())
            using (var file = File.OpenRead(Model))
            {
                var actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!actual.Equals(approved, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unreviewed Nose.fbx. Verify the export before regenerating.");
            }
            var head = AssetDatabase.LoadAssetAtPath<GameObject>(Model).transform;
            var zones = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "Maps/Zones.png");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || zones == null ||
                zones.width != 2048 || zones.height != 2048)
                throw new InvalidDataException("Generation requires graphics and the 2048² Zones map");

            // Read the linear working mask without changing the texture importer.
            var previous = RenderTexture.active;
            var buffer = RenderTexture.GetTemporary(zones.width, zones.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var mask = new Texture2D(zones.width, zones.height, TextureFormat.RGBA32, false, true);
            try
            {
                Graphics.Blit(zones, buffer);
                RenderTexture.active = buffer;
                mask.ReadPixels(new Rect(0, 0, zones.width, zones.height), 0, 0, false);
                var anchors = Anchors;
                string json = FaceBinding.Generate(head, anchors, uv => mask.GetPixelBilinear(uv.x, uv.y).r >= .5f);
                FaceBinding.Load(head, anchors, json);
                return json;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(buffer);
                Object.DestroyImmediate(mask);
            }
        }
    }
}
