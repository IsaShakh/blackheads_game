using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // One session, one finger and at most one PartKey. The ledger owns every transfer.
    public sealed partial class TweezersInput : IToolHandler
    {
        const ToolCode Code = ToolCode.Tweezers;
        const double Dwell = .1, Closing = .1, Flight = 14d/60;
        const float OpenGap = .0016f, PadHalf = .000042f, PadThickness = .00005f, PadHeight = .000035f;
        const float Entry = .00056f, Hold = .00076f, Slack = .00004f, Stretch = .00032f;
        const float SlipSpeed = .024f, Lag = .0038f;
        readonly GestureInput input;
        readonly MeshCollider rest;
        readonly Transform head;
        readonly Camera camera;
        readonly LoopSession session;
        readonly NoseLayout layout;
        readonly SupportQuery support;
        readonly Dictionary<int,Target> sites = new();

        enum Stage { Open, Waiting, Closing, Gripped, Carry, Lost }
        Stage stage;
        PartKey key;
        Target site;
        Section section;
        Seat seat;
        Vector3[][] pads;
        Vector3 rightAtGrip;
        Vector2 start, previous, grip, carriedFrom, carryOrigin;
        Vector3 slip;
        float scale, initialTravel, depth, gap, closure, tension, contact, speed;
        double since, checkedAt;
        bool loaded, reserved, ending;
        // A second Began may be queued at the exact stamp of the first Ended.
        // K3 commits them together, after Process has already reset the new grip.
        (PartKey Key, Seat Seat, ToolPose Pose)? releasing;
        internal bool Active => stage != Stage.Lost;
        internal double Deadline => stage == Stage.Waiting ? since+Dwell :
            stage == Stage.Closing ? since+Dwell+Closing :
            stage == Stage.Gripped ? session.Timeline.TweezersDue(key) : double.PositiveInfinity;
        public ToolPose? ReleasePose { get; private set; }
        public string LastRejection { get; private set; }

        internal TweezersInput(GestureInput input, CharacterSession run, MeshCollider rest, Camera camera,
            SupportQuery support)
        {
            this.input = input;
            session = run.Loop;
            layout = run.Layout;
            this.rest = rest;
            this.camera = camera;
            head = rest.transform;
            this.support = support;
            for (int i=0;i<layout.Count;i++) sites.Add(layout[i].Id,layout[i]);
            session.GroupCommitted += Observe;
        }

        internal void Disconnect() => session.GroupCommitted -= Observe;

        internal int Steps(Vector2 a,Vector2 b,double seconds)
        {
            if (!camera || !head) return 1;
            float z = depth > 0 ? depth : Pixel(Vector3.zero).z;
            float distance = (Local(b,z)-Local(a,z)).magnitude;
            return (int)Math.Clamp(Math.Ceiling(Math.Max(seconds*240-1e-8,distance/.00005f)),1,4096);
        }

        void Observe(Snapshot snapshot)
        {
            if (releasing is { } prior && session.TryRead(prior.Key,out var old) && old.Owner==Owner.InFlight)
            {
                Schedule(prior.Key,prior.Seat,prior.Pose,snapshot.At);
                releasing = null;
            }
            if (!reserved || !session.TryRead(key,out var part)) return;
            if (part.Owner == Owner.Jaws && stage != Stage.Carry)
            {
                stage = Stage.Carry;
                carriedFrom = carryOrigin = previous;
            }
            if (part.Owner != Owner.InFlight) return;
            // Scheduled now, registered by K3 only at L. A pause stops the active clock.
            Schedule(key,seat,Pose(snapshot.At),snapshot.At);
            reserved = false;
        }

        void Schedule(PartKey part, Seat landing, ToolPose pose, double at)
        {
            ReleasePose = pose;
            if (!session.TryLand(landing.At(part,at+Flight)))
                throw new InvalidOperationException("Reserved tweezers landing rejected.");
        }

        static float Opening(in Section s) => Mathf.Min(OpenGap,s.Width+.00012f);

        bool Pick(Vector2 px, double at)
        {
            var ray = camera.ScreenPointToRay(px);
            if (!rest.Raycast(ray,out var hit,camera.farClipPlane)) return false;
            var raw = LoopSupport.Resolve(layout.Support.Geometry,hit);
            var view = -head.InverseTransformVector(ray.direction).normalized;
            if (Vector3.Dot(view,raw.Normal)<.7f) return false;
            float best = float.MaxValue, path = float.MaxValue;
            const float epsilon = 1e-8f;
            foreach (var part in session.Current.Parts)
            {
                if (!part.Linked || !sites.TryGetValue(part.Key.Id,out var candidate) ||
                    Vector3.Dot(view,candidate.Normal)<.7f || !SectionFor(candidate,part,out var sample)) continue;
                float z = Pixel(sample.Center).z;
                float d = Vector3.Distance(Local(px,z),sample.Center);
                // A visible strand cannot lend its pad to an obscured neighbouring group.
                float radius = part.Kind==8 ? .00015f : Entry;
                if (d>radius || d>best+epsilon ||
                    !support.TryDistance(raw,candidate,camera,out float length)) continue;
                if (d>=best-epsilon && (length>path+epsilon || length>=path-epsilon &&
                    (part.Key.Id>key.Id || part.Key.Id==key.Id && part.Key.Part>=key.Part))) continue;
                if (!Pads(candidate,sample,part.Key,Opening(sample),null,out var edges)) continue;
                best = d;
                path = length;
                site = candidate;
                section = sample;
                key = part.Key;
                pads = edges;
                depth = z;
            }
            if (best==float.MaxValue) return false;
            stage = Stage.Waiting;
            start = px;
            since = at;
            scale = Vector3.Distance(Local(px,depth),Local(px+Vector2.up,depth));
            gap = Opening(section);
            return scale>0;
        }

        ToolPose Pose(double at)
        {
            var center = section.Center+slip;
            if (stage == Stage.Carry)
                center = seat.Site.Position + seat.Site.Normal*(seat.Radius+.00035f);
            var edge = section.Across*(gap*.5f);
            return new ToolPose(key.Run,at,Code,key,center,site.Normal,section.Across,
                new[]{center-edge,center+edge,section.Center,seat.Site.Position},
                new[]{closure,tension,contact,gap},speed,0,true);
        }

        void Open(ToolFrame output,double at,string reason,bool lost)
        {
            if (lost && stage is Stage.Gripped or Stage.Carry)
            {
                output.Drives = new[]{new Drive(key,Code,valid:false)};
                if (checkedAt<at && !ToolDriver.SameStamp(checkedAt,at)) output.LostAt = checkedAt;
            }
            if (stage != Stage.Carry) stage = lost ? Stage.Lost : Stage.Open;
            output.Reason = reason;
            LastRejection = reason;
            output.Poses = new[]{new ToolPose(session.Current.Run,at,Code,null,default,default,default,
                null,new[]{0f,0f,0f,OpenGap},0,0,false)};
            loaded = false;
        }

        static float Travel(in PartState p,in Shape shape) => p.Kind switch
        {
            7 => (float)(p.EndAM+p.EndBM),
            8 => (float)(p.Path*shape.Groups[p.Key.Part].DepthM),
            10 => (float)p.Path*.00135f,
            _ => (float)(p.Path*shape.DepthMeters)
        };

        // One projection along each tangent. K5 splits the remaining distance after B.
        Drive Pull(in PartState p, in Shape form, Vector2 delta, Vector2 movement, double dt)
        {
            float lift = Mathf.Max(0,delta.y-Slack);
            float extension = lift-(Travel(p,form)-initialTravel);
            tension = Mathf.Clamp01(extension/Stretch);
            float lateral = Mathf.Abs(delta.x);
            speed = dt>0 ? (float)(Mathf.Abs(movement.x)/dt) : 0;
            // Intersect each finite contact band with the same material section.
            // An error across the opening unloads the receding pad first.
            float across = Vector3.Dot(slip,section.Across);
            float along = Vector3.ProjectOnPlane(slip,section.Across).magnitude;
            float Overlap(float recession) => Mathf.Clamp01(1-along/(2*PadHalf)) *
                Mathf.Clamp01(1-Mathf.Max(0,recession)/PadThickness);
            float overlap = Mathf.Min(Overlap(across),Overlap(-across));
            contact = overlap*Mathf.Clamp01(1-speed/SlipSpeed)*Mathf.Clamp01(1-lateral/Hold);
            slip += rightAtGrip*(movement.x*(1-contact));
            if (extension>Lag) contact = 0;
            var pull = site.Normal*lift+rightAtGrip*delta.x;
            float Along(Vector3 axis) => lift>0 ? Mathf.Clamp01(Vector3.Dot(pull.normalized,axis)) : 0;
            if (p.Kind==7)
            {
                var advance = site.Normal*(lift-Mathf.Max(0,delta.y-movement.y-Slack))+rightAtGrip*movement.x;
                double Distance(Vector3 axis) => Math.Max(0,Vector3.Dot(advance,axis));
                return new Drive(key,Code,t:tension,c:contact,intervalSeconds:dt,
                    distanceM:Distance(p.EndBM < form.HiddenBM ? section.Axis : section.AfterB),
                    distanceAfterBM:Distance(section.AfterB));
            }
            float aligned = contact*Along(section.Axis);
            return new Drive(key,Code,p:p.Kind<=6 ? tension*aligned : 0,t:tension,c:aligned,
                jawOpeningMeters:OpenGap,freeCorner:p.Kind==10);
        }

        public void Process(in ToolSpan span,ToolFrame output)
        {
            var px = span.WorkingPx[0];
            bool begin = span.Current[0].Phase==Phase.Began;
            ending = span.Cancel || span.Current[0].Phase==Phase.Ended;
            if (begin)
            {
                if (reserved) releasing = (key,seat,Pose(span.To));
                stage = Stage.Open;
                LastRejection = null;
                closure = tension = contact = speed = depth = 0;
                slip = default;
                loaded = false;
                seat = default;
                reserved = false;
                previous = px;
            }
            double at = span.To, dt = at-span.From;
            checkedAt = at;
            if (span.Cancel && !span.VisiblePrefix) return;
            if (stage==Stage.Lost || !camera || !rest || !rest.enabled || !head ||
                rest.sharedMesh!=layout.RestMesh || !camera.worldToCameraMatrix.Equals(span.View.View) ||
                !camera.projectionMatrix.Equals(span.View.Projection) || !head.localToWorldMatrix.Equals(span.View.HeadToWorld))
            {
                Open(output,at,LastRejection ?? "lost",true);
                return;
            }
            if (stage==Stage.Open && !Pick(px,at))
            {
                Open(output,at,"section",false);
                return;
            }
            var movement = (px-previous)*scale;
            previous = px;
            if (stage==Stage.Carry)
            {
                var offset = Local(px,depth)-Local(carriedFrom,depth);
                if (!span.Cancel)
                {
                    if ((Local(px,depth)-Local(carryOrigin,depth)).magnitude>.003f ||
                        !TrySeat(seat.Site.Position+offset,true,out var next))
                    {
                        Open(output,at,"carry",true);
                        return;
                    }
                    if (offset.sqrMagnitude>1e-16f)
                    {
                        seat = next;
                        carriedFrom = px;
                    }
                }
                output.Poses = new[]{Pose(at)};
                return;
            }

            if (!session.TryRead(key,out var part) || !part.Linked)
            {
                Open(output,at,"owner",true);
                return;
            }
            var shape = session.ShapeFor(key.Id);
            // Preview the linked boundary before submitting any new load. Only K3 can detach.
            if (loaded && dt>0 && part.Kind!=7)
                checkedAt = session.Timeline.PreviewTweezers(span.From,at,null,ref part);
            if (!SectionFor(site,part,out var visible) || Vector3.Dot(visible.Across,section.Across)<=0)
            {
                Open(output,at,"side",true);
                return;
            }
            section = visible;
            if (stage is Stage.Waiting or Stage.Closing)
            {
                float distance = Vector3.Distance(Local(px,depth),section.Center);
                if ((px-start).magnitude*scale>Entry || distance>Hold)
                {
                    Open(output,at,"drift",stage==Stage.Closing);
                    return;
                }
                double elapsed = at-since;
                if (elapsed+5e-10>=Dwell) stage = Stage.Closing;
                closure = Mathf.SmoothStep(0,1,(float)((elapsed-Dwell)/Closing));
                gap = Mathf.Lerp(Opening(section),section.Width,closure);
                if (elapsed+5e-10>=Dwell+Closing)
                {
                    stage = Stage.Gripped;
                    grip = px;
                    initialTravel = Travel(part,shape);
                    rightAtGrip = Vector3.ProjectOnPlane(head.InverseTransformVector(camera.transform.right),site.Normal).normalized;
                    if (!Reserve()) { Open(output,at,"landing",true); return; }
                    reserved = true;
                }
            }
            if (stage==Stage.Gripped)
            {
                gap = section.Width;
                if (!TrySeat(seat.Site.Position,false,out _)) { Open(output,at,"landing",true); return; }
                var drive = Pull(part,shape,(px-grip)*scale,movement,dt);
                if (contact<=0) { Open(output,at,"slip",true); return; }
                if (part.Kind==7)
                {
                    if (loaded && dt>0)
                    {
                        output.Travel = drive;
                        checkedAt = session.Timeline.PreviewTweezers(span.From,at,drive,ref part);
                        if (!SectionFor(site,part,out var next) || Vector3.Dot(next.Across,section.Across)<=0)
                        {
                            Open(output,at,"side",true);
                            return;
                        }
                        section = next;
                        gap = section.Width;
                    }
                    drive = new Drive(key,Code,intervalSeconds:1);
                }
                if (!ending && (part.Kind==7 || drive.T>0 || loaded))
                {
                    output.Drives = new[]{drive};
                    loaded = true;
                }
            }
            LastRejection = null;
            if (!Pads(site,section,key,gap,pads,out var nextPads))
            {
                Open(output,at,LastRejection ?? "pad",true);
                return;
            }
            pads = nextPads;
            output.Poses = new[]{Pose(at)};
        }

        internal void Committed(List<ToolPose> poses)
        {
            releasing = null;
            if (ending || stage==Stage.Carry && !reserved)
            {
                ending = reserved = false;
                stage = Stage.Lost;
                loaded = false;
                return;
            }
            if (stage!=Stage.Carry || poses.Count==0 || poses[^1].Tool!=Code || !poses[^1].Valid) return;
            tension = 0;
            poses[^1] = Pose(poses[^1].At);
        }
    }
}
