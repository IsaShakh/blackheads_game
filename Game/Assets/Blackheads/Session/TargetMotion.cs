using System;
using System.Numerics;

namespace Blackheads.Session
{
    // A validated profile for one kind. Time in seconds, dimensions in metres.
    public readonly partial struct Shape
    {
        public readonly byte Kind;
        public readonly double DepthMeters, Hardness, MouthDiameterMeters;
        public readonly bool CanScrapeFromRest, CanRelease;
        public readonly double Delay, FirstSeconds, SecondDelay, SecondSeconds;
        readonly double minDelay, maxDelay, minShoulderDelay, maxShoulderDelay;
        public readonly double Threshold, TailThreshold, Split, BridgeShare, BodyWidthM;
        public readonly Vector3 GrainAxesM;
        public readonly Vector2 ApertureM;

        public Shape(double depthMeters, double hardness, bool canScrapeFromRest = false,
            double mouthDiameterMeters = 0)
            : this(1, LoopState.ResistanceFor(hardness), LoopState.DurationFor(depthMeters),
                depth: depthMeters, hardness: hardness)
        {
            if (!(mouthDiameterMeters >= 0 && double.IsFinite(mouthDiameterMeters)))
                throw new ArgumentOutOfRangeException(nameof(mouthDiameterMeters));
            CanScrapeFromRest = canScrapeFromRest;
            MouthDiameterMeters = mouthDiameterMeters;
        }

        private Shape(byte kind, double delay, double first, double threshold = 0, double second = 0,
            double secondDelay = 0, double split = 1, double depth = 0, double hardness = 0,
            double tailThreshold = 0, double bridgeShare = 0, double width = 0,
            bool canRelease = false, Vector3 axes = default, Vector2 aperture = default,
            double minDelay = 0, double maxDelay = 0, double minShoulderDelay = 0, double maxShoulderDelay = 0)
            : this()
        {
            this.minDelay = minDelay;
            this.maxDelay = maxDelay;
            this.minShoulderDelay = minShoulderDelay;
            this.maxShoulderDelay = maxShoulderDelay;
            Kind = kind;
            Delay = Positive(delay, nameof(delay));
            FirstSeconds = Positive(first, nameof(first));
            SecondDelay = kind == 3 ? Positive(secondDelay, nameof(secondDelay)) : 0;
            SecondSeconds = kind is 3 or 5 or 6 ? Positive(second, nameof(second)) : 0;
            Split = kind is 3 or 6 ? Fraction(split, nameof(split)) : 1;
            DepthMeters = kind is 1 or 2 or 3 or 6 ? Positive(depth, nameof(depth)) : 0;
            if (!(hardness >= 0 && hardness <= 1)) throw new ArgumentOutOfRangeException(nameof(hardness));
            Hardness = hardness;
            Threshold = kind >= 4 ? Fraction(threshold, nameof(threshold)) : 0;
            TailThreshold = kind == 6 ? Fraction(tailThreshold, nameof(tailThreshold)) : Threshold;
            if (kind == 6 && TailThreshold <= Threshold) throw new ArgumentOutOfRangeException(nameof(tailThreshold));
            BridgeShare = kind == 5 ? Fraction(bridgeShare, nameof(bridgeShare)) : 0;
            BodyWidthM = kind == 6 ? Positive(width, nameof(width)) : 0;
            GrainAxesM = axes;
            ApertureM = aperture;
            CanRelease = canRelease;
            CanScrapeFromRest = false;
            MouthDiameterMeters = 0;
        }

        private static double Positive(double x, string name) =>
            x > 0 && double.IsFinite(x) ? x : throw new ArgumentOutOfRangeException(name);

        private static double Fraction(double x, string name) =>
            x > 0 && x < 1 ? x : throw new ArgumentOutOfRangeException(name);

        private static double DelayAt(double hardness, double min, double max)
        {
            if (!(min > 0 && min < max && double.IsFinite(max)))
                throw new ArgumentOutOfRangeException(nameof(min));
            return min + hardness * (max - min);
        }

        public static Shape Closed(double depthMeters, double hardness, double travelSpeed,
            double minDelay, double maxDelay) =>
            new Shape(2, DelayAt(hardness, minDelay, maxDelay), depthMeters / Positive(travelSpeed, nameof(travelSpeed)),
                depth: depthMeters, hardness: hardness, minDelay: minDelay, maxDelay: maxDelay);

        public static Shape Macro(double depthMeters, double hardness, double travelSpeed,
            double minDelay, double maxDelay, double shoulder, double slowdown,
            double minShoulderDelay, double maxShoulderDelay)
        {
            if (!(slowdown > 1)) throw new ArgumentOutOfRangeException(nameof(slowdown));
            double total = depthMeters / Positive(travelSpeed, nameof(travelSpeed));
            double first = total * shoulder / (shoulder + slowdown * (1 - shoulder));
            return new Shape(3, DelayAt(hardness, minDelay, maxDelay), first,
                second: total - first, secondDelay: DelayAt(hardness, minShoulderDelay, maxShoulderDelay),
                split: shoulder, depth: depthMeters, hardness: hardness, minDelay: minDelay, maxDelay: maxDelay,
                minShoulderDelay: minShoulderDelay, maxShoulderDelay: maxShoulderDelay);
        }

        // Keep the calibrated travel speed and the two independent delay ranges of 03.
        // Direct blade eligibility belongs to the new layout, never to the template.
        public Shape WithPlugProperties(double sizeScale, double depthScale, double hardness)
        {
            if (Kind == 1)
                return new Shape(DepthMeters * depthScale, hardness, false, MouthDiameterMeters * sizeScale);
            if (Kind is not (2 or 3)) return this;
            return new Shape(Kind, DelayAt(hardness, minDelay, maxDelay), FirstSeconds * depthScale,
                second: SecondSeconds * depthScale,
                secondDelay: Kind == 3 ? DelayAt(hardness, minShoulderDelay, maxShoulderDelay) : 0,
                split: Split, depth: DepthMeters * depthScale, hardness: hardness,
                minDelay: minDelay, maxDelay: maxDelay, minShoulderDelay: minShoulderDelay,
                maxShoulderDelay: maxShoulderDelay);
        }

        public static Shape Grain(bool canRelease, Vector3 semiAxesM, Vector2 apertureRadiiM,
            double threshold, double delay, double travelSeconds)
        {
            Positive(semiAxesM.X, nameof(semiAxesM));
            Positive(semiAxesM.Y, nameof(semiAxesM));
            Positive(semiAxesM.Z, nameof(semiAxesM));
            if (!(apertureRadiiM.X >= 0 && apertureRadiiM.Y >= 0 &&
                float.IsFinite(apertureRadiiM.X) && float.IsFinite(apertureRadiiM.Y)))
                throw new ArgumentOutOfRangeException(nameof(apertureRadiiM));
            return new Shape(4, delay, travelSeconds, threshold, canRelease: canRelease,
                axes: semiAxesM, aperture: apertureRadiiM);
        }

        public static Shape Drop(double threshold, double delay, double flowSeconds,
            double neckSeconds, double bridgeShare) =>
            new Shape(5, delay, flowSeconds, threshold, neckSeconds, bridgeShare: bridgeShare);

        public static Shape Funnel(double depthMeters, double threshold, double tailThreshold,
            double delay, double bodySeconds, double tailSeconds, double tailStart, double bodyWidthM) =>
            new Shape(6, delay, bodySeconds, threshold, tailSeconds, split: tailStart, depth: depthMeters,
                tailThreshold: tailThreshold, width: bodyWidthM);
    }

