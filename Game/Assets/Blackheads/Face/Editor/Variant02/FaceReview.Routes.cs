using System;
using System.IO;
using Blackheads.Gestures;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face.Editor
{
    public sealed partial class FaceReview
    {
        Vector3 Point(float x,float y)
        {
            Require(loop.Rest.Raycast(new Ray(new Vector3(x,y,-65)*.001f,Vector3.forward),out var hit,.2f),"Surface");
            return hit.point;
        }

        public static void Plates()
        {
            using (var r = new FaceReview(900,900))
            {
                r.Plate("tip",0,1,0);
                r.Plate("bridge",0,17,0);
                r.Plate("lining",0,-7,0,35,-28.81f);
                foreach (int side in new[] {1,-1})
                {
                    string label = side > 0 ? "L" : "R";
                    foreach (var (name,x,y,angle) in new[] {("wing",13,0,35),("fold",17,-2,43),("join",22,3,32),
                            ("cheek",34,6,22),("side",54,6,53),("edge",59,4,58),("malar",43,11,48),
                            ("before",14,8,22),("after",22,8,22),("under",30,19,16)})
                        r.Plate(name+label,side*x,y,side*angle);
                }
                r.Plate("overview",0,0,0,46);
            }
            foreach (bool full in new[] {true,false})
            {
                using var r = new FaceReview(900,1600,full);
                string folder = full ? "full/" : "local/";
                foreach (var (id,key) in new[] {(4,"tip"),(12,"left"),(22,"right"),(15,"edgeL"),(25,"edgeR")})
                {
                    r.Aim(id);
                    r.Save(folder+key);
                }
                r.Aim(9);
                r.router.SetMode(GestureMode.Tool);
                r.Send(Phase.Began,r.Pos(9));
                r.Tick(20);
                r.Save(folder+"rim");
                if (!full)
                {
                    int i=0;
                    foreach (var layer in new[] {"normal","ao","visibility","wide","coat","relief","zones","pressure","albedo","film","surface"})
                    {
                        r.loop.Skin.SetFloat("_Diagnostic",++i);
                        r.Save("debug/"+layer);
                    }
                    r.loop.Skin.SetFloat("_Diagnostic",0);
                    try
                    {
                        GL.wireframe = true;
                        r.Save("debug/triangles");
                    }
                    finally { GL.wireframe = false; }
                }
            }
        }

        // Orthographic reference reproduces skin/render.py. Interactive views remain perspective.
        void Plate(string name,float x,float y,float angle,float span=7.6f,float pitch=0)
        {
            cam.orthographic = true;
            cam.orthographicSize = span*.0005f;
            var rotation = Quaternion.Euler(pitch,-angle,0);
            cam.transform.SetPositionAndRotation(Point(x,y)-rotation*Vector3.forward*.14f,rotation);
            Save("macro/"+name,false);
        }

        static float Ease(float t) => Mathf.SmoothStep(0,1,t);

        public static void Limits()
        {
            foreach (int width in new[] {675,900,1200})
            {
                using var r = new FaceReview(width/2,800);
                foreach (int mm in new[] {8,28})
                foreach (int x in new[] {-59,-34,-19,0,19,34,59})
                {
                    r.loop.Navigate(new Vector3(x,30,0)*.001f,mm*.001f,true);
                    r.Save($"limits/{width/2}-{mm}-{x}");
                }
            }
        }

        public static void Movies()
        {
            Tour();
            Actions();
            Crossings();
            Pads();
        }

        public static void Tour()
        {
            using (var r = new FaceReview())
            {
                r.Record("tour");
                r.Tick(10);
                for (int i=0; i<=70; i++)
                {
                    r.Aim(4,Mathf.Lerp(20.8f,7.6f,Ease(i/70f)));
                    r.Tick();
                }
                for (int i=0; i<60; i++)
                {
                    r.Aim(4,Mathf.Lerp(7.6f,16,Ease(i/59f)));
                    r.Tick();
                }
                foreach (int side in new[] {1,-1})
                    for (int i=0; i<=240; i++)
                    {
                        float t = Ease(1-Mathf.Abs(i-120)/120f);
                        r.loop.Navigate(new Vector3(side*.059f*t,Mathf.Lerp(.001f,.006f,t),0),.016f,true);
                        r.Tick();
                    }
                r.Tick(12);
            }
        }

        public static void Actions()
        {
            using (var r = new FaceReview())
            {
                foreach (var (id,name) in new[] {(4,"nose"),(12,"left"),(22,"right")})
                {
                    r.Record(name);
                    r.Action(id,name=="nose" ? "tip" : name,true);
                }
            }
        }

        public static void Pads()
        {
            using var r = new FaceReview();
            r.Record("pad");
            foreach (int side in new[] {1,-1})
            {
                r.loop.Navigate(r.Point(side*19,8),.025f,true);
                r.router.SetMode(GestureMode.Tool);
                r.router.SelectTool(ToolKind.Tissue);
                int start = side>0 ? 21 : 23;
                Vector3 a = r.loop.Control(start).Position;
                Vector3 b = r.loop.Control(start+1).Position;
                r.Send(Phase.Began,a);
                r.Tick(13);
                for (int k=0; k<=96; k++)
                {
                    float t = Ease(1-Mathf.Abs(k-48)/48f);
                    r.Send(Phase.Moved,Vector3.Lerp(a,b,t));
                    r.Tick();
                    Require(r.cloth.Visible,"Lost tissue on upper path");
                }
                r.Send(Phase.Ended,a);
                r.Tick(178);
            }
        }

        public static void Crossings()
        {
            foreach (bool reference in new[] {true,false})
            {
                using var r = new FaceReview(900,1600,reference);
                string mode = reference ? "full" : "local";
                r.Record(mode);
                foreach (int s in new[] {1,-1}) r.Slide(s,8,13,25,120);
            }
            foreach (bool hard in new[] {true,false})
            {
                using var r = new FaceReview();
                r.loop.OriginalSeat = hard;
                if (hard) r.loop.Skin.SetFloat("_Feather",0);
                r.Record(hard ? "hard" : "soft");
                foreach (int s in new[] {1,-1}) r.Slide(s,6,12.7f,15.2f,60);
            }
        }

        void Slide(int sign,float y,float a,float b,int steps)
        {
            loop.Navigate(Point(sign*(a+b)*.5f,y), (b-a+6)*.001f, true);
            router.SetMode(GestureMode.Tool);
            Send(Phase.Began,Point(sign*a,y));
            Tick(10);
            int misses = 0;
            for (int k=0; k<=2*steps; k++)
            {
                float t = 1-Mathf.Abs(k-steps)/(float)steps;
                var p = Point(sign*Mathf.Lerp(a,b,t),y);
                Send(Phase.Moved,p);
                Tick();
                if (!loop.LoopVisible) misses++;
            }
            Send(Phase.Ended,Point(sign*a,y));
            Tick(15);
            Debug.Log($"A416 route y={y} side={sign} misses={misses}");
            if (!loop.OriginalSeat) Require(misses==0,"Pass lost the loop");
        }
    }
}
