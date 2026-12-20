using System;
using System.Collections.Generic;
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

        private readonly Target[] targets;
        public int Count => targets.Length;
        public Target this[int index] => targets[index];

        // Supply FaceBinding.MeshHash after validation of the same rest mesh by FaceBinding.Load.
        public static NoseLayout Load(Mesh mesh, string meshHash, string json)
        {
            var table = JsonUtility.FromJson<Table>(json);
            if (table?.entries == null || string.IsNullOrEmpty(meshHash) || table.unityMeshSha256 != meshHash)
                throw new InvalidDataException("Missing or stale nose layout. Rebuild after checking Nose_Game.");
            return new NoseLayout(new Surface(mesh), table.entries);
        }

        private NoseLayout(Surface surface, Binding[] entries)
        {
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

        public bool TryCreateSession(out LoopSession session)
        {
            session = null;
            if (Count == 0) return false;
            var others = new LoopState[Count - 1];
            for (int i = 1; i < Count; i++) others[i - 1] = new LoopState(targets[i].Id);
            session = new LoopSession(new LoopState(targets[0].Id), others);
            return true;
        }
    }
}
