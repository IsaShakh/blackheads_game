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
        bool waiting;
        ViewSample lastAttempt;
        double active, surfaceTime;
        ToolPose? contact;
        ContactShade shade;
        PartKey? carried;
        double detachedAt;
        ToolPose? grip;
        TweezersInput source;
        bool surfaceChanged, lowDetail;

        internal CarrierSlots(LoopView loop,SkinCatalog catalog,Placement[] placements)
            : this(loop,loop.Parts,placements) { }

        internal CarrierSlots(LoopView loop,SkinParts skin,Placement[] placements)
        {
            this.loop = loop;
            this.skin = skin;
            run = skin.Session.Loop.Current.Run;
            for (int i = 0; i < placements.Length; ++i)
            {
                var p = placements[i];
                var site = skin.PreparedSite(i);
                if (p.Active) { targets.Add(p.Id,site); radii.Add(p.Id,p.RadiusM); }
                if (p.Kind >= 9) surfaces.Add(site);
            }
        }

        internal SkinSite Site(int id) => targets[id];
        internal float Radius(int id) => radii.TryGetValue(id,out var radius) ? radius : 0;

        // GroupCommitted runs inside K3. Reserve the exact *future* stop before the
        // next sample can cross it, even if a single AdvanceTo spans the entire flight.
        // Register checks the whole footprint. Only a later Landed group makes it real.
        internal void Observe(Snapshot current,ToolDriver driver,double? resumedAt = null)
        {
            if (current.Run != run) return;
            waiting = false;
            foreach (var p in current.Parts)
            {
                if (p.Owner == Owner.Jaws && !p.Key.Equals(carried))
                {
                    carried = p.Key;
                    detachedAt = current.At;
                }
                if (p.Owner == Owner.Landed) continue;
                if (p.Owner != Owner.InFlight)
                {
                    flights.Remove(p.Key);
                    continue;
                }
                if (flights.ContainsKey(p.Key)) continue;
                // T6 observes the commit first. A rebind may also arrive after
                // Unbind drained a queued release on the previous handler.
                if (Scheduled(p,driver.Tweezers?.ReleasePose) || Scheduled(p,source?.ReleasePose))
                    continue;
                // On an ordinary detach the group time is E. A previously rejected
                // mount starts moving only now, never from a timestamp in the past.
                double start = resumedAt ?? current.At;
                if (PartFlight.TryPlan(loop,Site(p.Key.Id),p,current,start,out var flight) &&
                    driver.Register(flight.Seat))
                {
                    flights.Add(p.Key,flight);
                    surfaceChanged = true;
                }
                else waiting = true;
            }
            source = driver.Tweezers;
            if (waiting) lastAttempt = driver.View;
        }

        bool Scheduled(PartState part,ToolPose? release)
        {
            if (release is not ToolPose pose || pose.Key is not PartKey key || !key.Equals(part.Key))
                return false;
            foreach (var seat in skin.Session.Loop.ScheduledLandings)
            {
                if (!seat.Key.Equals(key)) continue;
                var first = skin.HeldPose(part,Transfer(pose,pose.At));
                flights.Add(key,PartFlight.Scheduled(Site(key.Id),part,seat,first));
                surfaceChanged = true;
                return true;
            }
            return false;
        }

        // At E the last sample changes basis from material to reserved seat.
        // Ease the whole assembly together, clearing the rim before translating.
        // The same function supplies the release pose on a short tap.
        internal ToolPose Transfer(in ToolPose pose,double activeTime)
        {
            if (carried is not PartKey key || pose.Key is not PartKey k || !key.Equals(k)) return pose;
            return Transfer(pose,activeTime,detachedAt);
        }

        internal static ToolPose Transfer(in ToolPose pose,double activeTime,double detachedAt)
        {
            float t = Mathf.Clamp01((float)((activeTime-detachedAt)/.105));
            if (t >= 1) return pose;
            var shift = pose.Center-pose.Points[2];
            var lift = Vector3.Dot(shift,pose.Normal)*pose.Normal;
            var delta = lift*(Mathf.SmoothStep(0,1,t*1.6f)-1) +
                (shift-lift)*(Mathf.SmoothStep(0,1,(t-.15f)/.85f)-1);
            var points = new[]{pose.Points[0]+delta,pose.Points[1]+delta,pose.Points[2],pose.Points[3]};
            return new ToolPose(pose.Run,pose.At,pose.Tool,pose.Key,pose.Center+delta,pose.Normal,pose.Tangent,
                points,pose.Factors,pose.Speed,pose.CarrierId,true);
        }


        internal static SurfacePose SurfaceAt(SkinSite site,ToolPose? contact,double seconds)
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
            return FragmentMotion.Surface(site.Kind,site.Pose,Mathf.Clamp01((float)load),0,
                seconds,.045,.12);
        }

        internal void Hold(ToolPose? pose) => grip = pose;

        // A camera move can make an entire footprint valid without a K3 change.
        // Changes to neighbouring occupants already arrive through Observe.
        internal void Retry(ToolDriver driver)
        {
            if (!waiting || lastAttempt.Equals(driver.View)) return;
            Observe(driver.Current,driver,skin.Session.Loop.Timeline.ActiveSeconds);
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
                var before = site.Pose;
                var next = SurfaceAt(site,contact,at-surfaceTime);
                surfaceChanged |= before.Pressure != next.Pressure || before.Relief != next.Relief;
                skin.SetSurface(site.Site,site.Kind,next);
            }
            surfaceTime = at;
        }

        internal void Hide(long hiddenRun)
        {
            if (run != hiddenRun) return;
            contact = null;
            Render(skin.Session.Loop.Current,skin.Session.Loop.Timeline.ActiveSeconds,null,null);
        }

        internal void Render(Snapshot current,double time,TissueView cloth,SpatulaView tray)
        {
            if (current.Run != run) return;
            active = time;
            tissue = cloth;
            blade = tray;
            AdvanceSurface(time);
            // A stationary, landed body also needs its projected shadow
            // replaced when the displayed triangles change under the same key.
            bool changed = surfaceChanged || lowDetail != skin.LowDetail || !ReferenceEquals(current,confirmed);
            lowDetail = skin.LowDetail;
            surfaceChanged = false;
            if (changed) shade?.Reset();
            if (!ReferenceEquals(current,confirmed))
            {
                confirmed = current;
                mounts.Clear();
                seats.Clear();
                foreach (var mount in current.Mounts) TryPlace(mount);
                foreach (var seat in current.Landings) seats.Add(seat.Key,seat);
            }
            skin.Restore(current);
            if (current.LooseCount == 0 || !changed && shade?.Moving != true) return;
            shade ??= new ContactShade(skin.Surface);
            shade.Begin(changed);
            foreach (var b in skin.Bodies)
            {
                if (!b.Renderer.enabled) continue;
                if (b.State.Owner == Owner.Landed && seats.TryGetValue(b.State.Key,out var seat))
                    shade.Project(b,seat,false);
                else if (b.State.Owner == Owner.InFlight && flights.TryGetValue(b.State.Key,out var flight))
                    shade.Project(b,flight.Seat,true);
            }
            shade.Upload();
        }

        // F3 SitePose reads local occlusion from finish.z on the display copy.
        // Project the visible free mesh along the same key as the attached tip.
        // Preserve the F3 field, including unrelated areas and UV seam duplicates.
        sealed class ContactShade
        {
            readonly Mesh display;
            readonly List<Vector3> samples = new(), vertices = new();
            readonly List<Vector4> finish = new();
            readonly List<(int index,Vector4 original)> touched = new();
            bool applied;
            internal bool Moving { get; private set; }

            internal ContactShade(Mesh display)
            {
                this.display = display;
                display.GetUVs(1,samples);
            }

            internal void Reset()
            {
                if (applied) display.SetUVs(3,finish);
                applied = false;
            }

            internal void Begin(bool changed)
            {
                if (changed || finish.Count == 0) display.GetUVs(3,finish);
                Moving = false;
            }

            static Vector3 Local(System.Numerics.Vector3 p) => new(p.X,p.Y,p.Z);

            internal void Project(SkinParts.Body body,LandingData seat,bool moving)
            {
                Moving |= moving;
                var origin = Local(seat.PointM);
                var n = Local(seat.Normal);
                var u = Local(seat.Tangent);
                var v = Vector3.Cross(n,u);
                var pose = body.Renderer.transform;
                var offset = pose.localPosition-origin;
                var rotation = pose.localRotation;
                var right = Vector3.Cross(n,Vector3.up).normalized;
                var light = .45f*right+.65f*Vector3.Cross(n,right);
                var min = Vector2.positiveInfinity;
                var max = Vector2.negativeInfinity;
                float height = float.PositiveInfinity;
                body.Mesh.GetVertices(vertices);
                foreach (var vertex in vertices)
                {
                    var p = rotation*vertex+offset;
                    float h = Mathf.Max(0,Vector3.Dot(p,n));
                    height = Mathf.Min(height,h);
                    var projected = p+h*light;
                    var xy = new Vector2(Vector3.Dot(projected,u),Vector3.Dot(projected,v));
                    min = Vector2.Min(min,xy);
                    max = Vector2.Max(max,xy);
                }
                var centre = origin+.5f*((max.x+min.x)*u+(max.y+min.y)*v);
                var width = .58f*(max-min)+Vector2.one*(.0001f+.4f*height);
                float strength = .42f/(1+height*3900);
                float limit = width.sqrMagnitude+.00000025f;
                for (int i = 0; i < samples.Count; ++i)
                {
                    var d = samples[i]-centre;
                    if (d.sqrMagnitude > limit) continue;
                    float x = Vector3.Dot(d,u)/width.x, y = Vector3.Dot(d,v)/width.y;
                    float z = Vector3.Dot(d,n)/.0005f;
                    float falloff = Mathf.Max(0,1-x*x-y*y-z*z);
                    float value = strength*falloff*falloff;
                    var f = finish[i];
                    if (value <= f.z) continue;
                    touched.Add((i,f));
                    f.z = value;
                    finish[i] = f;
                }
            }

            internal void Upload()
            {
                if (applied || touched.Count != 0) display.SetUVs(3,finish);
                applied = touched.Count != 0;
                for (int i = touched.Count-1; i >= 0; --i)
                    finish[touched[i].index] = touched[i].original;
                touched.Clear();
            }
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
                    return grip is ToolPose pose && pose.Key is PartKey held && held.Equals(key)
                        ? skin.HeldPose(part,pose) : PartFlight.First(site,part);
                case Owner.Landed:
                    if (seats.TryGetValue(key,out var seat))
                        return flights.TryGetValue(key,out var landed) && landed.Seat.At == seat.At
                            ? landed.Evaluate(seat.At) : PartFlight.Rest(site,part,seat);
                    break;
                case Owner.Strip:
                    return StripPose(site,part,current);
                case Owner.Tissue:
                case Owner.Tray:
                    if (!mounts.TryGetValue(key,out var mount) || mount.CarrierId != part.CarrierId) break;
                    if (part.Owner == Owner.Tray) return blade?.ResolveCarrier(mount,site,part,current);
                    if (tissue) return tissue.ResolveCarrier(mount,site,part,current);
                    break;
            }
            return null;
        }

        Pose? StripPose(SkinSite site,PartState part,Snapshot current)
        {
            var sheet = loop.Strip;
            if (!ReferenceEquals(current,confirmed) || sheet == null || !sheet.Visible ||
                !mounts.TryGetValue(part.Key,out var seat) || seat.CarrierId != part.CarrierId ||
                !sheet.TryMount(seat,out var point,out var normal,out var along)) return null;

            // The two sectors share BOTH interfaces until the ledger opens their seam.
            // Resolve both feet on the bent sheet before choosing one frame for the collar.
            if (part.Kind == 8 && site.Shape.Groups.Count == 2 && skin.Intact(part.Key))
            {
                var other = new PartKey(run,part.Key.Id,1-part.Key.Part);
                if (!mounts.TryGetValue(other,out var peer) || peer.CarrierId != part.CarrierId ||
                    !sheet.TryMount(peer,out var q,out var n,out var tangent)) return null;
                point = (point+q)*.5f;
                normal = (normal+n).normalized;
                along = Vector3.ProjectOnPlane(along+tangent,normal).normalized;
            }
            var pose = skin.OnStrip(site,part,point,normal,along,new Vector2(seat.LocalM.X,seat.LocalM.Y));
            if (part.Kind == 10) skin.FitFlake(site,seat,sheet,pose);
            return pose;
        }
    }
}
