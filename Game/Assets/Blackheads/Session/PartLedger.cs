using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace Blackheads.Session
{
    // Only active instances belong in the ledger. A bundle can have several groups under one ID.
    public readonly struct SessionTarget
    {
        public readonly int Id, PartCount;
        public readonly Shape Shape;
        public readonly byte Kind;
        public readonly string Origin;

        public SessionTarget(int id, byte kind, string origin, int partCount = 1, Shape shape = default)
        {
            if (shape.Kind != 0 && shape.Kind != kind) throw new ArgumentException(nameof(shape));
            if (shape.Kind == 8 && shape.Groups.Count != partCount) throw new ArgumentException(nameof(partCount));
            Shape = shape;
            Id = id;
            Kind = kind;
            Origin = origin;
            PartCount = partCount;
        }
    }

    public readonly struct PartKey : IEquatable<PartKey>
    {
        public readonly long Run;
        public readonly int Id, Part;

        public PartKey(long run, int id, int part) => (Run, Id, Part) = (run, id, part);

        public bool Equals(PartKey other) => Run == other.Run && Id == other.Id && Part == other.Part;
        public override bool Equals(object obj) => obj is PartKey other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Run, Id, Part);
    }

    public enum PhaseKind { Rest, Partial, Released, Loading, Shoulder, Neck }
    public enum ResidueKind { None, Pore, ShallowDepression, Pinpoint, Swelling, Funnel, HairMouth, FaintFill, Texture }

    public readonly struct PartState
    {
        public readonly PartKey Key;
        public readonly byte Kind;
        public readonly string Origin;
        public readonly Owner Owner;
        public readonly int CarrierId;
        public readonly double Volume, Path, Preload, Neck;
        public readonly double EndAM, EndBM, RadiusM;
        public readonly Vector3 Bend;
        public double NeckRadiusM => RadiusM * (1 - Neck);
        public readonly bool AccessB, LimitPending, ShoulderPassed;
        public readonly PhaseKind Phase;
        public bool Linked => Owner == Owner.Target;
        public ResidueKind Residue => Linked ? ResidueKind.None : Kind switch
        {
            1 => ResidueKind.Pore,
            2 or 3 => ResidueKind.ShallowDepression,
            4 => ResidueKind.Pinpoint,
            5 => ResidueKind.Swelling,
            6 => ResidueKind.Funnel,
            7 => ResidueKind.HairMouth,
            8 => ResidueKind.Pore,
            9 => ResidueKind.FaintFill,
            10 => ResidueKind.Texture,
            _ => ResidueKind.None
        };

        internal PartState(PartKey key, byte kind, string origin, Owner owner = Owner.Target,
            int carrierId = 0, double volume = 0, double path = 0, bool accessB = false, bool limitPending = false,
            double preload = 0, double neck = 0, bool shoulderPassed = false, PhaseKind phase = PhaseKind.Rest,
            double endAM = 0, double endBM = 0, double radiusM = 0, Vector3 bend = default)
        {
            Key = key;
            Kind = kind;
            Origin = origin;
            Owner = owner;
            CarrierId = carrierId;
            Volume = volume;
            Path = owner == Owner.Target ? path : 1;
            AccessB = accessB;
            LimitPending = limitPending;
            Preload = preload;
            bool released = owner != Owner.Target;
            Neck = released && kind is 5 or 9 ? 1 : neck;
            EndAM = endAM;
            EndBM = endBM;
            RadiusM = radiusM;
            Bend = bend;
            ShoulderPassed = shoulderPassed || (released && kind == 3);
            Phase = released ? PhaseKind.Released :
                phase == PhaseKind.Rest && path > 0 && kind != 10 ? PhaseKind.Partial : phase;
        }

        internal PartState Pose(double path, double volume, double preload = 0, double neck = 0,
            bool shoulderPassed = false, PhaseKind phase = PhaseKind.Partial, bool limitPending = false,
            double? endAM = null, double? endBM = null, double? radiusM = null, Vector3? bend = null) =>
            new PartState(Key, Kind, Origin, volume: volume, path: path, accessB: AccessB,
                limitPending: limitPending, preload: preload, neck: neck, shoulderPassed: shoulderPassed, phase: phase,
                endAM: endAM ?? EndAM, endBM: endBM ?? EndBM, radiusM: radiusM ?? RadiusM, bend: bend ?? Bend);

        internal PartState Transfer(Owner owner, int carrierId = 0) =>
            new PartState(Key, Kind, Origin, owner, carrierId, volume: 1, accessB: AccessB,
                endAM: EndAM, endBM: EndBM, radiusM: RadiusM, bend: Bend);

        internal bool SameMotion(in PartState other) => Path == other.Path && Volume == other.Volume &&
            Preload == other.Preload && Neck == other.Neck && Phase == other.Phase &&
            EndAM == other.EndAM && EndBM == other.EndBM && RadiusM == other.RadiusM && Bend == other.Bend &&
            ShoulderPassed == other.ShoulderPassed && LimitPending == other.LimitPending && AccessB == other.AccessB;
    }

    public readonly struct Mount
    {
        public readonly PartKey Key;
        public readonly int CarrierId, Slot, Triangle;
        public readonly Vector3 LocalM, Weights;
        public readonly Quaternion Rotation;

        public Mount(PartKey key, int carrierId, Vector3 localM, Quaternion rotation,
            int triangle = -1, Vector3 weights = default, int slot = -1)
        {
            Key = key;
            CarrierId = carrierId;
            Slot = slot;
            LocalM = localM;
            Rotation = rotation;
            Triangle = triangle;
            Weights = weights;
        }

        internal Mount AtSlot(int slot) => new Mount(Key, CarrierId, LocalM, Rotation, Triangle, Weights, slot);
    }

    public readonly struct LandingData
    {
        public readonly PartKey Key;
        public readonly double At;
        public readonly int Triangle;
        public readonly Vector3 Weights, PointM, Normal, Tangent;
        public readonly IReadOnlyList<Vector3> FootprintM;

        public LandingData(PartKey key, double at, int triangle, Vector3 weights, Vector3 pointM,
            Vector3 normal, Vector3 tangent, Vector3[] footprintM)
        {
            Key = key;
            At = ContactTimeline.Normalize(at);
            Triangle = triangle;
            Weights = weights;
            PointM = pointM;
            Normal = normal;
            Tangent = tangent;
            FootprintM = Array.AsReadOnly((Vector3[])footprintM.Clone());
        }
    }

    public readonly struct PartChange
    {
        public readonly PartState Before, After;
        public readonly EventKind Event;
        public readonly Mount? Mount;
        internal readonly bool OpenOnDetach;
        internal readonly ToolCode? Tool;

        internal bool ConflictsWith(in PartChange other) => OpenOnDetach != other.OpenOnDetach ||
            Event != other.Event || After.Owner != other.After.Owner || !Nullable.Equals(Mount, other.Mount);

        public PartChange(PartState before, Owner destination, Mount? mount = null)
            : this(before, destination, mount, false) { }

        internal PartChange(PartState before, Owner destination, Mount? mount, bool openOnDetach, ToolCode? tool = null)
        {
            Before = before;
            Tool = tool ?? destination switch
            {
                Owner.Tissue => ToolCode.Tissue,
                Owner.Tray => ToolCode.Spatula,
                Owner.Reservoir => ToolCode.Vacuum,
                Owner.Strip => ToolCode.Strip,
                Owner.Jaws => ToolCode.Tweezers,
                Owner.InFlight when before.Owner == Owner.Jaws => ToolCode.Tweezers,
                _ => null
            };
            OpenOnDetach = openOnDetach && destination == Owner.Jaws;
            After = before.Transfer(destination, mount?.CarrierId ?? 0);
            Mount = mount;
            Event = before.Linked ? EventKind.PartReleased :
                destination == Owner.InFlight ? EventKind.FlightStarted : EventKind.Collected;
        }

        internal PartChange(PartState before)
        {
            Before = before;
            Tool = ToolCode.VidalNeedle;
            OpenOnDetach = false;
            After = new PartState(before.Key, before.Kind, before.Origin, volume: before.Volume,
                path: before.Path, accessB: true, limitPending: before.LimitPending);
            Event = EventKind.AccessConfirmed;
            Mount = null;
        }
    }

    // Full copies are built on demand. A retained snapshot never changes on a later contact.
    public sealed class Snapshot
    {
        public long Run { get; }
        public long Sequence { get; }
        public double At { get; }
        public int Score { get; }
        public int RemainingCount { get; }
        public int LooseCount { get; }
        public int CollectedCount { get; }
        public IReadOnlyList<PartState> Parts { get; }
        // Each key marks a permanent split between this group and its next neighbour.
        public IReadOnlyList<PartKey> SplitAfter { get; }
        public IReadOnlyList<Mount> Mounts { get; }
        public IReadOnlyList<LandingData> Landings { get; }

        internal Snapshot(long run, long sequence, double at, int score, int remaining, int loose,
            PartState[] parts, Mount[] mounts, LandingData[] landings, PartKey[] splitAfter)
        {
            Run = run;
            Sequence = sequence;
            At = at;
            Score = score;
            RemainingCount = remaining;
            LooseCount = loose;
            CollectedCount = mounts.Length;
            Parts = Array.AsReadOnly(parts);
            SplitAfter = Array.AsReadOnly(splitAfter);
            Mounts = Array.AsReadOnly(mounts);
            Landings = Array.AsReadOnly(landings);
        }
    }

    // Single writer for ownership and counts. No callbacks while a batch is being applied.
    internal sealed class PartLedger
    {
        static long nextRun;
        readonly long run = Interlocked.Increment(ref nextRun);
        readonly Dictionary<int, int> first = new();
        readonly Dictionary<int, int> links = new();
        readonly PartState[] parts;
        readonly List<(int Index, double LeftM, double RightM, double SlackM)> seams = new();
        readonly SortedSet<int> splits = new();
        readonly Dictionary<PartKey, LandingData> landings = new();
        readonly List<Mount> mounts = new();
        readonly Dictionary<(Owner, int), int> slots = new();
        readonly List<Transition> transitions = new();
        Snapshot snapshot;
        long sequence;

        internal double At { get; private set; }
        internal int Score { get; private set; }
        internal int LooseCount { get; private set; }
        internal int CollectedCount => mounts.Count;
        internal IReadOnlyList<Transition> Transitions { get; }
        internal Dictionary<PartKey, LandingData>.ValueCollection Landings => landings.Values;

        internal PartLedger(SessionTarget[] targets)
        {
            Transitions = transitions.AsReadOnly();
            var initial = new List<PartState>();
            foreach (var target in targets)
            {
                if (target.Id <= 0 || target.Kind < 1 || target.Kind > 10 || target.Origin == null ||
                    target.PartCount < 1 || (target.Kind != 8 && target.PartCount != 1))
                    throw new ArgumentException("Invalid active target or group count.", nameof(targets));

                first.Add(target.Id, initial.Count);
                links.Add(target.Id, target.PartCount);
                for (int i = 0; i < target.PartCount; i++)
                {
                    var shape = target.Shape;
                    if (shape.Kind == 8 && i > 0)
                        seams.Add((initial.Count - 1, shape.Groups[i-1].DepthM, shape.Groups[i].DepthM, shape.SeamSlackM));
                    initial.Add(new PartState(new PartKey(run, target.Id, i), target.Kind, target.Origin,
                        path: shape.Kind == 10 ? shape.InitialFree : 0));
                }
            }
            parts = initial.ToArray();
        }

        internal Snapshot Current
        {
            get
            {
                if (snapshot != null) return snapshot;
                var supports = new LandingData[landings.Count];
                landings.Values.CopyTo(supports, 0);
                var splitAfter = new PartKey[splits.Count];
                int i = 0;
                foreach (int index in splits) splitAfter[i++] = parts[index].Key;
                snapshot = new Snapshot(run, sequence, At, Score, first.Count - Score, LooseCount,
                    (PartState[])parts.Clone(), mounts.ToArray(), supports, splitAfter);
                return snapshot;
            }
        }

        internal (int InitialCount, int Score, int LooseCount, int CollectedCount) ZoneCounts(string origin)
        {
            int initial = 0, score = 0, loose = 0, collected = 0;
            foreach (var part in parts)
            {
                if (part.Origin != origin) continue;
                if (part.Key.Part == 0)
                {
                    initial++;
                    if (links[part.Key.Id] == 0) score++;
                }
                if (IsLoose(part.Owner)) loose++;
                if (IsCollected(part.Owner)) collected++;
            }
            return (initial, score, loose, collected);
        }

        internal PartState Single(int id) => parts[first[id]];

        // Compare neighbours only after ALL motion and ownership changes at a stamp.
        // Between knots both paths are linear, so the largest difference is at an endpoint.
        internal void UpdateSeams()
        {
            foreach (var seam in seams)
            {
                if (splits.Contains(seam.Index)) continue;
                var left = parts[seam.Index];
                var right = parts[seam.Index + 1];
                // Equal speeds computed from different ratios can differ by a few double ulps.
                // Scale by travel in metres so a zero-slack fan survives intermediate display samples.
                double roundoff = 1e-14 * Math.Max(seam.LeftM, seam.RightM);
                if (left.Owner == right.Owner && left.CarrierId == right.CarrierId &&
                    Math.Abs(left.Path * seam.LeftM - right.Path * seam.RightM) <= seam.SlackM + roundoff) continue;
                splits.Add(seam.Index);
                snapshot = null;
            }
        }

        internal bool TryPosition(int id, out Vector3 point)
        {
            point = default;
            if (!landings.TryGetValue(Single(id).Key, out var landing)) return false;
            point = landing.PointM;
            return true;
        }

        internal bool TryRead(PartKey key, out PartState state)
        {
            int i = Find(key);
            state = i < 0 ? default : parts[i];
            return i >= 0;
        }

        internal void SetMotion(in PartState pose, double at)
        {
            int i = Find(pose.Key);
            if (i < 0 || !parts[i].Linked || at < At) return;
            var part = parts[i];
            if (part.SameMotion(pose)) return;
            At = at;
            parts[i] = pose;
            snapshot = null;
            sequence++;
        }

        internal static bool IsCollected(Owner owner) =>
            owner is Owner.Tissue or Owner.Tray or Owner.Reservoir or Owner.Strip;

        static bool IsLoose(Owner owner) => owner is Owner.InFlight or Owner.Landed;

        int Find(PartKey key)
        {
            if (key.Run != run || !first.TryGetValue(key.Id, out int start) ||
                key.Part < 0 || key.Part >= parts.Length - start)
                return -1;
            int index = start + key.Part;
            return parts[index].Key.Equals(key) ? index : -1;
        }

        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        static bool ValidAnchor(int triangle, Vector3 w) =>
            triangle >= 0 && w.X >= 0 && w.Y >= 0 && w.Z >= 0 && Math.Abs(w.X + w.Y + w.Z - 1) < 1e-5f;

        internal bool CanLand(in LandingData data)
        {
            int index = Find(data.Key);
            if (index < 0 || parts[index].Owner != Owner.InFlight || data.At < At || !double.IsFinite(data.At) ||
                !ValidAnchor(data.Triangle, data.Weights) || !Finite(data.PointM) ||
                !Finite(data.Normal) || !Finite(data.Tangent) ||
                !(Vector3.Cross(data.Normal, data.Tangent).LengthSquared() > 0) ||
                data.FootprintM == null || data.FootprintM.Count == 0)
                return false;
            foreach (var p in data.FootprintM)
                if (!Finite(p)) return false;
            return true;
        }

        // Diagnostic v1 only knows a point and may refresh it. Never replace a registered contour.
        internal bool Land(in LandingData data, bool diagnostic)
        {
            int i = Find(data.Key);
            if (i < 0 || !Finite(data.PointM)) return false;
            var before = parts[i];
            if (diagnostic)
            {
                if (before.Owner != Owner.InFlight &&
                    (before.Owner != Owner.Landed || landings[data.Key].Triangle >= 0)) return false;
                // The v1 view asks again on rebind. Acknowledge the same point without replaying L.
                if (before.Owner == Owner.Landed && landings[data.Key].PointM == data.PointM) return true;
            }
            else if (!CanLand(data)) return false;

            At = data.At;
            landings[data.Key] = data;
            parts[i] = before.Transfer(Owner.Landed);
            snapshot = null;
            if (before.Owner == Owner.InFlight) Record(EventKind.Landed, before, parts[i]);
            else sequence++;
            return true;
        }

        static bool CanExtract(ToolCode tool, byte kind) =>
            SkinRules.Get(tool, kind) is Role.Direct or Role.Conditional;

        internal static bool ValidTransfer(in PartChange change, bool diagnostic)
        {
            Owner from = change.Before.Owner, to = change.After.Owner;
            byte kind = change.Before.Kind;
            if (change.Event == EventKind.AccessConfirmed)
                return from == Owner.Target && !change.Before.AccessB &&
                    SkinRules.Get(ToolCode.VidalNeedle, kind) == Role.Access;
            if (to == Owner.InFlight)
                return !change.Mount.HasValue && (from == Owner.Jaws || (from == Owner.Target &&
                    (CanExtract(ToolCode.Loop, kind) || CanExtract(ToolCode.Fingers, kind))));
            if (to == Owner.Jaws)
                return from == Owner.Target && !change.Mount.HasValue && CanExtract(ToolCode.Tweezers, kind);

            if (!IsCollected(to) || from != (to == Owner.Tissue ? Owner.Landed : Owner.Target) ||
                !change.Mount.HasValue) return false;

            var mount = change.Mount.Value;
            if (!mount.Key.Equals(change.Before.Key) || mount.CarrierId < 0 || !Finite(mount.LocalM) ||
                !(Math.Abs(mount.Rotation.LengthSquared() - 1) < 1e-4f)) return false;

            if (to == Owner.Tissue || to == Owner.Strip)
            {
                if (!diagnostic && !ValidAnchor(mount.Triangle, mount.Weights)) return false;
                if (to == Owner.Tissue) return true;
            }
            else if (mount.Triangle != -1) return false;

            var tool = to == Owner.Tray ? ToolCode.Spatula : to == Owner.Strip ? ToolCode.Strip : ToolCode.Vacuum;
            return CanExtract(tool, kind);
        }

        internal int CurrentIndex(in PartState state)
        {
            int i = Find(state.Key);
            if (i < 0) return -1;
            var current = parts[i];
            return current.Owner == state.Owner && current.SameMotion(state) ? i : -1;
        }

        internal bool Apply(double at, in PartChange change, bool diagnostic)
        {
            int i = CurrentIndex(change.Before);
            if (i < 0 || !double.IsFinite(at) || at < At || !ValidTransfer(change, diagnostic)) return false;
            var before = parts[i];

            At = at;
            snapshot = null;
            var after = change.After;
            parts[i] = after;
            if (before.Owner == Owner.Landed) landings.Remove(before.Key);
            if (IsLoose(before.Owner)) LooseCount--;
            if (IsLoose(after.Owner)) LooseCount++;

            if (change.Event == EventKind.AccessConfirmed)
                Record(change.Event, before, after, change.Tool);
            else if (before.Linked)
            {
                if (--links[before.Key.Id] == 0)
                {
                    Score++;
                    Record(EventKind.Detached, before, after, change.Tool);
                    if (Score == first.Count) Record(EventKind.Completed, before, after, change.Tool);
                }
                else Record(EventKind.PartReleased, before, after, change.Tool);
            }
            else if (change.Event == EventKind.FlightStarted)
                Record(EventKind.FlightStarted, before, after, change.Tool);

            if (change.Mount.HasValue)
            {
                var carrier = (after.Owner, after.CarrierId);
                slots.TryGetValue(carrier, out int slot);
                mounts.Add(change.Mount.Value.AtSlot(slot));
                slots[carrier] = slot + 1;
                Record(EventKind.Collected, before, after, change.Tool);
            }
            return true;
        }

        void Record(EventKind kind, in PartState before, in PartState state, ToolCode? tool = null) =>
            transitions.Add(new Transition(++sequence, At, kind, before, state, Score,
                mounts.Count, first.Count - Score, LooseCount, tool));
    }
}
