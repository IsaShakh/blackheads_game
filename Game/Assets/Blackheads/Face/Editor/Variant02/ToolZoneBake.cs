using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Blackheads.Gestures;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    // ToolsV2 is independent of DiagnosticV1. The source digest covers the original
    // Blender weights and versions. K6 covers the ordered gates, adjacency and mip 0.
    public static class ToolZoneBake
    {
        const string Folder = Variant02Importer.Root + "Tools/";
        const string RestHash = "33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59";
        const string Stage4Source = "74a4392785471a3960f27b90fc8c0806729bb24e429bde4a3adb643a169a6689";
        const string Stage4Support = "343746bdd4dbf772dab61fa7981ff2bdb45d651f77d3720f04fad50d34637ead";
        const string Stage5Source = "e2cbe0b2a5aa077319b01a8943ca8a83b44cc18ea907475bd8c306c9408d5e05";
        const string Stage5Support = "aed0adee6eee6ebe503027ebe5863ae8bf2bc452c73c3698428daeefcdc49377";
        const string Stage6Source = "92630e33ea93e23b0f416918bcd634eda2a2736f50621dc6b2a52c25654541ce";
        const string Stage6Support = "152c36e3968e8361df3938754af84a49f2117aba3ba2fcd2842365d6b608ec9a";
        const string SourceHash = "fa7b1cb2dc2653b5a486135b9193c2d9fe9678374c70c83a47ce91ec19c038de";
        internal const string SupportHash = "a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6";
        static readonly string[] Ids = { "nose", "left-cheek", "right-cheek", "forehead", "glabella", "chin", "jaw" };

        public static void Stage4() => Build(4);
        public static void Stage5() => Build(5);
        public static void Stage6() => Build(6);
        public static void Stage7() => Build(7);

        public static void Build(int stage) => Bake(stage, Folder, true);

        // Only write Bindings and Support into an isolated copy of the source files.
        public static void Build(int stage, string folder)
        {
            Require(folder != null && folder.StartsWith("Assets/", StringComparison.Ordinal) &&
                folder.EndsWith("/", StringComparison.Ordinal) && !folder.Contains("..") &&
                !folder.Contains('\\') && AssetDatabase.IsValidFolder(folder.TrimEnd('/')) &&
                !string.Equals(Path.GetFullPath(folder), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase),
                "Expected a temporary folder under Assets/");
            Bake(stage, folder, false);
        }

        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        static void Bake(int stage, string folder, bool publish)
        {
            var (expectedSource, expectedSupport) = stage switch
            {
                4 => (Stage4Source, Stage4Support),
                5 => (Stage5Source, Stage5Support),
                6 => (Stage6Source, Stage6Support),
                7 => (SourceHash, SupportHash),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            var ids = Ids.Take(stage).ToArray();
            var model = FaceSetup.Load<GameObject>("Face02.fbx").transform;
            var head = model.Find("Face02");
            Vector3 scale = model.Find("ScaleB").position - model.Find("ScaleA").position;
            Require(model.localToWorldMatrix.isIdentity && head.localToWorldMatrix.isIdentity &&
                (scale - Vector3.right * .01f).magnitude < 1e-7f, "Face02 frame or scale");
            var mesh = head.GetComponent<MeshFilter>().sharedMesh;
            Require(mesh && mesh.isReadable && mesh.subMeshCount == 1 && mesh.vertexCount == 106137 &&
                mesh.GetIndexCount(0) == 3 * 208652 && new NoseLayout.Surface(mesh).Fingerprint() == RestHash,
                "Unexpected Face02 rest geometry, corner order or UV");

            var bytes = File.ReadAllBytes(folder + "Anchors.json");
            using var sha = SHA256.Create();
            string digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            Require(digest == expectedSource, $"Stale stage {stage} anchors or versions");
            var source = JsonUtility.FromJson<Variant02Check.Source>(Encoding.UTF8.GetString(bytes));
            var gates = File.ReadAllBytes(folder + "Eligibility.bytes");
            Require(gates.Length == 2 * 208652, "Expected two eligibility bytes per triangle");
            foreach (var p in source.anchors)
            {
                int owner = gates[p.triangle], reason = gates[gates.Length/2 + p.triangle];
                Require(p.available ? owner == Array.IndexOf(ids, p.zone) + 1 && reason == 0 :
                    owner == 0 && reason != 0, "Eligibility mismatch at " + p.name);
            }

            var go = new GameObject("Face02 tool bake") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var rest = go.AddComponent<MeshCollider>();
                rest.sharedMesh = mesh;
                Physics.SyncTransforms();
                // Variant02Check.Corners measured ACB on this exact fingerprint.
                var json = Variant02Check.Bind(source, mesh, rest, ids, new[] { 0, 2, 1 });
                var table = JsonUtility.FromJson<FaceSetup.Table>(json);
                var header = new SurfaceHeader(table.meshVersion, table.masksVersion, table.controlPointsVersion,
                    table.unityMeshSha256, table.generatorSeed, ids, table.zones.Select(z => z.maskIndex).ToArray());
                var planes = ids.Concat(new[] { "Zones", "Exclude" })
                    .Select(name => ReadPlane(folder + name + ".png")).ToArray();
                var support = SurfacePackage.Encode(header, gates, Twins(mesh), planes);
                var opened = SurfacePackage.TryOpen(mesh, header, support, gates, out var package);
                Require(opened.Valid, $"K6 {opened.Reason} at triangle {opened.Triangle}");
                Require(package.SupportHash == expectedSupport,
                    $"Stale stage {stage} gates, masks or support");
                for (int i = 3; i < stage; i++)
                {
                    var points = table.zones[i].controlPoints;
                    // The jaw has two disconnected islands. Never sweep across the mouth.
                    if (ids[i] == "jaw")
                    {
                        CheckSweeps(rest, package, points.Take(5).ToArray(), gates, "jaw L");
                        CheckSweeps(rest, package, points.Skip(5).ToArray(), gates, "jaw R");
                    }
                    else CheckSweeps(rest, package, points, gates, ids[i]);
                }

                Write(folder + "Bindings.json", Encoding.UTF8.GetBytes(json));
                Write(folder + "Support.bytes", support);
                if (publish) FaceSetup.MakeToolsProfile(rest);
                Debug.Log($"Face02 stage {stage}, {source.anchors.Length} controls, {support.Length} bytes, " +
                    $"masksVersion={table.masksVersion} controlPointsVersion={table.controlPointsVersion} " +
                    $"supportHash={package.SupportHash}");
            }
            finally { Object.DestroyImmediate(go); }
        }

        static void Write(string path, byte[] bytes)
        {
            if (!File.Exists(path) || !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)))
                File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }

        static CoveragePlane ReadPlane(string path)
        {
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                Require(image.LoadImage(File.ReadAllBytes(path)) && image.width == 4096 && image.height == 4096, path);
                var pixels = image.GetPixels32(0);
                var bits = new byte[pixels.Length/8];
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].r == 255) bits[i >> 3] |= (byte)(1 << (i & 7));
                    else if (pixels[i].r != 0) throw new InvalidDataException("Non-binary R in " + path);
                }
                return new CoveragePlane(image.width, image.height, bits);
            }
            finally { Object.DestroyImmediate(image); }
        }

        static int[] Twins(Mesh mesh)
        {
            // On this closed rest mesh a UV split duplicates the exact endpoint positions.
            var v = mesh.vertices;
            var indices = mesh.triangles;
            var edges = new Dictionary<(Vector3 from, Vector3 to), int>(indices.Length);
            for (int i = 0; i < indices.Length; i++)
            {
                int next = i % 3 == 2 ? i-2 : i+1;
                if (!edges.TryAdd((v[indices[i]], v[indices[next]]), i))
                    throw new InvalidDataException("Ambiguous edge " + i);
            }
            var twins = new int[indices.Length];
            foreach (var edge in edges)
                if (!edges.TryGetValue((edge.Key.to, edge.Key.from), out twins[edge.Value]))
                    throw new InvalidDataException("Open edge " + edge.Value);
            return twins;
        }

        static void CheckSweeps(MeshCollider rest, SurfacePackage package, NoseLayout.Binding[] controls,
            byte[] gates, string zone)
        {
            var geometry = new NoseLayout.Surface(rest.sharedMesh);
            var query = new SupportQuery(rest, package);
            var eye = new GameObject(zone + " probe") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = eye.AddComponent<Camera>();
                camera.enabled = false;
                camera.nearClipPlane = .001f;
                camera.aspect = 9f/16;
                var center = geometry.Resolve(controls[0]);
                eye.transform.SetPositionAndRotation(center.Position + center.Normal * .116f,
                    Quaternion.LookRotation(-center.Normal));
                var previous = Disk(center);
                foreach (var binding in controls)
                {
                    if (gates[binding.triangle] == 0) continue;
                    var point = geometry.Resolve(binding);
                    var path = new Footprint(new Anchor(point.Triangle, point.Weights),
                        Disk(point), float.MaxValue, previous);
                    var result = query.Check(path, camera);
                    Require(result.Valid, $"{zone} sweep {point.Id}: {result.Reason} at {result.Triangle}");
                }
            }
            finally { Object.DestroyImmediate(eye); }
        }

        static Vector3[][] Disk(NoseLayout.Target center)
        {
            // This checks the tissue footprint. It does not certify a vacuum seal.
            var rim = new Vector3[96];
            float radius = TissueInput.NoseRadiusM / Mathf.Cos(Mathf.PI / rim.Length);
            var x = Vector3.Cross(center.Normal, Vector3.up).normalized;
            var y = Vector3.Cross(center.Normal, x);
            for (int i = 0; i < rim.Length; i++)
            {
                float angle = 2 * Mathf.PI * i / rim.Length;
                rim[i] = center.Position + radius * (x * Mathf.Cos(angle) + y * Mathf.Sin(angle));
            }
            return new[] { rim };
        }
    }
}
