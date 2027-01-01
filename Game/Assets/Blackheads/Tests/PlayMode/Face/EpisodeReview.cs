#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackheads.Face;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    // Kept in Face.PlayMode: the editor assembly cannot depend on a test assembly.
    // No camera, clocks, hooks or texture allocations in the player.
    internal sealed class EpisodeReview : IDisposable
    {
        [Serializable] internal sealed class Shot
        {
            public string png, light, detail, camera;
            public int angle, width, height;
            public float spanMm, pxPerMm, exposureEV;
            public Vector3 position;
            public Quaternion rotation;
            public Matrix4x4 projection, view;
        }

        static readonly Func<Texture2D,byte[]> Encode = (Func<Texture2D,byte[]>)
            Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true)
                .GetMethod("EncodeToPNG",new[]{typeof(Texture2D)}).CreateDelegate(typeof(Func<Texture2D,byte[]>));
        readonly LoopView loop;
        readonly string root;
        readonly Camera eye;
        readonly Dictionary<int,(RenderTexture rt,Texture2D pixels)> buffers = new();
        readonly string[] angles, lights, levels, spans;
        readonly bool custom;
        public Camera Eye => eye;

        static string[] Values(string key, string defaults) =>
            (Environment.GetEnvironmentVariable("A723_"+key) ?? defaults).Split(',');

        public EpisodeReview(LoopView loop, string root)
        {
            this.loop = loop;
            this.root = root;
            angles = Values("ANGLES","0,-45,45,-60,60");
            lights = Values("LIGHTS","portrait,grey,rake");
            levels = Values("LEVELS","high,low");
            spans = Values("SPANS","7.6,46");
            custom = new[]{"ANGLES","LIGHTS","LEVELS","SPANS"}.Any(k=>Environment.GetEnvironmentVariable("A723_"+k)!=null);
            eye = new GameObject("Face02 review",typeof(Camera)).GetComponent<Camera>();
            eye.CopyFrom(loop.Camera);
            eye.enabled = false;
            eye.nearClipPlane = .001f;
            eye.farClipPlane = .4f;
            eye.orthographic = false;
        }

        public void Dispose()
        {
            if (eye)
            {
                eye.targetTexture = null;
                Object.Destroy(eye.gameObject);
            }
            foreach (var b in buffers.Values)
            {
                b.rt.Release();
                Object.Destroy(b.rt);
                Object.Destroy(b.pixels);
            }
            buffers.Clear();
        }

        public Shot[] Capture(string prefix, SkinSite site, Vector3 focus, int movie, bool key, bool grid,
            Action afterRender = null)
        {
            var current = loop.Session.Current;
            var game = loop.Camera;
            var view = game.worldToCameraMatrix;
            var projection = game.projectionMatrix;
            var target = RenderTexture.active;
            var detail = loop.Appearance.LowDetail;
            float skin = loop.Skin.GetFloat("_Diagnostic");
            int parts = (int)loop.Parts.Material.GetFloat("_Diagnostic");
            var shots = new List<Shot>();
            try
            {
                if (movie >= 0)
                    shots.Add(Render($"motion/{prefix.Split('/')[0]}/{movie:D5}.png", site,site.Position,
                        0,10,540,"portrait","motion",afterRender));
                if (!key) return shots.ToArray();
                foreach (var level in levels)
                foreach (var light in lights)
                foreach (var span in spans)
                foreach (var a in angles)
                {
                    if (!grid && !custom && (level!="high" || light!="portrait" || a!="0")) continue;
                    if (!grid && custom &&
                        (levels.Length==2 && level!="high" || angles.Length==5 && a!="0" ||
                         lights.Length==3 && light!="portrait")) continue;
                    if (span=="46" && grid && !custom && (level!="high" || a!="0" || light!="portrait")) continue;
                    loop.SetLowDetail(level=="low");
                    int code = light switch { "portrait"=>0, "grey"=>12, "rake"=>13, _=>throw new ArgumentException(light) };
                    loop.Skin.SetFloat("_Diagnostic",code);
                    loop.Parts.SetDiagnostic(code);
                    float mm = span=="46" ? 46 : 7.6f;
                    shots.Add(Render($"frames/{prefix}-{span}-{a}-{light}-{level}.png",site,focus,
                        int.Parse(a),mm,900,light,span=="46" ? "overview" : "macro",afterRender));
                }
                return shots.ToArray();
            }
            finally
            {
                RenderTexture.active = target;
                loop.Skin.SetFloat("_Diagnostic",skin);
                loop.Parts.SetDiagnostic(parts);
                loop.SetLowDetail(detail);
                Assert.AreSame(current,loop.Session.Current);
                Assert.AreEqual(view,game.worldToCameraMatrix);
                Assert.AreEqual(projection,game.projectionMatrix);
            }
        }

        Shot Render(string file,SkinSite site,Vector3 focus,int angle,float mm,int width,
            string light,string kind,Action afterRender)
        {
            int height = width*16/9;
            if (!buffers.TryGetValue(width,out var b))
            {
                b = (new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB),
                    new Texture2D(width,height,TextureFormat.RGB24,false));
                buffers.Add(width,b);
            }
            var head = loop.Rest.transform;
            var normal = Quaternion.AngleAxis(angle,-site.Down)*site.Normal;
            var centre = head.TransformPoint(focus);
            var axis = head.TransformDirection(normal);
            var up = head.TransformDirection(-site.Down);
            eye.targetTexture = b.rt;
            eye.aspect = (float)width/height;
            eye.transform.SetPositionAndRotation(centre+.116f*axis,Quaternion.LookRotation(-axis,up));
            eye.fieldOfView = Camera.FocalLengthToFieldOfView(.116f,mm*.001f/eye.aspect);
            eye.ResetProjectionMatrix();
            var point = (Vector2)eye.WorldToScreenPoint(centre);
            float scale = Vector2.Distance(point,eye.WorldToScreenPoint(centre+.001f*up));
            Assert.AreEqual(width/mm,scale,.01f);
            Assert.AreEqual(Mathf.Cos(angle*Mathf.Deg2Rad),Vector3.Dot(normal,site.Normal),.00001f);
            eye.Render();
            afterRender?.Invoke();
            RenderTexture.active = b.rt;
            b.pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
            var path = Path.Combine(root,file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var stream = new FileStream(path,FileMode.CreateNew))
            {
                var png = Encode(b.pixels);
                stream.Write(png,0,png.Length);
            }
            return new Shot { png=file, camera=kind, angle=angle, width=width,height=height,
                position=eye.transform.position,rotation=eye.transform.rotation,spanMm=mm,light=light,
                detail=loop.Appearance.LowDetail ? "low" : "high", pxPerMm=scale, exposureEV=0,
                projection=eye.projectionMatrix,view=eye.worldToCameraMatrix };
        }
    }
}
#endif
