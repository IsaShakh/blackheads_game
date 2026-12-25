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
        private const double MetersPerSecond = 0.002;
        private readonly double resistanceSeconds;
        private readonly double travelSeconds;
        private readonly float lengthMeters;
        private double preload;
        private double travel;

        public int PoreId { get; }
        public float Progress { get; private set; }
        public bool IsCleared => Progress == 1;
        public DetachedPlug Detached { get; private set; }

        public LoopState(int poreId, float depthMeters = 0.001f, float lengthMeters = 0.0015f,
            float hardness = 0.5f)
        {
            if (poreId <= 0) throw new ArgumentOutOfRangeException(nameof(poreId));
            if (!float.IsFinite(depthMeters) || depthMeters <= 0)
                throw new ArgumentOutOfRangeException(nameof(depthMeters));
            if (!float.IsFinite(lengthMeters) || lengthMeters <= 0)
                throw new ArgumentOutOfRangeException(nameof(lengthMeters));
            if (!float.IsFinite(hardness) || hardness < 0 || hardness > 1)
                throw new ArgumentOutOfRangeException(nameof(hardness));

            PoreId = poreId;
            this.lengthMeters = lengthMeters;
            resistanceSeconds = 0.06 + 0.34 * hardness;
            travelSeconds = depthMeters / MetersPerSecond;
        }

        // A new run reuses only the physical parameters, never preload, travel or a detached plug.
        internal LoopState(LoopState source)
        {
            PoreId = source.PoreId;
            resistanceSeconds = source.resistanceSeconds;
            travelSeconds = source.travelSeconds;
            lengthMeters = source.lengthMeters;
        }

        internal void ResetResistance() => preload = 0;

        internal void Detach()
        {
            Progress = 1;
            Detached = new DetachedPlug(PoreId, lengthMeters);
        }

        public LoopResult Step(int poreId, float pressure, float deltaSeconds, bool cancelled)
        {
            // Zero means skin outside the pore. It still receives pressure.
            bool hit = poreId == PoreId;
            pressure = cancelled || !float.IsFinite(pressure) ? 0 : Math.Clamp(pressure, 0, 1);
            if (!hit || pressure == 0)
            {
                ResetResistance();
                return new LoopResult(hit ? PoreId : 0, pressure, hit ? Progress : 0, false);
            }

            if (IsCleared || !float.IsFinite(deltaSeconds) || deltaSeconds <= 0)
                return new LoopResult(PoreId, pressure, Progress, false);

            double effort = (double)pressure * deltaSeconds;
            if (travel == 0)
            {
                preload += effort;
                if (preload <= resistanceSeconds)
                    return new LoopResult(PoreId, pressure, 0, false);
                effort = preload - resistanceSeconds;
            }

            // Preserve partial extraction on release. The last part slides out faster.
            travel = Math.Min(1, travel + effort / travelSeconds);
            Progress = (float)(travel * (0.7 + 0.3 * travel));
            if (IsCleared) Detach();
            return new LoopResult(PoreId, pressure, Progress, IsCleared);
        }
    }
}
