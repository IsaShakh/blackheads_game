using System;
using System.Collections.Generic;

namespace Blackheads.Session
{
    public enum ActionKind { Load, Confirm, Cross, Release, Pickup }

    // A Load starts at its timestamp and lasts until the next sample or end.
    // P is effective load after alignment. Optional ramp rises from zero to P.
    public readonly struct Drive
    {
        public readonly PartKey Key;
        public readonly ToolCode Tool;
        public readonly double P, T, C, DistanceM, RampSeconds;
        public readonly ActionKind Action;
        public readonly bool Valid, CenterCrossed, EdgeReachable;

        public Drive(PartKey key, ToolCode tool, double p = 0, double t = 0, double c = 0,
            double distanceM = 0, ActionKind action = ActionKind.Load, bool valid = true,
            bool centerCrossed = false, bool edgeReachable = false, double rampSeconds = 0)
        {
            Key = key;
            Tool = tool;
            P = p;
            T = t;
            C = c;
            DistanceM = distanceM;
            Action = action;
            Valid = valid && p >= 0 && p <= 1 && t >= 0 && t <= 1 && c >= 0 && c <= 1 &&
                distanceM >= 0 && double.IsFinite(distanceM) && rampSeconds >= 0 && double.IsFinite(rampSeconds);
            CenterCrossed = centerCrossed;
            EdgeReachable = edgeReachable;
            RampSeconds = rampSeconds;
        }
    }

