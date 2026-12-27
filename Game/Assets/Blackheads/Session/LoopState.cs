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
        internal double Resistance => 0.06 + 0.34 * Shape.Hardness;
        internal double Duration => Shape.DepthMeters / 0.002;
        internal double Limit => Resistance + Duration;

        public int PoreId { get; }
        public double Travel { get; private set; }
        internal double Volume => Travel * (0.7 + 0.3 * Travel);
        public float Progress => (float)Volume;
        public bool IsCleared => Detached != null;
        public DetachedPlug Detached { get; private set; }

        public LoopState(int poreId, float depthMeters = 0.001f, float lengthMeters = 0.0015f,
            float hardness = 0.5f)
            : this(poreId, new Shape(depthMeters, hardness), lengthMeters) { }

        public LoopState(int poreId, Shape shape, float lengthMeters = 0.0015f)
        {
            if (poreId <= 0) throw new ArgumentOutOfRangeException(nameof(poreId));
            if (shape.DepthMeters <= 0) throw new ArgumentOutOfRangeException(nameof(shape));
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

        internal PartState Pose(in PartState before, bool limitPending) =>
            new PartState(before.Key, before.Kind, before.Origin, volume: Volume, path: Travel,
                accessB: before.AccessB, limitPending: limitPending);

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
