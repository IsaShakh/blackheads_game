using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Navigation and zone totals for a single layout. LoopSession owns plug state and scoring.
    public sealed class CharacterSession
    {
        public sealed class Zone
        {
            internal int[] PoreIds { get; }
            public string Id { get; }
            public Texture2D Mask { get; }
            public IReadOnlyList<NoseLayout.Target> ControlPoints { get; }

            internal Zone(string id, Texture2D mask, NoseLayout.Target[] controlPoints, NoseLayout.Binding[] targets)
            {
                Id = id;
                Mask = mask;
                ControlPoints = Array.AsReadOnly(controlPoints);
                PoreIds = Array.ConvertAll(targets, target => target.id);
            }
        }

        public readonly struct ZoneProgress
        {
            public int InitialCount { get; }
            public int Score { get; }
            public int RemainingCount => InitialCount - Score;
            public int CollectedCount { get; }
            public int LooseCount { get; }

            internal ZoneProgress(int initialCount, int score, int looseCount, int collectedCount)
            {
                InitialCount = initialCount;
                Score = score;
                LooseCount = looseCount;
                CollectedCount = collectedCount;
            }
        }

        private readonly GestureRouter router;
        private readonly Dictionary<string, Zone> zonesById = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> poreZones = new();
        private readonly HashSet<int> needleRoutes = new();

        internal GestureRouter Router => router;
        internal SessionLayout Template { get; set; }
        internal PreparedSession Prepared { get; set; }
        public SkinSettings AppliedSettings { get; internal set; } = SkinSettings.Default;
        public LoopSession Loop { get; }
        public NoseLayout Layout { get; }
        public string MeshVersion { get; }
        public string MasksVersion { get; }
        public string ControlPointsVersion { get; }
        public IReadOnlyList<Zone> Zones { get; }
        public string ActiveZoneId { get; private set; }
        // Material coordinates survive a camera rebind, but never a new run.
        internal StripSheet Sheet;
        internal int StripSequence;
        public bool IsComplete => Loop == null || Loop.IsComplete;

        internal CharacterSession(NoseLayout layout, GestureRouter router, Zone[] zones, string meshVersion,
            string masksVersion, string controlPointsVersion)
        {
            this.router = router;
            Layout = layout;
            MeshVersion = meshVersion;
            MasksVersion = masksVersion;
            ControlPointsVersion = controlPointsVersion;
            Zones = Array.AsReadOnly(zones);
            ActiveZoneId = zones[0].Id;
            foreach (var zone in zones)
            {
                zonesById.Add(zone.Id, zone);
                foreach (int id in zone.PoreIds) poreZones.Add(id, zone.Id);
            }
            layout.TryCreateSession(out var loop);
            if (!layout.HasDefinitions) loop?.BindOrigins(poreZones);
            Loop = loop;
        }

        internal bool CanContinueAfterAccess(int id) => needleRoutes.Contains(id);

        internal CharacterSession WithPlacements(Placement[] active, SessionTarget[] targets, Route[] proofs = null,
            GestureRouter isolated = null, int? seed = null)
        {
            var zones = new Zone[Zones.Count];
            for (int i = 0; i < zones.Length; i++)
            {
                var original = Zones[i];
                var points = new NoseLayout.Target[original.ControlPoints.Count];
                for (int j = 0; j < points.Length; j++) points[j] = original.ControlPoints[j];
                var bindings = new List<NoseLayout.Binding>();
                foreach (var site in active)
                    if (site.Zone == original.Id) bindings.Add(site.Binding);
                zones[i] = new Zone(original.Id, original.Mask, points, bindings.ToArray());
            }
            var session = new CharacterSession(Layout.WithPlacements(active, targets, seed), isolated ?? router, zones,
                MeshVersion, MasksVersion, ControlPointsVersion);
            // Trial runs can attempt the entire sequence. On the live router only a
            // successful shared proof below can ever enable the needle.
            if (isolated != null && isolated != router)
                foreach (var target in targets)
                    if (target.Kind is 2 or 3) session.needleRoutes.Add(target.Id);
            // Only K7's successful shared replay proves a continuation. Do not retain
            // mutable proof arrays, cameras or author-supplied alternative routes.
            if (proofs != null)
                foreach (var route in proofs)
                    if (route.Steps.Count >= 2 && route.Steps[0].Tool == ToolCode.VidalNeedle &&
                        route.Steps[1].Tool is ToolCode.Loop or ToolCode.Fingers)
                        session.needleRoutes.Add(route.Id);
            return session;
        }

        public bool SelectZone(string zoneId)
        {
            if (zoneId == null || !zonesById.ContainsKey(zoneId)) return false;
            if (zoneId == ActiveZoneId) return true;
            // A candidate awaiting scene commit shares the destination router,
            // but only the bound session owns its contacts and diagnostics.
            if (router.Driver && router.Driver.Character!=this)
            {
                ActiveZoneId = zoneId;
                return true;
            }
            router.Cancel();
            // The queued prefix, including the cancellation boundary, still
            // belongs to the old skin patch and its camera.
            router.Driver?.DrainStrip();
            ActiveZoneId = zoneId;
            router.Driver?.RecordZone(zoneId);
            return true;
        }

        public bool TryGetPoreZone(int id, out string zoneId) => poreZones.TryGetValue(id, out zoneId);

        public ZoneProgress GetZoneProgress(string zoneId)
        {
            var zone = zonesById[zoneId];
            if (Loop == null) return default;
            var counts = Loop.GetZoneCounts(zone.Id);
            return new ZoneProgress(counts.InitialCount, counts.Score, counts.LooseCount, counts.CollectedCount);
        }
    }
}