    // Integral of max(0, (p(t)-h)/(1-h)) and its inverse. Each stage starts where the last ended.
    internal struct MotionClock
    {
        private readonly double pressure, ramp, end, offset, fall;
        internal double Elapsed { get; private set; }

        internal MotionClock(in Drive input, double seconds)
            : this(input.P, input.RampSeconds, seconds, input.RampElapsed,input.FallSeconds) { }

        internal MotionClock(double load, double rise, double seconds, double rampElapsed = 0,double fallSeconds = 0)
        {
            pressure = load;
            offset = rampElapsed;
            fall = fallSeconds;
            ramp = rise;
            end = seconds;
            Elapsed = 0;
        }

        private static double Area(double time, double start, double plateau)
        {
            if (time <= start) return 0;
            double t = time - start;
            return time < plateau ? .5 * t * (t / (plateau - start)) : t - .5 * (plateau - start);
        }

        // Compare absolute phase boundaries on K3's clock, without rounding the carried remainder.
        internal static bool Reached(double due, double end, out double elapsed)
        {
            double ticks = Math.Round(due * 1e9, MidpointRounding.AwayFromZero);
            double last = Math.Round(end * 1e9, MidpointRounding.AwayFromZero);
            bool reached = double.IsFinite(due) && ticks <= last;
            elapsed = reached && ticks < last ? due : end;
            return reached;
        }

