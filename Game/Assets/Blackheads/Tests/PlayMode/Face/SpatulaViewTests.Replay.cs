#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed partial class SpatulaViewTests
    {
        // With -captureBlade the Game camera writes every rendered frame. The
        // synthetic contact clock is slowed down for inspection at 30 fps.
        [UnityTest]
        public IEnumerator MovingAndStationaryEdgeOnBothCheeks()
        {
            bool record = System.Environment.GetCommandLineArgs().Contains("-captureBlade");
            const int w=900, h=1200;
            const string dir = "Logs/A42/";
            var cam = loop.Camera;
            float previous = Time.captureDeltaTime;
            RenderTexture buffer = null;
            Texture2D pixels = null;
            try
            {
                if (record)
                {
                    Time.captureDeltaTime = 1f/30;
                    buffer = RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                    pixels = new Texture2D(w,h,TextureFormat.RGB24,false);
                    cam.targetTexture = buffer;
                    cam.aspect = (float)w/h;
                }
                foreach (int side in new[] {1,-1})
                {
                    Aim(side);
                    string name = side>0 ? "left" : "right";
                    if (record) Directory.CreateDirectory(dir);
                    using var movie = record ? File.Create(dir+name+".rgb") : null;
                    int n = record ? 60 : 12;
                    int before = record ? 10 : 1;
                    int after = record ? 32 : 4;
                    for (int i=-before; i<=n+after; ++i)
                    {
                        if (i>=0 && i<=n+3)
                        {
                            float x = side*(13+12f*Mathf.Min(i,n)/n);
                            Phase phase = i==0 ? Phase.Began : i==n+3 ? Phase.Ended : Phase.Moved;
                            router.Handle(-1,phase,cam.WorldToScreenPoint(Point(x,8)),time+=.25/n);
                        }
                        yield return null;
                        if (i>=0 && i<=n+2)
                        {
                            Assert.IsTrue(Blade.Visible && input.Current.Touching,name+" "+i);
                            float pressure = loop.Skin.GetVector("_Blade").w;
                            if (i>0 && i<=n) Assert.Greater(pressure,.5f);
                            else Assert.Zero(pressure);
                        }
                        if (!record) continue;
                        Read(movie);
                        if (i==n/2 || i==n || i==n+2)
                        {
                            var g = Blade.Geometry;
                            var p = input.Current.Center;
                            string key = i==n/2 ? "fold" : i==n ? "loaded" : "hold";
                            var old = new Pose(cam.transform.position,cam.transform.rotation);
                            float fov = cam.fieldOfView;
                            // Keep the rays of the game camera unchanged during input.
                            Zoom(key,old.rotation,p-.0013f*g.Forward,.0076f);
                            Vector3 eye = (g.Normal*.29f+g.Forward*.05f+side*g.Across).normalized;
                            Zoom(key+"-side",Quaternion.LookRotation(-eye,g.Normal),p,.0062f);
                            cam.transform.SetPositionAndRotation(old.position,old.rotation);
                            cam.fieldOfView = fov;
                            void Zoom(string label, Quaternion q, Vector3 target,float span)
                            {
                                cam.transform.SetPositionAndRotation(target-q*Vector3.forward*.116f,q);
                                cam.fieldOfView = Camera.FocalLengthToFieldOfView(.116f,span/cam.aspect);
                                using var still = File.Create(dir+name+"-"+label+".rgb");
                                Read(still);
                            }
                        }
                    }
                    Assert.AreEqual(side==1 ? 2 : 4,Blade.Count);
                    Assert.AreEqual(Blade.Count,loop.Session.Score);
                    Assert.Zero(loop.Skin.GetVector("_Across").w);
                    if (record) Assert.IsFalse(Blade.Visible);
                }
            }
            finally
            {
                if (record)
                {
                    cam.targetTexture = null;
                    cam.ResetAspect();
                    Time.captureDeltaTime = previous;
                    RenderTexture.ReleaseTemporary(buffer);
                    Object.Destroy(pixels);
                }
            }

            void Read(Stream file)
            {
                var old = RenderTexture.active;
                // RenderMeshInstanced submissions are consumed by a camera pass.
                // Submit again for every manual render, including the side view.
                loop.Submit();
                cam.Render();
                RenderTexture.active = buffer;
                pixels.ReadPixels(new Rect(0,0,w,h),0,0,false);
                RenderTexture.active = old;
                file.Write(pixels.GetRawTextureData());
            }
        }
    }
}
#endif
