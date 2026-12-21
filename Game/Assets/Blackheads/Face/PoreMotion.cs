using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One instance per anchor. Elastic motion is reversible until LoopSession
    // reports actual progress. Only its one-shot event can release the root.
    public sealed class PoreMotion
    {
        public readonly FaceBinding.Target Target;
        public readonly float RadiusMm, LengthMm;
        public readonly Vector3 Right, Up;
        public float Phase { get; private set; }
        public bool Detached { get; private set; }
        public float Opening => Ease(.36f, .68f, Phase);
        public float Recovery => Ease(.85f, 1, Phase);
        public float WallDepthMm => LengthMm * .955f * Opening * (1 - Recovery) * (1 - Recovery);

        const float SeatedPhase = .74f;
        const float LoadedPhase = .32f; // Before Blender starts opening the wall at .36.
        float elapsed, progress, load;
        bool travelling;
        readonly Mesh mesh;
        readonly Vector3[] rest, points, emerge, seat;
        readonly int root;
        internal readonly PlugFlight Flight;
        internal readonly MeshRenderer Renderer;
        internal float SinceDetach { get; private set; }
        internal bool Landed { get; private set; }
        internal bool Carried { get; set; }
        internal Vector3 ClearRoot => points[root];
        internal Vector3[] Points => points;

        public PoreMotion(FaceBinding.Target target, Mesh copy)
        {
            Target = target;
            (RadiusMm, LengthMm) = target.Id switch
            {
                1 => (.36f, 1.65f),
                2 => (.45f, 1.95f),
                3 => (.51f, 2.15f),
                _ => throw new System.ArgumentOutOfRangeException(nameof(target))
            };
            // Blender track Z, up Y after the (X,Z,Y) axis exchange.
            Right = Vector3.Cross(target.Normal, Vector3.up).normalized;
            Up = Vector3.Cross(Right, target.Normal);
            mesh = copy;
            Renderer = target.Plug.GetComponent<MeshRenderer>();
            Flight = PlugFlight.For(target.Id);
            rest = copy.vertices;
            points = new Vector3[rest.Length];
            emerge = new Vector3[rest.Length];
            seat = new Vector3[rest.Length];
            var profile = new Vector4[rest.Length];

            // Port the approved Emerge and SeatedRoot shape keys from pores.py.
            // FBX already contains the basis and per-vertex pigment in head space.
            for (int i = 0; i < rest.Length; ++i)
            {
                var d = (rest[i] - target.Position) * 1000;
                profile[i].w = target.Id;
                if (Vector3.Dot(rest[i]-rest[this.root],target.Normal) < 0) this.root = i;
                float x = Vector3.Dot(d, Right), y = Vector3.Dot(d, Up);
                float t = 1 + Vector3.Dot(d, target.Normal) / LengthMm;
                float bend = Mathf.Clamp01(t) * Mathf.Clamp01(t);
                float root = 1 - Mathf.Clamp01(t);
                float lift = .94f * LengthMm + (-.21f + .66f * x - .21f * y) * bend;
                emerge[i] = Offset((-.31f * LengthMm * t - .25f * x) * bend, .31f * bend, lift);
                seat[i] = Offset(0, -.49f * RadiusMm, -.15f * LengthMm) * (root * root);
            }
            mesh.SetUVs(1,profile);
        }

        Vector3 Offset(float x, float y, float z) => (Right * x + Up * y + Target.Normal * z) * .001f;
        static float Ease(float a, float b, float t) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));

        internal void Apply(LoopResult result)
        {
            if (Detached) return;
            Detached = result.DetachedThisStep;
            progress = result.Progress;
        }

        internal void Advance(float dt, float force)
        {
            if (!Detached)
            {
                // While the pore resists, raise the cap along the original shape key.
                // Limit the rate when sliding onto a new target under full pressure.
                // Once travel starts, retain the loaded pose across interrupted holds.
                if (!travelling)
                {
                    load = Mathf.MoveTowards(load, force, dt / (force > load ? .4f : .16f));
                    travelling = progress > 0;
                }
                Pose(Mathf.Lerp(LoadedPhase * Mathf.Sqrt(load), SeatedPhase, progress));
                return;
            }
            if (Phase >= 1) return;
            // The first sample of the release key is already visible at
            // DetachedThisStep. Flight time itself starts at that event.
            if (elapsed > 0) SinceDetach += dt;
            elapsed = SinceDetach + 1f/60;
            // Lift clear first, then hold the cavity open before contracting.
            float phase = elapsed < .22f ? Mathf.Lerp(SeatedPhase, .85f, elapsed / .22f)
                : Mathf.Lerp(.85f, 1, (elapsed - .68f) / 1.6f);
            if (!Landed)
            {
                if (Phase < .765f) Pose(Mathf.Min(phase,.765f));
                if (SinceDetach >= PlugFlight.Clear)
                {
                    if (SinceDetach >= PlugFlight.Stop-1e-6f)
                    {
                        Landed = true;
                        SinceDetach = PlugFlight.Stop;
                    }
                    var flight = Flight.Evaluate(SinceDetach,ClearRoot,Target.Normal);
                    Place(flight.position,flight.rotation);
                }
            }
            Phase = phase;
        }

        internal void Place(Vector3 rootPosition, Quaternion rotation) =>
            Target.Plug.SetLocalPositionAndRotation(rootPosition-rotation*ClearRoot,rotation);

        void Pose(float phase)
        {
            if (phase == Phase) return;
            Phase = phase;
            float lift = Ease(.15f, .74f, phase);
            float trail = Ease(.50f, .625f, phase) * (1 - Ease(.64f, .765f, phase));
            var release = Offset(0, 0, .34f * LengthMm) * Ease(.735f, .785f, phase)
                + Offset(-5, 5, 3.8f - .34f * LengthMm) * Ease(.76f, .82f, phase);
            for (int i = 0; i < rest.Length; ++i)
                points[i] = rest[i] + emerge[i] * lift + seat[i] * trail + release;
            mesh.vertices = points;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
