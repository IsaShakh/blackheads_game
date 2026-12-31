using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Blackheads.Gestures
{
    [CreateAssetMenu(menuName = "Blackheads/Character Profile")]
    public sealed class CharacterProfile : ScriptableObject
    {
        [SerializeField] private Mesh mesh;
        [SerializeField] private Texture2D[] masks;
        [SerializeField] private string masksVersion;
        [SerializeField] private TextAsset bindings;
        public enum ProfileMode { DiagnosticV1, ToolsV2 }
        [SerializeField] private ProfileMode mode;
        [SerializeField] private TextAsset support, eligibility;

        [Serializable]
        private sealed class ZoneBindings
        {
            public string id;
            public int maskIndex;
            public NoseLayout.Binding[] controlPoints;
            public NoseLayout.Binding[] targets;
        }

        [Serializable]
        private sealed class Table
        {
            public int schemaVersion;
            public string meshVersion, unityMeshSha256, masksVersion, controlPointsVersion, generatorSeed;
            public ZoneBindings[] zones;
        }

        // Validate on isolated runs. The caller keeps the old run (including its gesture) on any refusal.
        public Validation TryStart(MeshCollider surface, GestureRouter router, Placement[] candidates,
            ScrapeLimits limits, float gapM, IPathProbe probe, ref CharacterSession current)
        {
            if (mode != ProfileMode.ToolsV2 || !support || !eligibility)
                return new Validation(0, "ToolsV2 requires Support.bytes and Eligibility.bytes.");
            try
            {
                var source = OpenSupported(surface, router, support.bytes, eligibility.bytes);
                var validator = new RouteValidator(surface, source, limits, gapM);
                var result = validator.Validate(candidates, probe);
                if (!result.Valid) return result;
                var accepted = source.WithPlacements(validator.Active, validator.Targets, result.Proofs);
                accepted.Template = new SessionLayout(this, source.Layout, candidates, limits, gapM, probe);
                accepted.AppliedSettings = accepted.Template.InitialSettings;
                current = accepted;
                return result;
            }
            catch (InvalidDataException error)
            {
                return new Validation(0, error.Message);
            }
        }

        public CharacterSession CreateSession(MeshCollider surface, GestureRouter router)
        {
            if (mode == ProfileMode.DiagnosticV1 && !support && !eligibility)
                return Open(surface, router, false, null, null);
            CharacterSession empty = null;
            var result = TryStart(surface, router, Array.Empty<Placement>(), default, 0, null, ref empty);
            if (!result.Valid) throw new InvalidDataException(result.Reason);
            return empty;
        }

        internal CharacterSession OpenSupported(MeshCollider surface, GestureRouter router)
        {
            if (mode != ProfileMode.ToolsV2 || !support || !eligibility)
                throw new InvalidDataException("ToolsV2 requires Support.bytes and Eligibility.bytes.");
            return OpenSupported(surface, router, support.bytes, eligibility.bytes);
        }

        internal CharacterSession OpenSupported(MeshCollider surface, GestureRouter router, byte[] data, byte[] gates)
            => Open(surface, router, true, data, gates);

        private CharacterSession Open(MeshCollider surface, GestureRouter router, bool tools, byte[] data, byte[] gates)
        {
            if (router == null) throw new ArgumentNullException(nameof(router));
            if (!mesh || !mesh.isReadable || !surface || surface.convex || surface.sharedMesh != mesh)
                throw new InvalidDataException("The profile and nonconvex collider must use the same readable rest mesh.");
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) != MeshTopology.Triangles)
                    throw new InvalidDataException("The rest mesh must contain only triangles.");
            if (!bindings) throw new InvalidDataException("The character profile has no bindings.");

            var table = ReadTable();
            var geometry = new NoseLayout.Surface(mesh);
            if (!tools && !string.Equals(table.unityMeshSha256, geometry.Fingerprint(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("unityMeshSha256 changed. Regenerate the zone bindings for this mesh.");
            if (string.IsNullOrWhiteSpace(masksVersion) || table.masksVersion != masksVersion)
                throw new InvalidDataException("masksVersion does not match the profile.");

            SurfacePackage package = null;
            if (tools)
            {
                var header = new SurfaceHeader(table.meshVersion, table.masksVersion, table.controlPointsVersion,
                    table.unityMeshSha256, table.generatorSeed, Array.ConvertAll(table.zones, z => z?.id),
                    Array.ConvertAll(table.zones, z => z?.maskIndex ?? -1));
                var result = SurfacePackage.TryOpen(mesh, geometry, header, data, gates, out package);
                if (!result.Valid) throw new InvalidDataException($"Support: {result.Reason}, triangle {result.Triangle}.");
            }

            var zoneIds = new HashSet<string>(StringComparer.Ordinal);
            var controlIds = new HashSet<int>();
            var targets = new List<NoseLayout.Binding>();
            var zones = new CharacterSession.Zone[table.zones.Length];
            for (int i = 0; i < zones.Length; i++)
            {
                var source = table.zones[i];
                if (source == null || string.IsNullOrWhiteSpace(source.id) || !zoneIds.Add(source.id))
                    throw new InvalidDataException("Zone IDs must be present and unique.");
                if (masks == null || source.maskIndex < 0 || source.maskIndex >= masks.Length ||
                    !masks[source.maskIndex])
                    throw new InvalidDataException($"Zone '{source.id}' has no mask at index {source.maskIndex}.");
                if (source.controlPoints == null || source.controlPoints.Length == 0 || source.targets == null)
                    throw new InvalidDataException($"Zone '{source.id}' needs control points and a target array.");

                var points = new NoseLayout.Target[source.controlPoints.Length];
                for (int j = 0; j < points.Length; j++)
                {
                    var binding = source.controlPoints[j];
                    if (binding.id <= 0 || !controlIds.Add(binding.id))
                        throw new InvalidDataException($"Invalid or duplicate control point ID {binding.id}.");
                    points[j] = geometry.Resolve(binding);
                }

                zones[i] = new CharacterSession.Zone(source.id, masks[source.maskIndex], points, source.targets);
                if (package != null)
                {
                    // Control landmarks may intentionally lie outside the playable mask.
                    var patch = new List<Vector2>(1);
                    foreach (var binding in source.targets)
                    {
                        var target = geometry.Resolve(binding);
                        patch.Clear();
                        patch.Add(target.UV);
                        string reason = package.GateError(target.Triangle) ??
                            (package.Owner(target.Triangle) != i+1 ? "owner" : package.CoverageError(target.Triangle, patch));
                        if (reason != null)
                            throw new InvalidDataException($"Target {target.Id}: {reason}, triangle {target.Triangle}.");
                    }
                }
                targets.AddRange(source.targets);
            }

            var layout = new NoseLayout(mesh, geometry, targets.ToArray(), table.generatorSeed, package);
            var positions = new HashSet<Vector3>();
            for (int i = 0; i < layout.Count; i++)
                if (!positions.Add(layout[i].Position))
                    throw new InvalidDataException($"Pore {layout[i].Id} overlaps another pore at the same position.");

            return new CharacterSession(layout, router, zones, table.meshVersion, table.masksVersion,
                table.controlPointsVersion);
        }

        private Table ReadTable()
        {
            Table table;
            try
            {
                table = JsonUtility.FromJson<Table>(bindings.text);
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("The character bindings are not valid JSON.", error);
            }
            if (table == null || table.schemaVersion != 1)
                throw new InvalidDataException("Expected character bindings with schemaVersion 1.");
            if (string.IsNullOrWhiteSpace(table.meshVersion) || string.IsNullOrWhiteSpace(table.controlPointsVersion))
                throw new InvalidDataException("Missing meshVersion or controlPointsVersion.");
            if (table.zones == null || table.zones.Length == 0)
                throw new InvalidDataException("The character profile needs at least one zone.");
            if (!string.IsNullOrEmpty(table.generatorSeed) &&
                !int.TryParse(table.generatorSeed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                throw new InvalidDataException("generatorSeed must be a 32-bit integer.");
            return table;
        }
    }
}