        // Spend exactly the work required for a phase, or return only the available part.
        internal bool Spend(double required, double threshold, out double used)
        {
            used = 0;
            if (required <= 0) return true;
            if (Elapsed >= end || pressure <= threshold)
            {
                Elapsed = end;
                return false;
            }
            double rate = (pressure - threshold) / (1 - threshold);
            if (fall>0) return Descend(required,threshold,rate,out used);
            double start = ramp * (threshold / pressure);
            double origin = Area(Elapsed + offset, start, ramp);
            double area = origin + required / rate;
            double rise = ramp - start;
            double due = start - offset + (area < rise / 2 ? Math.Sqrt(2 * area * rise) : area + rise / 2);
            bool reached = Reached(due, end, out double elapsed);
            Elapsed = elapsed;
            used = reached ? required : (Area(end + offset, start, ramp) - origin) * rate;
            return reached;
        }

        // The clipped rate is a triangle. Solve for the time at which its
        // integral reaches the phase boundary, then keep the remaining time.
        bool Descend(double required,double threshold,double rate,out double used)
        {
            double stop = fall*(1-threshold/pressure);
            double remaining = Math.Max(0,stop-Elapsed);
            double height = remaining>0 ? rate*remaining/stop : 0;
            double work = height*remaining*.5;
            if (required<=work && height>0)
            {
                double dt = 2*required/(height*(1+Math.Sqrt(Math.Max(0,1-required/work))));
                if (Reached(Elapsed+dt,end,out double elapsed))
                {
                    used = required;
                    Elapsed = elapsed;
                    return true;
                }
            }
            double duration = Math.Min(remaining,end-Elapsed);
            used = remaining>0 ? height*duration*(1-.5*duration/remaining) : 0;
            Elapsed = end;
            return false;
        }

        internal bool Charge(ref double preload, double delay, double threshold)
        {
            bool ready = Spend(delay - preload, threshold, out double used);
            preload = ready ? delay : preload + used;
            return ready;
        }

        internal bool Move(ref double path, double limit, double secondsPerUnit, double threshold)
        {
            bool reached = Spend((limit - path) * secondsPerUnit, threshold, out double used);
            path = reached ? limit : Math.Min(limit, path + used / secondsPerUnit);
            return reached;
        }
    }

