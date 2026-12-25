using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using Blackheads.Gestures;

namespace Blackheads.Face.Editor
{
    public sealed partial class FaceReview
    {
        public static void Landings()
        {
            using var r = new FaceReview();
            using var log = File.CreateText(Dir+"reports/landings.csv");
            log.WriteLine("id,hits,samples,minGapMm,score");
            var loop = r.loop;
            r.router.SetMode(GestureMode.Tool);
            for (int id=4; id<=25; id++)
            {
                r.Aim(id,9);
                var pose = loop.Pore(id);
                r.Send(UnityEngine.InputSystem.TouchPhase.Began,r.Pos(id));
                for (int i=0; i<65 && !pose.Detached; i++) r.Tick();
                Require(pose.Detached,"Extraction "+id);
                r.Send(UnityEngine.InputSystem.TouchPhase.Ended,r.Pos(id));
                r.Tick(40);
                Require(pose.Landed && loop.Session.TryGetLoosePosition(id,out _),"Missing landing "+id);
                var axis = pose.Target.Normal;
                float min = float.PositiveInfinity;
                int hits = 0;
                for (int i=0; i<pose.VertexCount; i++)
                {
                    var p = pose.Flight.Root+pose.Flight.Rest*(pose.Point(i)-pose.ClearRoot);
                    if (!loop.Rest.Raycast(new Ray(p+axis*.004f,-axis),out var hit,.008f)) continue;
                    min = Mathf.Min(min,Vector3.Dot(p-hit.point,axis)*1000);
                    hits++;
                }
                log.WriteLine($"{id},{hits},{pose.VertexCount},{min:R},{loop.Session.Score}");
                Require(min >= -.001f && min < .01f && loop.Session.Score == id-3,"Support "+id);
            }
        }

        public static void Measures()
        {
            using var r = new FaceReview();
            var loop = r.loop;
            var mesh = loop.Display;
            var pos = mesh.vertices;
            var norm = mesh.normals;
            var tri = mesh.triangles;
            var profile = new List<Vector4>();
            mesh.GetUVs(1,profile);
            using (var dump = new BinaryWriter(File.Create(Work+"display.bin")))
            {
                dump.Write(pos.Length);
                dump.Write(tri.Length);
                for (int i=0; i<pos.Length; i++)
                {
                    for (int j=0; j<3; j++) dump.Write(pos[i][j]*1000);
                    for (int j=0; j<3; j++) dump.Write(norm[i][j]);
                    for (int j=0; j<4; j++) dump.Write(profile[i][j]);
                }
                foreach (int i in tri) dump.Write(i);
            }
            using var file = File.CreateText(Dir+"reports/seating.csv");
            file.WriteLine("group,side,index,x,y,z,nx,ny,nz,owner,fit,seat,ax,ay,az,stepMm,rimStepMm");
            var gates = FaceSetup.Load<TextAsset>("Eligibility.bytes").bytes;
            var previous = new Vector3[96];
            foreach (int side in new[] {1,-1})
            {
                foreach (int y in new[] {8,6,4,2,0,-2})
                foreach (int direction in new[] {1,-1})
                {
                    Vector3 last = default;
                    bool valid = false;
                    for (int k=0; k<=120; k++)
                    {
                        float x = side*(19+direction*(k-60)*.1f);
                        bool pass = Sample("path"+y+"_"+direction,side,k,x,y,ref last,ref valid);
                        if (y==8) Require(pass,"Upper path");
                    }
                }
                foreach (var (x,y) in new[] {(12f,3f),(14.7f,2.2f),(19.7f,5f),(12f,0f),(14.7f,-2f),(19.7f,-2f)})
                {
                    Vector3 last = default;
                    bool valid = false;
                    var pass = Sample("probe",side,0,side*x,y,ref last,ref valid);
                    if (y>0) Require(pass,"Probe");
                }
            }

            using var targets = File.CreateText(Dir+"reports/profiles.csv");
            targets.WriteLine("slot,id,radius,length,ax,ay,az");
            for (int i=0; i<loop.Count; i++)
            {
                var pore = loop.At(i);
                var axis = pore.Target.Normal;
                Require(loop.Rim.Seat(pore.Target.Position,ref axis),"Seat "+i);
                targets.WriteLine($"{i+1},{pore.Target.Id},{pore.RadiusMm:R},{pore.LengthMm:R},{axis.x:R},{axis.y:R},{axis.z:R}");
            }

            bool Sample(string group,int side,int index,float x,float y,ref Vector3 last,ref bool valid)
            {
                var ray = new Ray(new Vector3(x,y,-65)*.001f,Vector3.forward);
                Require(loop.Rest.Raycast(ray,out var hit,.2f),"Ray");
                var n = loop.Rim.Normal(hit);
                var p = hit.point;
                bool fit = loop.Rim.Fit(p,n);
                var axis = n;
                bool seat = loop.Rim.Seat(p,ref axis);
                float step = index == 0 ? 0 : (p-last).magnitude*1000;
                float shift = 0;
                if (seat && valid)
                    for (int i=0; i<96; i++) shift = Mathf.Max(shift,(loop.Rim.Contacts[i]-previous[i]).magnitude*1000);
                if (seat) loop.Rim.Contacts.CopyTo(previous,0);
                valid = seat;
                last = p;
                int owner = gates[hit.triangleIndex];
                file.WriteLine($"{group},{side},{index},{x:R},{y:R},{p.z*1000:R},{n.x:R},{n.y:R},{n.z:R},{owner},{fit},{seat},{axis.x:R},{axis.y:R},{axis.z:R},{step:R},{shift:R}");
                return seat && owner!=0;
            }
        }
    }
}
