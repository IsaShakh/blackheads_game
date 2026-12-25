using System;
using System.Collections.Generic;
using System.IO;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Head-local metres. Each sample is one supported section for the fold and the tray.
    public readonly struct SpatulaSample
    {
        public readonly Vector3 Center, Normal, Direction, Left, Right;
        public readonly float Force, Speed;
        public readonly IReadOnlyList<int> Ids;
        public readonly bool Touching;

        internal SpatulaSample(Vector3 center, Vector3 normal, Vector3 direction, Vector3 left, Vector3 right,
            float speed, float force, IReadOnlyList<int> ids)
        {
            Center = center;
            Normal = normal;
            Direction = direction;
            Left = left;
            Right = right;
            Speed = speed;
            Force = force;
            Ids = ids;
            Touching = true;
        }

        internal static readonly SpatulaSample Released = new(Array.Empty<int>());
        private SpatulaSample(int[] empty) : this() => Ids = empty;
    }

    internal sealed class SpatulaStroke
    {
        // The edge is a straight 3 mm strip. No rounded caps or reach beyond the stroke.
        internal const float HalfWidth = .0015f;
        private const float StepMeters = .0001f;
        private const float MaxGap = .00035f;
        private const float MinCosine = .7f;
        private const int MaxSteps = 1024;
        private readonly CharacterSession character;
        private readonly MeshCollider collider;
        private readonly Transform head;
        private readonly Camera camera;
        private readonly byte[] gates;
        private readonly int triangleCount;
        private Vector2 lastScreen;
        private double lastTime;
        private bool tracking;
        private Vector3 lastPoint, lastNormal;
        internal SpatulaSample Current { get; private set; } = SpatulaSample.Released;
        internal event Action<SpatulaSample> Sampled;

        internal SpatulaStroke(CharacterSession character, MeshCollider collider, Camera camera, TextAsset eligibility)
        {
            this.character = character;
            this.collider = collider;
            this.camera = camera;
            head = collider.transform;
            if (collider.convex || collider.sharedMesh != character.Layout.RestMesh)
                throw new InvalidDataException("Spatula requires the character's nonconvex rest collider.");
            var mesh = collider.sharedMesh;
            for (int i = 0; i < mesh.subMeshCount; i++) triangleCount += (int)mesh.GetIndexCount(i) / 3;
            gates = eligibility.bytes;
            if (gates.Length != 2 * triangleCount) throw new InvalidDataException("Eligibility size changed.");
            for (int i = 0; i < triangleCount; i++)
            {
                byte owner = gates[i], reason = gates[i + triangleCount];
                if (owner > character.Zones.Count || (owner == 0) != (reason != 0))
                    throw new InvalidDataException($"Invalid eligibility at triangle {i}.");
            }
            for (int i = 0; i < character.Layout.Count; i++)
            {
                var target = character.Layout[i];
                if (!Allowed(target.Triangle) || !character.TryGetPoreZone(target.Id, out string owner) ||
                    character.Zones[gates[target.Triangle] - 1].Id != owner)
                    throw new InvalidDataException($"Eligibility disagrees with profile at ID {target.Id}.");
            }
        }

        private bool Allowed(int triangle) => triangle >= 0 && triangle < triangleCount &&
            gates[triangle] > 0 && gates[triangle] <= character.Zones.Count && gates[triangle + triangleCount] == 0;

        private bool Hit(Vector2 screen, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            if (!camera.pixelRect.Contains(screen)) return false;
            var ray = camera.ScreenPointToRay(screen);
            if (!collider.Raycast(ray, out var hit, camera.farClipPlane) || !Allowed(hit.triangleIndex)) return false;
            point = head.InverseTransformPoint(hit.point);
            normal = head.localToWorldMatrix.transpose.MultiplyVector(hit.normal).normalized;
            return Vector3.Dot(normal, -head.InverseTransformVector(ray.direction).normalized) >= MinCosine;
        }

        // Project the whole working edge back onto the first visible surface, including both tips.
        private bool Seat(Vector3 center, Vector3 normal, Vector3 side, out Vector3 left, out Vector3 right)
        {
            left = right = default;
            for (int i = -6; i <= 6; i++)
            {
                if (i == 0) continue;
                var expected = center + side * (HalfWidth * i / 6);
                var screen = camera.WorldToScreenPoint(head.TransformPoint(expected));
                if (!Hit(screen, out var support, out var axis) || Vector3.Dot(axis, normal) < MinCosine ||
                    (support - expected).sqrMagnitude > MaxGap * MaxGap) return false;
                if (i == -6) left = support;
                if (i == 6) right = support;
            }
            return true;
        }

        internal void Begin(Vector2 screen, double time)
        {
            Release();
            lastScreen = screen;
            lastTime = time;
            tracking = Hit(screen, out lastPoint, out lastNormal);
            if (tracking) Rest();
        }

        private void Rest()
        {
            var across = head.InverseTransformVector(camera.transform.right);
            var side = Vector3.ProjectOnPlane(across, lastNormal).normalized;
            if (Seat(lastPoint, lastNormal, side, out var left, out var right))
                Publish(new SpatulaSample(lastPoint, lastNormal, Vector3.zero, left, right, 0, 0, Array.Empty<int>()));
            else Release();
        }

        internal void Hold()
        {
            if (!Current.Touching || Current.Speed == 0) return;
            Publish(new SpatulaSample(Current.Center, Current.Normal, Current.Direction, Current.Left, Current.Right,
                0, 0, Array.Empty<int>()));
        }

        internal void Move(Vector2 screen, double time)
        {
            if (screen == lastScreen)
            {
                lastTime = time;
                Hold();
                return;
            }
            float seconds = (float)(time - lastTime);
            var from = lastScreen;
            lastScreen = screen;
            lastTime = time;
            // Measure in the rest mesh's frame, independent of zoom and screen resolution.
            float depth = camera.WorldToScreenPoint(head.TransformPoint(lastPoint)).z;
            Vector3 At(Vector2 p) => head.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(p.x, p.y, depth)));
            float length = Vector3.Distance(At(from), At(screen));
            if (!float.IsFinite(length) || length > MaxSteps * StepMeters || !float.IsFinite(seconds) || seconds < 0)
            {
                Release();
                return;
            }
            int count = Mathf.Max(1, Mathf.CeilToInt(length / StepMeters));
            for (int i = 1; i <= count; i++)
            {
                if (!Hit(Vector2.Lerp(from, screen, (float)i / count), out var point, out var normal))
                {
                    Release();
                    continue;
                }
                if (tracking) Advance(point, normal, Mathf.Max(seconds, 1f / 240) / count);
                lastPoint = point;
                lastNormal = normal;
                tracking = true;
            }
        }

        private void Advance(Vector3 next, Vector3 normal, float seconds)
        {
            var travel = next - lastPoint;
            float distance = travel.magnitude;
            if (distance < 1e-8f) return;
            var direction = travel / distance;
            var side = Vector3.Cross(direction, normal).normalized;
            if (distance > MaxGap || Vector3.Dot(normal, lastNormal) < MinCosine ||
                Mathf.Abs(Vector3.Dot(normal, direction)) > .7f || side == Vector3.zero ||
                !Seat(lastPoint, lastNormal, side, out _, out _) ||
                !Seat(next, normal, side, out var left, out var right))
            {
                Release();
                return;
            }

            float speed = distance / seconds;
            float force = Mathf.Clamp01(speed / .1f);
            var hits = Collect(next, direction, side, normal, distance);
            Publish(new SpatulaSample(next, normal, direction, left, right, speed, force, hits));
        }

        private IReadOnlyList<int> Collect(Vector3 next, Vector3 direction, Vector3 side, Vector3 normal, float length)
        {
            List<int> hits = null;
            for (int i = 0; i < character.Layout.Count; i++)
            {
                var target = character.Layout[i];
                var delta = target.Position - lastPoint;
                float along = Vector3.Dot(direction, delta);
                if (along < -1e-8f || along > length + 1e-8f ||
                    Mathf.Abs(Vector3.Dot(side, delta)) > HalfWidth + 1e-8f ||
                    Mathf.Abs(Vector3.Dot(normal, delta)) > MaxGap ||
                    Vector3.Dot(normal, target.Normal) < MinCosine) continue;
                if (character.Loop.GetPlugState(target.Id) is PlugState.OnSpatula or PlugState.Loose or PlugState.OnTissue)
                    continue;
                var screen = camera.WorldToScreenPoint(head.TransformPoint(target.Position));
                if (!Hit(screen, out var visible, out _) ||
                    (visible - target.Position).sqrMagnitude > .00005f * .00005f) continue;
                if (character.Loop.TryScrape(target.Id)) (hits ??= new List<int>()).Add(target.Id);
            }
            return hits == null ? Array.Empty<int>() : hits.AsReadOnly();
        }

        internal void Release()
        {
            tracking = false;
            if (Current.Touching) Publish(SpatulaSample.Released);
        }

        private void Publish(SpatulaSample sample)
        {
            Current = sample;
            Sampled?.Invoke(sample);
        }
    }
}
