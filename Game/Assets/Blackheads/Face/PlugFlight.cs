using Blackheads.Session;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Face
{
    // Rigid part of A2.0.5. reference.py reads these two rotations and support
    // points from plug.blend. Distances below are mm in the FBX head frame.
    internal readonly struct PlugFlight
    {
        // Unity's imported vertex/index hash from Bindings, distinct from Blender's meshVersion.
        public const string MeshHash = "cfea26443421b60ba0f304cea0a842e6428f627a5bc47e318b65e593b9e28223";
        public const float Clear = 2f/60, Touch = 10f/60, Stop = 14f/60;
        public readonly Vector3 Support, Root;
        public readonly Quaternion Rest;
        readonly Vector3 pivot, correction;
        readonly Quaternion impact;

        public static PlugFlight For(int id) => id switch
        {
            1 => new(new(-1.369490f,16.683819f,-14.196404f), new(-1.369566f,16.684015f,-14.196896f),
                new(-.1283022f,16.08798f,-14.533029f), new(.26551467f,.44783568f,.18422207f,.83367103f),
                new(.25111824f,.42396393f,.17478140f,.85243517f)),
            2 => new(new(-.956727f,2.628345f,-22.811127f), new(-.956722f,2.628439f,-22.81165f),
                new(-.09642152f,1.1619312f,-22.919016f), new(.49505696f,.27360249f,-.12805572f,.81465459f),
                new(.47201574f,.25601322f,-.12660506f,.83404410f)),
            3 => new(new(10.434342f,1.452785f,-15.833681f), new(10.43473f,1.452978f,-15.833931f),
                new(11.864597f,.18528509f,-15.467538f), new(.32401761f,.14466216f,.37236625f,.85757148f),
                new(.30385101f,.12596834f,.35823259f,.87377113f)),
            _ => throw new System.ArgumentOutOfRangeException(nameof(id))
        };

        internal PlugFlight(Vector3 support, Vector3 contact, Vector3 root, Quaternion hit, Quaternion rest, Vector3 correction = default)
        {
            Support = support*.001f;
            pivot = contact*.001f;
            Root = root*.001f;
            impact = hit;
            this.correction = correction;
            Rest = rest;
        }

        public Pose Evaluate(float seconds, Vector3 start, Vector3 axis)
        {
            var arm = Quaternion.Inverse(Rest)*(pivot-Root);
            if (seconds >= Stop) return new Pose(Root,Rest);
            if (seconds >= Touch)
            {
                float settle = Out((seconds-Touch)/(Stop-Touch));
                var q = Quaternion.Slerp(impact,Rest,settle);
                return new Pose(pivot-q*arm+correction*(1-settle),q);
            }
            float t = Mathf.InverseLerp(Clear,Touch,seconds);
            float tilt = Mathf.SmoothStep(0,1,t);
            var delta = pivot-impact*arm-start+correction;
            float lateral = Out(t);
            float h = Vector3.Dot(delta,axis)*(tilt-lateral)+.00070f*t*Mathf.Pow(1-t,5);
            return new Pose(start+delta*lateral+axis*h,Quaternion.Slerp(Quaternion.identity,impact,tilt));
        }

        static float Out(float t) => 1-(1-t)*(1-t)*(1-t);
    }

    // One trajectory per released key. Only the session can confirm the proposed
    // landing. Sampling the visual pose never advances a clock or changes an owner.
    internal sealed class PartFlight
    {
        const double Duration = 14d/60;
        readonly double start;
        readonly Pose first, rest;
        readonly Vector3 lift;
        internal LandingData Seat { get; }

        PartFlight(SkinSite site,PartState part,double start,in LandingData seat,Pose? release = null)
        {
            this.start = start;
            Seat = seat;
            first = release ?? First(site,part);
            rest = Rest(site,part,seat);
            // A release can be in the same batch as detachment. Reuse the
            // carrier arc only to make up the height not yet gained in Transfer.
            float raised = release.HasValue
                ? Mathf.Max(0,Vector3.Dot(first.position-site.Position,site.Normal)) : 0;
            float clearance = Mathf.Max(.00055f,.65f*(float)site.Data.landingRadiusM);
            lift = (site.Normal+Local(seat.Normal)).normalized*Mathf.Max(0,clearance-raised);
        }

        // Flatten the same corner progressively on approach, reaching the
        // seated shape before K3 transfers ownership to the resting surface.
        internal static float RemainingFold(in LandingData seat,double active) =>
            Mathf.SmoothStep(0,1,(float)((seat.At-active)/Duration));

        internal static PartFlight Scheduled(SkinSite site,PartState part,in LandingData seat,Pose? release) =>
            new(site,part,seat.At-Duration,seat,release);

        internal static bool TryPlan(LoopView loop,SkinSite site,PartState part,Snapshot current,double start,
            out PartFlight flight)
        {
            flight = null;
            if (!loop || !loop.Rest || !loop.Camera || loop.Layout?.Support == null ||
                current == null || site == null || !site.Active || part.Kind != site.Kind ||
                part.Owner != Owner.InFlight || part.Key.Id != site.Id || part.Key.Run != current.Run ||
                !double.IsFinite(start) || start < 0 ||
                !PartLanding.Find(loop,site,part.Key,current,start+Duration,out var seat)) return false;
            flight = new PartFlight(site,part,start,seat);
            return true;
        }

        internal Pose Evaluate(double active)
        {
            if (active <= start) return first;
            if (active >= Seat.At) return rest;
            float t = (float)((active-start)/(Seat.At-start));
            // Lift before tilting, finish the turn by frame 10/14, then lose the
            // remaining motion at the support. Both position derivatives vanish at L.
            float tilt = Mathf.SmoothStep(0,1,1.4f*t);
            float slide = Mathf.SmoothStep(0,1,t);
            float arc = 6.75f*t*(1-t)*(1-t);
            return new Pose(Vector3.Lerp(first.position,rest.position,slide)+arc*lift,
                Quaternion.Slerp(first.rotation,rest.rotation,tilt));
        }

        internal static Pose First(SkinSite site,PartState part)
        {
            var root = site.Position;
            if (site.Kind == 5 && part.Owner == Owner.InFlight)
                root += site.Normal*(SkinRelief.ExitM(site,part)+(float)site.Data.bridgeLengthM);
            return new Pose(root,site.Rotation);
        }

        static Vector3 Local(V3 v) => new(v.X,v.Y,v.Z);

        // +Z is the exit axis of F3, +X the long axis of its landing outline.
        // Lay curved strands in the tangent plane and preserve the flake's two sides.
        internal static Quaternion Orientation(SkinSite site,PartState part,Vector3 normal,Vector3 tangent)
        {
            if (site.Kind == 10) return Quaternion.LookRotation(normal,Vector3.Cross(normal,tangent));
            if (site.Kind == 6) return Quaternion.LookRotation(tangent,Vector3.Cross(tangent,normal));
            if (site.Kind == 1 || site.Kind == 8 && part.Key.Part == 0)
                return Quaternion.LookRotation(tangent,-normal);
            var side = Quaternion.LookRotation(tangent,normal);
            if (site.Kind != 9) return side;
            var bend = Local(part.Bend);
            float angle = Mathf.Atan2(Vector3.Dot(bend,site.Down),Vector3.Dot(bend,site.Right));
            return side*Quaternion.AngleAxis(-angle*Mathf.Rad2Deg,Vector3.forward);
        }

        internal static Pose Rest(SkinSite site,PartState part,in LandingData seat)
        {
            var point = Local(seat.PointM);
            var normal = Local(seat.Normal);
            var tangent = Local(seat.Tangent);
            var rotation = Orientation(site,part,normal,tangent);
            // K6 retains the anchor on the rest mesh and checks the whole supporting
            // plane at the height of the highest patch. Reuse it even on re-entry.
            float rise = Mathf.Max(0,Vector3.Dot(Local(seat.FootprintM[0])-point,normal));
            var offset = PoreMotion.LandingOffset(site,part);
            return new Pose(point+normal*(rise+.000004f)-rotation*offset,rotation);
        }
    }
}
