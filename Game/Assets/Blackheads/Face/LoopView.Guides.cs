#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Blackheads.Face
{
    public sealed partial class LoopView
    {
        [Header("Scene view • dense layout")]
        [SerializeField] bool showNeighbours;
        [SerializeField] int inspectId;
        [SerializeField, Range(1,5)] float neighbourRangeMm = 1.85f;
        [SerializeField] bool showRadii = true, showLabels = true;

        // Shared by Scene view and the recorded overlay. No player update.
        internal struct Guide
        {
            internal Color color;
            internal Vector3[] points;
            internal string label;
        }

        void OnDrawGizmos()
        {
            if (!showNeighbours || Layout == null || Session == null) return;
            Color previous = Handles.color;
            foreach (var guide in Guides(inspectId))
            {
                Handles.color = guide.color;
                if (guide.label == null) Handles.DrawAAPolyLine(2,guide.points);
                else Handles.Label(guide.points[0],guide.label,
                    new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = guide.color } });
            }
            Handles.color = previous;
        }

        internal List<Guide> Guides(int focus)
        {
            var guides = new List<Guide>();
            int id = selected != 0 ? selected : focus;
            if (id == 0) id = Session.LastDetachedId != 0 ? Session.LastDetachedId : Layout[0].Id;
            if (!slots.ContainsKey(id)) return guides;
            var center = Pore(id).Target;
            Color amber = new(1,.78f,.12f), mint = new(.1f,1,.81f), lilac = new(.78f,.56f,1);
            foreach (var p in pores)
            {
                var t = p.Target;
                float distance = (center.Position-t.Position).magnitude*1000;
                if (distance > neighbourRangeMm) continue;
                var origin = transform.TransformPoint(t.Position);
                var ray = view.ScreenPointToRay(view.WorldToScreenPoint(origin));
                bool accessible = surface.Raycast(ray,out var hit,view.farClipPlane) && hit.triangleIndex == t.Triangle;
                var color = !accessible ? Color.gray : t.Id == id ? amber : p.Detached ? lilac : mint;
                void Ring(float mm, Color ink, int shape = 0)
                {
                    var path = new Vector3[49];
                    for (int k = 0; k <= 48; k++)
                    {
                        float a = k*Mathf.PI/24;
                        float r = mm*.001f;
                        if (shape == 1) r *= .965f*(1+.038f*Mathf.Sin(3*a+t.Id*2.3f));
                        if (shape == 2) r *= .93f*(1+.048f*Mathf.Sin(3*a+4.6f)+.035f*Mathf.Cos(5*a-4.6f));
                        path[k] = transform.TransformPoint(t.Position+r*(p.Right*Mathf.Cos(a)+
                            p.Up*Mathf.Sin(a)*(shape == 0 ? 1 : .91f)));
                    }
                    guides.Add(new Guide { points = path, color = ink });
                }
                Ring(p.RadiusMm*(1-.52f*p.Recovery),color,1);
                if (!p.Detached) Ring(p.RadiusMm,Color.white,2);
                if (t.Id == id)
                {
                    Ring(.055f,amber);
                    if (showRadii)
                    {
                        Ring(PickRadius*1000,amber);
                        Ring(4,new Color(.28f,.61f,1));
                        if (LoopVisible)
                        {
                            var path = new Vector3[Rim.Contacts.Length+1];
                            for (int j = 0; j < path.Length; ++j)
                                path[j] = transform.TransformPoint(Rim.Contacts[j%Rim.Contacts.Length]);
                            guides.Add(new Guide { points = path, color = Color.cyan });
                        }
                    }
                }
                if (showLabels)
                {
                    string label = t.Id == id ? $"#{t.Id}  {p.Progress*100:F0}%  {Session.GetPlugState(t.Id)}" :
                        $"#{t.Id}  {distance:F2} mm  {p.Progress*100:F0}%";
                    guides.Add(new Guide { points = new[] { origin }, label = label, color = color });
                }
                if (p.Landed && !p.Carried)
                {
                    var q = transform.TransformPoint(p.Flight.Support);
                    guides.Add(new Guide { points = new[] { q-.00013f*view.transform.right,q+.00013f*view.transform.right },
                        color = Color.magenta });
                    guides.Add(new Guide { points = new[] { q-.00013f*view.transform.up,q+.00013f*view.transform.up },
                        color = Color.magenta });
                }
            }
            return guides;
        }
    }
}
#endif
