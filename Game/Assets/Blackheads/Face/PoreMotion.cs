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
        internal PlugFlight Flight;
        internal readonly MeshRenderer Renderer;
        internal float SinceDetach { get; private set; }
        internal bool Landed { get; private set; }
        internal bool Carried { get; set; }
        internal Vector3 ClearRoot => template == null ? points[root] : Point(template.Root);
        internal Vector3 Point(int i) => template == null ? points[i] :
            Target.Position + Orientation * (template.Clear[i] * Scale);
        internal int VertexCount => template == null ? points.Length : template.Clear.Length;
        internal float Progress => progress;
        internal bool Detailed => Phase > 0;
        internal bool Visible = true;
        internal readonly Quaternion Orientation;
        internal readonly float Scale, Tint, Setback;
        internal bool Changed = true;
        internal Pose Rigid = new(Vector3.zero, Quaternion.identity);
        readonly WaxTemplate template;
        internal Vector3[] Emerge => emerge;
        internal Vector3[] Seat => seat;
        internal int RootIndex => root;
        internal int RootIndexDense => template.Root;

        // Only state and a transform per dense target. Shape keys and pigment
        // live once on the shared template, including the hidden taper.
        internal PoreMotion(Blackheads.Gestures.NoseLayout.Target target, WaxTemplate source,
            Vector3? refinementCenter = null)
        {
            template = source;
            Target = new FaceBinding.Target(target.Id,target.Triangle,target.Weights,
                refinementCenter ?? target.Position,target.Normal,target.UV,null);
            uint seed = unchecked((uint)target.Id * 2654435761u);
            float Sample()
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                return (seed >> 8) / 16777216f;
            }
            Scale = Mathf.Lerp(.80f,1.005f,Sample());
            Tint = Mathf.Lerp(.68f,1.24f,Sample());
            Setback = Mathf.Lerp(-.000012f,.000039f,Sample());
            RadiusMm = .45f * Scale;
            LengthMm = 1.95f * Scale;
            var spin = Quaternion.AngleAxis(360*Sample(),target.Normal);
            Right = spin * Vector3.Cross(target.Normal,Vector3.up).normalized;
            Up = Vector3.Cross(Right,target.Normal);
            Orientation = Quaternion.LookRotation(-target.Normal,Up)*source.InverseBasis;
        }

        internal void Reset()
        {
            Visible = Changed = true;
            Detached = Landed = Carried = travelling = false;
            Phase = SinceDetach = elapsed = progress = load = 0;
            Flight = default;
            Rigid = new Pose(Vector3.zero,Quaternion.identity);
        }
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
        internal static float Ease(float a, float b, float t) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));

        // ToolsV2 keeps Tip's curved centreline, translating each section
        // without squeezing it. K4 already converted travel into visible q.
        // Contact pressure acts later, independently of the retained section.
        internal static Vector3 RetainedTip(Vector3 point, in Shape shape, float q)
        {
            const float length = .00195f, radius = .00045f;
            float scale = (float)shape.MouthDiameterMeters / (2 * radius);
            float depth = (float)shape.DepthMeters;
            float t = 1 + point.z / length;
            float bend = Mathf.Clamp01(t);
            // A softer stem yields earlier. Both ends of the motion stay on
            // the calibrated rest and landing profiles, even for extreme plugs.
            float give = 1 + .6f*(.5f-(float)shape.Hardness)*(1-q);
            float lean = .31f * bend * bend * q * give;
            return new Vector3(point.x * scale - depth * t * lean,
                (point.y - .001f * lean) * scale, depth * (point.z / length + q));
        }

        // Local point projected to the centre of the F3 landing outline, at the
        // bottom of the body after the roll chosen by PartFlight. This construction
        // is independent of the previous render frame and of the active LOD.
        internal static Vector3 LandingOffset(SkinSite site,PartState part)
        {
            var data = site.Data;
            float radius = .5f*(float)data.mouthDiameterM;
            float half = .5f*(float)data.exitM;
            switch (site.Kind)
            {
                // Outer +Y of the released Tip (RetainedTip, q=1) is 0.21434 mm.
                case 1: return new Vector3(0,.000215f*(radius/.0004f),half);
                case 2: return new Vector3(0,-.87f*radius,half);
                case 3: return new Vector3(0,-.81f*radius,half);
                case 4: return new Vector3(0,-data.semiAxesM.y,half);
                case 5:
                    float r = (float)System.Math.Pow(3*data.volumeM3/(4*System.Math.PI),1d/3);
                    return new Vector3(0,-r,r);
                case 6: return new Vector3(-radius,0,half);
                case 7:
                    // The conservative disk covers half the length in either direction
                    // from the material midpoint, not the midpoint of the chord.
                    var arch = new Vector3[33];
                    HairParts.Arch(site,part,arch);
                    float remaining = .5f*(float)site.Shape.VisibleHairM(part);
                    for (int i = 1; i < arch.Length; ++i)
                    {
                        float step = Vector3.Distance(arch[i-1],arch[i]);
                        if (remaining <= step)
                        {
                            var mid = Vector3.Lerp(arch[i-1],arch[i],remaining/step);
                            return new Vector3(mid.x,-(float)data.strandRadiusM,mid.z);
                        }
                        remaining -= step;
                    }
                    throw new System.InvalidOperationException("Missing midpoint of the released hair.");
                case 8:
                    // The two F3 sectors rest on opposite sides of the common sheath.
                    float side = radius*1.12f + (float)data.strandRadiusM;
                    return new Vector3(0,part.Key.Part == 0 ? side : -side,half);
                case 9: return FilamentOffset(site,part);
                case 10: return Vector3.zero;
                default: throw new System.ArgumentOutOfRangeException(nameof(site));
            }
        }

        // Invert the circular arc used by DropAndFlake.Filament. The widest
        // ring sits halfway along it, even when the exposed tip bent sideways.
        static Vector3 FilamentOffset(SkinSite site,PartState part)
        {
            float length = (float)site.Shape.LengthM;
            float radius = (float)site.Shape.BodyRadiusM(part);
            var bend = new Vector3(part.Bend.X,part.Bend.Y,part.Bend.Z);
            var local = new Vector3(Vector3.Dot(bend,site.Right),Vector3.Dot(bend,site.Down),0);
            float shift = local.magnitude;
            if (shift == 0) return new Vector3(0,-radius,.5f*length);
            float lo = 0, hi = 1.5f;
            for (int i = 0; i < 18; ++i)
            {
                float mid = .5f*(lo+hi);
                float s = Mathf.Sin(.5f*mid);
                if (2*s*s*length < mid*shift) lo = mid;
                else hi = mid;
            }
            float angle = Mathf.Min(.5f*(lo+hi),.8f*length/radius);
            var along = local/shift;
            return (length/angle)*(along*(1-Mathf.Cos(.5f*angle)) + Vector3.forward*Mathf.Sin(.5f*angle))
                + radius*Vector3.Cross(along,Vector3.forward);
        }

        internal void Apply(LoopResult result)
        {
            if (Detached) return;
            Detached = result.DetachedThisStep;
            progress = result.Progress;
        }

        // The same mesh moves directly onto the blade. No loose flight or
        // landing is registered with the tissue, even after a partial press.
        internal void Scrape()
        {
            Detached = Carried = Changed = true;
            Phase = progress = 1;
            Show(false);
        }

        internal void Advance(float dt, float force)
        {
            if (!Detached)
            {
                if (force == 0 && load == 0 && progress == 0) return;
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
            Changed = true;
            Phase = phase;
        }

        internal void Place(Vector3 rootPosition, Quaternion rotation)
        {
            Changed = true;
            Rigid = new Pose(rootPosition-rotation*ClearRoot,rotation);
            if (template == null) Target.Plug.SetLocalPositionAndRotation(Rigid.position,rotation);
        }

        internal void Show(bool visible)
        {
            Changed |= visible != Visible;
            Visible = visible;
            if (template == null) Renderer.enabled = visible;
        }

        internal static Vector3 ReleaseOffset(float phase, float length) =>
            new Vector3(0,0,.34f * length) * Ease(.735f,.785f,phase)
            + new Vector3(-5,5,3.8f - .34f * length) * Ease(.76f,.82f,phase);

        void Pose(float phase)
        {
            if (phase == Phase) return;
            Phase = phase;
            if (template != null) { Changed = true; return; }
            float lift = Ease(.15f, .74f, phase);
            float trail = Ease(.50f, .625f, phase) * (1 - Ease(.64f, .765f, phase));
            var delta = ReleaseOffset(phase,LengthMm);
            var release = Offset(delta.x,delta.y,delta.z);
            for (int i = 0; i < rest.Length; ++i)
                points[i] = rest[i] + emerge[i] * lift + seat[i] * trail + release;
            mesh.vertices = points;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }
    }
}
