using System;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    public sealed partial class StripInput
    {
        const float GapLimit = .00025f;
        readonly MeshCollider rest;
        readonly Transform head;
        readonly Camera camera;
        readonly SupportQuery support;
        readonly ToolDriver driver;
        readonly GestureInput input;
        readonly CharacterSession character;

        // Optional F7 samples. Contact fractions and gaps supplement, never bypass, K6.
        public Func<PartState,Shape,StripPatch> Profile { get; set; }
        public Func<int,int,Vector3,(float Fraction,float GapM)> Contact { get; set; }

        Vector3 Pixel(Vector3 point) => camera.WorldToScreenPoint(head.TransformPoint(point));
        Vector3 Local(Vector2 point,float z) => head.InverseTransformPoint(
            camera.ScreenToWorldPoint(new Vector3(point.x,point.y,z)));

        bool Visible(Vector3 p)
        {
            Vector3 pixel = Pixel(p);
            if (pixel.z<camera.nearClipPlane || pixel.z>camera.farClipPlane ||
                !camera.pixelRect.Contains(pixel) || !Screen.safeArea.Contains(pixel) || input.BlockingUi(pixel))
                return false;
            var ray = camera.ScreenPointToRay(pixel);
            float distance = Vector3.Distance(ray.origin,head.TransformPoint(p));
            return !rest.Raycast(ray,out _,distance-1e-6f);
        }

        bool Forbidden(int face)
        {
            int zone = character.Layout.Support.Owner(face)-1;
            return zone<0 || zone>=character.Zones.Count || character.Zones[zone].Id=="glabella";
        }

        StripSheet Place(Vector2 px,Vector2 direction)
        {
            if (character.ActiveZoneId=="glabella" ||
                !rest.Raycast(camera.ScreenPointToRay(px),out var hit,camera.farClipPlane)) return null;
            var site = LoopSupport.Resolve(character.Layout.Support.Geometry,hit);
            var n = site.Normal;
            float depth = Pixel(site.Position).z;
            var root = Local(px,depth);
            var move = Local(px+direction,depth)-root;
            var along = Vector3.ProjectOnPlane(move.magnitude>.00035f ? move :
                head.InverseTransformVector(camera.transform.up),n).normalized;
            if (along.sqrMagnitude<.99f)
                along = Vector3.ProjectOnPlane(head.InverseTransformVector(camera.transform.right),n).normalized;
            if (along.sqrMagnitude<.99f) return null;
            var sheet = new StripSheet(site,along,character.ActiveZoneId,character.StripSequence+1);
            for (int row=0;row<=StripSheet.Rows;row++)
            for (int col=0;col<=StripSheet.Columns;col++)
            {
                var estimate = site.Position+along*((col-6)*.001f)+sheet.Across*((row-1)*.002f);
                if (!LoopSupport.Project(rest,character.Layout.Support.Geometry,estimate,n,out var node) ||
                    Vector3.Dot(n,node.Normal)<.7f) return null;
                sheet.Grid[StripSheet.Index(row,col)] = node.Position;
            }
            if (!Check(sheet) || !Visible(Tab(sheet))) return null;
            return sheet;
        }

        bool Check(StripSheet sheet)
        {
            if (!rest || !head || !camera || !rest.enabled || rest.sharedMesh!=character.Layout.RestMesh ||
                character.ActiveZoneId!=sheet.Zone || sheet.Zone=="glabella") return false;
            var n = sheet.Site.Normal;
            bool any = false;
            // Each convex patch is clipped against all triangles and mask boundaries.
            // A local anchor avoids bridging a hidden fold by a long straight chord.
            for (int row=0;row<StripSheet.Rows;row++)
            for (int col=0;col<StripSheet.Columns;col++)
            {
                var a = sheet.Node(row,col);
                var b = sheet.Node(row,col+1);
                var c = sheet.Node(row+1,col);
                var d = sheet.Node(row+1,col+1);
                var center = (a+b+c+d)*.25f;
                if ((a-b).sqrMagnitude>1.55e-6f || (c-d).sqrMagnitude>1.55e-6f ||
                    (a-c).sqrMagnitude>6.2e-6f || (b-d).sqrMagnitude>6.2e-6f ||
                    !LoopSupport.Project(rest,character.Layout.Support.Geometry,center,n,out var anchor)) return false;
                var area = new Footprint(new Anchor(anchor.Triangle,anchor.Weights),
                    new[]{new[]{a,b,c},new[]{d,c,b}},GapLimit);
                var check = support.Check(area,camera);
                if (!check.Valid) return false;
                sheet.Anchors[row*StripSheet.Columns+col] = anchor;
                float gap = 0;
                foreach (var hit in check.Supports)
                {
                    var eye = -head.InverseTransformVector(camera.ScreenPointToRay(Pixel(hit.PointM)).direction).normalized;
                    if (Forbidden(hit.Triangle) || Vector3.Dot(eye,hit.Normal)<.7f ||
                        Vector3.Dot(n,hit.Normal)<.7f) return false;
                    gap = Mathf.Max(gap,hit.GapM);
                }
                var min = Vector2.Min(Vector2.Min(Pixel(a),Pixel(b)),Vector2.Min(Pixel(c),Pixel(d)));
                var max = Vector2.Max(Vector2.Max(Pixel(a),Pixel(b)),Vector2.Max(Pixel(c),Pixel(d)));
                if (!driver.InViewport(min) || !driver.InViewport(max) || input.CoversButton(min,max)) return false;
                var (fraction,extra) = Contact?.Invoke(row,col,center) ?? (1f,0f);
                if (!(fraction>=0 && fraction<=1 && extra>=0 && extra<=GapLimit)) return false;
                gap = Mathf.Max(extra,gap<1e-7f ? 0 : gap);
                sheet.Contact[row,col] = fraction*Mathf.Clamp01(1-gap/GapLimit);
                any |= sheet.Contact[row,col]>0;
            }
            foreach (var data in character.Loop.Current.Landings) if (Overlaps(sheet,data)) return false;
            foreach (var data in character.Loop.ScheduledLandings) if (Overlaps(sheet,data)) return false;
            return any;
        }

        // The finger can still be on screen when the tab has already left it.
        // Follow the physical path (at most .1 mm per sample) to the first loss.
        internal double VisibleTravel(StripSheet sheet,double start,double travel)
        {
            if (travel<=0) return 1;
            int steps = (int)Math.Ceiling(travel/.0001);
            Vector3 p = Tab(sheet,start);
            for (int i=1;i<=steps;i++)
            {
                double hi = (double)i/steps;
                Vector3 q = Tab(sheet,start+travel*hi);
                bool Clear(Vector3 point) => Visible(point) && input.FirstButton(Pixel(p),Pixel(point))>1;
                if (Clear(q)) { p=q; continue; }
                double lo = (double)(i-1)/steps;
                while ((hi-lo)*travel>1e-8)
                {
                    double mid = (lo+hi)*.5;
                    if (Clear(Tab(sheet,start+travel*mid))) lo=mid;
                    else hi=mid;
                }
                return lo;
            }
            return 1;
        }

        static bool Overlaps(StripSheet sheet,in LandingData data)
        {
            var p = data.PointM;
            var delta = new Vector3(p.X,p.Y,p.Z)-sheet.Site.Position;
            float radius = 0;
            foreach (var vertex in data.FootprintM)
                radius = Mathf.Max(radius,(vertex-p).Length());
            return Mathf.Abs(Vector3.Dot(delta,sheet.Along))<=.006f+radius &&
                Mathf.Abs(Vector3.Dot(delta,sheet.Across))<=.002f+radius &&
                Mathf.Abs(Vector3.Dot(delta,sheet.Site.Normal))<=.003f+radius;
        }

        StripPatch DefaultPatch(in Target site,in PartState part,in Shape shape,Vector3 direction)
        {
            if (part.Kind==1)
                return new StripPatch(default,shape.MouthDiameterMeters>0 ?
                    (float)shape.MouthDiameterMeters*.5f : .0004f,site.Normal);
            var x = Vector3.Cross(site.Normal,Mathf.Abs(site.Normal.y)>.999f ? Vector3.forward : Vector3.up).normalized;
            if (part.Kind==8)
            {
                float offset = (part.Key.Part-(shape.Groups.Count-1)*.5f)*.00036f;
                return new StripPatch(x*offset,.00006f,site.Normal);
            }
            if (driver.BladeProfile==null) return new StripPatch(-x*.00055f,.00012f,x);
            var blade = driver.BladeProfile(part,shape,direction);
            return new StripPatch(blade.CenterOffsetM,blade.RadiusM,blade.Opening);
        }

        void Capture(StripSheet sheet)
        {
            foreach (var part in character.Loop.Current.Parts)
            {
                if (!part.Linked || part.Kind is not (1 or 8 or 10) || part.Origin=="glabella") continue;
                if (!sites.TryGetValue(part.Key.Id,out var site) || Forbidden(site.Triangle) ||
                    Vector3.Dot(site.Normal,sheet.Site.Normal)<.7f) continue;
                var shape = character.Loop.ShapeFor(site.Id);
                var patch = Profile!=null ? Profile(part,shape) : DefaultPatch(site,part,shape,sheet.Along);
                if (!(patch.RadiusM>0 && patch.RadiusM<.05f && patch.Axis.sqrMagnitude>.99f &&
                    float.IsFinite(patch.OffsetM.sqrMagnitude))) continue;
                var point = site.Position+patch.OffsetM;
                if (Mathf.Abs(Vector3.Dot(point-sheet.Site.Position,sheet.Site.Normal))>.003f ||
                    !sheet.Locate(point,part.Key,out var seat) || !Visible(point)) continue;
                // The full sheet is already checked cell by cell. Join the target
                // to its own patch so curvature does not cut across the skin.
                var anchor = sheet.Anchors[seat.Triangle/2];
                if (!support.TryDistance(anchor,site,camera,out _)) continue;
                var lift = part.Kind==10 ? sheet.Along : sheet.Site.Normal;
                float align = Mathf.Clamp01(Vector3.Dot(lift,patch.Axis));
                sheet.Front.Add(seat,align>.999999f ? 1 : align,patch.RadiusM);
            }
        }
    }
}
