using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Target = Blackheads.Gestures.NoseLayout.Target;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // Same focal distance and neutral orbit as Face02. All motion below is in
    // raw pixels at the chosen zoom, with seconds local to the start of a step.
    internal static class FaceGestures
    {
        internal static void Aim(Camera camera,MeshCollider rest,Target p,Tool tool)
        {
            const float distance = .116f;
            float yaw = Mathf.Atan2(-p.Normal.x,-p.Normal.z)*Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(p.Normal.y,-1,1))*Mathf.Rad2Deg;
            var rotation = rest.transform.rotation*Quaternion.Euler(Mathf.Clamp(pitch,-50,50),yaw,0);
            float width = tool is Tool.Strip or Tool.Tissue ? .028f : .016f;
            var pivot = rest.transform.TransformPoint(p.Position);
            if (tool==Tool.Strip) pivot += rotation*Vector3.right*.0093f;
            camera.transform.SetPositionAndRotation(pivot-rotation*Vector3.forward*distance,rotation);
            var ray = new Ray(camera.transform.position,camera.transform.forward);
            if (!rest.Raycast(ray,out var hit,camera.farClipPlane) ||
                Vector3.Dot(hit.normal,-ray.direction)<.7f) throw new InvalidDataException("camera occlusion");
            camera.fieldOfView = Camera.FocalLengthToFieldOfView(hit.distance,width/camera.aspect);
        }

        internal static bool AimScene(IFaceTrial geometry,ToolDriver live,Placement site,Target p,Tool tool)
        {
            var anchor = site.Anchor;
            if (tool == Tool.Strip)
            {
                var right = Vector3.Cross(p.Normal,Vector3.up).normalized;
                if (!LoopSupport.Project(live.Rest,live.Character.Layout.Support.Geometry,
                    p.Position+right*.0093f,p.Normal,out var hit)) return false;
                anchor = new Anchor(hit.Triangle,hit.Weights);
            }
            float width = tool switch
            {
                Tool.Strip or Tool.Tissue or Tool.Vacuum => .028f,
                Tool.VidalNeedle => .018f,
                _ => .016f
            };
            return geometry.TryAim(anchor,width);
        }

        internal static Route[] Build(Camera camera, ToolDriver live, Placement site, Target p, FaceExamples face,
            IFaceTrial geometry)
        {
            var rest = live.Rest;
            string side = site.Zone is "jaw" or "left-cheek" or "right-cheek" ?
                (p.Position.x>0 ? "left" : "right") : "center";
            var gesture = face.Gesture(site.Id);
            Route Make(params RouteStep[] steps) => new(site.Id,side,null,steps);
            RouteStep Step(Tool tool,int part=0)
            {
                if (geometry == null) Aim(camera,rest,p,tool);
                else if (!AimScene(geometry,live,site,p,tool)) throw new InvalidDataException("camera occlusion");
                var correction = live.Correction;
                var shift = correction.Fixed ? correction.Offset :
                    tool is Tool.Loop or Tool.Fingers or Tool.Tweezers or Tool.VidalNeedle or Tool.Strip ?
                    LoopContact.Offset(camera.pixelRect,Screen.dpi) : Vector2.zero;
                var origin = rest.transform.TransformPoint(p.Position);
                Vector2 Px(float x,float y=0) => camera.WorldToScreenPoint(origin+
                    camera.transform.rotation*new Vector3(x,y,0)*.001f);
                TouchSample T(Phase phase,double at,float x=0,int id=8) => new(id,phase,Px(x),at);
                RouteStep With(params TouchSample[] samples)
                {
                    for (int i=0;i<samples.Length;i++)
                    {
                        var s = samples[i];
                        samples[i] = new TouchSample(s.Id,s.Phase,s.Px-shift,s.At);
                    }
                    float gain = correction.Gain;
                    if (tool==Tool.Fingers)
                        gain = correction.Fixed ? Mathf.Min(1,gain) :
                            new FingerPairInput(live.Input,rest,camera).Gain(samples[0].Px,samples[1].Px);
                    var frame = new ViewSample(camera.worldToCameraMatrix,camera.projectionMatrix,
                        rest.transform.localToWorldMatrix,camera.pixelRect,Screen.safeArea,Screen.dpi,shift,gain);
                    return new RouteStep(tool,part,frame,samples);
                }
                switch (tool)
                {
                    case Tool.Spatula:
                        return With(T(Phase.Began,.01,-2),T(Phase.Ended,.09,2));
                    case Tool.VidalNeedle:
                        if (geometry == null) return With(T(Phase.Began,.05),T(Phase.Ended,.45));
                        // Keep the summit visible beside the tip throughout the dwell.
                        // These are F9's head-local offsets for the two dome profiles.
                        var across = Vector3.Cross(p.Normal,Vector3.up).normalized;
                        var down = Vector3.Cross(p.Normal,across);
                        var aim = p.Position+(site.Kind==3 ? .000125f*across-.000372f*down :
                            .00024f*across-.00015f*down);
                        Vector2 tip = camera.WorldToScreenPoint(rest.transform.TransformPoint(aim));
                        return With(new TouchSample(8,Phase.Began,tip,.05),new TouchSample(8,Phase.Ended,tip,.45));
                    case Tool.Fingers:
                        float inner = site.Kind switch { 3=>3.45f, 5=>3.37f, _=>3.42f };
                        return With(T(Phase.Began,.05,-4),T(Phase.Began,.05,4,2),
                            T(Phase.Moved,.25,-inner),T(Phase.Moved,.25,inner,2),
                            T(Phase.Ended,10,-inner),T(Phase.Ended,10,inner,2));
                    case Tool.Tweezers:
                        var g = face.Data(site.Kind).grips.First(v=>v.part==part);
                        var right = Vector3.Cross(p.Normal,Vector3.up).normalized;
                        var rotation = Quaternion.LookRotation(p.Normal,Vector3.Cross(p.Normal,right));
                        var start = rest.transform.TransformPoint(p.Position+rotation*g.center);
                        float travel = site.Kind==7 ? .0042f : .002f;
                        TouchSample Pull(Phase phase,double at,float portion)
                        {
                            var px = (Vector2)camera.WorldToScreenPoint(start+camera.transform.up*(travel*portion));
                            return new TouchSample(8,phase,px,at);
                        }
                        return With(Pull(Phase.Began,.1,0),Pull(Phase.Moved,.3,0),Pull(Phase.Moved,.6,.45f),
                            Pull(Phase.Moved,site.Kind==8 ? .72 : .98,1),Pull(Phase.Ended,1.48,1));
                    case Tool.Tissue:
                        return With(T(Phase.Began,.05,-2),T(Phase.Moved,.35,3),T(Phase.Ended,.4,3));
                    case Tool.Strip:
                        return With(T(Phase.Began,.01,4.5f),T(Phase.Ended,.1,5.5f),
                            T(Phase.Began,1.1,-2.5f),T(Phase.Moved,2.2,19.9f),T(Phase.Ended,2.21,19.9f));
                    default:
                        float offset = gesture=="miss" ? 3 : 0;
                        return With(T(Phase.Began,.05,offset),T(Phase.Ended,5,offset));
                }
            }

            return gesture switch
            {
                "blade-loop" => new[]{Make(Step(Tool.Spatula)),Make(Step(Tool.Loop))},
                "loop-blade" => new[]{Make(Step(Tool.Loop)),Make(Step(Tool.Spatula))},
                "blade" => new[]{Make(Step(Tool.Spatula))},
                "loop" or "miss" => new[]{Make(Step(Tool.Loop))},
                "collect" => new[]{Make(Step(Tool.Loop),Step(Tool.Tissue))},
                "needle" => new[]{Make(Step(Tool.VidalNeedle))},
                "needle-loop" => new[]{Make(Step(Tool.VidalNeedle),Step(Tool.Loop))},
                "needle-pair" => new[]{Make(Step(Tool.VidalNeedle),Step(Tool.Fingers))},
                "pair" => new[]{Make(Step(Tool.Fingers))},
                "vacuum" => new[]{Make(Step(Tool.Vacuum))},
                "strip" => new[]{Make(Step(Tool.Strip))},
                "jaws" => new[]{Make(Enumerable.Range(0,site.Shape.Groups?.Count ?? 1)
                    .Select(i=>Step(Tool.Tweezers,i)).ToArray())},
                _ => throw new InvalidDataException("unknown gesture")
            };
        }
    }
}
