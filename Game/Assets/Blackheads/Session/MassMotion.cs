using System;

namespace Blackheads.Session
{
    public static class MassMotion
    {
        private static double Smooth(double x) => x * x * (3 - 2 * x);

        // Phase coordinates are independent of the fraction visible above the skin.
        internal static PartState Advance(in PartState before, in Shape shape, ref MotionClock clock,
            out bool finished)
        {
            finished = false;
            double path = before.Path, preload = before.Preload;
            double threshold = before.Kind == 6 && path >= shape.Split ? shape.TailThreshold : shape.Threshold;
            if ((path == 0 || before.Kind is 4 or 6) && !clock.Charge(ref preload, shape.Delay, threshold))
                return before.Pose(path, before.Volume, preload, phase: PhaseKind.Loading);

            switch (before.Kind)
            {
                case 2:
                case 4:
                    finished = clock.Move(ref path, 1, shape.FirstSeconds, threshold);
                    return before.Pose(path, Smooth(path), path == 0 || before.Kind == 4 ? preload : 0,
                        phase: path == 0 ? PhaseKind.Loading : PhaseKind.Partial);
                case 3:
                    if (path < shape.Split)
                    {
                        if (!clock.Move(ref path, shape.Split, shape.FirstSeconds / shape.Split, 0))
                            return before.Pose(path, path, path == 0 ? preload : 0,
                                phase: path == 0 ? PhaseKind.Loading : PhaseKind.Partial);
                        preload = 0;
                    }
                    if (!before.ShoulderPassed && !clock.Charge(ref preload, shape.SecondDelay, 0))
                        return before.Pose(path, path, preload, phase: PhaseKind.Shoulder);
                    finished = clock.Move(ref path, 1, shape.SecondSeconds / (1 - shape.Split), 0);
                    return path == shape.Split ? before.Pose(path, path, preload, phase: PhaseKind.Shoulder) :
                        before.Pose(path, path, shoulderPassed: true);
                case 5:
                    if (!clock.Move(ref path, 1, shape.FirstSeconds, threshold))
                        return before.Pose(path, (1 - shape.BridgeShare) * path, path == 0 ? preload : 0);
                    double neck = before.Neck;
                    finished = clock.Move(ref neck, 1, shape.SecondSeconds, threshold);
                    return before.Pose(1, 1 - shape.BridgeShare * (1 - neck), neck: neck, phase: PhaseKind.Neck);
                case 6:
                    if (path < shape.Split &&
                        !clock.Move(ref path, shape.Split, shape.FirstSeconds / shape.Split, threshold))
                        return before.Pose(path, path, preload, phase: path == 0 ? PhaseKind.Loading : PhaseKind.Partial);
                    finished = clock.Move(ref path, 1, shape.SecondSeconds / (1 - shape.Split), shape.TailThreshold);
                    return before.Pose(path, path, preload);
                default:
                    throw new ArgumentOutOfRangeException(nameof(before));
            }
        }

        public static double GrainCenterM(in PartState part, in Shape shape)
        {
            if (part.Kind != 4 || shape.Kind != 4) throw new ArgumentException(nameof(shape));
            return (2 * part.Path - 1) * shape.GrainAxesM.Z;
        }

        public static (double Inside, double Bridge, double Outside) DropFractions(in PartState part, in Shape shape)
        {
            if (part.Kind != 5 || shape.Kind != 5) throw new ArgumentException(nameof(shape));
            double bridge = shape.BridgeShare * part.Path * (1 - part.Neck);
            return (1 - part.Path, bridge, part.Path - bridge);
        }

        public static double FunnelRemainingM(in PartState part, in Shape shape)
        {
            if (part.Kind != 6 || shape.Kind != 6) throw new ArgumentException(nameof(shape));
            return shape.DepthMeters * (1 - part.Path);
        }
    }
}
