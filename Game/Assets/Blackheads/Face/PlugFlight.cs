using UnityEngine;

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
}
