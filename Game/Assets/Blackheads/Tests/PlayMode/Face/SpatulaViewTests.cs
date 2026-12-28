#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed partial class SpatulaViewTests
    {
        LoopView loop;
        GestureRouter router;
        SpatulaInput input;
        double time;
        SpatulaView Blade => loop.Blade;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            LoopView.EditorFaceForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            Assert.IsNotNull(Blade);
            input = Object.FindFirstObjectByType<SpatulaInput>();
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Physics.SyncTransforms();
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Spatula);
            time = 0;
        }

        [TearDown]
        public void Clear() => LoopView.EditorLaunchForNextLoad = false;

        Vector3 Point(float x, float y)
        {
            var ray = new Ray(new Vector3(x,y,-65)*.001f,Vector3.forward);
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.2f));
            return hit.point;
        }

        void Send(Phase phase,float x,float y=8,double seconds=.01)
        {
            var p = loop.Camera.WorldToScreenPoint(Point(x,y));
            router.Handle(-1,phase,p,time+=seconds);
            Blade.Draw(1f/60);
        }

        void Aim(int side) => loop.Navigate(new Vector3(side*.019f,.008f,0),.016f,true);

        [TestCase(1,9,10)]
        [TestCase(-1,19,20)]
        public void FastPassRetainsEveryEventOnOneTray(int side,int nose,int cheek)
        {
            Aim(side);
            var ids = new List<int>();
            input.Sampled += s => ids.AddRange(s.Ids);
            Send(Phase.Began,side*13);
            Send(Phase.Moved,side*25,8,.08);
            Assert.That(ids,Is.EqualTo(new[]{nose,cheek}));
            Assert.That(Enumerable.Range(0,Blade.Count).Select(Blade.Id),Is.EqualTo(ids));
            Assert.IsTrue(Blade.Visible);
            Assert.Greater(loop.Skin.GetVector("_Blade").w,.9f);
            Send(Phase.Moved,side*13,8,.08);
            Assert.AreEqual(2,Blade.Count);
            loop.Dense.Refresh();
            Assert.AreEqual(2,loop.Dense.Bodies);
            Assert.AreEqual(20,loop.Dense.Caps);
            Assert.AreEqual(0,loop.Session.LooseCount);
            Assert.AreEqual(2,loop.Session.Score);
            foreach (int id in ids)
            {
                var pore = loop.Pore(id);
                Assert.AreEqual(PlugState.OnSpatula,loop.Session.GetPlugState(id));
                Assert.IsTrue(pore.Visible && pore.Carried && pore.Detached && !pore.Landed);
                Assert.AreEqual(1,pore.Recovery);
                var root = pore.Rigid.position+pore.Rigid.rotation*pore.ClearRoot;
                Assert.Less(Vector3.Distance(root,input.Current.Center),.004f);
            }
            Assert.IsFalse(loop.Pore(side>0 ? 8 : 18).Detached);
            Send(Phase.Ended,side*13);
            Assert.Zero(loop.Skin.GetVector("_Across").w);
            router.SelectTool(ToolKind.Tissue);
            Blade.Draw(.02f);
            Assert.IsFalse(Blade.Visible);
            Assert.IsFalse(loop.Pore(nose).Visible);
            Assert.IsFalse(loop.GetComponent<TissueView>().Transfer.InFlightNear(loop.Pore(nose).Target.Position));
            router.SelectTool(ToolKind.Spatula);
            Send(Phase.Began,side*21);
            Assert.IsTrue(loop.Pore(nose).Visible && loop.Pore(cheek).Visible);
            Send(Phase.Canceled,side*21);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void ContactFollowsTheSurfaceInBothDirections(int side)
        {
            Aim(side);
            float maxGap=0, maxStep=0;
            var last = new Vector3[Blade.Geometry.Contacts.Length];
            int breaks = 0;
            input.Sampled += s => { if (!s.Touching) breaks++; };
            for (int i=0; i<=240; ++i)
            {
                float x = side*(25-Mathf.Abs(i-120)*.1f);
                Send(i==0 ? Phase.Began : Phase.Moved,x);
                Assert.IsTrue(Blade.Visible && input.Current.Touching,"At "+x);
                var g = Blade.Geometry;
                if (i>0)
                    Assert.Greater(Vector3.Dot(g.Forward,input.Current.Direction),.96f);
                for (int j=0; j<last.Length; ++j)
                {
                    Vector3 p = g.Contacts[j];
                    var ray = new Ray(p+g.Normal*.0005f,-g.Normal);
                    Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.001f));
                    maxGap = Mathf.Max(maxGap,Vector3.Distance(hit.point,p)*1000);
                    if (i>1 && i!=121) maxStep = Mathf.Max(maxStep,Mathf.Abs(last[j].z-p.z)*1000);
                    last[j]=p;
                }
            }
            Debug.Log($"A42 side={side} gap={maxGap:F6} stepZ={maxStep:F6} mm");
            Assert.Zero(breaks);
            Assert.Less(maxGap,.001f);
            Assert.Less(maxStep,.10f);
            Assert.AreEqual(2,Blade.Count);
            Send(Phase.Moved,side*13);
            Assert.Zero(loop.Skin.GetVector("_Blade").w);
            Assert.IsTrue(Blade.Visible);
            Send(Phase.Ended,side*13);
            Blade.Draw(.7f);
            Assert.IsFalse(Blade.Visible);
        }

        [Test]
        public void PartlyPressedTipMovesOnceAndLossOfSupportRemovesTheFold()
        {
            loop.Navigate(loop.Pore(4).Target.Position,.011f,true);
            loop.Session.Step(4,1,.4f,false);
            loop.Tick(1f/60);
            Assert.AreEqual(PlugState.PartiallyExtracted,loop.Session.GetPlugState(4));
            Send(Phase.Began,-2,1);
            Send(Phase.Moved,-1,1,.1);
            float slow = loop.Skin.GetVector("_Blade").w;
            Assert.Greater(slow,0);
            Send(Phase.Moved,2,1,.02);
            Assert.Greater(loop.Skin.GetVector("_Blade").w,slow);
            Assert.AreEqual(1,Blade.Count);
            Assert.AreEqual(4,Blade.Id(0));
            Assert.AreEqual(PlugState.OnSpatula,loop.Session.GetPlugState(4));
            Assert.IsFalse(loop.Pore(4).Landed);
            router.Handle(-1,Phase.Moved,new Vector2(-1,-1),time+=.1);
            Blade.Draw(.02f);
            Assert.IsFalse(input.Current.Touching);
            Assert.Zero(loop.Skin.GetVector("_Across").w);
            Send(Phase.Canceled,2,1);
            Assert.AreEqual(1,loop.Session.Score);
        }

        [UnityTest]
        public IEnumerator RestartDropsOldTrayAndRebindsToNewCharacter()
        {
            Aim(1);
            Send(Phase.Began,13);
            Send(Phase.Moved,25);
            Assert.AreEqual(2,Blade.Count);
            var session = loop.Session;
            loop.RestartSession();
            yield return null;
            yield return null;
            Assert.AreNotSame(session,loop.Session);
            Assert.Zero(Blade.Count);
            Assert.AreEqual(1,Object.FindObjectsByType<SpatulaInput>(FindObjectsSortMode.None).Length);
            router.SelectTool(ToolKind.Spatula);
            Send(Phase.Began,25);
            Send(Phase.Ended,13);
            Assert.AreEqual(10,Blade.Id(0));
            Assert.AreEqual(9,Blade.Id(1));
            Assert.AreEqual(2,loop.Session.Score);
        }
    }
}
#endif
