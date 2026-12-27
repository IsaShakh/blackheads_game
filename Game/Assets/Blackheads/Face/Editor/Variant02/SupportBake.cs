using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Blackheads.Gestures;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    // Face02 only. K6 consumes the same Unity triangle order and the original v1 anchors.
    public static class SupportBake
    {
        const string Root = Variant02Importer.Root;
        const string RestHash = "33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59";
        const string MeshVersion = "8de2da184772b3a921a091d6d95c81d33c7100aefde929a40ed146b45880b6e3";
        const string MasksVersion = "81173448e0eeadcfb22553f930bf8e3379d60ecf46621c78e39d2f25c6ed44d2";
        const string ControlVersion = "d2ea9152bfb868bbdadf6a36fb9874f79b71c302a13c4da57da166a3467318be";
        // masksVersion in Blender includes the pre-import UV array, not available in a player.
        const string GateHash = "0980430099b650c4e931b982f024e9da118882c2ce0c035b3ee4c7e0eb9c8e88";
        static readonly string[] Zones = { "nose", "left-cheek", "right-cheek" };
        // Diagnostic IDs which deliberately share a location with a named landmark.
        static readonly Dictionary<int, int> LandmarkForTarget = new()
        {
            [4] = 2, [5] = 1, [9] = 21, [10] = 22, [11] = 8, [12] = 9, [13] = 11,
            [14] = 10, [19] = 23, [20] = 24, [21] = 17, [22] = 18, [23] = 20, [24] = 19
        };

#pragma warning disable CS0649
        [Serializable] sealed class Anchor
        {
            public int id, triangle;
            public string zone;
            public Vector3 position, normal;
            public Vector2 uv;
        }

        [Serializable] sealed class Source
        {
            public string meshVersion, masksVersion, controlPointsVersion, units, axes;
            public Anchor[] anchors;
        }
#pragma warning restore CS0649

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidDataException(error);
        }

        static byte[] Hash(byte[] bytes, int count)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes, 0, count);
        }

        static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();

        sealed class Plane
        {
            public readonly int Width, Height;
            public readonly byte[] Bits;

            public Plane(string path)
            {
                var image = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    Require(image.LoadImage(File.ReadAllBytes(path)), path);
                    Width = image.width;
                    Height = image.height;
                    var pixels = image.GetPixels32(0);
                    Bits = new byte[(pixels.Length + 7) / 8];
                    for (int i = 0; i < pixels.Length; i++)
                        if (pixels[i].r >= 128) Bits[i >> 3] |= (byte)(1 << (i & 7));
                }
                finally { Object.DestroyImmediate(image); }
            }

            public bool At(Vector2 uv)
            {
                Require(uv.x >= 0 && uv.x < 1 && uv.y >= 0 && uv.y < 1, "UV outside mip 0");
                int i = Mathf.FloorToInt(uv.y * Height) * Width + Mathf.FloorToInt(uv.x * Width);
                return (Bits[i >> 3] & (1 << (i & 7))) != 0;
            }
        }

        static void CheckTable(FaceSetup.Table table, Source source, string fingerprint)
        {
            Require(table.schemaVersion == 1 && table.unityMeshSha256 == fingerprint &&
                table.meshVersion == source.meshVersion && table.masksVersion == source.masksVersion &&
                table.controlPointsVersion == source.controlPointsVersion && table.generatorSeed == "",
                "Incompatible Face02 bindings or versions");
            Require(table.zones?.Length == Zones.Length, "Expected three Face02 zones");
            for (int i = 0; i < Zones.Length; i++)
            {
                var zone = table.zones[i];
                Require(zone != null && zone.id == Zones[i] && zone.maskIndex == i &&
                    zone.controlPoints?.Length > 0 && zone.targets != null, "Invalid zone " + i);
            }
        }

        static void CheckBindings(NoseLayout.Surface rest, Source source, FaceSetup.Table bindings,
            FaceSetup.Table diagnostic, byte[] gates, Plane[] maps)
        {
            var controls = new Dictionary<int, NoseLayout.Target>();
            var targets = new HashSet<int>();
            var centers = new HashSet<Vector3>();
            for (int i = 0; i < Zones.Length; i++)
            {
                var zone = bindings.zones[i];
                var copy = diagnostic.zones[i];
                Require(zone.targets.Length == 0 && zone.controlPoints.SequenceEqual(copy.controlPoints),
                    "Changed v1 control points in " + zone.id);
                foreach (var binding in zone.controlPoints)
                {
                    var point = rest.Resolve(binding);
                    var anchor = Array.Find(source.anchors, a => a.id == point.Id);
                    // Source weights are in Blender order. Compare resolved geometry, never swap Unity weights.
                    Require(point.Id > 0 && controls.TryAdd(point.Id, point) && anchor != null && anchor.zone == zone.id &&
                        anchor.triangle == point.Triangle && Vector3.Distance(anchor.position, point.Position) < 1e-6f &&
                        Vector3.Dot(anchor.normal, point.Normal) > .9999f && Vector2.Distance(anchor.uv, point.UV) < 1e-5f,
                        "Invalid control " + point.Id);
                }
                foreach (var binding in copy.targets)
                {
                    var point = rest.Resolve(binding);
                    int face = point.Triangle;
                    Require(point.Id >= 4 && point.Id <= 25 && targets.Add(point.Id) && centers.Add(point.Position) &&
                        gates[face] == i + 1 && gates[gates.Length / 2 + face] == 0 &&
                        maps[i].At(point.UV) && maps[Zones.Length].At(point.UV) && !maps[Zones.Length + 1].At(point.UV) &&
                        !maps[(i + 1) % 3].At(point.UV) && !maps[(i + 2) % 3].At(point.UV),
                        $"Invalid target {point.Id} on triangle {face}");
                    if (LandmarkForTarget.TryGetValue(point.Id, out int id))
                        Require(controls.TryGetValue(id, out var control) && control.Triangle == face &&
                            Vector3.Distance(control.Position, point.Position) < 1e-6f,
                            $"Target {point.Id} moved away from control {id}");
                }
            }
            Require(controls.Count == 24 && targets.Count == 22, "Incomplete Face02 controls or targets");
        }

        static int[] Twins(Mesh mesh)
        {
            var positions = mesh.vertices;
            var ids = new int[positions.Length];
            var unique = new Dictionary<Vector3, int>();
            for (int i = 0; i < positions.Length; i++)
            {
                // Exact rest coordinates on this fingerprinted, closed mesh. No distance tolerance.
                if (!unique.TryGetValue(positions[i], out int id))
                    unique.Add(positions[i], id = unique.Count);
                ids[i] = id;
            }

            var indices = mesh.triangles;
            var edges = new Dictionary<(int from, int to), int>(indices.Length);
            for (int i = 0; i < indices.Length; i++)
            {
                int a = ids[indices[i]], b = ids[indices[i % 3 == 2 ? i - 2 : i + 1]];
                if (a == b || !edges.TryAdd((a, b), i)) throw new InvalidDataException("Ambiguous edge " + i);
            }
            var result = new int[indices.Length];
            foreach (var edge in edges)
                if (!edges.TryGetValue((edge.Key.to, edge.Key.from), out result[edge.Value]))
                    throw new InvalidDataException("Open edge " + edge.Value);
            return result;
        }

        public static byte[] Build(Mesh rest, string folder)
        {
            Require(rest && rest.isReadable && rest.subMeshCount == 1 && rest.GetTopology(0) == MeshTopology.Triangles,
                "Expected the readable Face02 rest mesh");
            var surface = new NoseLayout.Surface(rest);
            string fingerprint = surface.Fingerprint();
            Require(fingerprint == RestHash, "Wrong Face02 fingerprint");
            T Read<T>(string file) => JsonUtility.FromJson<T>(File.ReadAllText(Path.Combine(folder, file)));
            var source = Read<Source>("Anchors.json");
            var bindings = Read<FaceSetup.Table>("Bindings.json");
            var diagnostic = Read<FaceSetup.Table>("Diagnostic.json");
            Require(source.units == "m" && source.axes == "Unity local XYZ" && source.anchors?.Length == 24 &&
                source.meshVersion == MeshVersion && source.masksVersion == MasksVersion &&
                source.controlPointsVersion == ControlVersion, "Invalid Face02 anchor source");
            CheckTable(bindings, source, fingerprint);
            CheckTable(diagnostic, source, fingerprint);

            int n = (int)rest.GetIndexCount(0) / 3;
            byte[] gates = File.ReadAllBytes(Path.Combine(folder, "Eligibility.bytes"));
            Require(gates.Length == 2 * n, "Eligibility must contain owner and reason");
            for (int i = 0; i < n; i++)
            {
                int owner = gates[i], reason = gates[n + i];
                if (owner > Zones.Length || reason > 3 || (owner == 0) != (reason != 0))
                    throw new InvalidDataException($"Triangle {i}: owner={owner}, reason={reason}");
            }
            Require(Hex(Hash(gates, gates.Length)) == GateHash, "Eligibility changed since Face02 export");
            var maps = Zones.Concat(new[] { "Zones", "Exclude" })
                .Select(id => new Plane(Path.Combine(folder, id + ".png"))).ToArray();
            CheckBindings(surface, source, bindings, diagnostic, gates, maps);

            // Mirrors K6 SurfacePackage.Encode, without a build dependency on the parallel branch.
            // Int32 counts precede gates, twins and planes. BinaryWriter UTF-8 strings.
            // Slot 3*f+k starts at corner k, ends at (k+1)%3. Twin / 3 is the adjacent face.
            // Planes are bottom-up, row-major, LSB first, no row padding. Exclude bit 1 vetoes.
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(2);
            writer.Write(source.meshVersion);
            writer.Write(source.masksVersion);
            writer.Write(source.controlPointsVersion);
            writer.Write(fingerprint);
            writer.Write(bindings.generatorSeed);
            writer.Write(Zones.Length);
            foreach (var zone in bindings.zones)
            {
                writer.Write(zone.id);
                writer.Write(zone.maskIndex);
            }
            writer.Write(gates.Length);
            writer.Write(gates);
            int[] twins = Twins(rest);
            writer.Write(twins.Length);
            foreach (int twin in twins) writer.Write(twin);
            writer.Write(maps.Length);
            foreach (var map in maps)
            {
                writer.Write(map.Width);
                writer.Write(map.Height);
                writer.Write(map.Bits.Length);
                writer.Write(map.Bits);
            }
            byte[] supportHash = Hash(stream.GetBuffer(), (int)stream.Length);
            writer.Write(supportHash);
            return stream.ToArray();
        }

        public static void Release()
        {
            var root = FaceSetup.Load<GameObject>("Face02.fbx").transform;
            var head = root.Find("Face02");
            Vector3 scale = root.Find("ScaleB").position - root.Find("ScaleA").position;
            Require(root.localToWorldMatrix.isIdentity && head.localToWorldMatrix.isIdentity &&
                (scale - Vector3.right * .01f).magnitude < 1e-7f, "Face02 frame or scale");
            byte[] bytes = Build(head.GetComponent<MeshFilter>().sharedMesh, Root);
            File.WriteAllBytes(Root + "Support.bytes", bytes);
            AssetDatabase.ImportAsset(Root + "Support.bytes", ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"Face02 support: {bytes.Length} bytes, supportHash={Hex(bytes[^32..])}");
        }
    }
}
