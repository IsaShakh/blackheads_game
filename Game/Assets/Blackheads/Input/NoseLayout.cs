using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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

            public Surface(Mesh mesh)
            {
                vertices = mesh.vertices;
                normals = mesh.normals;
                uv = mesh.uv;
                indices = mesh.triangles;
            }

            public Target Resolve(Binding binding)
            {
                var w = binding.weights;
                if (binding.triangle < 0 || binding.triangle >= indices.Length / 3 ||
                    !(w.x >= 0 && w.y >= 0 && w.z >= 0 && Mathf.Abs(w.x + w.y + w.z - 1) < 1e-6f))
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
        private readonly int? seed;
        private readonly Target[] targets;
        public int Count => targets.Length;
        public Target this[int index] => targets[index];

        // Supply FaceBinding.MeshHash after validation of the same rest mesh by FaceBinding.Load.
        public static NoseLayout Load(Mesh mesh, string meshHash, string json)
        {
            var table = JsonUtility.FromJson<Table>(json);
            if (table?.entries == null || string.IsNullOrEmpty(meshHash) || table.unityMeshSha256 != meshHash)
                throw new InvalidDataException("Missing or stale nose layout. Rebuild after checking Nose_Game.");
            return new NoseLayout(mesh, table.entries, table.generatorSeed);
        }

        private NoseLayout(Mesh mesh, Binding[] entries, string generatorSeed)
        {
            rest = mesh;
            if (int.TryParse(generatorSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                seed = value;
            var surface = new Surface(mesh);
            targets = new Target[entries.Length];
            var ids = new HashSet<int>();
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.id <= 3 || !ids.Add(entry.id))
                    throw new InvalidDataException("Reserved or duplicate dense pore ID.");
                targets[i] = surface.Resolve(entry);
            }
        }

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
                    !collider.Raycast(new Ray(ray.origin, toCenter), out var visible, float.PositiveInfinity) ||
                    visible.triangleIndex != candidate.Triangle) continue;
                best = distance;
                target = candidate;
            }
            return target.Id != 0;
        }

        public bool TryCreateSession(out LoopSession session)
        {
            session = null;
            if (Count == 0) return false;
            var others = new LoopState[Count - 1];
            for (int i = 1; i < Count; i++) others[i - 1] = new LoopState(targets[i].Id);
            session = new LoopSession(new LoopState(targets[0].Id), others, seed);
            return true;
        }
    }
}
