using System;
using System.Collections.Generic;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One prospective roster. Only Reset, Observe and Restore advance this private copy
    // of F3. Pure geometry predicates can be called repeatedly, in any order, on the
    // Unity thread. The caller owns the disabled camera and all mechanics of its trial.
    public sealed class FaceGeometry : IDisposable
    {
        readonly LoopView owner;
        readonly Mesh rest;
        readonly NoseLayout.Surface mesh;
        readonly string hash;
        readonly SkinSite[] sites;
        readonly Dictionary<int,(SkinSite site,Placement placement)> targets = new();
        readonly Dictionary<PartKey,int> index = new();
        readonly Dictionary<PartKey,double> detached = new();
        List<LandingData> scheduled = new(), pendingSeats = new();
        readonly int partCount;
        SkinParts skin;
        bool disposed;
        ToolPose? previous, held, release;
        double surfaceTime;

        internal Camera Camera { get; }
        internal SkinParts Field => skin;
        internal SupportQuery Support { get; }
        internal IEnumerable<LandingData> Scheduled => scheduled;
        internal double ActiveSeconds { get; private set; }
        internal SkinSite Site(int id) => targets[id].site;
        internal float Radius(int id) => targets[id].placement.RadiusM;
        internal bool TryDetached(PartKey key,out double at) => detached.TryGetValue(key,out at);
        public Snapshot Current { get; private set; }
        public SkinCatalog Catalog { get; }

        // Optional visible carrier pose, in head-local metres. Only K3-confirmed
        // mounts are passed here. A carrier hidden during this step has no pose.
        public Func<PartState,Mount,Pose?> MountedPose { get; set; }

        // Report the trial's actual pressing tissue footprint in head-local metres.
        // Leave unset when there is no tissue contact in the trial.
        public Func<Vector3,bool> TissueCovers { get; set; }

        internal FaceGeometry(LoopView owner,Camera camera,SkinCatalog catalog,NoseLayout.Surface mesh,
            SkinSite[] sites,Placement[] placements)
        {
            this.owner = owner;
            Camera = camera;
            Catalog = catalog;
            this.mesh = mesh;
            this.sites = sites;
            rest = owner.Rest.sharedMesh;
            hash = owner.Layout.Support.SupportHash;
            Support = new SupportQuery(owner.Rest,owner.Layout.Support);
            for (int i=0;i<sites.Length;i++)
            {
                if (!sites[i].Active) continue;
                targets.Add(sites[i].Id,(sites[i],placements[i]));
                partCount += sites[i].Shape.Groups?.Count ?? 1;
            }
        }

        bool Available => !disposed && owner && owner.CanProbe(Camera,this) && rest &&
            owner.Rest.sharedMesh == rest && owner.Layout.Support.SupportHash == hash;

        public bool TryAim(Anchor anchor,float widthM,Vector2 deltaDegrees)
        {
            if (!Available) return false;
            try
            {
                var point = mesh.Resolve(new NoseLayout.Binding { triangle=anchor.Triangle,weights=anchor.Weights });
                return owner.AimProbe(Camera,Support,point,widthM,deltaDegrees);
            }
            catch (InvalidDataException) { return false; }
        }

        public SupportResult Check(Footprint area) => Available ? Support.Check(area,Camera) : default;

        // T9 retains the untouched dome envelope. Supply the actual initial snapshot
        // from the trial, before the first drive. A later Reset reuses that geometry
        // and drops every knot, grip, mount, landing and blood effect of the old pass.
        public bool Reset(Snapshot initial,Func<PartState,Shape,JawSection> grips = null)
        {
            if (grips?.Target is FaceGeometry) return false;
            Current = null;
            if (!Available || !Matches(initial,true)) return false;
            foreach (var site in sites)
            {
                site.GripLift = 0;
                site.Pose = default;
            }
            surfaceTime = ActiveSeconds = initial.At;
            previous = held = release = null;
            detached.Clear();
            scheduled.Clear();
            skin ??= SkinParts.PrepareGeometry(owner,Catalog,sites,initial);
            skin.BindProbe(this,grips);
            Current = initial;
            skin.Receiver = Receive;
            skin.Restore(initial);
            return true;
        }

        bool Matches(Snapshot state,bool reset)
        {
            if (state == null || state.Parts.Count != partCount) return false;
            if (reset) index.Clear();
            for (int i=0;i<state.Parts.Count;i++)
            {
                var p = state.Parts[i];
                var key = p.Key;
                if (key.Run != state.Run || !targets.TryGetValue(key.Id,out var t) ||
                    p.Kind != t.site.Kind || p.Origin != t.placement.Zone ||
                    (uint)key.Part >= (t.site.Shape.Groups?.Count ?? 1)) return false;
                if (reset)
                {
                    if (!p.Linked || p.Phase != PhaseKind.Rest || p.AccessB || p.Preload != 0 ||
                        p.Path != t.site.Shape.InitialFree || !index.TryAdd(key,i)) return false;
                }
                else if (!index.TryGetValue(key,out int at) || at != i) return false;
            }
            return !reset || state.SplitAfter.Count == 0;
        }

        internal bool TryRead(PartKey key,out PartState part)
        {
            part = default;
            if (Current == null || !index.TryGetValue(key,out int i)) return false;
            part = Current.Parts[i];
            return true;
        }

        // Match ContactTimeline.Stamp and ToolDriver.SameStamp. ToolPose timestamps
        // still carry the fractional part that the K3 snapshot rounded off.
        static bool Earlier(double a,double b) => a < b &&
            Math.Round(a*1e9,MidpointRounding.AwayFromZero) < Math.Round(b*1e9,MidpointRounding.AwayFromZero);

        bool ValidKnot(in ToolPose pose)
        {
            if (Current == null || pose.Run != Current.Run || !double.IsFinite(pose.At) ||
                pose.Key is PartKey key && !TryRead(key,out _)) return false;
            if (!pose.Valid) return true;
            if (!float.IsFinite(pose.Center.sqrMagnitude) || !float.IsFinite(pose.Tangent.sqrMagnitude) ||
                !float.IsFinite(pose.Normal.sqrMagnitude) || pose.Points == null || pose.Factors == null) return false;
            foreach (var point in pose.Points)
                if (!float.IsFinite(point.sqrMagnitude)) return false;
            foreach (float factor in pose.Factors)
                if (!float.IsFinite(factor)) return false;
            return pose.Tool != ToolCode.Tweezers ||
                pose.Key.HasValue && pose.Points.Length == 4 && pose.Factors.Length == 4;
        }

        // Feed every Posed knot, even an invalid one (release). Only a committed
        // snapshot can change ownership. Prefix replay begins with Reset.
        public void Observe(ToolPose pose)
        {
            if (!Available || !ValidKnot(pose) || Earlier(pose.At,surfaceTime)) return;
            AdvanceSurface(pose.At);
            previous = pose.Valid ? pose : null;
            if (pose.Tool != ToolCode.Tweezers)
            {
                if (held.HasValue) skin.Grip(null);
                held = null;
                return;
            }
            held = previous;
            skin.Grip(pose);
        }

        void AdvanceSurface(double at)
        {
            if (at <= surfaceTime) return;
            foreach (var site in sites)
            {
                if (site.Kind < 9) continue;
                skin.SetSurface(site.Site,site.Kind,CarrierSlots.SurfaceAt(site,previous,at-surfaceTime));
            }
            surfaceTime = at;
        }

        public bool Restore(Snapshot state,double activeSeconds,IEnumerable<LandingData> pending = null,
            ToolPose? releasePose = null)
        {
            if (!Available || Current == null || state == null || state.Run != Current.Run ||
                !double.IsFinite(activeSeconds) || Earlier(activeSeconds,surfaceTime) || Earlier(activeSeconds,state.At) ||
                state.Sequence < Current.Sequence || !Matches(state,false)) return false;
            if (releasePose is ToolPose released && (!released.Valid || released.Tool != ToolCode.Tweezers ||
                Earlier(activeSeconds,released.At) || !ValidKnot(released))) return false;

            // Never drop existing reservations on a failed restore. K3's pending
            // collection belongs to its writer and can change after the call.
            pendingSeats.Clear();
            if (pending != null)
                foreach (var seat in pending)
                {
                    if (!index.TryGetValue(seat.Key,out int i) || state.Parts[i].Owner != Owner.InFlight ||
                        !double.IsFinite(seat.At) || Earlier(seat.At,state.At) ||
                        seat.FootprintM == null || seat.FootprintM.Count < 3) return false;
                    foreach (var other in pendingSeats)
                        if (other.Key.Equals(seat.Key)) return false;
                    foreach (var point in seat.FootprintM)
                        if (!float.IsFinite(point.LengthSquared())) return false;
                    pendingSeats.Add(seat);
                }
            (scheduled,pendingSeats) = (pendingSeats,scheduled);
            for (int i=0;i<state.Parts.Count;i++)
            {
                var p = state.Parts[i];
                if (!p.Linked) detached.TryAdd(p.Key,state.At);
            }
            ActiveSeconds = activeSeconds;
            Current = state;
            release = releasePose;
            AdvanceSurface(activeSeconds);
            if (TissueCovers != null) skin.Wipe(null,TissueCovers);
            skin.Restore(state);
            return true;
        }

        Pose? Receive(PartState part,Snapshot snapshot)
        {
            var key = part.Key;
            var site = Site(key.Id);
            if (part.Owner == Owner.Landed)
            {
                foreach (var seat in snapshot.Landings)
                    if (seat.Key.Equals(key)) return PartFlight.Rest(site,part,seat);
                return null;
            }
            if (part.Owner is Owner.InFlight or Owner.Jaws)
            {
                var pose = part.Owner == Owner.Jaws ? held : release;
                Pose? first = pose is ToolPose p && p.Key is PartKey k && k.Equals(key) &&
                    detached.TryGetValue(key,out double at) && p.Points is { Length: >= 4 }
                    ? skin.HeldPose(part,CarrierSlots.Transfer(p,part.Owner == Owner.Jaws ? ActiveSeconds : p.At,at))
                    : null;
                if (part.Owner == Owner.InFlight)
                    foreach (var seat in scheduled)
                        if (seat.Key.Equals(key)) return PartFlight.Scheduled(site,part,seat,first).Evaluate(ActiveSeconds);
                return first ?? PartFlight.First(site,part);
            }
            if (MountedPose != null)
                foreach (var mount in snapshot.Mounts)
                    if (mount.Key.Equals(key) && mount.CarrierId == part.CarrierId) return MountedPose(part,mount);
            return null;
        }

        // T6 asks for a future linked section via PreviewTweezers before K3
        // commits the predicted load. Never accept a rollback or new ownership.
        static bool ForwardPreview(PartState from,PartState to) =>
            from.Linked && to.Linked && from.Kind == to.Kind && from.Origin == to.Origin &&
            from.AccessB == to.AccessB && to.Path >= from.Path && to.Path <= 1 &&
            to.EndAM >= from.EndAM && to.EndBM >= from.EndBM;

        bool Matches(PartState part,Shape shape,bool preview = false) =>
            Available && TryRead(part.Key,out var actual) &&
            (actual.Equals(part) || preview && ForwardPreview(actual,part)) &&
            shape.Kind == part.Kind && Catalog.Fits(shape) && shape.Hardness == Site(part.Key.Id).Shape.Hardness &&
            shape.Groups?.Count == Site(part.Key.Id).Shape.Groups?.Count;

        public BladeSection BladeProfile(PartState part,Shape shape,Vector3 direction) =>
            Matches(part,shape) ? skin.BladeProfile(part,shape,direction) : default;

        public JawSection Profile(PartState part,Shape shape) =>
            Matches(part,shape,true) ? skin.Profile(part,shape) : default;

        public bool PadClear(PartKey key,Vector3 tip) =>
            Available && Current != null && skin.PadClear(key,tip);

        public bool SeatClear(PartKey key,Footprint sweep) =>
            Available && Current != null && skin.SeatClear(key,sweep);

        public bool NeedleClear(ToolPose pose) => NeedleClear(pose,out _);

        public bool NeedleClear(ToolPose pose,out float gapM)
        {
            gapM = 0;
            return Available && Current != null &&
                SkinParts.ProbeNeedle(owner,Camera,skin,pose,Current,out gapM,out _);
        }

        public bool TryFindLanding(PartKey key,double at,out LandingData seat)
        {
            seat = default;
            return Available && TryRead(key,out var part) && part.Owner is Owner.Target or Owner.Jaws or Owner.InFlight &&
                double.IsFinite(at) && !Earlier(at,ActiveSeconds) &&
                PartLanding.Find(owner,Site(key.Id),key,Current,at,out seat,this);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.Forget(this);
            Current = null;
            MountedPose = null;
            TissueCovers = null;
            skin?.Dispose();
            skin = null;
        }
    }

    public sealed partial class SkinParts
    {
        internal void BindProbe(FaceGeometry geometry,Func<PartState,Shape,JawSection> grips)
        {
            if (Session != null || loop.Parts == this || disposed) throw new InvalidOperationException();
            probe = geometry;
            exported = grips;
            Grip(null);
            ClearSpots();
            dirty = true;
        }
    }
}
