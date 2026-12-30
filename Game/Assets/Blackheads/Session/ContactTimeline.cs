using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    public enum ActionKind { Load, Confirm, Cross, Release, Pickup }

    // A Load starts at its timestamp and lasts until the next sample or end.
    // P is effective load after alignment. Optional ramp rises from zero to P.
    public readonly struct Drive
    {
        public readonly PartKey Key;
        public readonly ToolCode Tool;
        public readonly double P, T, C, DistanceM, RampSeconds, RampElapsed, JawOpeningMeters;
        // A measured unloading segment extrapolates from P to zero in FallSeconds.
        // Its next sample replaces this drive at the physical endpoint.
        public readonly double FallSeconds;
        public readonly ActionKind Action;
        public readonly bool Valid, CenterCrossed, EdgeReachable, FreeCorner;
        // Finite travel of 07, projected on each tangent over the same whole interval.
        public readonly double IntervalSeconds, DistanceAfterBM;
        // Physical seconds per open K3 second for a measured blade segment delivered late.
        public readonly double MeasuredRate;
        public readonly Vector3? Bend;

        public Drive(PartKey key, ToolCode tool, double p = 0, double t = 0, double c = 0,
            double distanceM = 0, ActionKind action = ActionKind.Load, bool valid = true,
            bool centerCrossed = false, bool edgeReachable = false, double rampSeconds = 0,
            double jawOpeningMeters = 0, double intervalSeconds = 0, double distanceAfterBM = 0,
            Vector3? bend = null, bool freeCorner = false, double rampElapsed = 0, double measuredRate = 1,
            double fallSeconds = 0)
        {
            Key = key;
            Tool = tool;
            P = p;
            T = t;
            C = c;
            DistanceM = distanceM;
            IntervalSeconds = intervalSeconds;
            DistanceAfterBM = distanceAfterBM;
            FreeCorner = freeCorner;
            Bend = bend;
            MeasuredRate = measuredRate;
            FallSeconds = fallSeconds;
            Action = action;
            JawOpeningMeters = jawOpeningMeters;
            Valid = valid && jawOpeningMeters >= 0 && double.IsFinite(jawOpeningMeters) &&
                p >= 0 && p <= 1 && t >= 0 && t <= 1 && c >= 0 && c <= 1 &&
                distanceM >= 0 && double.IsFinite(distanceM) && rampSeconds >= 0 && double.IsFinite(rampSeconds) &&
                rampElapsed >= 0 && rampElapsed <= rampSeconds && (rampElapsed == 0 || tool is ToolCode.Loop or ToolCode.Fingers) &&
                (fallSeconds==0 || tool==ToolCode.Fingers && rampSeconds==0 &&
                    fallSeconds>0 && double.IsFinite(fallSeconds)) &&
                intervalSeconds >= 0 && double.IsFinite(intervalSeconds) &&
                (measuredRate == 1 || tool == ToolCode.Spatula && action == ActionKind.Load &&
                    measuredRate > 0 && double.IsFinite(measuredRate)) &&
                distanceAfterBM >= 0 && double.IsFinite(distanceAfterBM) &&
                (!bend.HasValue || float.IsFinite(bend.Value.LengthSquared()));
            CenterCrossed = centerCrossed;
            EdgeReachable = edgeReachable;
            RampSeconds = rampSeconds;
            RampElapsed = rampElapsed;
        }
    }

    public readonly struct MotionStep
    {
        public readonly PartState State;
        public readonly double ConsumedSeconds;
        public readonly Owner? Destination;

        public MotionStep(PartState state, double consumedSeconds, Owner? destination = null) =>
            (State, ConsumedSeconds, Destination) = (state, consumedSeconds, destination);
    }

    // Recorded at the calculation boundary, before ownership changes, never on a render tick.
    public readonly struct DriveTrace
    {
        public readonly double InputAt, At;
        public readonly Drive Input;
        public readonly Mount? Mount;
        public readonly PartState State;
        public readonly bool CanScrapeFromRest;
        public readonly string Reason;

        internal DriveTrace(double inputAt, double at, Drive input, Mount? mount, PartState state,
            bool direct, string reason) =>
            (InputAt, At, Input, Mount, State, CanScrapeFromRest, Reason) =
            (inputAt, at, input, mount, state, direct, reason);
    }

    // One active clock per run. Push every sample on a boundary before closing it with Flush.
    public sealed class ContactTimeline
    {
        internal const double Hz = 1_000_000_000d;
        private readonly LoopSession session;
        private readonly List<Sample> inputs = new();
        private readonly List<Hold> holds = new();
        private readonly List<PartChange> changes = new();
        private readonly HashSet<PartKey> lost = new();
        private readonly Dictionary<PartKey, Sample> loads = new();
        private readonly HashSet<PartKey> released = new();
        private long closed = -1;
        private bool stopped, flushing;
        internal bool HasHistory { get; private set; }
        public double ActiveSeconds => Math.Max(0, closed) / Hz;
        public event Action<DriveTrace> DriveRecorded;
        public event Action<double> Cancelled;

        internal ContactTimeline(LoopSession session) => this.session = session;
        internal void Stop() => stopped = true;
        internal bool IsFuture(double at) => HasHistory && Stamp(at) > closed;

        private readonly struct Sample
        {
            internal readonly long At;
            internal readonly double InputAt;
            internal readonly Drive Input;
            internal readonly Mount? Mount;
            internal readonly Func<Mount?> Bind;

            internal Sample(long at, double inputAt, Drive input, Mount? mount, Func<Mount?> bind = null) =>
                (At, InputAt, Input, Mount, Bind) = (at, inputAt, input, mount, bind);
        }

        // Evaluate the integral from the original knot, never from the previous display frame.
        private readonly struct Hold
        {
            internal readonly Sample Start;
            internal readonly long Due;
            private readonly PartState initial;
            private readonly Shape shape;
            private readonly MotionStep completion;

            internal Hold(in Sample start, in PartState part, in Shape profile)
            {
                Start = start;
                initial = part;
                shape = profile;
                // Ask the same solver for the end of this constant/ramped load. A stall has no deadline.
                completion = TargetMotion.Advance(part, start.Input, profile, double.MaxValue);
                double ticks = completion.ConsumedSeconds / start.Input.MeasuredRate * Hz;
                Due = !completion.Destination.HasValue || ticks >= long.MaxValue - start.At ? long.MaxValue :
                    start.At + Math.Max(1L, (long)Math.Round(ticks, MidpointRounding.AwayFromZero));
            }

            // Only the timestamp is rounded. Reintegrating up to that rounded value can lose
            // a sub-nanosecond remainder and schedule the same deadline indefinitely.
            internal MotionStep Advance(long at) => at == Due ? completion :
                TargetMotion.Advance(initial, Start.Input, shape, (at - Start.At) / Hz * Start.Input.MeasuredRate);

            internal bool LosesSupport(in PartState part, in Sample next) =>
                next.Input.Tool != Start.Input.Tool || ((next.Input.P > 0 || initial.Kind >= 7) &&
                    (!TargetMotion.CanLoad(part, next.Input, shape, out var to) ||
                     !PartLedger.ValidTransfer(new PartChange(part, to, next.Mount), false)));

            internal bool LosesPressure(in Drive next) => TargetMotion.LosesPressure(initial.Kind, next, shape);
        }

        internal static long Stamp(double seconds)
        {
            double ticks = seconds * Hz;
            if (!(ticks >= 0 && ticks < long.MaxValue)) throw new ArgumentOutOfRangeException(nameof(seconds));
            return (long)Math.Round(ticks, MidpointRounding.AwayFromZero);
        }

        internal static double Normalize(double seconds) =>
            seconds >= 0 && seconds * Hz < long.MaxValue ? Stamp(seconds) / Hz : double.NaN;

        public void Push(double at, in Drive input, Mount? mount = null) => Push(at, input, mount, null);

        // Ask the sheet for a provisional mount only once the input group is complete.
        // Registration at L is drained first and cancellation on the same stamp wins.
        public void PushPickup(double at, PartKey key, Func<Mount?> bind) =>
            Push(at, new Drive(key, ToolCode.Tissue, action: ActionKind.Pickup), null,
                bind ?? throw new ArgumentNullException(nameof(bind)));

        void Push(double at, in Drive input, Mount? mount, Func<Mount?> bind)
        {
            if (stopped) return;
            long stamp = Stamp(at);
            if (stamp <= closed || stamp < Stamp(session.Ledger.At))
                throw new ArgumentOutOfRangeException(nameof(at), "Already committed time.");
            if (!session.Ledger.TryRead(input.Key, out _)) return;
            HasHistory = true;
            // A listener can insert a new boundary before already queued future samples.
            int index = inputs.Count;
            while (index > 0 && inputs[index - 1].At > stamp) index--;
            inputs.Insert(index, new Sample(stamp, at, input, mount, bind));
        }

        // Once the next position is known, integrate its travel from the last committed
        // pose. Never reopen a closed stamp, create a grip or overwrite an earlier result.
        public void ContinueLoop(double from, in Drive travel) => ContinueLoad(from,travel,ToolCode.Loop);
        public void ContinueVacuum(double from, in Drive travel) => ContinueLoad(from,travel,ToolCode.Vacuum);
        public void ContinueTweezers(double from, in Drive travel) => ContinueLoad(from,travel,ToolCode.Tweezers);

        public void BreakFingers()
        {
            if (stopped || flushing) return;
            for (int i=holds.Count-1;i>=0;i--)
            {
                var previous = holds[i].Start.Input;
                if (previous.Tool!=ToolCode.Fingers) continue;
                holds.RemoveAt(i);
                if (session.TryRead(previous.Key,out var part) && part.Linked)
                    session.SetMotion(TargetMotion.Stop(part),ActiveSeconds);
            }
        }

        // The first measured compression starts at zero, so there may be no
        // preceding hold to continue. Only affect the still-open interval.
        public void MeasureFingers(double from,in Drive travel)
        {
            if (stopped || flushing || Stamp(from)!=closed || travel.Tool!=ToolCode.Fingers ||
                !travel.Valid || travel.Action!=ActionKind.Load) return;
            var sample = new Sample(closed,from,travel,null);
            if (!session.TryRead(travel.Key,out var part) ||
                LoadError(part,sample,session.ShapeFor(travel.Key.Id))!="") return;
            for (int i=holds.Count-1;i>=0;i--)
                if (holds[i].Start.Input.Key.Equals(travel.Key)) holds.RemoveAt(i);
            Begin(sample);
            if (DriveRecorded!=null) Trace(sample,ActiveSeconds,false);
        }

        // A strip can load several independent keys in one measured interval.
        // A load at the already closed left endpoint describes only the time
        // ahead, just as ContinueLoop does. Never backdate a transition.
        public void MeasureStrip(double from, double until,
            IReadOnlyList<(double At, Drive Load, Mount Seat)> starts, bool release,double? lostAt)
        {
            if (stopped || flushing || Stamp(from)!=closed || Stamp(until)<=closed) return;
            double end = lostAt ?? until;
            for (int i=holds.Count-1;i>=0;i--)
            {
                var previous = holds[i].Start.Input;
                if (previous.Tool!=ToolCode.Strip) continue;
                holds.RemoveAt(i);
                bool continuous = false;
                foreach (var next in starts)
                    if (next.Load.Key.Equals(previous.Key) && Stamp(next.At)==closed && Stamp(end)>closed)
                    { continuous=true; break; }
                if (!continuous && session.TryRead(previous.Key,out var part) && part.Linked)
                    session.SetMotion(TargetMotion.Stop(part),ActiveSeconds);
            }
            foreach (var (at,load,seat) in starts)
            {
                long tick = Stamp(at);
                if (load.Tool!=ToolCode.Strip || load.Action!=ActionKind.Load ||
                    tick<closed || tick>=Stamp(end)) continue;
                if (tick==closed)
                {
                    var sample = new Sample(closed,from,load,seat);
                    Begin(sample);
                    if (DriveRecorded!=null) Trace(sample,ActiveSeconds,false);
                }
                else Push(at,load,seat);
                if (lostAt.HasValue) Push(end,new Drive(load.Key,ToolCode.Strip,valid:false));
                else if (release) Push(end,new Drive(load.Key,ToolCode.Strip,action:ActionKind.Release));
            }
        }

        bool GripHold(PartKey key, out Hold hold)
        {
            foreach (var active in holds)
                if (active.Start.Input.Tool==ToolCode.Tweezers && active.Start.Input.Key.Equals(key))
                {
                    hold = active;
                    return true;
                }
            hold = default;
            return false;
        }

        public double TweezersDue(PartKey key) =>
            GripHold(key,out var hold) && hold.Due<long.MaxValue ? hold.Due/Hz : double.PositiveInfinity;

        // Validate the same final material section that K3 will commit, including
        // measured 07 travel. A rejected section must interrupt no later than Due.
        public double PreviewTweezers(double from, double until, Drive? travel, ref PartState part)
        {
            Hold hold;
            if (travel is Drive move)
            {
                if (!move.Key.Equals(part.Key) || ProjectLoad(from,move,ToolCode.Tweezers,out hold)<0) return until;
            }
            else if (!GripHold(part.Key,out hold)) return until;
            long stamp = Math.Min(Stamp(until),hold.Due);
            part = hold.Advance(stamp).State;
            return stamp / Hz;
        }

        // A second grip is only admissible if the old one will still be linked
        // when it leaves the aperture. Use K3's exact rounding and loss priority.
        public bool VacuumFinishesBefore(double from, in Drive travel, double loss) =>
            ProjectLoad(from,travel,ToolCode.Vacuum,out var projected) >= 0 && projected.Due < Stamp(loss);

        void ContinueLoad(double from, in Drive travel, ToolCode tool)
        {
            int index = ProjectLoad(from,travel,tool,out var next);
            if (index < 0) return;
            holds[index] = next;
            if (DriveRecorded != null) Trace(next.Start,ActiveSeconds,false);
        }

        int ProjectLoad(double from, in Drive travel, ToolCode tool, out Hold projected)
        {
            projected = default;
            if (stopped || flushing || Stamp(from) != closed || travel.Tool != tool ||
                !travel.Valid || travel.Action != ActionKind.Load ||
                !session.Ledger.TryRead(travel.Key, out var part)) return -1;
            for (int i = 0; i < holds.Count; i++)
            {
                var old = holds[i].Start.Input;
                if (old.Tool != tool || !old.Key.Equals(travel.Key)) continue;
                var next = new Sample(closed, from, travel, holds[i].Start.Mount);
                var shape = session.ShapeFor(travel.Key.Id);
                if (LoadError(part, next, shape) != "") return -1;
                projected = new Hold(next,part,shape);
                return i;
            }
            return -1;
        }

        public void Flush(double through, double? cancelAt = null)
        {
            if (stopped) return;
            if (flushing) throw new InvalidOperationException("Cannot flush from a transition listener.");
            long end = Stamp(through);
            long until = cancelAt.HasValue ? Stamp(cancelAt.Value) : end;
            if (end < closed || until > end || until < closed || until < Stamp(session.Ledger.At))
                throw new ArgumentOutOfRangeException(nameof(through));
            if (end == closed && !cancelAt.HasValue) return;

            flushing = true;
            int index = 0;
            try
            {
                while (!stopped)
                {
                    long at = index < inputs.Count ? Math.Min(inputs[index].At, until) : until;
                    foreach (var hold in holds) at = Math.Min(at, hold.Due);
                    if (session.NextPending is double pending) at = Math.Min(at, Stamp(pending));
                    int first = index;
                    while (index < inputs.Count && inputs[index].At == at) index++;
                    closed = at;
                    session.DrainPending(at / Hz);
                    if (stopped) break;
                    Process(at, first, index, cancelAt.HasValue && at == until);
                    if (at == until) break;
                }
                closed = end;
                if (!stopped && cancelAt.HasValue) session.DrainPending(end / Hz);
            }
            finally
            {
                flushing = false;
                if (stopped || cancelAt.HasValue) inputs.Clear();
                else inputs.RemoveRange(0, index);
            }
        }

        private void Process(long at, int first, int end, bool cancel)
        {
            double seconds = at / Hz;
            changes.Clear();
            lost.Clear();
            loads.Clear();
            released.Clear();

            // A broken support wins even if its message arrived after an ordinary Ended.
            for (int i = first; i < end; i++)
            {
                var sample = inputs[i];
                var d = sample.Input;
                if (!d.Valid) lost.Add(d.Key);
                else if (d.Action == ActionKind.Release) released.Add(d.Key);
                else if (d.Action == ActionKind.Load)
                {
                    if (loads.TryGetValue(d.Key, out var other) &&
                        (!d.Equals(other.Input) || !Nullable.Equals(sample.Mount, other.Mount)))
                        lost.Add(d.Key);
                    else loads[d.Key] = sample;
                }
            }

            for (int i = holds.Count - 1; i >= 0; i--)
            {
                var hold = holds[i];
                var key = hold.Start.Input.Key;
                if (!session.Ledger.TryRead(key, out var before) || !before.Linked)
                {
                    holds.RemoveAt(i);
                    continue;
                }
                bool update = loads.TryGetValue(key, out var next);
                var step = hold.Advance(at);
                bool interrupted = cancel || lost.Contains(key) || (update && hold.LosesSupport(step.State, next));
                bool ended = interrupted || released.Contains(key) || (update && hold.LosesPressure(next.Input));
                bool detach = step.Destination.HasValue && !interrupted;
                var pose = ended && !detach
                    ? TargetMotion.Stop(step.State, atLimit: step.Destination.HasValue) : step.State;
                session.SetMotion(pose, seconds);
                if (detach)
                    changes.Add(new PartChange(pose, step.Destination.Value, hold.Start.Mount,
                        openOnDetach: released.Contains(key), tool: hold.Start.Input.Tool));
                if (ended || update || detach) holds.RemoveAt(i);
            }

            if (!cancel)
            {
                for (int i = first; i < end; i++)
                {
                    var sample = inputs[i];
                    var drive = sample.Input;
                    if (lost.Contains(drive.Key) || drive.Action == ActionKind.Load) continue;
                    if (!session.Ledger.TryRead(drive.Key, out var part)) continue;
                    if (sample.Bind != null && part.Owner == Owner.Landed)
                        inputs[i] = sample = new Sample(at, sample.InputAt, drive, sample.Bind());
                    Discrete(part, sample, out var change);
                    if (change.HasValue) changes.Add(change.Value);
                }
            }
            if (cancel || lost.Count > 0)
            {
                // Cancellation releases only an already detached grip. Landing is confirmed separately.
                foreach (var part in session.Current.Parts)
                    if (part.Owner == Owner.Jaws && (cancel || lost.Contains(part.Key)))
                        changes.Add(new PartChange(part, Owner.InFlight));
            }
            if (DriveRecorded != null)
                for (int i = first; i < end; i++) Trace(inputs[i], seconds, cancel);
            if (cancel)
            {
                session.StopAudio();
                Cancelled?.Invoke(seconds);
            }
            else if (lost.Count > 0 || released.Count > 0) session.StopAudio();
            if (changes.Count > 0) session.CommitTimelineGroup(seconds, changes);
            else session.Ledger.UpdateSeams();
            if (stopped || cancel) return;
            foreach (var entry in loads)
                if (!lost.Contains(entry.Key) && !released.Contains(entry.Key)) Begin(entry.Value);
            if (first < end || changes.Count > 0)
            {
                foreach (var hold in holds)
                    if (hold.Start.Input.Tool == ToolCode.Vacuum && hold.Start.Input.P > 0)
                    {
                        session.Motor(seconds, hold.Start.Input.Key);
                        return;
                    }
                session.StopMotor();
            }
        }

        void Trace(in Sample sample, double at, bool cancel)
        {
            var d = sample.Input;
            if (!session.Ledger.TryRead(d.Key, out var state)) return;
            var shape = session.ShapeFor(d.Key.Id);
            string reason;
            if (cancel) reason = "cancel";
            else if (lost.Contains(d.Key)) reason = "support";
            else if (d.Action == ActionKind.Load)
                reason = released.Contains(d.Key) ? "release" : LoadError(state, sample, shape);
            else
            {
                reason = Discrete(state, sample, out var proposed);
                if (proposed is PartChange change)
                {
                    if (!PartLedger.ValidTransfer(change, false)) reason = "mount";
                    foreach (var other in changes)
                        if (other.Before.Key.Equals(d.Key) && change.ConflictsWith(other)) reason = "conflict";
                }
            }
            DriveRecorded?.Invoke(new DriveTrace(sample.InputAt, at, d, sample.Mount, state,
                shape.CanScrapeFromRest, reason));
        }

        static string LoadError(in PartState part, in Sample sample, in Shape shape)
        {
            var d = sample.Input;
            if (!part.Linked) return "released";
            if (part.Kind == 7 && d.IntervalSeconds <= 0) return "interval";
            if (!TargetMotion.CanLoad(part, d, shape, out var to)) return "ineligible";
            return PartLedger.ValidTransfer(new PartChange(part, to, sample.Mount), false) ? "" : "mount";
        }

        private void Begin(in Sample sample)
        {
            var d = sample.Input;
            if (!session.Ledger.TryRead(d.Key, out var part)) return;
            var shape = session.ShapeFor(d.Key.Id);
            if (LoadError(part, sample, shape) == "") holds.Add(new Hold(sample, part, shape));
        }

        private string Discrete(in PartState part, in Sample sample, out PartChange? change)
        {
            change = null;
            var d = sample.Input;
            switch (d.Action)
            {
                case ActionKind.Cross when d.Tool == ToolCode.Spatula && part.Kind == 1:
                    if (!part.Linked) return "released";
                    var shape = session.ShapeFor(part.Key.Id);
                    var step = TargetMotion.Advance(part, d, shape, 0);
                    if (!step.Destination.HasValue)
                        return part.Path > 0 ? "edge" : !shape.CanScrapeFromRest ? "rest" : "center";
                    change = new PartChange(part, step.Destination.Value, sample.Mount);
                    return "";
                case ActionKind.Confirm when d.Tool == ToolCode.VidalNeedle:
                    if (!part.Linked || SkinRules.Get(d.Tool, part.Kind) != Role.Access) return "ineligible";
                    if (part.AccessB) return "confirmed";
                    change = new PartChange(part);
                    return "";
                case ActionKind.Pickup when d.Tool == ToolCode.Tissue:
                    if (part.Owner != Owner.Landed) return "not-landed";
                    change = new PartChange(part, Owner.Tissue, sample.Mount);
                    return "";
                case ActionKind.Release:
                    if (d.Tool == ToolCode.Tweezers && part.Owner == Owner.Jaws)
                        change = new PartChange(part, Owner.InFlight);
                    return "";
                default: return "ineligible";
            }
        }
    }
}
