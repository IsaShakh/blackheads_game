using System;
using System.IO;
using Blackheads.Face;
using Blackheads.Face.Editor;
using Blackheads.Session;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Point = System.Numerics.Vector3;

namespace Blackheads.Gestures.Editor
{
    // Compiled with the existing Face editor assembly so the check runs the actual LoopRim.Fit.
    public static class NoseLayoutBaker
    {
        private const string Output = "Assets/Blackheads/Input/NoseLayout.json";
        private const int Seed = 20261220;
        private const float Spacing = .001f;

        [MenuItem("Blackheads/Rebuild dense nose layout")]
        public static void Rebuild()
        {
            string json = Generate() + "\n";
            if (File.Exists(Output) && File.ReadAllText(Output).Replace("\r\n", "\n") == json) return;
            File.WriteAllText(Output, json);
            AssetDatabase.ImportAsset(Output, ImportAssetOptions.ForceSynchronousImport);
        }

        public static string Generate(Predicate<Vector2> extraMask = null, int requested = 430, int maxAttempts = 100000)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(BindingGenerator.Model).transform;
            var face = FaceBinding.Load(model, BindingGenerator.Anchors, File.ReadAllText(BindingGenerator.Data));
            var mesh = model.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh;
            var probe = new GameObject("Nose layout probe") { hideFlags = HideFlags.HideAndDontSave };
            Texture2D mask = null;
            LoopRim rim = null;
            try
            {
                // The source PNG is linear data. Keep compression and GPU readbacks out of the bake.
                mask = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
                if (!mask.LoadImage(File.ReadAllBytes(BindingGenerator.Folder + "Maps/Zones.png")))
                    throw new InvalidDataException("Cannot read Zones.png.");

                var skin = probe.AddComponent<MeshCollider>();
                skin.sharedMesh = mesh;
                rim = new LoopRim(skin);
                var surface = new NoseLayout.Surface(mesh);
                var vertices = Array.ConvertAll(mesh.vertices, p => new Point(p.x, p.y, p.z));
                var sites = PoreLayout.Generate(vertices, mesh.triangles, Reachable, requested, Seed, Spacing, maxAttempts);
                var entries = new NoseLayout.Binding[sites.Count];
                for (int i = 0; i < entries.Length; i++) entries[i] = Bind(sites[i], i + 4);
                var table = new NoseLayout.Table
                {
                    unityMeshSha256 = face.MeshHash,
                    generatorSeed = Seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    entries = entries
                };
                return JsonUtility.ToJson(table, true);

                bool Reachable(PoreSite site)
                {
                    var target = surface.Resolve(Bind(site, 0));
                    var uv = target.UV;
                    return (extraMask == null || extraMask(uv)) && mask.GetPixelBilinear(uv.x, uv.y).r >= .5f &&
                        Visible(skin, target) && rim.Fit(target.Position, target.Normal);
                }
            }
            finally
            {
                if (rim != null) Object.DestroyImmediate(rim.Mesh);
                if (mask != null) Object.DestroyImmediate(mask);
                Object.DestroyImmediate(probe);
            }
        }

        private static NoseLayout.Binding Bind(PoreSite site, int id) => new()
        {
            id = id,
            triangle = site.TriangleIndex,
            weights = new Vector3(site.Barycentric.X, site.Barycentric.Y, site.Barycentric.Z)
        };

        // Require a witness from LoopView's initial portrait camera, with room for the finger offset.
        private static bool Visible(MeshCollider skin, NoseLayout.Target target)
        {
            const float width = .052f, distance = width / .4f;
            var rotation = Quaternion.Euler(-6.277f, 0, 0);
            var origin = new Vector3(0, .007f, -.011f) - rotation * Vector3.forward * distance;
            var delta = target.Position - origin;
            var local = Quaternion.Inverse(rotation) * delta;
            float span = width * local.z / distance;
            return Mathf.Abs(local.x) < .48f * span && Mathf.Abs(local.y) < .45f * span &&
                Vector3.Dot(delta, target.Normal) < 0 &&
                skin.Raycast(new Ray(origin, delta), out var hit, float.PositiveInfinity) &&
                hit.triangleIndex == target.Triangle && Vector3.Dot(hit.normal, target.Normal) >= .7f;
        }
    }
}
