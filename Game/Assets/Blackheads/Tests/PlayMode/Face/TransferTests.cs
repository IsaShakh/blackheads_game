#if UNITY_EDITOR
using System.Collections;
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
    public class TransferTests
    {
        LoopView loop;
        TissueView view;
        GestureRouter router;
        TissueInput tissue;
        int fps, clicks, pulses, collected;
        double now;
        Vector2[] offsets;
        float Dt => 1f/fps;
        Vector2 Point(Vector3 p) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(p));
        void Send(Phase phase, Vector2 p) => router.Handle(-1,phase,p,now);
        void Step(int count = 1)
        {
            for (int i = 0; i < count; ++i)
            {
                loop.Tick(Dt);
                view.Tick(Dt);
                now += Dt;
            }
        }

        [UnitySetUp]
        public IEnumerator Setup()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            view = loop.GetComponent<TissueView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            tissue = Object.FindFirstObjectByType<TissueInput>();
            Physics.SyncTransforms();
            fps = 60;
            now = clicks = pulses = collected = 0;
            offsets = new Vector2[3];
            loop.Session.SoundRequested += () => clicks++;
            loop.Session.HapticRequested += () => pulses++;
            tissue.Collected += hits =>
            {
                foreach (var hit in hits)
                {
                    offsets[hit.PoreId-1] = hit.TissueMeters;
                    collected++;
                }
            };
            router.SetMode(GestureMode.Tool);
            loop.Frame(loop.Pore(2).Target.Position,0,.048f);
        }

        void Detach(int id)
        {
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,Point(loop.Pore(id).Target.Position));
            for (int i = 0; i < 2*fps && !loop.Pore(id).Detached; ++i) Step();
            Assert.AreEqual(PlugState.Loose,loop.Session.GetPlugState(id));
            Assert.IsFalse(loop.Session.TryGetLoosePosition(id,out _));
        }

        void Land(int id)
        {
            Detach(id);
            Send(Phase.Ended,default);
            Step(fps/3);
            Assert.IsTrue(loop.Session.TryGetLoosePosition(id,out var p));
            Assert.That(Vector3.Distance(new Vector3(p.X,p.Y,p.Z),loop.Pore(id).Flight.Support),
                Is.LessThan(.000001f));
        }

        [TestCase(1,30,0), TestCase(1,60,60)]
        [TestCase(2,30,45), TestCase(2,60,0)]
        [TestCase(3,30,60), TestCase(3,60,45)]
        public void LooseOnlyBecomesCollectableAtRest(int id, int rate, int angle)
        {
            fps = rate;
            var pore = loop.Pore(id);
            loop.Frame(pore.Target.Position,angle,.038f);
            var original = pore.Renderer.GetComponent<MeshFilter>().sharedMesh;
            Detach(id);
            Send(Phase.Ended,default);
            router.SelectTool(ToolKind.Tissue);
            var hit = Point(pore.Flight.Support);
            Send(Phase.Began,hit);
            for (int k = 1; k < 14*rate/60; k++)
            {
                Step();
                Send(Phase.Moved,hit);
                Assert.IsTrue(pore.Renderer.enabled);
                Assert.IsFalse(loop.Session.TryGetLoosePosition(id,out _));
                Assert.AreEqual(PlugState.Loose,loop.Session.GetPlugState(id));
            }
            Step();
            Assert.IsTrue(loop.Session.TryGetLoosePosition(id,out _));
            Send(Phase.Ended,hit);
            Assert.IsNull(tissue.Pose);
            Assert.AreEqual(PlugState.OnTissue,loop.Session.GetPlugState(id));
            Assert.IsFalse(loop.Session.TryGetLoosePosition(id,out _));
            Step(rate/2);
            var anchor = view.Transfer.Anchor(id);
            Assert.AreEqual(offsets[id-1],view.Transfer.Offset(id));
            Assert.IsTrue(view.TryBind(offsets[id-1],out var expected));
            Assert.AreEqual(expected,anchor);
            Assert.IsTrue(pore.Carried);
            for (int k = 0; k < 4*rate; ++k)
            {
                Step();
                Assert.AreSame(original,pore.Renderer.GetComponent<MeshFilter>().sharedMesh);
                Assert.IsTrue(pore.Renderer.enabled && view.Visible);
                Assert.AreEqual(anchor,view.Transfer.Anchor(id));
                Assert.AreEqual(Vector3.one,pore.Target.Plug.localScale);
                var a = view.Resolve(anchor,out var n);
                var d = pore.Renderer.bounds.center-a;
                Assert.That(d.magnitude,Is.LessThan(.002f));
                Assert.That(Vector3.Dot(d,n),Is.GreaterThan(0));
            }
            Assert.That((clicks,pulses,collected,loop.Session.Score),Is.EqualTo((1,1,1,1)));
        }

        [TestCase(30), TestCase(60)]
        public void FinalSampleBetweenFramesUsesFirstOffsetEvenAfterPoseIsGone(int rate)
        {
            fps = rate;
            Land(2);
            Land(3);
            router.SelectTool(ToolKind.Tissue);
            var support = loop.Pore(2).Flight.Support;
            var a = Point(support-Vector3.right*.006f);
            var b = Point(support+Vector3.right*.006f);
            Send(Phase.Began,a);
            Send(Phase.Ended,b);
            Assert.IsNull(tissue.Pose);
            Assert.AreEqual(1,collected);
            Assert.That(offsets[1].x,Is.GreaterThan(.002f));
            Step();
            Assert.IsFalse(loop.Pore(2).Carried);
            Assert.IsTrue(loop.Pore(2).Renderer.enabled);
            Step(rate);
            Assert.IsTrue(loop.Pore(2).Carried && loop.Pore(2).Renderer.enabled);
            Assert.AreEqual(PlugState.Loose,loop.Session.GetPlugState(3));
            Send(Phase.Began,b);
            Send(Phase.Moved,a);
            Step();
            Send(Phase.Ended,a);
            Assert.AreEqual(offsets[1],view.Transfer.Offset(2));
            Assert.AreEqual((2,2,1,2),(clicks,pulses,collected,loop.Session.Score));
        }

        [TestCase("focus"), TestCase("pause"), TestCase("switch"), TestCase("cancel"), TestCase("miss")]
        public void CommittedPickupSurvivesInterruptionsAndNewStroke(string kind)
        {
            Land(2);
            router.SelectTool(ToolKind.Tissue);
            var p = Point(loop.Pore(2).Flight.Support);
            Send(Phase.Began,p);
            Step();
            Assert.IsTrue(view.Transfer.Pending);
            Assert.IsFalse(loop.Pore(2).Carried);
            if (kind == "focus" || kind == "pause")
            {
                string message = kind == "focus" ? "OnApplicationFocus" : "OnApplicationPause";
                tissue.SendMessage(message,kind == "pause");
                view.SendMessage(message,kind == "pause");
                router.Reset();
            }
            else if (kind == "switch") router.SelectTool(ToolKind.Loop);
            else if (kind == "miss") Send(Phase.Moved,new Vector2(-1,-1));
            else Send(Phase.Canceled,p);
            Step(fps);
            Send(Phase.Ended,p);
            Assert.IsTrue(loop.Pore(2).Carried);
            Assert.AreEqual(view.Visible,loop.Pore(2).Renderer.enabled);
            router.SelectTool(ToolKind.Tissue);
            Send(Phase.Began,p);
            Step(35);
            Assert.IsTrue(view.Visible && loop.Pore(2).Renderer.enabled);
            Send(Phase.Ended,p);
            Step(135);
            router.SetMode(GestureMode.Camera);
            Step();
            Assert.IsFalse(view.Visible || loop.Pore(2).Renderer.enabled);
            Assert.AreEqual(PlugState.OnTissue,loop.Session.GetPlugState(2));
            Assert.AreEqual((1,1,1,1),(clicks,pulses,collected,loop.Session.Score));
        }

        [Test]
        public void DistinctIdsOnOneStrokeAndReturn()
        {
            Land(2);
            Land(3);
            router.SelectTool(ToolKind.Tissue);
            var a = Point(loop.Pore(2).Flight.Support);
            var b = Point(loop.Pore(3).Flight.Support);
            Send(Phase.Began,a);
            Step(35);
            Send(Phase.Moved,b);
            Step(45);
            Send(Phase.Moved,a);
            Step(20);
            Send(Phase.Ended,a);
            Step(270);
            Assert.AreEqual((2,2,2,2),(clicks,pulses,collected,loop.Session.Score));
            Assert.AreNotEqual(view.Transfer.Anchor(2),view.Transfer.Anchor(3));
            foreach (int id in new[]{2,3})
            {
                Assert.IsTrue(loop.Pore(id).Renderer.enabled);
                Assert.AreEqual(offsets[id-1],view.Transfer.Offset(id));
                Assert.That((loop.Pore(id).Renderer.bounds.center-view.Resolve(view.Transfer.Anchor(id),out _)).magnitude,
                    Is.LessThan(.002f));
            }
        }

        [TestCase(30,false), TestCase(60,false), TestCase(30,true), TestCase(60,true)]
        public void HoldOrSlideThenOrbitKeepsTheOriginalSupport(int rate, bool slide)
        {
            fps = rate;
            Detach(2);
            var pore = loop.Pore(2);
            if (slide) Send(Phase.Moved,Point(pore.Target.Position+Vector3.right*.006f));
            Step(rate);
            Assert.IsTrue(pore.Landed && pore.Renderer.enabled);
            var rest = pore.Target.Plug.localToWorldMatrix;
            Send(Phase.Ended,default);
            router.SetMode(GestureMode.Camera);
            for (int k = 0; k <= 60; k += 5)
            {
                loop.Frame(pore.Target.Position,k,Mathf.Lerp(.04f,.012f,k/60f));
                Step(2);
                Assert.AreEqual(rest,pore.Target.Plug.localToWorldMatrix);
                Assert.IsTrue(loop.Session.TryGetLoosePosition(2,out _));
                Assert.AreEqual(1,loop.Session.Score);
            }
        }

        [Test]
        public void WingSupportHiddenBehindTheTipCannotBeCollected()
        {
            Land(3);
            var support = loop.Pore(3).Flight.Support;
            loop.Frame(support,-60,.038f);
            var p = Point(support);
            var ray = loop.Camera.ScreenPointToRay(p);
            Assert.IsTrue(loop.GetComponentInChildren<MeshCollider>().Raycast(ray,out var hit,.2f));
            Assert.That(Vector3.Distance(hit.point,support),Is.GreaterThan(.00005f));
            router.SelectTool(ToolKind.Tissue);
            Send(Phase.Began,p);
            Step(25);
            Send(Phase.Ended,p);
            Assert.AreEqual(0,collected);
            Assert.IsTrue(loop.Session.TryGetLoosePosition(3,out _));
        }

        [Test]
        public void SameOffsetOnTwoPassesKeepsBothIdsAndBothAnchors()
        {
            Land(2);
            Land(3);
            router.SelectTool(ToolKind.Tissue);
            foreach (int id in new[]{2,3})
            {
                var p = Point(loop.Pore(id).Flight.Support);
                Send(Phase.Began,p);
                Step(30);
                Send(Phase.Ended,p);
                Step(24);
                router.SelectTool(ToolKind.Loop);
                Step();
                router.SelectTool(ToolKind.Tissue);
            }
            Assert.AreEqual(2,collected);
            Assert.That(Vector2.Distance(offsets[1],offsets[2]),Is.LessThan(.00001f));
            Send(Phase.Began,Point(loop.Pore(2).Flight.Support));
            Step(30);
            Send(Phase.Ended,Point(loop.Pore(2).Flight.Support));
            Step(260);
            Assert.IsTrue(loop.Pore(2).Renderer.enabled && loop.Pore(3).Renderer.enabled);
            Assert.AreEqual(offsets[1],view.Transfer.Offset(2));
            Assert.AreEqual(offsets[2],view.Transfer.Offset(3));
            var n = view.Resolve(view.Transfer.Anchor(2),out var normal);
            float Depth(int id) => Vector3.Dot(loop.Pore(id).Renderer.bounds.center-n,normal);
            Assert.That(Depth(3)-Depth(2),Is.GreaterThan(.0006f));
            Assert.AreEqual((2,2,2,2),(clicks,pulses,collected,loop.Session.Score));
        }

        [Test]
        public void TwoPickupsDuringOneFinalSampleUseSeparateWaypoints()
        {
            Land(2);
            Land(3);
            var tip = loop.Pore(2).Target.Position;
            loop.Frame(tip+Vector3.right*.005f,0,.039f);
            router.SelectTool(ToolKind.Tissue);
            Send(Phase.Began,Point(tip-Vector3.right*.009f));
            Assert.AreEqual(0,collected);
            Send(Phase.Ended,Point(tip+Vector3.right*.009f));
            Assert.AreEqual(2,collected);
            Assert.IsNull(tissue.Pose);
            bool separate = false;
            for (int i = 0; i < fps; i++)
            {
                Step();
                separate |= loop.Pore(2).Carried && !loop.Pore(3).Carried;
                Assert.IsTrue(loop.Pore(2).Renderer.enabled && loop.Pore(3).Renderer.enabled);
            }
            Assert.IsTrue(separate && loop.Pore(3).Carried);
            Assert.AreEqual(offsets[1],view.Transfer.Offset(2));
            Assert.AreEqual(offsets[2],view.Transfer.Offset(3));
            Assert.AreEqual((2,2,2,2),(clicks,pulses,collected,loop.Session.Score));
        }

        [Test]
        public void NewPassDuringPeelDoesNotRestartTheDrop()
        {
            Land(2);
            router.SelectTool(ToolKind.Tissue);
            var pore = loop.Pore(2);
            var p = Point(pore.Flight.Support);
            Send(Phase.Began,p);
            Step(40);
            Send(Phase.Ended,p);
            Step(15);
            var before = pore.Renderer.bounds.center;
            Send(Phase.Began,p);
            Step();
            Assert.That(Vector3.Distance(before,pore.Renderer.bounds.center),Is.LessThan(.0005f));
            Assert.AreEqual(1,collected);
        }

        [Test]
        public void MeasureCarriedPlug()
        {
            Land(2);
            router.SelectTool(ToolKind.Tissue);
            var a = loop.Pore(2).Flight.Support;
            Send(Phase.Began,Point(a));
            Step(45);
            var ms = new double[240];
            var timer = new System.Diagnostics.Stopwatch();
            long bytes = 0;
            for (int k = -30; k < ms.Length; k++)
            {
                Send(Phase.Moved,Point(a+Vector3.right*(.006f*Mathf.Sin(.06f*k))));
                loop.Tick(Dt);
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                view.Tick(Dt);
                timer.Stop();
                long cost = System.GC.GetAllocatedBytesForCurrentThread()-before;
                if (k < 0) continue;
                bytes += cost;
                ms[k] = timer.Elapsed.TotalMilliseconds;
            }
            System.Array.Sort(ms);
            Debug.Log($"A22 carried CPU ms median {ms[120]:F4} p95 {ms[227]:F4} worst {ms[239]:F4}, allocated {bytes} B / 240");
            Assert.AreEqual(0,bytes);
            Assert.IsTrue(view.Visible && loop.Pore(2).Carried);
        }
    }
}
#endif
