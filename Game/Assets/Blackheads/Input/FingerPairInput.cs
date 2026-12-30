using System;
using Blackheads.Session;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;

namespace Blackheads.Gestures
{
    // One gesture owns one pair of touch IDs and at most one material key.
    public sealed partial class FingerPairInput : IToolHandler
    {
        const double MinDistance = .006, Jitter = .00005, SlipSpeed = .04;
        Seat start, previous;
        int left;
        bool broken;
        PartKey? key;
        double minimum, pressure, aim;
        public string LastRejection { get; private set; }

        void Reject(in ToolSpan span,ToolFrame output,string reason)
        {
            if (key.HasValue)
            {
                output.LostAt ??= span.From;
                output.Drives = new[]{new Drive(key.Value,Tool.Fingers,valid:false)};
            }
            key = null;
            broken = true;
            if (reason!=null) output.Reason = LastRejection = reason;
            output.Poses = new[]{new ToolPose(span.Character.Loop.Current.Run,span.To,Tool.Fingers,null,
                default,default,default,null,null,0,0,false)};
        }

        // Test the open window in material coordinates. Keep the original key
        // through the wider hold radius. Do not silently pass a squeeze to a neighbour.
        bool Select(in ToolSpan span,Seat seat,bool entering,out double alignment)
        {
            alignment = 0;
            var loop = span.Character.Loop;
            var layout = span.Character.Layout;
            double best = entering ? .8*.8 : 1;
            PartKey? next = null;
            for (int i=0;i<layout.Count;i++)
            {
                var site = layout[i];
                if (!entering && site.Id!=key?.Id) continue;
                var delta = site.Position-seat.Middle.Position;
                var partKey = new PartKey(loop.Current.Run,site.Id,0);
                if (!loop.TryRead(partKey,out var part) || !part.Linked) continue;
                var role = SkinRules.Get(Tool.Fingers,part.Kind);
                if (role!=Role.Direct && !(role==Role.Conditional && part.AccessB)) continue;
                var shape = loop.ShapeFor(site.Id);
                double radius = Math.Max(layout.SiteRadiiM[i],Math.Max(shape.BodyWidthM,shape.MouthDiameterMeters)*.5);
                double rx = seat.Distance*.5-LongRadius-radius;
                double ry = CrossRadius-radius;
                if (rx<=0 || ry<=0 || Vector3.Dot(site.Normal,seat.Middle.Normal)<.7f) continue;
                double x = Math.Round(Vector3.Dot(delta,seat.Axis),7)/rx;
                double y = Math.Round(Vector3.Dot(delta,seat.Across),7)/ry;
                double rho2 = x*x+y*y;
                if (rho2>=1 || rho2>best+1e-8 ||
                    (Math.Abs(rho2-best)<=1e-8 && (!next.HasValue || site.Id>=next.Value.Id))) continue;
                if (!span.Support.TryDistance(seat.Middle,site,camera,out _)) continue;
                next = partKey;
                best = rho2;
                minimum = Math.Max(MinDistance,2*(LongRadius+radius+.00012));
            }
            if (!next.HasValue) return false;
            key = next;
            alignment = (1-best)*(1-best);
            return true;
        }

        static Drive Travel(PartKey key,double p0,double p1,double dt)
        {
            // Integrate both signs of pressure change on the common motion
            // clock so a threshold or an exit may fall inside this interval.
            if (p1>p0+1e-9)
            {
                double offset = dt*p0/(p1-p0);
                return new Drive(key,Tool.Fingers,p:p1,c:1,rampSeconds:dt+offset,rampElapsed:offset);
            }
            if (p0>p1+1e-9)
                return new Drive(key,Tool.Fingers,p:p0,c:1,fallSeconds:dt*p0/(p0-p1));
            return new Drive(key,Tool.Fingers,p:p1,c:1);
        }

        string CheckMove(in ToolSpan span,Seat seat,out double alignment)
        {
            alignment = 0;
            if (!Fit(span,seat)) return "support";
            if (Vector3.Dot(start.Axis,seat.Axis)<.0001f) return "turn";
            if (seat.Distance<minimum) return "span";
            if (key.HasValue && !Select(span,seat,false,out alignment)) return "window";
            return null;
        }

        // Clip the measured step at the first lost support. Do not feed
        // the previous stationary pressure through the invalid remainder.
        double Prefix(in ToolSpan span,string reason,ref Seat seat,ref double alignment)
        {
            if (!key.HasValue || span.To<=span.From) return 0;
            double low = 0, high = 1;
            if (reason=="span")
            {
                if (previous.Distance<=minimum) return 0;
                high = (previous.Distance-minimum)/(previous.Distance-seat.Distance);
            }
            for (int i=0;i<15;i++)
            {
                double f = i==0 && reason=="span" ? high : (low+high)*.5;
                var points = new Vector2[2];
                for (int j=0;j<2;j++)
                    points[j] = Vector2.Lerp(previous.Pixels[j],span.WorkingPx[j],(float)f);
                var step = new ToolSpan(span.From,span.From+(span.To-span.From)*f,span.Previous,span.Current,
                    span.View,span.Tool,false,points,span.Character,span.Support);
                var candidate = new Seat();
                if (CheckMove(step,candidate,out double a)!=null) high = f;
                else
                {
                    seat = candidate;
                    alignment = a;
                    low = f;
                    if (low==high) break;
                }
            }
            return (span.To-span.From)*low;
        }

