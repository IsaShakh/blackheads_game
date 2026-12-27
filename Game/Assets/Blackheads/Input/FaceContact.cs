using System.IO;
using UnityEngine;

namespace Blackheads.Gestures
{
    internal sealed class FaceContact
    {
        internal const float MinCosine = .7f;
        private readonly int zoneCount;
        private readonly MeshCollider collider;
        private readonly Transform head;
        private readonly Camera camera;
        private readonly byte[] gates;
        private readonly int triangleCount;
        private readonly SupportQuery support;
        internal FaceContact(CharacterSession character, MeshCollider collider, Camera camera, TextAsset eligibility)
        {
            zoneCount = character.Zones.Count;
            this.collider = collider;
            this.camera = camera;
            head = collider.transform;
            if (collider.convex || collider.sharedMesh != character.Layout.RestMesh)
                throw new InvalidDataException("Tool requires the character's nonconvex rest collider.");
            var mesh = collider.sharedMesh;
            for (int i = 0; i < mesh.subMeshCount; i++) triangleCount += (int)mesh.GetIndexCount(i) / 3;
            if (!eligibility) throw new InvalidDataException("Missing eligibility.");
            gates = eligibility.bytes;
            if (character.Layout.Support is SurfacePackage package)
            {
                if (!package.Matches(gates)) throw new InvalidDataException("Eligibility changed after opening ToolsV2.");
                support = new SupportQuery(collider, package);
            }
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
            gates[triangle] > 0 && gates[triangle] <= zoneCount && gates[triangle + triangleCount] == 0;

        internal bool Hit(Vector2 screen, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            if (!camera.pixelRect.Contains(screen)) return false;
            var ray = camera.ScreenPointToRay(screen);
            if (!collider.Raycast(ray, out var hit, camera.farClipPlane) || !Allowed(hit.triangleIndex)) return false;
            point = head.InverseTransformPoint(hit.point);
            normal = head.localToWorldMatrix.transpose.MultiplyVector(hit.normal).normalized;
            if (support != null)
            {
                var origin = new Anchor(hit.triangleIndex, hit.barycentricCoordinate);
                if (!support.Check(new Footprint(origin, new[] { new[] { point } }, .000001f), camera).Valid)
                    return false;
            }
            return Vector3.Dot(normal, -head.InverseTransformVector(ray.direction).normalized) >= MinCosine;
        }

        internal Vector2 Project(Vector3 point) => camera.WorldToScreenPoint(head.TransformPoint(point));
    }
}
