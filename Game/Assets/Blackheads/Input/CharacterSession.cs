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
            public int LooseCount => Score - CollectedCount;

            internal ZoneProgress(int initialCount, int score, int collectedCount)
            {
                InitialCount = initialCount;
                Score = score;
                CollectedCount = collectedCount;
            }
        }

        private readonly GestureRouter router;
        private readonly Dictionary<string, Zone> zonesById = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> poreZones = new();

        public LoopSession Loop { get; }
        public NoseLayout Layout { get; }
        public string MeshVersion { get; }
        public string MasksVersion { get; }
        public string ControlPointsVersion { get; }
        public IReadOnlyList<Zone> Zones { get; }
        public string ActiveZoneId { get; private set; }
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
            Loop = loop;
        }

        public bool SelectZone(string zoneId)
        {
            if (zoneId == null || !zonesById.ContainsKey(zoneId)) return false;
            if (zoneId == ActiveZoneId) return true;
            router.Cancel();
            ActiveZoneId = zoneId;
            return true;
        }

        public bool TryGetPoreZone(int id, out string zoneId) => poreZones.TryGetValue(id, out zoneId);

        public ZoneProgress GetZoneProgress(string zoneId)
        {
            var ids = zonesById[zoneId].PoreIds;
            int loose = 0, collected = 0;
            foreach (int id in ids)
            {
                switch (Loop.GetPlugState(id))
                {
                    case PlugState.Loose: loose++; break;
                    case PlugState.OnTissue:
                    case PlugState.OnSpatula:
                    case PlugState.InReservoir: collected++; break;
                }
            }
            return new ZoneProgress(ids.Length, loose + collected, collected);
        }
    }
}
