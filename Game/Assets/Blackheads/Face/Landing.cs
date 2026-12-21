using UnityEngine;

namespace Blackheads.Face
{
    // A2.0.5 in the current tangent frame. The direction also depends on the
    // pieces still on the skin, so a table of absolute poses cannot be reused.
    internal sealed class Landing
    {
        readonly MeshCollider skin;
        readonly PoreMotion[] all;
        readonly Vector3[] offsets = new Vector3[TissueDrape.PlugSize];
        readonly bool[] stem = new bool[TissueDrape.PlugSize];

        internal Landing(MeshCollider skin, PoreMotion[] pores)
        {
            this.skin = skin;
            all = pores;
        }

        internal PlugFlight Solve(PoreMotion p)
        {
            var n = p.Target.Normal;
            var centre = p.Target.Position;
            var tr = skin.transform;
            var root = p.ClearRoot;
            var tip = Vector3.zero;
            for (int i = 0; i < offsets.Length; ++i)
            {
                var d = offsets[i] = p.Point(i)-root;
                if (Vector3.Dot(d-tip,n) > 0) tip = d;
            }
            float length = tip.magnitude;
            for (int i = 0; i < stem.Length; ++i)
                stem[i] = Vector3.Dot(offsets[i],tip) < .36f*length*length;

            float best = float.NegativeInfinity;
            var direction = p.Right;
            for (int k = 0; k < 24; ++k)
            {
                var candidate = Quaternion.AngleAxis(15*k,n)*p.Right;
                var a = centre-candidate*.00018f;
                float clearance = .00045f;
                foreach (var other in all)
                {
                    if (other == p || other.Carried || (other.Target.Position-centre).sqrMagnitude > .005f*.005f) continue;
                    Score(other.Detached ? other.Flight.Support : other.Target.Position);
                    if (other.Detached)
                    {
                        Score(other.Flight.Root);
                        Score((other.Flight.Root+other.Flight.Support)*.5f);
                    }
                    void Score(Vector3 point)
                    {
                        var d = point-a;
                        float t = Mathf.Clamp(Vector3.Dot(d,candidate),0,length);
                        clearance = Mathf.Min(clearance,(d-t*candidate).magnitude-
                            other.RadiusMm*.001f-p.RadiusMm*.001f*Mathf.Lerp(.54f,1,t/length));
                    }
                }
                if (clearance <= best) continue;
                if (!Project(a+length*candidate,out var end) ||
                    Mathf.Abs(Vector3.Dot(end-centre,n)) > .0008f) continue;
                best = clearance;
                direction = candidate;
            }

            var across = Vector3.Cross(n,direction);
            var flat = Quaternion.FromToRotation(tip,direction);
            var basePoint = centre-direction*.00018f;
            float angle = 0, raise = 0;
            Quaternion rest = default;
            Vector3 support = default;
            // Balance the lowest cap and tail samples. Projection is against
            // the unchanged mesh, in metres. Only runs at the detach event.
            for (int step = 0; step < 7; ++step)
            {
                rest = Quaternion.AngleAxis(angle*Mathf.Rad2Deg,across)*flat;
                float tail = -1, cap = -1, tx = 0, cx = 0;
                for (int i = 0; i < offsets.Length; ++i)
                {
                    var q = rest*offsets[i];
                    var world = basePoint+q;
                    if (!Project(world,out var surface)) continue;
                    float h = Vector3.Dot(surface-world,n);
                    if (stem[i])
                    {
                        if (h > tail) { tail = h; tx = Vector3.Dot(q,direction); }
                    }
                    else if (h > cap)
                    {
                        cap = h;
                        cx = Vector3.Dot(q,direction);
                        support = surface;
                    }
                }
                raise = Mathf.Max(tail,cap)+.000004f;
                if (Mathf.Abs(tail-cap) < .0000005f || step == 6) break;
                angle = Mathf.Clamp(angle+(tail-cap)/Mathf.Max(.0005f,cx-tx),-.86f,.86f);
            }
            // The first point of contact can change on a convex ridge.
            // Solve the tilted pose as well, then ease the correction away.
            var final = basePoint+n*raise;
            var pivot = support+.000004f*n;
            var impact = Quaternion.AngleAxis(4,across)*rest;
            var start = pivot-impact*(Quaternion.Inverse(rest)*(pivot-final));
            float adjust = 0;
            foreach (var offset in offsets)
            {
                var point = start+impact*offset;
                if (Project(point,out var surface))
                    adjust = Mathf.Max(adjust,Vector3.Dot(surface-point,n)+.000004f);
            }
            return new PlugFlight(support*1000,pivot*1000,final*1000,impact,rest,n*adjust);

            bool Project(Vector3 point, out Vector3 surface)
            {
                var ray = new Ray(tr.TransformPoint(point+n*.004f),tr.TransformDirection(-n));
                bool ok = skin.Raycast(ray,out var hit,.008f);
                surface = tr.InverseTransformPoint(hit.point);
                return ok;
            }
        }
    }
}
