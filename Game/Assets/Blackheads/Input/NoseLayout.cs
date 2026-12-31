using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // One dense set replaces the three control pores. Positions are in head-local metres.
    public sealed class NoseLayout
    {
        [Serializable]
        public struct Binding
        {
            public int id, triangle;
            public Vector3 weights;
        }

        [Serializable]
        public class Table
        {
            public string unityMeshSha256;
            // Missing on older or hand-authored layouts. Zero is a valid seed.
            public string generatorSeed;
            public Binding[] entries;
        }

        public readonly struct Target
        {
            public readonly int Id, Triangle;
            public readonly Vector3 Weights, Position, Normal;
            public readonly Vector2 UV;

            internal Target(Binding binding, Vector3 position, Vector3 normal, Vector2 uv)
            {
                Id = binding.id;
                Triangle = binding.triangle;
                Weights = binding.weights;
                Position = position;
                Normal = normal;
                UV = uv;
            }
        }

        // The baker and the player must interpolate the very same UV and smooth normal.
        public sealed class Surface
        {
            private readonly Vector3[] vertices, normals;
            private readonly Vector2[] uv;
            private readonly int[] indices;
            internal int FaceCount => indices.Length / 3;
            internal Vector3 Vertex(int corner) => vertices[indices[corner]];
            internal Vector2 Texel(int corner) => uv[indices[corner]];
            internal Vector3 Normal(int corner) => normals[indices[corner]];

            internal static bool ValidWeights(Vector3 w) => w.x >= 0 && w.y >= 0 && w.z >= 0 &&
                Math.Abs((double)w.x + w.y + w.z - 1) < 1e-6;

            public Surface(Mesh mesh)
            {
                vertices = mesh.vertices;
                normals = mesh.normals;
                uv = mesh.uv;
                indices = mesh.triangles;
            }

            public string Fingerprint()
            {
                if (vertices.Length == 0 || normals.Length != vertices.Length || uv.Length != vertices.Length ||
                    indices.Length == 0)
                    throw new InvalidDataException("Expected mesh vertices, normals, UV and triangles.");

                // Same little-endian layout as the imported nose in FaceBinding.
                using var bytes = new MemoryStream(8 + vertices.Length * 32 + indices.Length * 4);
                using var writer = new BinaryWriter(bytes);
                writer.Write(vertices.Length);
                writer.Write(indices.Length);
                for (int i = 0; i < vertices.Length; i++)
                {
                    writer.Write(vertices[i].x);
                    writer.Write(vertices[i].y);
                    writer.Write(vertices[i].z);
                    writer.Write(normals[i].x);
                    writer.Write(normals[i].y);
                    writer.Write(normals[i].z);
                    writer.Write(uv[i].x);
                    writer.Write(uv[i].y);
                }
                foreach (int index in indices) writer.Write(index);
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes.GetBuffer(), 0, (int)bytes.Length))
                    .Replace("-", "").ToLowerInvariant();
            }

            public Target Resolve(Binding binding)
            {
                var w = binding.weights;
                if (binding.triangle < 0 || binding.triangle >= indices.Length / 3 ||
                    !ValidWeights(w))
                    throw new InvalidDataException("Invalid dense pore binding.");
                int k = 3 * binding.triangle;
                int a = indices[k], b = indices[k + 1], c = indices[k + 2];
                return new Target(binding,
                    vertices[a] * w.x + vertices[b] * w.y + vertices[c] * w.z,
                    (normals[a] * w.x + normals[b] * w.y + normals[c] * w.z).normalized,
                    uv[a] * w.x + uv[b] * w.y + uv[c] * w.z);
            }
        }

        private const float MinNormalDot = .7f;
        private readonly Mesh rest;
        internal Mesh RestMesh => rest;
        public SurfacePackage Support { get; }
        private readonly int? seed;
        private readonly SessionTarget[] definitions;
        internal bool HasDefinitions => definitions != null;
        private readonly Target[] targets;
        internal readonly float[] SiteRadiiM;
        public int Count => targets.Length;
        public Target this[int index] => targets[index];

        // Supply FaceBinding.MeshHash after validation of the same rest mesh by FaceBinding.Load.
        public static NoseLayout Load(Mesh mesh, string meshHash, string json)
        {
            var table = JsonUtility.FromJson<Table>(json);
            if (table?.entries == null || string.IsNullOrEmpty(meshHash) || table.unityMeshSha256 != meshHash)
                throw new InvalidDataException("Missing or stale nose layout. Rebuild after checking Nose_Game.");
            return new NoseLayout(mesh, new Surface(mesh), table.entries, table.generatorSeed);
        }

        internal NoseLayout(Mesh mesh, Surface surface, Binding[] entries, string generatorSeed,
            SurfacePackage support = null, SessionTarget[] definitions = null, float[] siteRadiiM = null)
        {
            rest = mesh;
            Support = support;
            this.definitions = definitions;
            SiteRadiiM = siteRadiiM;
            if (int.TryParse(generatorSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                seed = value;
            targets = new Target[entries.Length];
            var ids = new HashSet<int>();
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.id <= (definitions == null ? 3 : 0) || !ids.Add(entry.id))
                    throw new InvalidDataException("Reserved or duplicate dense pore ID.");
                targets[i] = surface.Resolve(entry);
            }
        }

        internal NoseLayout WithPlacements(Placement[] active, SessionTarget[] approved, int? layoutSeed = null) =>
            new NoseLayout(rest, Support.Geometry, Array.ConvertAll(active, site => site.Binding),
                (layoutSeed ?? seed)?.ToString(CultureInfo.InvariantCulture), Support, approved, Array.ConvertAll(active, site => site.RadiusM));

        // Same rules as FaceBinding.Pick. The caller supplies the rest collider and a world ray.
        public bool TryPick(MeshCollider collider, Ray ray, float radiusMeters, out Target target)
        {
            target = default;
            if (Count == 0 || !collider || collider.convex || !rest || collider.sharedMesh != rest ||
                !float.IsFinite(radiusMeters) || radiusMeters <= 0 ||
                !collider.Raycast(ray, out var hit, float.PositiveInfinity)) return false;

            var t = collider.transform;
            var point = t.InverseTransformPoint(hit.point);
            var normal = t.localToWorldMatrix.transpose.MultiplyVector(hit.normal).normalized;
            float best = radiusMeters * radiusMeters;
            for (int i = 0; i < targets.Length; i++)
            {
                ref readonly var candidate = ref targets[i];
                float distance = (candidate.Position - point).sqrMagnitude;
                if (distance > best || (distance == best && target.Id != 0 && candidate.Id >= target.Id) ||
                    Vector3.Dot(normal, candidate.Normal) < MinNormalDot) continue;

                // A closer patch behind a fold must not shrink the search radius.
                var toCenter = t.TransformPoint(candidate.Position) - ray.origin;
                if (Vector3.Dot(t.InverseTransformVector(toCenter), candidate.Normal) >= 0 ||
                    !collider.Raycast(new Ray(ray.origin, toCenter), out var visible, float.PositiveInfinity))
                    continue;
                if (visible.triangleIndex != candidate.Triangle)
                {
                    // At a shared edge the collider can report either triangle at the same point.
                    // A hit in front of the target still occludes it.
                    var weights = candidate.Weights;
                    const float edgeTolerance = .000001f;
                    if ((weights.x > 0 && weights.y > 0 && weights.z > 0) ||
                        (t.InverseTransformPoint(visible.point) - candidate.Position).sqrMagnitude >
                        edgeTolerance * edgeTolerance) continue;
                }
                best = distance;
                target = candidate;
            }
            return target.Id != 0;
        }

        // ToolsV2: candidates must have a live, compatible part and a connected visible path.
        // DiagnosticV1 keeps the original TryPick behaviour and control radii.
        internal bool PickLoop(in Target hit, PartKey? held, LoopSession session, SupportQuery query,
            Camera camera, out Target selected, out PartKey key, out float distance)
        {
            selected = default;
            key = default;
            distance = float.PositiveInfinity;
            var current = session.Current;
            foreach (var target in targets)
            {
                bool captured = held?.Id == target.Id && held.Value.Run == current.Run;
                float radius = captured ? LoopContact.HoldRadiusM : LoopContact.EntryRadiusM;
                if ((target.Position - hit.Position).sqrMagnitude > radius * radius ||
                    Vector3.Dot(target.Normal, hit.Normal) < MinNormalDot) continue;
                var shape = session.ShapeFor(target.Id);
                var role = SkinRules.Get(ToolCode.Loop, shape.Kind);
                if (role is not (Role.Direct or Role.Conditional)) continue;
                foreach (var part in current.Parts)
                {
                    if (part.Key.Id != target.Id) continue;
                    if (!SkinRules.Allows(role, new EligibilityState {
                        Kind = part.Kind, Tool = ToolCode.Loop, Active = true, Supported = true,
                        Owner = part.Owner, Linked = part.Linked, Path = part.Path,
                        AccessB = part.AccessB, CanRelease = shape.CanRelease
                    })) break;
                    if (!query.TryDistance(hit, target, camera, out float d) || d > radius) break;
                    // Sub-ten-nanometre differences are below K6's clipping tolerance.
                    const float tolerance = 1e-8f;
                    if (!captured && (d > distance + tolerance ||
                        Mathf.Abs(d - distance) <= tolerance && target.Id >= selected.Id)) break;
                    selected = target;
                    key = part.Key;
                    distance = d;
                    if (captured) return true;
                    break;
                }
            }
            return selected.Id != 0;
        }

        public bool TryCreateSession(out LoopSession session)
        {
            if (definitions != null)
            {
                session = LoopSession.CreateTools(definitions, seed);
                return true;
            }
            session = null;
            if (Count == 0) return false;
            var others = new LoopState[Count - 1];
            for (int i = 1; i < Count; i++) others[i - 1] = new LoopState(targets[i].Id);
            session = new LoopSession(new LoopState(targets[0].Id), others, seed);
            return true;
        }
    }
}
