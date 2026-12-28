using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // ToolsV2: geometry proposes loads, the session clock alone can detach a part.
    public sealed partial class VacuumInput
    {
        const float StepM = .0001f;
        const float EpsilonM = 1e-8f;
        const float EntryMarginM = .0001f;
        const float WallM = .0004f;
        bool routed;
        MeshCollider rest;
        Camera view;
        Ring ring;
        PartKey? selected;
        Mount? mount;
        Vector3? waitAt;
        Vector2 lastPixel;
        Vector3 lastMouth;
        float lastApplied;

        public Func<PartKey, Mount?> Carrier { get; set; }
        NoseLayout.Surface Geometry => character.Layout.Support.Geometry;
        Transform Head => rest.transform;
        bool Active => input && input.Router.Mode == GestureMode.Tool &&
            input.Router.SelectedTool == ToolKind.Vacuum && isActiveAndEnabled;

        internal static VacuumInput Bind(GestureInput source, CharacterSession run, MeshCollider mesh, Camera camera)
        {
            var nozzle = Create(source,run);
            nozzle.routed = true;
            nozzle.rest = mesh;
            nozzle.view = camera;
            nozzle.gameObject.SetActive(true);
            return nozzle;
        }

        void CheckSelection()
        {
            if (Active) return;
            Current = default;
            Silence();
        }

        sealed class Ring
        {
            internal Target Center;
            internal Vector3 Axis;
            internal readonly Vector3[] Points = new Vector3[Supports];
            internal readonly Vector3[] Outline = new Vector3[Supports * 4];
            internal int Mask;
            internal float Seal, Suction;
        }

        internal int Steps(Vector2 start, Vector2 end)
        {
            if (!view || !rest) return 1;
            var ray = view.ScreenPointToRay(start);
            float z = view.WorldToScreenPoint(rest.Raycast(ray,out var hit,view.farClipPlane)
                ? hit.point : rest.bounds.center).z;
            Vector3 Local(Vector2 p) => Head.InverseTransformPoint(view.ScreenToWorldPoint(new Vector3(p.x,p.y,z)));
            return Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(Local(start),Local(end))/StepM),1,1024);
        }

        Vector2 Pixel(Vector3 point) => view.WorldToScreenPoint(Head.TransformPoint(point));

        bool Hit(Vector2 px, out Target hit, bool rim = false)
        {
            hit = default;
            if (!view.pixelRect.Contains(px) || !Screen.safeArea.Contains(px)) return false;
            var ray = view.ScreenPointToRay(px);
            if (!rest.Raycast(ray,out var sample,view.farClipPlane)) return false;
            hit = LoopSupport.Resolve(Geometry,sample);
            return rim || Facing(hit,ray);
        }

        bool Facing(in Target hit, Ray ray) =>
            Vector3.Dot(hit.Normal,-Head.InverseTransformVector(ray.direction).normalized) >= FaceContact.MinCosine;

        bool Matches(in ViewSample sample) => isActiveAndEnabled && view && rest && rest.enabled &&
            rest.sharedMesh == character.Layout.RestMesh && view.worldToCameraMatrix.Equals(sample.View) &&
            view.projectionMatrix.Equals(sample.Projection) && view.pixelRect.Equals(sample.Rect) &&
            Head.localToWorldMatrix.Equals(sample.HeadToWorld) && Screen.safeArea.Equals(sample.SafeArea);

        Ring Seat(SupportQuery support, Vector2 px, Ring previous)
        {
            if (!Hit(px,out var center) || character.ActiveZoneId == "glabella") return null;
            var n = center.Normal;
            var x = Vector3.Cross(n,Mathf.Abs(n.y) > .9f ? Vector3.right : Vector3.up).normalized;
            var y = Vector3.Cross(n,x);
            var next = new Ring { Center = center, Axis = x };
            var outline = next.Outline;
            float outer = (Radius+WallM) / Mathf.Cos(Mathf.PI/outline.Length);
            for (int i = 0; i < outline.Length; i++)
            {
                float angle = 2*Mathf.PI*i/outline.Length;
                var direction = x*Mathf.Cos(angle) + y*Mathf.Sin(angle);
                outline[i] = center.Position + direction*outer;
                if (i%4 == 0) next.Points[i/4] = center.Position + direction*Radius;
            }

            // K6 tests the full disk and the swept area for visibility, adjacency and
            // masks. A gap on a continuous permitted slope is scored separately below.
            var footprint = new Footprint(new Anchor(center.Triangle,center.Weights),
                new[] { outline },float.MaxValue,previous == null ? null : new[] { previous.Outline });
            var area = support.Check(footprint,view);
            if (!area.Valid) return null;
            foreach (var p in area.Supports)
            {
                int zone = character.Layout.Support.Owner(p.Triangle)-1;
                if (character.Zones[zone].Id == "glabella") return null;
            }

            int count = 0;
            for (int i = 0; i < Supports; i++)
            {
                var point = next.Points[i];
                var pixel = Pixel(point);
                if (input.FirstButton(px,pixel) <= 1 ||
                    input.FirstButton(pixel,Pixel(next.Points[(i+1)%Supports])) <= 1 ||
                    !Hit(pixel,out var surface,rim:true)) return null;
                if (!Facing(surface,view.ScreenPointToRay(pixel)) || Vector3.Dot(surface.Normal,n) < FaceContact.MinCosine ||
                    (point-surface.Position).sqrMagnitude > Gap*Gap) continue;
                count++;
                next.Mask |= 1 << i;
            }
            next.Seal = (float)count/Supports;
            next.Suction = Mathf.Clamp01((count-16)/8f);
            return next;
        }

        PartKey? Pick(Ring next, PartKey? previous, out float applied, out Vector3 mouth)
        {
            applied = 0;
            mouth = default;
            if (next.Suction == 0) return null;
            var layout = character.Layout;
            var session = character.Loop;
            var origin = next.Center;
            PartKey? best = null;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < layout.Count; i++)
            {
                var pore = layout[i];
                var offset = pore.Position-origin.Position;
                float z = Vector3.Dot(offset,origin.Normal);
                float r = (offset-z*origin.Normal).magnitude;
                if (r >= Radius || Mathf.Abs(z) > Gap ||
                    Vector3.Dot(origin.Normal,pore.Normal) < FaceContact.MinCosine) continue;
                var key = new PartKey(session.Current.Run,pore.Id,0);
                if (!session.TryRead(key,out var part) || !part.Linked ||
                    part.Kind is not (1 or 9) || part.Origin == "glabella") continue;
                bool keep = previous.HasValue && previous.Value.Equals(key);
                if (!keep && (r > nearest+EpsilonM ||
                    Mathf.Abs(r-nearest) <= EpsilonM && best.HasValue && pore.Id >= best.Value.Id)) continue;
                var shape = session.ShapeFor(pore.Id);
                // Bound the entire body before separation. At zero neck radius
                // the K5 filament has its largest cross-section.
                float body = part.Kind == 1 ? (float)shape.MouthDiameterMeters*.5f :
                    (float)shape.PortionRadiusM*Mathf.Sqrt(2.4f) + part.Bend.Length();
                float radius = Mathf.Max(layout.SiteRadiiM[i],body);
                if (r + radius + (keep ? 0 : EntryMarginM) > Radius+EpsilonM ||
                    !Hit(Pixel(pore.Position),out var actual) ||
                    (actual.Position-pore.Position).sqrMagnitude > .00005f*.00005f) continue;
                best = key;
                mouth = pore.Position;
                nearest = r;
                if (keep) break;
            }
            if (best.HasValue) applied = next.Suction*Mathf.Clamp01(1-nearest*nearest/(Radius*Radius));
            return best;
        }

        static Drive Lost(PartKey key) => new(key,ToolCode.Vacuum,valid:false);

        void Travel(in ToolSpan span, PartKey key, bool lost, float applied, ToolFrame output)
        {
            if (span.To <= span.From || !Matches(span.View)) return;
            float end = applied;
            if (lost)
            {
                // Only the visible prefix still carries the old target. Resolve
                // its last supported position before K3 can close a deadline.
                double lo = 0, hi = 1;
                end = lastApplied;
                while ((hi-lo)*(span.To-span.From) > 1e-9)
                {
                    double t = (lo+hi)*.5;
                    if (t == lo || t == hi) break;
                    var point = Vector2.Lerp(lastPixel,span.WorkingPx[0],(float)t);
                    var sample = Seat(span.Support,point,ring);
                    if (sample != null && Pick(sample,key,out float weight,out _) is PartKey match && match.Equals(key))
                    {
                        lo = t;
                        end = weight;
                    }
                    else hi = t;
                }
                output.LostAt = Math.Min(span.To,Math.Max(span.From+1e-9,span.From+(span.To-span.From)*hi));
            }
            output.Travel = new Drive(key,ToolCode.Vacuum,p:.5*(lastApplied+end),c:1);
        }

        static bool Waiting(Vector3? anchor, Ring sample) => anchor.HasValue &&
            Vector3.Distance(anchor.Value,sample.Center.Position) <= EntryMarginM+EpsilonM;

        void Enter(in ToolSpan span, PartKey key, float applied, Vector3? anchor, ToolFrame output)
        {
            double lo = 0, hi = 1;
            float start = applied;
            while ((hi-lo)*(span.To-span.From) > 1e-9)
            {
                double t = (lo+hi)*.5;
                if (t == lo || t == hi) break;
                var point = Vector2.Lerp(lastPixel,span.WorkingPx[0],(float)t);
                var sample = Seat(span.Support,point,ring);
                if (sample != null && !Waiting(anchor,sample) &&
                    Pick(sample,null,out float weight,out _) is PartKey match && match.Equals(key))
                {
                    hi = t;
                    start = weight;
                }
                else lo = t;
            }
            double at = Math.Max(span.From+1e-9,span.From+(span.To-span.From)*hi);
            if (at < span.To && !ToolDriver.SameStamp(at,span.To))
                output.Entry = (at,new Drive(key,ToolCode.Vacuum,p:.5*(start+applied),c:1),mount.Value);
        }

        // Head-local guide from the actual mouth to the axis, then around the
        // collar. F5 animates the accepted body, K2 already owns its final seat.
        static Vector3[] Path(Ring sample, Vector3 mouth)
        {
            const int bends = 6;
            var points = new Vector3[Supports+bends+3];
            sample.Points.CopyTo(points,0);
            points[Supports] = mouth;
            for (int i=0; i<=bends; i++)
            {
                float angle = Mathf.PI*.5f*i/bends;
                points[Supports+1+i] = sample.Center.Position +
                    Radius*(sample.Center.Normal*(1+Mathf.Sin(angle)) + sample.Axis*(1-Mathf.Cos(angle)));
            }
            points[^1] = points[^2]+sample.Axis*Radius;
            return points;
        }

        public void Process(in ToolSpan span, ToolFrame output)
        {
            var phase = span.Current[0].Phase;
            // Same-stamp Began + Moved is represented by the last sample.
            if (phase == Phase.Began || span.Previous.Length == 0)
            {
                ring = null;
                waitAt = null;
                selected = null;
            }
            if (span.Cancel || phase == Phase.Ended && span.WorkingPx[0].Equals(lastPixel))
            {
                selected = null;
                ring = null;
                return;
            }

            var old = selected;
            var px = span.WorkingPx[0];
            bool same = phase == Phase.Stationary || px.Equals(lastPixel);
            var next = !Matches(span.View) ? null : same && ring != null ? ring : Seat(span.Support,px,ring);
            float applied = 0;
            var anchor = waitAt;
            if (next != null && !Waiting(anchor,next)) waitAt = null;
            Vector3 mouth = default;
            selected = next != null && !waitAt.HasValue ? Pick(next,old,out applied,out mouth) : null;
            bool changed = !Nullable.Equals(old,selected);
            if (old.HasValue && !same) Travel(span,old.Value,changed,applied,output);
            bool finishing = output.LostAt is double loss && output.Travel is Drive travel &&
                character.Loop.Timeline.VacuumFinishesBefore(span.From,travel,loss);
            if (finishing)
            {
                // Keep the accepted key and its guide for presentation. Do not
                // reserve a seat or start an invisible hold for the next part.
                selected = null;
                applied = 0;
                mouth = lastMouth;
            }
            if (selected is PartKey key && !Nullable.Equals(old,selected))
            {
                mount = Carrier == null ? new Mount(key,0,default,System.Numerics.Quaternion.Identity) : Carrier(key);
                if (!mount.HasValue || !mount.Value.Key.Equals(key) ||
                    !character.Loop.CanSeat(mount.Value,Owner.Reservoir))
                {
                    selected = null;
                    applied = 0;
                    output.Reason = "mount";
                }
            }

            if (!old.HasValue && selected.HasValue && !same && ring != null &&
                phase != Phase.Began && span.To > span.From) Enter(span,selected.Value,applied,anchor,output);
            lastApplied = applied;
            if (old.HasValue && changed) output.Drives = new[] { Lost(old.Value) };
            if (selected.HasValue && (changed || !same) && phase != Phase.Ended)
            {
                var load = new Drive(selected.Value,ToolCode.Vacuum,p:applied,c:1);
                output.Drives = old.HasValue && changed ? new[] { Lost(old.Value),load } : new[] { load };
                output.Mounts = new[] { mount.Value };
            }
            lastPixel = px;
            lastMouth = mouth;
            ring = next;
            if (next == null)
            {
                output.Reason = "support";
                output.Poses = new[] { new ToolPose(character.Loop.Current.Run,span.To,ToolCode.Vacuum,
                    null,default,default,default,null,null,0,0,false) };
                return;
            }
            var displayed = finishing ? old : selected;
            output.Poses = new[] { new ToolPose(character.Loop.Current.Run,span.To,ToolCode.Vacuum,displayed,
                next.Center.Position,next.Center.Normal,next.Axis,displayed.HasValue ? Path(next,mouth) : next.Points,
                new[] { next.Seal,next.Suction,next.Suction>0 ? applied/next.Suction : 0,0f,0f,(float)next.Mask },0,
                displayed.HasValue ? mount.Value.CarrierId : 0,true) };
        }

        internal void Committed(List<ToolPose> poses, int first, bool stopped)
        {
            var session = character.Loop;
            PartKey? taken = null;
            for (int i = first; i < session.Transitions.Count; i++)
            {
                var item = session.Transitions[i];
                if (item.Event != EventKind.Collected || item.After != Owner.Reservoir) continue;
                taken = item.Key;
                selected = null;
                if (ring != null) waitAt = ring.Center.Position;
            }
            for (int i = 0; i < poses.Count; i++)
            {
                var pose = poses[i];
                if (pose.Tool != ToolCode.Vacuum) continue;
                if (!pose.Valid || stopped || !Active)
                {
                    if (pose.Valid) poses[i] = new ToolPose(pose.Run,pose.At,ToolCode.Vacuum,
                        null,default,default,default,null,null,0,0,false);
                    Publish(default);
                    continue;
                }
                var f = pose.Factors;
                var key = taken ?? pose.Key;
                if (key.HasValue && session.TryRead(key.Value,out var part))
                {
                    f[3] = (float)part.Volume;
                    f[4] = (float)part.Neck;
                }
                int id = key?.Id ?? 0;
                Publish(new VacuumSample(pose.Center,pose.Normal,f[0],f[1],id,f[1]*f[2],f[3],
                    taken.HasValue,(int)f[5],f[4]));
                taken = null;
            }
        }
    }
}
