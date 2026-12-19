using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Blackheads.Face
{
    // One immutable snapshot of the imported rest surface, in head-local metres.
    // The session owns pressure, extraction and score.
    public sealed class FaceBinding
    {
        const float PositionTolerance = .00001f;
        const float MinNormalDot = .7f;
        static readonly string[] ControlNames = { "Bridge", "Tip", "Wing" };

        [Serializable]
        public struct Anchor
        {
            public int id;
            public string name;
            public Vector3 position, normal;
            public Vector2 uv;
        }

        [Serializable]
        struct Source
        {
            public string mesh, meshVersion, units, space, right, up, outward;
            public Anchor[] anchors;
        }

        [Serializable]
        struct Entry
        {
            public int id, triangle;
            public Vector3 weights;
        }

        [Serializable]
        struct Table
        {
            public string meshVersion, unityMeshSha256;
            public Entry[] entries;
        }

        public readonly struct Target
        {
            public readonly int Id, Triangle;
            public readonly Vector3 Weights, Position, Normal;
            public readonly Vector2 UV;
            public readonly Transform Plug;

            internal Target(int id, int triangle, Vector3 weights, Vector3 position,
                Vector3 normal, Vector2 uv, Transform plug)
            {
                Id = id;
                Triangle = triangle;
                Weights = weights;
                Position = position;
                Normal = normal;
                UV = uv;
                Plug = plug;
            }
        }

        readonly Dictionary<int, Target> targets = new();
        readonly MeshFilter skin;
        readonly Mesh rest;
        public int Count => targets.Count;
        internal string MeshHash { get; private set; }
        public bool TryGetTarget(int poreId, out Target target) => targets.TryGetValue(poreId, out target);

        public static FaceBinding Load(Transform head, string anchorsJson, string bindingsJson)
        {
            var source = Parse(anchorsJson);
            var data = JsonUtility.FromJson<Table>(bindingsJson);
            Require(data.meshVersion == source.meshVersion, "meshVersion changed. Recheck the export and regenerate bindings.");
            var surface = new Surface(head);
            Require(data.unityMeshSha256 == surface.Fingerprint(), "Unity mesh changed. Recheck the import and regenerate bindings.");
            return new FaceBinding(head, source, surface, data.entries) { MeshHash = data.unityMeshSha256 };
        }

        FaceBinding(Transform head, Source source, Surface surface, Entry[] entries)
        {
            skin = surface.Filter;
            rest = skin.sharedMesh;
            Require(entries != null && entries.Length == source.anchors.Length, "Incomplete face bindings");
            foreach (var e in entries)
            {
                Require(e.id > 0 && e.id <= entries.Length && !targets.ContainsKey(e.id), "Invalid or duplicate ID");
                var a = source.anchors[e.id - 1];
                var marker = Child(head, a.name);
                var plug = Child(head, "Plug_" + a.name);
                var p = surface.Resolve(e, plug);
                Require(Vector3.Distance(marker.localPosition, a.position) < PositionTolerance &&
                        Vector3.Distance(p.Position, a.position) < PositionTolerance, a.name + " position mismatch");
                Require(Mathf.Abs(a.normal.magnitude - 1) < .00001f &&
                        Vector3.Dot(p.Normal, a.normal) > .9999f, a.name + " normal mismatch");
                Require(Vector2.Distance(p.UV, a.uv) * 2048 < .05f, a.name + " UV mismatch");
                var filter = plug.GetComponent<MeshFilter>();
                Require(filter != null && filter.sharedMesh != null && filter.sharedMesh.name == plug.name &&
                        filter.sharedMesh.bounds.Contains(plug.InverseTransformPoint(head.TransformPoint(p.Position))),
                    "Mismatched " + plug.name);
                targets.Add(e.id, p);
            }
        }

        // World ray against the caller's non-convex collider only. A second ray to
        // the candidate prevents a nearby but occluded patch from winning.
        public int Pick(MeshCollider collider, Ray ray, float radiusMeters)
        {
            if (collider == null || skin == null || collider.transform != skin.transform || collider.convex ||
                collider.sharedMesh != rest || skin.sharedMesh != rest || !float.IsFinite(radiusMeters) || radiusMeters <= 0 ||
                !collider.Raycast(ray, out var hit, float.PositiveInfinity)) return 0;

            Transform t = skin.transform;
            var point = t.InverseTransformPoint(hit.point);
            var normal = t.localToWorldMatrix.transpose.MultiplyVector(hit.normal).normalized;
            int id = 0;
            float best = radiusMeters * radiusMeters;
            foreach (var p in targets.Values)
            {
                var delta = p.Position - point;
                float distance = delta.sqrMagnitude;
                if (distance > best || (distance == best && id != 0 && p.Id >= id) ||
                    Vector3.Dot(normal, p.Normal) < MinNormalDot) continue;
                var toTarget = t.TransformPoint(p.Position) - ray.origin;
                if (Vector3.Dot(t.InverseTransformVector(toTarget), p.Normal) >= 0 ||
                    !collider.Raycast(new Ray(ray.origin, toTarget), out var visible, float.PositiveInfinity) ||
                    visible.triangleIndex != p.Triangle) continue;
                best = distance;
                id = p.Id;
            }
            return id;
        }

        static Source Parse(string json)
        {
            var s = JsonUtility.FromJson<Source>(json);
            Require(s.mesh == "Nose_Game" && s.meshVersion?.Length == 64 && s.units == "m" &&
                    s.space == "head-local" && s.right == "+X" && s.up == "+Y" && s.outward == "-Z",
                "Invalid meshVersion or coordinate system in Anchors.json");
            Require(s.anchors?.Length == ControlNames.Length, "Missing control anchors");
            Array.Sort(s.anchors, (a, b) => a.id.CompareTo(b.id));
            for (int i = 0; i < s.anchors.Length; i++)
                Require(s.anchors[i].id == i + 1 && s.anchors[i].name == ControlNames[i], "Invalid anchor ID or name");
            return s;
        }

        static Transform Child(Transform head, string name)
        {
            Transform found = null;
            foreach (Transform child in head)
            {
                if (child.name != name) continue;
                Require(found == null, "Duplicate " + name);
                found = child;
            }
            Require(found != null, "Missing " + name);
            return found;
        }

        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

#if UNITY_EDITOR
        // Explicit editor operation, never an import callback or a runtime fallback.
        public static string Generate(Transform head, string anchorsJson, Func<Vector2, bool> allowed)
        {
            var source = Parse(anchorsJson);
            const string approved = "6a0678248be75dccf6f2476a7f2beb5336d1eb1083116bab636e120fe4002bda";
            Require(source.meshVersion == approved, "Unreviewed meshVersion. Verify the source before regenerating.");
            var surface = new Surface(head);
            var entries = Array.ConvertAll(source.anchors, surface.FirstHit);
            var face = new FaceBinding(head, source, surface, entries);
            foreach (var p in face.targets.Values)
                Require(allowed(p.UV), p.Plug.name + " outside Zones.R");
            var data = new Table { meshVersion = source.meshVersion, unityMeshSha256 = surface.Fingerprint(), entries = entries };
            return JsonUtility.ToJson(data, true) + "\n";
        }
#endif

        // Buffers live only during generation or validation, never per gesture.
        sealed class Surface
        {
            public readonly MeshFilter Filter;
            readonly Vector3[] v, n;
            readonly Vector2[] uv;
            readonly int[] indices;

            public Surface(Transform head)
            {
                var node = Child(head, "Nose_Game");
                Filter = node.GetComponent<MeshFilter>();
                var mesh = Filter != null ? Filter.sharedMesh : null;
                Require(mesh != null && mesh.name == node.name && mesh.isReadable &&
                        mesh.subMeshCount == 1 && mesh.GetTopology(0) == MeshTopology.Triangles &&
                        Matrix4x4.TRS(node.localPosition, node.localRotation, node.localScale).isIdentity,
                    "Expected readable Unity Nose_Game triangles in head-local metres");
                v = mesh.vertices;
                n = mesh.normals;
                uv = mesh.uv;
                indices = mesh.triangles;
                Require(n.Length == v.Length && uv.Length == v.Length, "Missing Unity normals or UV");
            }

            public string Fingerprint()
            {
                // BinaryWriter writes little-endian float32/int32, independent of locale.
                using var buffer = new MemoryStream(8 + v.Length * 32 + indices.Length * 4);
                using var writer = new BinaryWriter(buffer);
                writer.Write(v.Length);
                writer.Write(indices.Length);
                for (int i = 0; i < v.Length; i++)
                {
                    writer.Write(v[i].x); writer.Write(v[i].y); writer.Write(v[i].z);
                    writer.Write(n[i].x); writer.Write(n[i].y); writer.Write(n[i].z);
                    writer.Write(uv[i].x); writer.Write(uv[i].y);
                }
                foreach (var index in indices) writer.Write(index);
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(buffer.GetBuffer(), 0, (int)buffer.Length))
                    .Replace("-", "").ToLowerInvariant();
            }

            public Target Resolve(Entry e, Transform plug)
            {
                var w = e.weights;
                Require(e.triangle >= 0 && e.triangle < indices.Length / 3 &&
                        w.x >= 0 && w.y >= 0 && w.z >= 0 && Mathf.Abs(w.x + w.y + w.z - 1) < 1e-6f,
                    "Invalid triangle or barycentric weights");
                int offset = 3 * e.triangle;
                int a = indices[offset], b = indices[offset + 1], c = indices[offset + 2];
                var position = v[a] * w.x + v[b] * w.y + v[c] * w.z;
                var normal = (n[a] * w.x + n[b] * w.y + n[c] * w.z).normalized;
                var texel = uv[a] * w.x + uv[b] * w.y + uv[c] * w.z;
                var face = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                Require(face.z < 0 && normal.z < 0 && Vector3.Dot(face, normal) > 0, "Back-facing triangle");
                return new Target(e.id, e.triangle, w, position, normal, texel, plug);
            }

#if UNITY_EDITOR
            // Match Blender's frontal +Z projection. Test both windings for
            // occlusion, then reject a back face instead of searching behind it.
            public Entry FirstHit(Anchor anchor)
            {
                float depth = float.PositiveInfinity;
                var entry = new Entry { id = anchor.id, triangle = -1 };
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = v[indices[i]];
                    var ab = v[indices[i + 1]] - a;
                    var ac = v[indices[i + 2]] - a;
                    var ap = anchor.position - a;
                    float area = Vector3.Cross(ab, ac).z;
                    if (area == 0) continue;
                    float s = Vector3.Cross(ap, ac).z / area;
                    float t = Vector3.Cross(ab, ap).z / area;
                    if (s < 0 || t < 0 || 1 - s - t < 0) continue;
                    float z = a.z + ab.z * s + ac.z * t;
                    if (z >= depth) continue;
                    depth = z;
                    entry.triangle = i / 3;
                    entry.weights = new Vector3(1 - s - t, s, t);
                }
                Require(entry.triangle >= 0, "Missed " + anchor.name);
                return entry;
            }
#endif
        }
    }
}
