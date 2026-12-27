using System;

namespace Blackheads.Session
{
    public readonly struct LoopResult
    {
        public readonly int PoreId;
        public readonly float Pressure;
        public readonly float Progress;
        public readonly bool DetachedThisStep;

        internal LoopResult(int poreId, float pressure, float progress, bool detached)
        {
            PoreId = poreId;
            Pressure = pressure;
            Progress = progress;
            DetachedThisStep = detached;
        }
    }

    public sealed class DetachedPlug
    {
        public int PoreId { get; }
        public float LengthMeters { get; }

        internal DetachedPlug(int poreId, float lengthMeters)
        {
            PoreId = poreId;
            LengthMeters = lengthMeters;
        }
    }

    // One instance per pore. Pressure integrated over time first overcomes
    // initial resistance, then advances the plug along its remaining path.
    public sealed class LoopState
    {
        private readonly float lengthMeters;
        internal Shape Shape { get; }
        internal double Effort { get; private set; }
        internal static double ResistanceFor(double hardness) => 0.06 + 0.34 * hardness;
        internal static double DurationFor(double depthMeters) => depthMeters / 0.002;
        internal double Resistance => Shape.Delay;
        internal double Duration => Shape.FirstSeconds;
        internal double Limit => Resistance + Duration;

        public int PoreId { get; }
        public double Travel { get; private set; }
        private static double Visible(double path) => path * (0.7 + 0.3 * path);
        internal double Volume => Visible(Travel);
        public float Progress => (float)Volume;
        public bool IsCleared => Detached != null;
        public DetachedPlug Detached { get; private set; }

        public LoopState(int poreId, float depthMeters = 0.001f, float lengthMeters = 0.0015f,
            float hardness = 0.5f)
            : this(poreId, new Shape(depthMeters, hardness), lengthMeters) { }

        public LoopState(int poreId, Shape shape, float lengthMeters = 0.0015f)
        {
            if (poreId <= 0) throw new ArgumentOutOfRangeException(nameof(poreId));
            if (shape.Kind != 1) throw new ArgumentOutOfRangeException(nameof(shape));
            if (!float.IsFinite(lengthMeters) || lengthMeters <= 0)
                throw new ArgumentOutOfRangeException(nameof(lengthMeters));
            PoreId = poreId;
            Shape = shape;
            this.lengthMeters = lengthMeters;
        }

        internal LoopState(LoopState source) : this(source.PoreId, source.Shape, source.lengthMeters) { }

        internal void ResetResistance()
        {
            if (Travel == 0) Effort = 0;
        }

        // Integrate only the excess over resistance. Keep the exact path separate from the visible q.
        internal void SetEffort(double total)
        {
            Effort = Math.Min(total, Limit);
            Travel = Effort >= Limit ? 1 : Math.Max(0, (Effort - Resistance) / Duration);
        }

        internal void Detach()
        {
            SetEffort(Limit);
            Detached ??= new DetachedPlug(PoreId, lengthMeters);
        }

        internal static PartState Advance(in PartState before, in Shape shape, ref MotionClock clock,
            out bool finished)
        {
            double path = before.Path, preload = before.Preload;
            finished = false;
            if (path == 0 && !clock.Charge(ref preload, shape.Delay, 0))
                return before.Pose(0, 0, preload, phase: PhaseKind.Loading);
            finished = clock.Move(ref path, 1, shape.FirstSeconds, 0);
            return path == 0 ? before.Pose(0, 0, preload, phase: PhaseKind.Loading) :
                before.Pose(path, Visible(path));
        }

        internal void Restore(in PartState pose)
        {
            Travel = pose.Path;
            Effort = Travel > 0 ? Resistance + Travel * Duration : pose.Preload;
        }

        internal PartState Pose(in PartState before, bool limitPending) =>
            before.Pose(Travel, Volume, Travel > 0 ? 0 : Effort,
                phase: Travel == 0 && Effort > 0 ? PhaseKind.Loading : PhaseKind.Rest, limitPending: limitPending);

        public LoopResult Step(int poreId, float pressure, float deltaSeconds, bool cancelled)
        {
            // Without recorded history cancellation is at the start of the step.
            bool hit = poreId == PoreId;
            pressure = cancelled || !float.IsFinite(pressure) ? 0 : Math.Clamp(pressure, 0, 1);
            if (!hit || pressure == 0)
            {
                ResetResistance();
                return new LoopResult(hit ? PoreId : 0, pressure, hit ? Progress : 0, false);
            }

            if (IsCleared || !float.IsFinite(deltaSeconds) || deltaSeconds <= 0)
                return new LoopResult(PoreId, pressure, Progress, false);

            SetEffort(Effort + (double)pressure * deltaSeconds);
            if (Effort >= Limit) Detach();
            return new LoopResult(PoreId, pressure, Progress, IsCleared);
        }
    }
}