    public readonly struct Shape
    {
        public readonly double DepthMeters, Hardness, MouthDiameterMeters;
        public readonly bool CanScrapeFromRest;

        public Shape(double depthMeters, double hardness, bool canScrapeFromRest = false,
            double mouthDiameterMeters = 0)
        {
            if (!(depthMeters > 0 && double.IsFinite(depthMeters)))
                throw new ArgumentOutOfRangeException(nameof(depthMeters));
            if (!(hardness >= 0 && hardness <= 1)) throw new ArgumentOutOfRangeException(nameof(hardness));
            if (!(mouthDiameterMeters >= 0 && double.IsFinite(mouthDiameterMeters)))
                throw new ArgumentOutOfRangeException(nameof(mouthDiameterMeters));
            DepthMeters = depthMeters;
            Hardness = hardness;
            CanScrapeFromRest = canScrapeFromRest;
            MouthDiameterMeters = mouthDiameterMeters;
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

    // One active clock per run. Push every sample on a boundary before closing it with Flush.
    public sealed class ContactTimeline
    {
        private const double Hz = 1_000_000_000d;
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

        internal ContactTimeline(LoopSession session) => this.session = session;
        internal void Stop() => stopped = true;
        internal bool IsFuture(double at) => HasHistory && Stamp(at) > closed;

        private readonly struct Sample
        {
            internal readonly long At;
            internal readonly Drive Input;
            internal readonly Mount? Mount;

            internal Sample(long at, Drive input, Mount? mount) => (At, Input, Mount) = (at, input, mount);
        }

        // Evaluate the integral from the original knot, never from the previous display frame.
        private readonly struct Hold
        {
            internal readonly Sample Start;
            internal readonly LoopState Pore;
            internal readonly Owner Destination;
            internal readonly long Due;
            private readonly long resistanceAt;
            private readonly double initial, duration;

            internal Hold(Sample start, LoopState pore, Owner destination)
            {
                Start = start;
                Pore = pore;
                Destination = destination;
                initial = pore.Effort;
                resistanceAt = initial < pore.Resistance
                    ? Deadline(start.At, TimeFor(start.Input, pore.Resistance - initial)) : -1;
                duration = TimeFor(start.Input, pore.Limit - initial);
                Due = Deadline(start.At, duration);
            }

            // Inverse integral of P * min(elapsed / ramp, 1).
            private static double TimeFor(in Drive drive, double effort)
            {
                double full = effort / drive.P;
                double ramp = drive.RampSeconds;
                return full < ramp / 2 ? Math.Sqrt(2 * full * ramp) : full + ramp / 2;
            }

            private static long Deadline(long start, double seconds)
            {
                double ticks = seconds * Hz;
                // Even a pending limit needs a fresh, nonzero interval to release.
                return ticks >= long.MaxValue - start ? long.MaxValue :
                    start + Math.Max(1L, (long)Math.Round(ticks, MidpointRounding.AwayFromZero));
            }

            internal MotionStep Advance(in PartState before, long at, bool interrupted)
            {
                double elapsed = (at - Start.At) / Hz;
                double ramp = Start.Input.RampSeconds;
                double dose = elapsed < ramp ? .5 * elapsed * (elapsed / ramp) : elapsed - ramp / 2;
                bool reached = at == Due;
                // On T, accumulated floating-point error must not turn preload into persistent travel.
                Pore.SetEffort(reached ? Pore.Limit :
                    at == resistanceAt ? Pore.Resistance : initial + Start.Input.P * dose);
                return new MotionStep(Pore.Pose(before, reached && interrupted), reached ? duration : elapsed,
                    reached && !interrupted ? Destination : null);
            }
        }

        private static long Stamp(double seconds)
        {
            double ticks = seconds * Hz;
            if (!(ticks >= 0 && ticks < long.MaxValue)) throw new ArgumentOutOfRangeException(nameof(seconds));
            return (long)Math.Round(ticks, MidpointRounding.AwayFromZero);
        }

        internal static double Normalize(double seconds) =>
            seconds >= 0 && seconds * Hz < long.MaxValue ? Stamp(seconds) / Hz : double.NaN;

        public void Push(double at, in Drive input, Mount? mount = null)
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
            inputs.Insert(index, new Sample(stamp, input, mount));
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
                    if (loads.TryGetValue(d.Key, out var other) && !sample.Equals(other))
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
                bool switched = update && next.Input.Tool != hold.Start.Input.Tool;
                bool interrupted = cancel || lost.Contains(key) || switched;
                var step = hold.Advance(before, at, interrupted);
                session.Ledger.SetMotion(step.State, seconds);
                if (step.Destination.HasValue)
                    changes.Add(new PartChange(step.State, step.Destination.Value, hold.Start.Mount,
                        openOnDetach: released.Contains(key)));

                bool ended = interrupted || released.Contains(key) || (update && next.Input.P == 0);
                if (ended) hold.Pore.ResetResistance();
                if (ended || update || step.Destination.HasValue) holds.RemoveAt(i);
            }

            if (!cancel)
            {
                for (int i = first; i < end; i++)
                {
                    var sample = inputs[i];
                    var drive = sample.Input;
                    if (lost.Contains(drive.Key) || drive.Action == ActionKind.Load) continue;
                    if (session.Ledger.TryRead(drive.Key, out var part)) Discrete(part, sample);
                }
            }
            if (cancel || lost.Count > 0)
            {
                // Cancellation releases only an already detached grip. Landing is confirmed separately.
                foreach (var part in session.Current.Parts)
                    if (part.Owner == Owner.Jaws && (cancel || lost.Contains(part.Key)))
                        changes.Add(new PartChange(part, Owner.InFlight));
            }
            if (changes.Count > 0) session.CommitGroup(seconds, changes);
            if (stopped || cancel) return;
            foreach (var entry in loads)
                if (!lost.Contains(entry.Key) && !released.Contains(entry.Key)) Begin(entry.Value);
        }

        private void Begin(in Sample sample)
        {
            var d = sample.Input;
            if (d.P <= 0 || !session.Ledger.TryRead(d.Key, out var part) || !part.Linked || part.Kind != 1)
                return;
            Owner to;
            switch (d.Tool)
            {
                case ToolCode.Loop:
                case ToolCode.Fingers: to = Owner.InFlight; break;
                case ToolCode.Tweezers when part.Path > 0: to = Owner.Jaws; break;
                case ToolCode.Vacuum: to = Owner.Reservoir; break;
                case ToolCode.Strip: to = Owner.Strip; break;
                default: return;
            }
            // Geometry gates (e.g. both visible sides) are supplied by the tool in Valid.
            if (!PartLedger.ValidTransfer(new PartChange(part, to, sample.Mount), false)) return;
            holds.Add(new Hold(sample, session.Pore(d.Key.Id), to));
        }

        private void Discrete(in PartState part, in Sample sample)
        {
            var d = sample.Input;
            switch (d.Action)
            {
                case ActionKind.Cross when d.Tool == ToolCode.Spatula && part.Kind == 1 && part.Linked:
                    var state = new EligibilityState
                    {
                        Kind = part.Kind, Tool = d.Tool, Owner = part.Owner,
                        Active = true, Supported = true, Linked = true, Path = part.Path,
                        CanScrapeFromRest = session.Pore(part.Key.Id).Shape.CanScrapeFromRest,
                        CenterCrossed = d.CenterCrossed, EdgeReachable = d.EdgeReachable
                    };
                    if (SkinRules.Allows(Role.Conditional, state))
                        changes.Add(new PartChange(part, Owner.Tray, sample.Mount));
                    break;
                case ActionKind.Confirm when d.Tool == ToolCode.VidalNeedle:
                    if (part.Linked && !part.AccessB && SkinRules.Get(d.Tool, part.Kind) == Role.Access)
                        changes.Add(new PartChange(part));
                    break;
                case ActionKind.Pickup when d.Tool == ToolCode.Tissue && part.Owner == Owner.Landed:
                    changes.Add(new PartChange(part, Owner.Tissue, sample.Mount));
                    break;
                case ActionKind.Release when d.Tool == ToolCode.Tweezers && part.Owner == Owner.Jaws:
                    changes.Add(new PartChange(part, Owner.InFlight));
                    break;
            }
        }
    }
}
