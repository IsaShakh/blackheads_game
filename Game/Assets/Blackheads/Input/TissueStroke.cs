using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Contact coordinates as seen by the camera. Normal points out of the skin.
    public readonly struct TissuePose
    {
        public readonly Vector3 Center, Normal, Right, Up;

        internal TissuePose(Vector3 center, Vector3 normal, Vector3 cameraUp, Vector3 cameraRight)
        {
            Center = center;
            Normal = normal;
            Right = Vector3.Cross(normal, cameraUp).normalized;
            if (Right == Vector3.zero)
                Right = Vector3.ProjectOnPlane(cameraRight, normal).normalized;
            Up = Vector3.Cross(Right, normal);
        }
    }

    public readonly struct TissuePickup
    {
        public readonly int PoreId;
        public readonly Vector2 TissueMeters;

        internal TissuePickup(int id, TissuePose pose, Vector3 point)
        {
            PoreId = id;
            var offset = point - pose.Center;
            TissueMeters = new Vector2(Vector3.Dot(offset, pose.Right), Vector3.Dot(offset, pose.Up));
        }
    }

    // All distances and normals are in the head frame, even if the face moves in the scene.
    internal sealed partial class TissueStroke
    {
        private const float MinNormalDot = .7f; // Same side of a fold as in FaceBinding.Pick.
        private const float SurfaceTolerance = .00005f;
        private readonly LoopSession session;
        private readonly Transform head;
        private readonly MeshCollider surface;
        private readonly Camera view;
        private readonly float radius;
        private readonly Predicate<int> visible;
        private Vector2 previousScreen;
        private TissuePose start, end;
        private List<TissuePickup> pickups;

        public TissuePose? Pose { get; private set; }

        public TissueStroke(LoopSession session, Transform head, MeshCollider surface, Camera view, float radius)
        {
            this.session = session;
            this.head = head;
            this.surface = surface;
            this.view = view;
            this.radius = radius;
            visible = TryContact;
        }

        public void Release() => Pose = null;

        public IReadOnlyList<TissuePickup> Move(Vector2 screen, out float travel)
        {
            travel = 0;
            bool touching = Hit(screen, out var target);
            if (Pose.HasValue)
            {
                // A chord from wing to wing can run under the whole tip.
                // On exit, estimate the screen span at the last known depth.
                var from = Pose.Value.Center;
                float depth = view.WorldToScreenPoint(head.TransformPoint(from)).z;
                var to = touching ? target.Center : head.InverseTransformPoint(
                    view.ScreenToWorldPoint(new Vector3(screen.x, screen.y, depth)));
                float distance = Vector3.Distance(from, to);
                int count = Mathf.Clamp(Mathf.CeilToInt(distance / (radius * .25f)), 1, 256);
                for (int i = 1; i < count; i++)
                {
                    var sample = Vector2.Lerp(previousScreen, screen, (float)i / count);
                    if (Hit(sample, out var pose)) travel += Sweep(pose);
                    else Release();
                }
            }
            previousScreen = screen;
            if (touching) travel += Sweep(target);
            else Release();
            if (pickups == null) return Array.Empty<TissuePickup>();
            var result = pickups;
            pickups = null; // Deliver the entire input sample, including intermediate hits.
            return result;
        }

        private bool Hit(Vector2 screen, out TissuePose pose)
        {
            pose = default;
            if (!view.pixelRect.Contains(screen) ||
                !surface.Raycast(view.ScreenPointToRay(screen), out var hit, view.farClipPlane)) return false;
            var point = head.InverseTransformPoint(hit.point);
            var axis = head.localToWorldMatrix.transpose.MultiplyVector(hit.normal).normalized;
            pose = PoseAt(point, axis);
            return true;
        }

        private TissuePose PoseAt(Vector3 center, Vector3 normal) => new(center, normal,
            head.InverseTransformDirection(view.transform.up), head.InverseTransformDirection(view.transform.right));

        private float Sweep(TissuePose target)
        {
            start = Pose ?? target;
            end = target;
            // At a silhouette, neighbouring rays can land on unrelated patches.
            if (Vector3.Distance(start.Center, end.Center) > radius ||
                Vector3.Dot(start.Normal, end.Normal) < MinNormalDot)
                start = end;
            session.CollectWithTissue(Meters(start.Center), Meters(end.Center), radius, visible);
            Pose = end;
            return Vector3.Distance(start.Center, end.Center);
        }

        // The session calls this only for loose IDs inside the swept capsule, before removing them.
        private bool TryContact(int id)
        {
            if (!session.TryGetLoosePosition(id, out var p)) return false;
            var point = new Vector3(p.X, p.Y, p.Z);
            var screen = view.WorldToScreenPoint(head.TransformPoint(point));
            if (screen.z < view.nearClipPlane || screen.z > view.farClipPlane ||
                !Hit(screen, out var skin) || Vector3.Distance(skin.Center, point) > SurfaceTolerance)
                return false;

            if (!FirstContact(point, skin.Normal, out var pose)) return false;
            (pickups ??= new List<TissuePickup>()).Add(new TissuePickup(id, pose, point));
            return true;
        }

        private bool FirstContact(Vector3 point, Vector3 plugNormal, out TissuePose pose)
        {
            // Entry into the radius, not the closest approach or the end-of-frame position.
            pose = start;
            var offset = point - start.Center;
            var path = end.Center - start.Center;
            if (path.sqrMagnitude == 0) return Vector3.Dot(start.Normal, plugNormal) >= MinNormalDot;
            float along = Vector3.Dot(offset, path);
            float discriminant = along * along - path.sqrMagnitude * (offset.sqrMagnitude - radius * radius);
            float halfSpan = Mathf.Sqrt(Mathf.Max(0, discriminant));
            float t = Mathf.Clamp01((along - halfSpan) / path.sqrMagnitude);
            var normal = Vector3.Slerp(start.Normal, end.Normal, t);
            if (Vector3.Dot(normal, plugNormal) < MinNormalDot)
            {
                // The plug can enter the allowed angle later, while still under the cloth.
                // In the plane of the normal arc the dot is x*cos(angle) + y*sin(angle).
                var tangent = Vector3.ProjectOnPlane(end.Normal, start.Normal);
                float turn = Mathf.Atan2(tangent.magnitude, Vector3.Dot(start.Normal, end.Normal));
                if (turn < .00001f) return false;
                float x = Vector3.Dot(plugNormal, start.Normal);
                float y = Vector3.Dot(plugNormal, tangent.normalized);
                float amplitude = Mathf.Sqrt(x * x + y * y);
                if (amplitude < MinNormalDot) return false;
                float allowed = (Mathf.Atan2(y, x) - Mathf.Acos(MinNormalDot / amplitude)) / turn;
                if (allowed < t || allowed > 1 || allowed > (along + halfSpan) / path.sqrMagnitude)
                    return false;
                t = allowed;
                normal = Vector3.Slerp(start.Normal, end.Normal, t);
            }
            pose = PoseAt(Vector3.Lerp(start.Center, end.Center, t), normal);
            return true;
        }

        private static System.Numerics.Vector3 Meters(Vector3 v) => new(v.x, v.y, v.z);
    }
}
