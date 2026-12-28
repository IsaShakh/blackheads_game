using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // Geometry and animations live only for this layout. A mount here is an index
    // into the last confirmed snapshot, never a request to change ownership.
    internal sealed class CarrierSlots
    {
        readonly LoopView loop;
        readonly SkinParts skin;
        readonly Dictionary<int,SkinSite> targets = new();
        readonly Dictionary<int,float> radii = new();
        readonly List<SkinSite> surfaces = new();
        readonly Dictionary<PartKey,PartFlight> flights = new();
        readonly Dictionary<PartKey,Mount> mounts = new();
        readonly Dictionary<PartKey,LandingData> seats = new();
        readonly long run;
        TissueView tissue;
        SpatulaView blade;
        Snapshot confirmed;
        double active, surfaceTime;
        ToolPose? contact;

        internal CarrierSlots(LoopView loop,SkinCatalog catalog,Placement[] placements)
        {
            this.loop = loop;
            skin = loop.Parts;
            var session = skin.Session;
            run = session.Loop.Current.Run;
            var geometry = new NoseLayout.Surface(loop.Rest.sharedMesh);
            foreach (var p in placements)
            {
                var target = geometry.Resolve(new NoseLayout.Binding {
                    id = p.Id, triangle = p.Anchor.Triangle, weights = p.Anchor.Weights });
                var site = new SkinSite(catalog,target,p.Site,p.Kind,p.Id,p.Kind == 12 && p.RadiusM == 0,
                    p.Active ? session.Loop.ShapeFor(p.Id) : default);
                if (p.Active) { targets.Add(p.Id,site); radii.Add(p.Id,p.RadiusM); }
                if (p.Kind >= 9) surfaces.Add(site);
            }
        }

        internal SkinSite Site(int id) => targets[id];
        internal float Radius(int id) => radii.TryGetValue(id,out var radius) ? radius : 0;

        // GroupCommitted runs inside K3. Reserve the exact *future* stop before the
        // next sample can cross it, even if a single AdvanceTo spans the entire flight.
        // Register checks the whole footprint. Only a later Landed group makes it real.
        internal void Observe(Snapshot current,ToolDriver driver)
        {
            if (current.Run != run) return;
            foreach (var p in current.Parts)
            {
                if (p.Owner == Owner.Landed) continue;
                if (p.Owner != Owner.InFlight)
                {
                    flights.Remove(p.Key);
                    continue;
                }
                if (flights.ContainsKey(p.Key)) continue;
                double start = current.At;
                var history = skin.Session.Loop.Transitions;
                for (int i = history.Count-1; i >= 0; --i)
                {
                    var item = history[i];
                    if (!item.Key.Equals(p.Key) || item.After != Owner.InFlight) continue;
                    start = item.At;
                    break;
                }
                if (PartFlight.TryPlan(loop,Site(p.Key.Id),p,current,start,out var flight) &&
                    driver.Register(flight.Seat)) flights.Add(p.Key,flight);
            }
        }

        internal void Apply(in ToolPose pose)
        {
            if (surfaces.Count == 0) return;
            AdvanceSurface(pose.At);
            contact = pose.Valid ? pose : null;
        }

        // Integrate the previous section up to the next knot. The F3 mesh is
        // rebuilt only once after all knots in the frame have been consumed.
        void AdvanceSurface(double at)
        {
            if (at <= surfaceTime) return;
            foreach (var site in surfaces)
            {
                double load = 0;
                if (contact is ToolPose p && p.Factors.Length > 0)
                {
                    var offset = site.Position-p.Center;
                    if (p.Blade is SpatulaSample edge)
                    {
                        var side = (edge.Right-edge.Left).normalized;
                        if (Mathf.Abs(Vector3.Dot(offset,side)) <= .0015f &&
                            Mathf.Abs(Vector3.Dot(offset,edge.Direction)) <= .0006f && offset.sqrMagnitude < 4e-6f)
                            load = edge.Force;
                    }
                    else if (p.Tool is ToolCode.Tissue or ToolCode.Loop &&
                        offset.magnitude < (p.Tool == ToolCode.Tissue ? TissueView.Radius : .00212f))
                        load = p.Factors[0];
                }
                site.Pose = FragmentMotion.Surface(site.Kind,site.Pose,Mathf.Clamp01((float)load),0,
                    at-surfaceTime,.045,.12);
                skin.SetSurface(site.Site,site.Kind,site.Pose);
            }
            surfaceTime = at;
        }

        internal void Hide(long hiddenRun)
        {
            if (run != hiddenRun) return;
            contact = null;
            tissue = null;
            blade = null;
            skin.Restore(skin.Session.Loop.Current);
        }

        internal void Render(Snapshot current,double time,TissueView cloth,SpatulaView tray)
        {
            if (current.Run != run) return;
            active = time;
            tissue = cloth;
            blade = tray;
            AdvanceSurface(time);
            if (!ReferenceEquals(current,confirmed))
            {
                confirmed = current;
                mounts.Clear();
                seats.Clear();
                foreach (var mount in current.Mounts) TryPlace(mount);
                foreach (var seat in current.Landings) seats.Add(seat.Key,seat);
            }
            skin.Restore(current);
        }

        internal bool TryPlace(in Mount mount)
        {
            if (mount.Key.Run != run || mount.Slot < 0 || !targets.ContainsKey(mount.Key.Id)) return false;
            // K2 publishes an ordered, append-only list. A proposal, even with a
            // guessed slot, cannot enter the index ahead of that list.
            if (confirmed == null || mounts.Count >= confirmed.Mounts.Count ||
                !confirmed.Mounts[mounts.Count].Equals(mount)) return false;
            return mounts.TryAdd(mount.Key,mount);
        }

        internal Pose? Receive(PartState part,Snapshot current)
        {
            var key = part.Key;
            if (key.Run != run || current.Run != run) return null;
            var site = Site(key.Id);
            switch (part.Owner)
            {
                case Owner.InFlight:
                    return flights.TryGetValue(key,out var flight)
                        ? flight.Evaluate(active) : PartFlight.First(site,part);
                case Owner.Jaws:
                    return PartFlight.First(site,part);
                case Owner.Landed:
                    if (seats.TryGetValue(key,out var seat))
                        return flights.TryGetValue(key,out var landed) && landed.Seat.At == seat.At
                            ? landed.Evaluate(seat.At) : PartFlight.Rest(site,part,seat);
                    break;
                case Owner.Tissue:
                case Owner.Tray:
                    if (!mounts.TryGetValue(key,out var mount) || mount.CarrierId != part.CarrierId) break;
                    if (part.Owner == Owner.Tray) return blade?.ResolveCarrier(mount,site,part,current);
                    if (tissue) return tissue.ResolveCarrier(mount,site,part,current);
                    break;
            }
            return null;
        }
    }
}
