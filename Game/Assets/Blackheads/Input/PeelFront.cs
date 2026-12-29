using System;
using System.Collections.Generic;
using Blackheads.Session;

namespace Blackheads.Gestures
{
    // An event is a slack boundary, cell edge, first contact, release or slope limit.
    // Time is shared between both rows. A leading row may slow down but never pulls its neighbour.
    internal sealed class PeelFront
    {
        const double PullSpeed = .020, FrontSpeed = .010, Resistance = .3;
        const double Skew = .35, MaxLead = StripSheet.RowWidth*.95;
        const double Length = StripSheet.Columns*StripSheet.Step, Epsilon = 1e-11;
        internal readonly Line[] Lines = { new(), new() };

        internal sealed class Line
        {
            internal double Position, Slack, Tension, Start, Speed, Next;
            internal readonly List<Grip> Contacts = new();

            internal void Command(double from,double dt,double movement)
            {
                Start = double.PositiveInfinity;
                Tension = 0;
                foreach (var grip in Contacts) grip.Until = -1;
                if (movement<=Slack)
                {
                    Slack = Math.Min(Position,Slack-movement);
                    return;
                }
                Start = from+dt*Slack/movement;
                Slack = 0;
                Tension = Math.Min(1,movement/(dt*PullSpeed));
                if (Tension>.9999) Tension = 1;
            }
        }

        internal sealed class Grip
        {
            internal readonly Mount Seat;
            internal readonly double U, Alignment, Radius;
            internal double Until;
            internal bool Entered, Missed;
            internal Grip(Mount seat,double alignment,double radius)
            {
                Seat = seat;
                U = Math.Round(seat.LocalM.X,7);
                Alignment = alignment;
                Radius = radius;
            }
        }

        internal void Relax()
        {
            foreach (var line in Lines) line.Tension = 0;
        }

        internal void Add(Mount seat,double alignment,double radius)
        {
            int row = seat.LocalM.Y<=0 ? 0 : 1;
            Lines[row].Contacts.Add(new Grip(seat,alignment,radius));
        }

        // Calculate only a proposal. K3 decides the actual owner, including a
        // cancellation at the exact exit. The next interval reads the ledger again.
        static void Catch(StripSheet sheet,LoopSession session,Grip grip,double tension,
            double at, ToolFrame output)
        {
            var key = grip.Seat.Key;
            grip.Until = at;
            if (grip.Missed || !session.TryRead(key,out var part) || !part.Linked) return;
            var shape = session.ShapeFor(key.Id);
            double c = sheet.Coverage(grip.U,grip.Seat.LocalM.Y,grip.Radius);
            double transfer = c*grip.Alignment;
            double threshold = part.Kind==8 ? shape.Groups[key.Part].Threshold : shape.Threshold;
            if (c<=(grip.Entered ? .25 : .5) || transfer<=threshold)
            {
                grip.Missed = true;
                return;
            }
            grip.Entered = true;
            var drive = new Drive(key,ToolCode.Strip,p:part.Kind==1 ? tension*transfer : 0,
                t:tension,c:transfer,freeCorner:part.Kind==10);
            var step = TargetMotion.Advance(part,drive,shape,double.MaxValue);
            grip.Until = step.Destination==Owner.Strip
                ? at+Math.Max(1e-9,Math.Round(step.ConsumedSeconds,9,MidpointRounding.AwayFromZero))
                : double.PositiveInfinity;
            output.StripLoads.Add((at,drive,grip.Seat));
        }

        void Prepare(int row,StripSheet sheet,LoopSession session,double at,ToolFrame output,ref double next)
        {
            var line = Lines[row];
            line.Speed = 0;
            if (line.Position>=Length-Epsilon) return;
            if (line.Start>at+Epsilon) { next = Math.Min(next,line.Start); return; }
            int col = Math.Min(StripSheet.Columns-1,(int)((line.Position+Epsilon)/StripSheet.Step));
            double r = Resistance*sheet.Contact[row,col];
            if (line.Tension<=r) return;
            line.Next = (col+1)*StripSheet.Step;
            double blocked = at;
            foreach (var grip in line.Contacts)
            {
                if (grip.Missed || grip.U<line.Position-Epsilon) continue;
                if (grip.U>line.Position+Epsilon)
                {
                    line.Next = Math.Min(line.Next,grip.U);
                    continue;
                }
                if (grip.Until<0) Catch(sheet,session,grip,line.Tension,at,output);
                blocked = Math.Max(blocked,grip.Until);
            }
            if (blocked>at+Epsilon) { next = Math.Min(next,blocked); return; }
            line.Speed = FrontSpeed*(line.Tension-r)/(1-r);
        }

        internal double Advance(in ToolSpan span,ToolFrame output,StripSheet sheet,StripInput input,
            double along,double across)
        {
            double at = span.From, dt = span.To-at;
            if (dt<=0 || !double.IsFinite(along) || !double.IsFinite(across)) return double.PositiveInfinity;
            double skew = Skew*Math.Clamp(across,-Math.Abs(along),Math.Abs(along));
            Lines[0].Command(at,dt,along-skew);
            Lines[1].Command(at,dt,along+skew);
            output.StripLoads = new();
            // A cancellation exactly at the last edge keeps the length, not
            // the flip. Require a fresh positive pull after taking up slack.
            if (Lines[0].Position>=Length-Epsilon && Lines[1].Position>=Length-Epsilon)
            {
                double resume = Math.Max(Lines[0].Start,Lines[1].Start);
                for (int i=0;i<Lines.Length;i++)
                    if (Lines[i].Tension<=Resistance*sheet.Contact[i,StripSheet.Columns-1])
                        return double.PositiveInfinity;
                return resume<span.To ? resume : double.PositiveInfinity;
            }
            while (at<span.To-Epsilon)
            {
                double next = span.To;
                for (int i=0;i<Lines.Length;i++) Prepare(i,sheet,span.Character.Loop,at,output,ref next);
                for (int i=0;i<Lines.Length;i++)
                {
                    var line = Lines[i];
                    var other = Lines[1-i];
                    double relative = line.Speed-other.Speed;
                    if (relative<=0) continue;
                    double margin = MaxLead-(line.Position-other.Position);
                    if (margin<=Epsilon) line.Speed = other.Speed;
                    else next = Math.Min(next,at+margin/relative);
                }
                foreach (var line in Lines)
                    if (line.Speed>0) next = Math.Min(next,at+(line.Next-line.Position)/line.Speed);
                if (next<=at) break;
                double visible = input.VisibleTravel(sheet,Lines[0].Position+Lines[1].Position,
                    (next-at)*(Lines[0].Speed+Lines[1].Speed));
                if (visible<1)
                {
                    next = at+(next-at)*visible;
                    output.LostAt = next;
                }
                foreach (var line in Lines)
                    line.Position = Math.Min(Length,line.Position+(next-at)*line.Speed);
                if (visible<1) break;
                at = next;
                if (Lines[0].Position>=Length-Epsilon && Lines[1].Position>=Length-Epsilon) return at;
            }
            return double.PositiveInfinity;
        }
    }
}