    public static class TargetMotion
    {
        // A proposal never changes ownership or awards a point. Only the session commits a transition.
        public static MotionStep Advance(in PartState before, in Drive input, in Shape shape, double seconds)
        {
            if (before.Kind >= 7) return FragmentMotion.Advance(before, input, shape, seconds);
            if (!double.IsFinite(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!before.Linked || !before.Key.Equals(input.Key) || shape.Kind != before.Kind)
                return new MotionStep(before, 0);
            if (input.Action == ActionKind.Cross)
            {
                bool allowed = input.Tool == ToolCode.Spatula && before.Kind == 1 && Eligible(before, input, shape);
                return allowed ? new MotionStep(before.Pose(1, 1), 0, Owner.Tray) : new MotionStep(before, 0);
            }
            if (!input.Valid || input.Action == ActionKind.Release || input.P == 0)
                return new MotionStep(Stop(before), 0);
            if (seconds == 0 || !CanLoad(before, input, shape, out Owner destination))
                return new MotionStep(before, 0);
            // A fresh ramp starts below the pressure floor even if its final P is unchanged.
            var start = LosesPressure(before.Kind, input, shape) ? Stop(before) : before;
            double floor = start.Kind == 6 && start.Path >= shape.Split ? shape.TailThreshold : shape.Threshold;
            if (input.P <= floor || seconds + input.RampElapsed <= input.RampSeconds * (floor / input.P))
                return new MotionStep(start, seconds);

            var clock = new MotionClock(input, seconds);
            bool finished;
            PartState pose;
            if (start.Kind == 1)
                pose = LoopState.Advance(start, shape, ref clock, out finished);
            else
                pose = MassMotion.Advance(start, shape, ref clock, out finished);
            return new MotionStep(pose, clock.Elapsed, finished ? destination : null);
        }

        internal static bool LosesPressure(byte kind, in Drive input, in Shape shape) =>
            (kind <= 6 && input.P == 0) || (kind is 4 or 5 && (input.P <= shape.Threshold ||
                    input.RampSeconds > 0 && input.P * input.RampElapsed <= shape.Threshold * input.RampSeconds));

        internal static bool CanLoad(in PartState part, in Drive d, in Shape shape, out Owner destination)
        {
            destination = d.Tool switch
            {
                ToolCode.Tweezers => Owner.Jaws,
                ToolCode.Vacuum => Owner.Reservoir,
                ToolCode.Strip => Owner.Strip,
                ToolCode.Spatula => Owner.Tray,
                _ => Owner.InFlight
            };
            if (d.Action != ActionKind.Load || (part.Kind <= 6 && (d.P <= 0 || d.Tool == ToolCode.Spatula)) ||
                part.Kind != shape.Kind || !part.Linked || !Eligible(part, d, shape)) return false;
            if (part.Kind == 10 && !d.FreeCorner) return false;
            if (part.Kind == 4 && (shape.ApertureM.X < shape.GrainAxesM.X ||
                shape.ApertureM.Y < shape.GrainAxesM.Y)) return false;
            if (part.Kind == 6 && d.Tool == ToolCode.Tweezers &&
                (part.Path < shape.Split || d.JawOpeningMeters < shape.BodyWidthM)) return false;
            return true;
        }

        private static bool Eligible(in PartState part, in Drive d, in Shape shape)
        {
            var role = SkinRules.Get(d.Tool, part.Kind);
            if (role is not (Role.Direct or Role.Conditional)) return false;
            var state = new EligibilityState
            {
                Kind = part.Kind, Tool = d.Tool, Owner = part.Owner, Path = part.Path,
                Active = true, Supported = d.Valid, Linked = part.Linked, SideVisible = d.Valid,
                CanRelease = shape.CanRelease, AccessB = part.AccessB, CanScrapeFromRest = shape.CanScrapeFromRest,
                CenterCrossed = d.CenterCrossed, EdgeReachable = d.EdgeReachable
            };
            return SkinRules.Allows(role, state);
        }

        internal static PartState Stop(in PartState pose, bool atLimit = false)
        {
            // Once the drop opens, stopping at f=0 still preserves the opening.
            if (pose.Kind == 5 && pose.Phase == PhaseKind.Partial && pose.Path == 0) return pose;
            var phase = pose.Phase == PhaseKind.Loading ? PhaseKind.Rest : pose.Phase;
            bool pending = atLimit || pose.LimitPending;
            const double lastLinked = .9999999999999999;
            double path = atLimit && pose.Kind is 4 or 6 or 8 or 10 ? lastLinked : pose.Path;
            double neck = atLimit && pose.Kind is 5 or 9 ? lastLinked : pose.Neck;
            return pose.Pose(path, pose.Volume, neck: neck, shoulderPassed: pose.ShoulderPassed,
                phase: phase, limitPending: pending);
        }
    }
}
