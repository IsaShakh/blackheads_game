using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    public readonly struct StrandGroup
    {
        public readonly double Share, DepthM, Threshold, Seconds;
        public readonly IReadOnlyList<int> Indices;

        public StrandGroup(double share, double depthM, double threshold, double seconds, params int[] indices)
        {
            if (!(share > 0 && share <= 1 && depthM > 0 && double.IsFinite(depthM) &&
                threshold >= 0 && threshold < 1 && seconds > 0 && double.IsFinite(seconds)) ||
                indices == null || indices.Length == 0) throw new ArgumentException("Invalid strand group.");
            Share = share;
            DepthM = depthM;
            Threshold = threshold;
            Seconds = seconds;
            Indices = Array.AsReadOnly((int[])indices.Clone());
        }
    }

    public readonly partial struct Shape
    {
        public readonly double LengthM, HiddenAM, HiddenBM, InitialFree, PortionRadiusM, BaseRatio;
        public readonly double SeamSlackM;
        public readonly IReadOnlyList<StrandGroup> Groups;
        public readonly IReadOnlyList<double> LengthsM;

        private Shape(byte kind, StrandGroup[] groups = null, double[] lengthsM = null, double slack = 0,
            double length = 0, double a = 0, double b = 0, double threshold = 0, double tail = 0,
            double first = 0, double second = 0, double radius = 0, double ratio = 0, double free = 0) : this()
        {
            Kind = kind;
            if (!(threshold >= 0 && threshold < 1 && tail >= 0 && tail < 1))
                throw new ArgumentOutOfRangeException(nameof(threshold));
            Threshold = threshold;
            TailThreshold = tail;
            FirstSeconds = first;
            SecondSeconds = second;
            LengthM = length;
            HiddenAM = a;
            HiddenBM = b;
            PortionRadiusM = radius;
            BaseRatio = ratio;
            InitialFree = free;
            SeamSlackM = slack;
            if (groups != null)
            {
                Groups = Array.AsReadOnly((StrandGroup[])groups.Clone());
                LengthsM = Array.AsReadOnly((double[])lengthsM.Clone());
            }
        }

        public static Shape Hair(double lengthM, double hiddenAM, double hiddenBM, double thresholdA, double thresholdB)
        {
            if (!(hiddenAM > 0 && hiddenBM > 0 && lengthM > hiddenAM + hiddenBM && double.IsFinite(lengthM)))
                throw new ArgumentException("The hair needs a visible span and two hidden ends.");
            return new Shape(7, length: lengthM, a: hiddenAM, b: hiddenBM, threshold: thresholdB, tail: thresholdA);
        }

        public double VisibleHairM(in PartState state) =>
            LengthM - (HiddenBM - state.EndBM) - (HiddenAM - state.EndAM);

        // Group order is PartKey.Part. A hidden strand is legal, a completely hidden group is not.
        public static Shape Bundle(double[] lengthsM, double visibleM, double seamSlackM, params StrandGroup[] groups)
        {
            if (lengthsM == null || lengthsM.Length is < 5 or > 60 || groups == null ||
                !(visibleM > 0 && double.IsFinite(visibleM) &&
                seamSlackM >= 0 && double.IsFinite(seamSlackM))) throw new ArgumentException("Invalid bundle.");
            var seen = new bool[lengthsM.Length];
            int count = 0, visible = 0;
            double share = 0;
            foreach (var group in groups)
            {
                if (group.Indices == null) throw new ArgumentException(nameof(groups));
                int previous = visible;
                foreach (int j in group.Indices)
                {
                    if (j < 0 || j >= seen.Length || seen[j] ||
                        !(lengthsM[j] >= group.DepthM && double.IsFinite(lengthsM[j])))
                        throw new ArgumentException("Invalid, short or repeated strand.");
                    seen[j] = true;
                    count++;
                    if (lengthsM[j] >= group.DepthM + visibleM) visible++;
                }
                if (previous == visible) throw new ArgumentException("No visible tip in group.");
                share += group.Share;
            }
            if (count != seen.Length || visible < 2 || Math.Abs(share - 1) > 1e-10)
                throw new ArgumentException("Incomplete partition or fewer than two visible tips.");
            return new Shape(8, groups, lengthsM, seamSlackM);
        }

        public static Shape Filament(double lengthM, double radiusM, double threshold, double flowSeconds,
            double neckSeconds, double baseRatio) =>
            new Shape(9, length: Positive(lengthM, nameof(lengthM)), radius: Positive(radiusM, nameof(radiusM)),
                threshold: threshold, first: Positive(flowSeconds, nameof(flowSeconds)),
                second: Positive(neckSeconds, nameof(neckSeconds)), ratio: Fraction(baseRatio, nameof(baseRatio)));

        // Integrate the base frustum and the rounded tip (a paraboloid), each of length fL/2.
        // V = π fL (a² + ab + 2.5b²) / 6. At first full flow a/b is BaseRatio.
        internal double BaseRadiusM => PortionRadiusM * BaseRatio * Math.Sqrt(6 / (BaseRatio * BaseRatio + BaseRatio + 2.5));

        public double BodyRadiusM(in PartState state)
        {
            if (state.Path <= 0) return 0;
            double a = state.Path < 1 ? BaseRadiusM : state.NeckRadiusM;
            return (Math.Sqrt(60 * PortionRadiusM * PortionRadiusM - 9 * a * a) - a) / 5;
        }

        public static Shape Flake(double initialFree, double resistance, double releaseSeconds) =>
            new Shape(10, free: Fraction(initialFree, nameof(initialFree)), threshold: resistance,
                first: Positive(releaseSeconds, nameof(releaseSeconds)));
    }

    // Normalised reversible channels for the surface renderer. No target key or ownership.
    public readonly struct SurfacePose
    {
        public readonly double Pressure, Relief;
        internal SurfacePose(double pressure, double relief) => (Pressure, Relief) = (pressure, relief);
    }

    public static class FragmentMotion
    {
        public static SurfacePose Surface(byte kind, SurfacePose pose, double p, double stretch,
            double seconds, double pressureSeconds, double reliefSeconds)
        {
            if (kind < 9 || kind > 12 || !(p >= 0 && p <= 1 && stretch >= 0 && stretch <= 1 &&
                seconds >= 0 && double.IsFinite(seconds) && pressureSeconds > 0 && double.IsFinite(pressureSeconds) &&
                reliefSeconds > 0 && double.IsFinite(reliefSeconds))) throw new ArgumentException("Invalid surface input.");
            double Follow(double from, double load, double tau)
            {
                double goal = load * (2 - load);
                double value = goal + (from - goal) * Math.Exp(-seconds / tau);
                return load == 0 && value < 1e-8 ? 0 : value;
            }
            return new SurfacePose(Follow(pose.Pressure, p, pressureSeconds),
                kind == 12 ? Follow(pose.Relief, stretch, reliefSeconds) : 0);
        }

        public static MotionStep Advance(in PartState before, in Drive input, in Shape shape, double seconds)
        {
            if (!(seconds >= 0 && double.IsFinite(seconds))) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0 || before.Kind < 7 || before.Kind > 10 || !before.Key.Equals(input.Key) ||
                !TargetMotion.CanLoad(before, input, shape, out Owner destination))
                return new MotionStep(before, 0);

            if (before.Kind == 7) return Hair(before, input, shape, seconds, destination);
            if (before.Kind == 9) return Filament(before, input, shape, seconds, destination);
            if (before.Kind == 10) return Flake(before, input, shape, seconds, destination);

            if (before.Key.Part >= shape.Groups.Count) return new MotionStep(before, 0);
            var group = shape.Groups[before.Key.Part];
            double load = input.T * input.C;
            if (load <= group.Threshold) return new MotionStep(before, seconds);
            var clock = new MotionClock(load, 0, seconds);
            double path = before.Path;
            bool free = clock.Move(ref path, 1, group.Seconds, group.Threshold);
            return new MotionStep(before.Pose(path, path), clock.Elapsed, free ? destination : null);
        }

        private static MotionStep Flake(in PartState before, in Drive input, in Shape shape, double seconds, Owner to)
        {
            // Rising pressure linearly reduces traction. Clip the slope at the threshold,
            // then integrate the plateau (possibly zero) without replaying the ramp.
            double start = input.T * input.C;
            double end = start * (1 - input.P);
            double h = shape.Threshold;
            if (start <= h || (input.RampSeconds == 0 && end <= h)) return new MotionStep(before, seconds);
            double high = (start - h) / (1 - h);
            double low = Math.Max(0, (end - h) / (1 - h));
            double span = input.RampSeconds;
            if (end < h) span *= (start - h) / (start - end);
            double area = span * ((high + low) / 2);
            double required = (1 - before.Path) * shape.FirstSeconds;
            double due;
            if (span > 0 && required <= area)
            {
                // Smaller root of the integrated slope, rationalised for nearly constant loads.
                double rate = Math.Sqrt(Math.Max(0, high * high - 2 * (high - low) * (required / span)));
                due = 2 * required / (high + rate);
            }
            else due = low > 0 ? span + (required - area) / low : double.PositiveInfinity;
            if (MotionClock.Reached(due, seconds, out double elapsed))
                return new MotionStep(before.Pose(1, 1), elapsed, to);

            double used = seconds < span
                ? seconds * (high - .5 * (high - low) * (seconds / span))
                : area + (seconds - span) * low;
            double path = Math.Min(1, before.Path + used / shape.FirstSeconds);
            return new MotionStep(before.Pose(path, path), seconds);
        }

        private static MotionStep Hair(in PartState before, in Drive input, in Shape shape, double seconds, Owner to)
        {
            // For a standalone step the whole displacement is over seconds. A timeline always supplies
            // the original duration, even when observed partway through the interval or long after it.
            double interval = input.IntervalSeconds > 0 ? input.IntervalSeconds : seconds;
            double span = Math.Min(seconds, interval);
            double q = input.T * input.C;
            double a = before.EndAM, b = before.EndBM;
            double distance = input.DistanceM;
            var clock = new MotionClock(q, 0, span);
            if (b < shape.HiddenBM)
            {
                if (distance == 0 || q <= shape.Threshold) return new MotionStep(before, span);
                clock.Move(ref b, shape.HiddenBM, interval / distance, shape.Threshold);
                distance = input.DistanceAfterBM;
            }
            bool free = b == shape.HiddenBM && clock.Elapsed < span && distance > 0 && q > shape.TailThreshold &&
                clock.Move(ref a, shape.HiddenAM, interval / distance, shape.TailThreshold);
            if (!free && a == before.EndAM && b == before.EndBM) return new MotionStep(before, span);
            double path = (a + b) / (shape.HiddenAM + shape.HiddenBM);
            var pose = before.Pose(path, path, endAM: a, endBM: b);
            return new MotionStep(pose, free ? clock.Elapsed : span, free ? to : null);
        }

        private static Vector3 ClampBend(Vector3 bend, double exposedM)
        {
            double length = bend.Length();
            return length > exposedM ? bend * (float)(exposedM / length) : bend;
        }

        private static MotionStep Filament(in PartState before, in Drive input, in Shape shape, double seconds, Owner to)
        {
            double load = input.P * input.C;
            if (load <= shape.Threshold || seconds + input.RampElapsed <= input.RampSeconds * (shape.Threshold / load))
            {
                // Tangential displacement can redirect an exposed tip even with no outward flow.
                if (!input.Bend.HasValue || input.C == 0 || before.Path == 0) return new MotionStep(before, seconds);
                var shifted = before.Pose(before.Path, before.Volume, neck: before.Neck, phase: before.Phase,
                    limitPending: before.LimitPending, bend: ClampBend(input.Bend.Value, before.Path * shape.LengthM));
                return new MotionStep(shifted, seconds);
            }
            var clock = new MotionClock(load, input.RampSeconds, seconds, input.RampElapsed,input.FallSeconds);
            double f = before.Path, neck = before.Neck, radius = before.RadiusM;
            bool full = clock.Move(ref f, 1, shape.FirstSeconds, shape.Threshold);
            if (full && before.Path < 1) radius = shape.BaseRadiusM;
            bool free = full && clock.Move(ref neck, 1, shape.SecondSeconds, shape.Threshold);

            var bend = ClampBend(input.Bend ?? before.Bend, f * shape.LengthM);
            var pose = before.Pose(f, f, neck: neck, radiusM: radius, bend: bend,
                phase: full ? PhaseKind.Neck : PhaseKind.Partial);
            return new MotionStep(pose, clock.Elapsed, free ? to : null);
        }
    }
}
