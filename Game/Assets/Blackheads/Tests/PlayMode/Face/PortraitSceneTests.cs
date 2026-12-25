#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Blackheads.Face;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class PortraitSceneTests
    {
        LoopView loop;
        GestureRouter router;
        TissueView tissue;
        double time;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorFaceForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            tissue = loop.GetComponent<TissueView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Physics.SyncTransforms();
            Assert.AreSame(loop.Session,loop.Character.Loop);
            Assert.AreEqual(22,loop.Count);
            Assert.AreNotSame(loop.Rest.sharedMesh,loop.Display);
            Assert.AreEqual(106137,loop.Rest.sharedMesh.vertexCount);
            Assert.That(loop.Display.vertexCount,Is.InRange(106137,250000));
        }

        [TearDown]
        public void Clear() => LoopView.EditorFaceForNextLoad = false;

        void Steps(int count)
        {
            for (int i=0; i<count; i++)
            {
                loop.Tick(1f/30);
                tissue.Tick(1f/30);
                time += 1d/30;
            }
        }

        void Send(Phase phase,Vector3 position)
        {
            Vector2 at = loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(position));
            router.Handle(-1,phase,at,time+=.01);
        }

        [Test]
        public void EveryDiagnosticTargetHasOneOwnerAndReceivesTheTool()
        {
            var ids = new HashSet<int>();
            for (int i=1; i<=24; i++)
                Assert.That(loop.Control(i).Normal.magnitude,Is.EqualTo(1).Within(.0001f));
            for (int i=0; i<loop.Count; i++)
            {
                var t = loop.At(i).Target;
                Assert.IsTrue(ids.Add(t.Id));
                Assert.IsTrue(loop.Allowed(t.Triangle));
                Assert.IsTrue(loop.Character.TryGetPoreZone(t.Id,out var zone));
                router.SetMode(GestureMode.Camera);
                loop.Navigate(t.Position,.009f);
                Steps(36);
                var u = loop.Camera.WorldToViewportPoint(loop.transform.TransformPoint(t.Position));
                Assert.That(u.x,Is.InRange(0f,1f),t.Id.ToString());
                Assert.That(u.y,Is.InRange(0f,1f),t.Id.ToString());
                Assert.AreEqual(zone,loop.Character.ActiveZoneId,t.Id.ToString());
                router.SetMode(GestureMode.Tool);
                Send(Phase.Began,t.Position);
                Assert.IsTrue(loop.LoopVisible,t.Id.ToString());
                Assert.AreEqual(t.Id,loop.SelectedId);
                Send(Phase.Canceled,t.Position);
                Assert.AreEqual(0,loop.Pressure);
            }
            Assert.AreEqual(0,loop.Session.Score);
        }

        [Test]
        public void ActualDragAndPinchReachBothCheeksAndRespectTheMacroStop()
        {
            router.SetMode(GestureMode.Camera);
            float width = loop.Camera.pixelWidth;
            Vector2 start = new Vector2(width*.5f,loop.Camera.pixelHeight*.5f);
            void Finger(int id,Phase phase,float x) =>
                router.Handle(id,phase,start+Vector2.right*(width*x),time+=.02);
            Finger(1,Phase.Began,-.03f);
            Finger(2,Phase.Began,.03f);
            Finger(2,Phase.Moved,.44f);
            Finger(2,Phase.Ended,.44f);
            Finger(1,Phase.Ended,-.03f);
            Steps(26);
            Assert.AreEqual(LoopView.CloseWidth,loop.Width,1e-6f);
            foreach (int side in new[] {1,-1})
            {
                loop.Navigate(loop.Control(side==1 ? 21 : 23).Position,.018f,true);
                Steps(25);
                Assert.AreEqual("nose",loop.Character.ActiveZoneId);
                for (int i=0; i<5; i++)
                {
                    Finger(1,Phase.Began,.39f*side);
                    for (int step=1; step<=16; step++)
                    {
                        Finger(1,Phase.Moved,(.39f-.78f*step/16)*side);
                        Steps(1);
                    }
                    Finger(1,Phase.Ended,-.39f*side);
                    Steps(21);
                    if (i==0)
                    {
                        var ray = loop.Camera.ViewportPointToRay(new Vector3(.5f,.5f));
                        Assert.IsTrue(loop.Rest.Raycast(ray,out var crossing,.3f));
                        Assert.AreEqual(.014f+.78f*loop.Width,side*crossing.point.x,.00015f,"Drag cut short at the boundary");
                    }
                }
                var cam = loop.Camera;
                Assert.IsTrue(loop.Rest.Raycast(cam.ViewportPointToRay(new Vector3(.5f,.5f)),out var hit,.3f));
                Assert.Greater(side*hit.point.x,.052f);
                Assert.AreEqual(side==1 ? "left-cheek" : "right-cheek",loop.Character.ActiveZoneId);
                var pose = cam.transform.position;
                Steps(10);
                Assert.Less(Vector3.Distance(pose,cam.transform.position),1e-6f);
            }
        }

        [Test]
        public void CrossBothFoldsInBothDirectionsAndRecover()
        {
            foreach (int side in new[] {1,-1})
            {
                loop.Navigate(new Vector3(side*.019f,.008f,0),.018f,true);
                router.SetMode(GestureMode.Tool);
                for (int i=0; i<=240; i++)
                {
                    float x = side*(25-Mathf.Abs(i-120)*.1f);
                    var ray = new Ray(new Vector3(x,8,-65)*.001f,Vector3.forward);
                    Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.2f));
                    Assert.IsTrue(loop.Allowed(hit.triangleIndex));
                    Send(i==0 ? Phase.Began : Phase.Moved,hit.point);
                    Steps(1);
                    Assert.IsTrue(loop.LoopVisible,x.ToString());
                    if (i==240) Send(Phase.Ended,hit.point);
                }
                Steps(30);
                Assert.Less(loop.Indentation,.0001f);
                Assert.IsFalse(loop.LoopVisible);
            }
        }

        [UnityTest]
        public IEnumerator SharedProgressAndPickupAcrossThreeZonesThenRestart()
        {
            int done = 0;
            var session = loop.Session;
            foreach (int id in new[] {4,12,22})
            {
                var p = loop.Pore(id).Target.Position;
                router.SetMode(GestureMode.Camera);
                loop.Navigate(p,.009f);
                Steps(36);
                router.SetMode(GestureMode.Tool);
                router.SelectTool(ToolKind.Loop);
                Send(Phase.Began,p);
                Steps(17);
                Send(Phase.Ended,p);
                Steps(12);
                Assert.AreEqual(done,session.Score);
                float progress = loop.Pore(id).Progress;
                Assert.Greater(progress,0);
                router.SetMode(GestureMode.Camera);
                loop.Navigate(loop.Pore(id==4 ? 12 : 4).Target.Position,.009f);
                Steps(36);
                loop.Navigate(p,.009f);
                Steps(36);
                Assert.AreSame(session,loop.Session);
                Assert.AreEqual(progress,loop.Pore(id).Progress,.0001f);
                router.SetMode(GestureMode.Tool);
                Send(Phase.Began,p);
                for (int i=0; i<60 && session.Score==done; i++) Steps(1);
                Assert.AreEqual(++done,session.Score);
                Assert.AreEqual(id,session.LastDetachedId);
                Steps(3);
                Send(Phase.Ended,p);
                Steps(26);
                Assert.IsTrue(session.TryGetLoosePosition(id,out var support));
                var centre = new Vector3(support.X,support.Y,support.Z);
                var right = loop.transform.InverseTransformDirection(loop.Camera.transform.right);
                router.SelectTool(ToolKind.Tissue);
                Send(Phase.Began,centre-.003f*right);
                Steps(13);
                for (int k=1; k<=21; k++)
                {
                    Send(Phase.Moved,centre+(.006f*k/21-.003f)*right);
                    Steps(1);
                }
                Send(Phase.Ended,centre+.003f*right);
                Assert.AreEqual(done,session.CollectedCount);
                Assert.AreEqual(id,session.LastCollectedId);
                Steps(188);
                Assert.IsFalse(tissue.Visible);
            }
            loop.RestartSession();
            yield return null;
            yield return null;
            Assert.AreNotSame(session,loop.Session);
            Assert.AreEqual(0,loop.Session.Score);
            Assert.AreEqual(22,loop.Session.RemainingCount);
        }
    }
}
#endif