        public void Process(in ToolSpan span,ToolFrame output)
        {
            if (!input || !input.isActiveAndEnabled || span.Cancel && !span.VisiblePrefix &&
                span.Previous.Length==span.Current.Length &&
                span.Previous[0].Px==span.Current[0].Px && span.Previous[^1].Px==span.Current[^1].Px)
            {
                key = null;
                return;
            }
            if (span.Current.Length==1)
            {
                key = null;
                if (!Matches(span.View,span.Character.Layout) || !Ray(span,0,out var hover))
                {
                    Reject(span,output,"hover");
                    return;
                }
                output.Poses = new[]{new ToolPose(span.Character.Loop.Current.Run,span.To,Tool.Fingers,null,
                    hover.Position,hover.Normal,default,new[]{hover.Position},Array.Empty<float>(),0,0,true)};
                return;
            }

            var px = span.WorkingPx;
            bool entering = span.Previous.Length!=2;
            if (entering)
            {
                previous = null;
                broken = false;
                LastRejection = null;
                key = null;
                pressure = aim = 0;
                minimum = MinDistance;
                left = px[0].x==px[1].x ? (px[0].y<=px[1].y ? 0 : 1) : (px[0].x<px[1].x ? 0 : 1);
            }
            if (broken || !Matches(span.View,span.Character.Layout))
            {
                Reject(span,output,broken ? null : "view");
                return;
            }
            bool still = !entering && previous.Pixels[0].Equals(px[0]) && previous.Pixels[1].Equals(px[1]);
            var seat = still ? previous : new Seat();
            double alignment = aim, dt = span.To-span.From;
            string loss = null;
            if (still)
            {
                // Rest geometry, both rays and the view are unchanged. Only
                // overlay controls can enter these already verified patches.
                foreach (var patch in seat.Patches)
                    if (!Clear(span.View,patch))
                    {
                        Reject(span,output,"ui");
                        return;
                    }
            }
            else if (entering)
            {
                if (!Fit(span,seat))
                {
                    Reject(span,output,"support");
                    return;
                }
                start = previous = seat;
                Select(span,seat,true,out alignment);
                if (start.Distance<=minimum)
                {
                    Reject(span,output,"span");
                    return;
                }
            }
            else if ((loss = CheckMove(span,seat,out alignment))!=null)
            {
                dt = Prefix(span,loss,ref seat,ref alignment);
                output.LostAt = span.From+dt;
                if (ToolDriver.SameStamp(span.From,span.From+dt))
                {
                    Reject(span,output,loss);
                    return;
                }
            }

            double shortening = Math.Max(0,start.Distance-seat.Distance);
            double closure = Math.Min(1,shortening/(start.Distance-minimum));
            double shift = Math.Round(Vector3.Dot(seat.Middle.Position-start.Middle.Position,seat.Axis),7);
            double bias = shortening==0 ? 0 : Math.Clamp(2*shift/Math.Max(shortening,Jitter),-1,1);
            double a = closure/(1+Math.Max(0,-bias));
            double b = closure/(1+Math.Max(0,bias));
            double load = a+b>0 ? 2*a*b/(a+b) : 0;
            var da = seat.A.Position-previous.A.Position;
            var db = seat.B.Position-previous.B.Position;
            double slip = Math.Abs(Vector3.Dot(da+db,seat.Axis))+
                Math.Abs(Vector3.Dot(da,seat.Across))+Math.Abs(Vector3.Dot(db,seat.Across));
            double speed = dt>0 && slip>2e-7 ? Math.Round(slip*.5,7)/dt : 0;
            double grip = 1/(1+speed/SlipSpeed);
            if (!still && key is PartKey target)
            {
                double p0 = pressure*aim*grip;
                double p1 = load*alignment*grip;
                if (dt>0 && (p0>0 || p1>0)) output.Travel = Travel(target,p0,p1,dt);
                if (loss==null && (p1>0 || pressure>0))
                    output.Drives = new[]{new Drive(target,Tool.Fingers,p:load*alignment,c:1)};
            }
            if (loss!=null)
            {
                Reject(span,output,loss);
                return;
            }
            output.Poses = new[]{new ToolPose(span.Character.Loop.Current.Run,span.To,Tool.Fingers,key,
                seat.Middle.Position,seat.Middle.Normal,seat.Axis,seat.Points,
                new[]{(float)a,(float)b,(float)bias,(float)(alignment*grip)},(float)speed,0,true)};
            previous = seat;
            pressure = load;
            aim = alignment;
        }

        // Seats are immutable once fitted. A display sample may read them
        // but must never become the origin of the next measured movement.
        internal ToolFrame Preview(in ToolSpan span)
        {
            var sample = (FingerPairInput)MemberwiseClone();
            var output = new ToolFrame();
            sample.Process(span,output);
            return output;
        }

        internal ToolPose Committed(in ToolPose pose,LoopSession session)
        {
            if (pose.Key is not PartKey target ||
                session.TryRead(target,out var part) && part.Linked) return pose;
            key = null;
            broken = true;
            return new ToolPose(pose.Run,pose.At,Tool.Fingers,null,default,default,default,null,null,0,0,false);
        }
    }
}
