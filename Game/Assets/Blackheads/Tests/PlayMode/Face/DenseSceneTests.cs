#if UNITY_EDITOR
using System.Collections;
using System.IO;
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
    public sealed class DenseSceneTests
    {
        LoopView loop;
        GestureRouter router;
        TissueView tissue;
        float previous;
        double time;

        [SetUp]
        public void SetUp()
        {
            previous = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f/60;
        }

        [TearDown]
        public void Restore()
        {
            LoopView.EditorLayoutForNextLoad = null;
            Time.captureDeltaTime = previous;
        }

        IEnumerator Load(int count)
        {
            string json = File.ReadAllText("Assets/Blackheads/Input/NoseLayout.json");
            var table = JsonUtility.FromJson<NoseLayout.Table>(json);
            Assert.AreEqual(430,table.entries.Length);
            if (count < table.entries.Length)
            {
                System.Array.Resize(ref table.entries,count);
                json = JsonUtility.ToJson(table);
            }
            LoopView.EditorLayoutForNextLoad = json;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            tissue = loop.GetComponent<TissueView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            Assert.AreEqual(count,loop.Count);
            if (count > 0)
            {
                Assert.AreEqual(20261220,loop.Session.LayoutSeed);
                Assert.AreEqual(count,loop.Session.RemainingCount);
                loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            }
            Physics.SyncTransforms();
            router.SetMode(GestureMode.Tool);
        }

        Vector2 At(Vector3 local) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(local));
        void Send(Phase phase, int id) => router.Handle(-1,phase,At(loop.Pore(id).Target.Position),time+=.02);
        void Steps(int n)
        {
            for (int i = 0; i < n; ++i)
            {
                loop.Tick(Time.captureDeltaTime);
                tissue.Tick(Time.captureDeltaTime);
                time += Time.captureDeltaTime;
            }
        }

        [UnityTest]
        public IEnumerator EveryCentreUsesTheLayoutAndExactlyOneCap()
        {
            yield return Load(430);
            Assert.AreEqual(430,loop.Dense.Caps);
            Assert.AreEqual(0,loop.Dense.Bodies);
            Assert.IsNull(loop.Session.GetPlugState(2));
            var ids = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < loop.Count; ++i)
            {
                var t = loop.Layout[i];
                Assert.IsTrue(ids.Add(t.Id));
                Assert.AreEqual(t.Position,loop.Pore(t.Id).Target.Position);
                Assert.AreEqual(t.Normal,loop.Pore(t.Id).Target.Normal);
                Assert.AreEqual(t.Weights,loop.Pore(t.Id).Target.Weights);
                Send(Phase.Began,t.Id);
                Assert.AreEqual(t.Id,loop.SelectedId);
                Send(Phase.Ended,t.Id);
            }
            Assert.AreEqual(0,loop.Session.Score);
        }

        [UnityTest]
        public IEnumerator ClosestPairAndThirdKeepProgressThroughSwitchAndCancel()
        {
            yield return Load(430);
            loop.Frame(loop.Pore(53).Target.Position,60,LoopView.CloseWidth);
            Send(Phase.Began,53);
            Steps(28);
            var first = loop.Pore(53).Progress;
            Assert.That(first,Is.InRange(.001f,.99f));
            Assert.AreEqual(0,loop.Pore(425).Phase);
            Send(Phase.Moved,425);
            Steps(22);
            Assert.AreEqual(425,loop.SelectedId);
            Assert.Greater(loop.Pore(425).Progress,0);
            Send(Phase.Moved,384);
            Assert.AreEqual(384,loop.SelectedId);
            Send(Phase.Moved,53);
            Send(Phase.Canceled,53);
            Steps(12);
            Assert.AreEqual(first,loop.Pore(53).Progress);
            Assert.AreEqual(0,loop.Session.Score);
            loop.Dense.Refresh();
            Assert.AreEqual(2,loop.Dense.Bodies);
            Assert.AreEqual(428,loop.Dense.Caps);
            Send(Phase.Began,53);
            Steps(90);
            Send(Phase.Ended,53);
            Send(Phase.Began,53);
            Steps(80);
            Send(Phase.Ended,53);
            Assert.AreEqual(1,loop.Session.Score);
            Assert.AreEqual(PlugState.PartiallyExtracted,loop.Session.GetPlugState(425));
            Assert.AreEqual(PlugState.InPore,loop.Session.GetPlugState(384));
        }

        [UnityTest]
        public IEnumerator FastFinalSamplePicksTwoAndKeepsBothThroughFlip()
        {
            yield return Load(430);
            var s = loop.Session;
            int[] ids = {381,244};
            foreach (int id in ids)
            {
                Send(Phase.Began,id);
                for (int i = 0; i < 90 && !loop.Pore(id).Detached; ++i) Steps(1);
                Send(Phase.Ended,id);
                Steps(18);
                Assert.IsTrue(s.TryGetLoosePosition(id,out _));
            }
            Assert.AreEqual(2,s.LooseCount);
            var a = loop.Pore(ids[0]).Flight.Support;
            var b = loop.Pore(ids[1]).Flight.Support;
            var d = (b-a).normalized*.0045f;
            router.SelectTool(ToolKind.Tissue);
            var offsets = new System.Collections.Generic.Dictionary<int,Vector2>();
            Object.FindFirstObjectByType<TissueInput>().Collected += hits =>
            {
                foreach (var hit in hits) offsets.Add(hit.PoreId,hit.TissueMeters);
            };
            void Swipe()
            {
                router.Handle(-1,Phase.Began,At(a-d),time+=.02);
                router.Handle(-1,Phase.Ended,At(b+d),time+=.02);
            }
            Swipe();
            Assert.AreEqual(2,s.CollectedCount);
            Assert.AreEqual(428,s.RemainingCount);
            foreach (var id in ids)
            {
                Assert.IsFalse(loop.Pore(id).Carried);
                Assert.IsTrue(loop.Pore(id).Visible);
                Assert.IsTrue(tissue.TryBind(offsets[id],out var anchor));
                Assert.AreEqual(anchor,tissue.Transfer.Anchor(id));
            }
            Steps(60);
            foreach (int id in ids) Assert.IsTrue(loop.Pore(id).Carried);
            Steps(230);
            loop.Dense.Refresh();
            Assert.IsTrue(tissue.Visible);
            Assert.AreEqual(2,loop.Dense.Bodies);
            Assert.AreEqual(428,loop.Dense.Caps);
            Steps(110);
            Assert.IsFalse(tissue.Visible);
            Swipe();
            Steps(3);
            Assert.AreEqual(2,offsets.Count);
            Assert.AreEqual(2,s.Score);
            router.SelectTool(ToolKind.Loop);
            Steps(1);
            loop.Dense.Refresh();
            Assert.AreEqual(0,loop.Dense.Bodies);
            Assert.AreEqual(428,loop.Dense.Caps);
        }

        [UnityTest]
        public IEnumerator EmptyCanOrbit()
        {
            yield return Load(0);
            Assert.IsNull(loop.Session);
            router.SetMode(GestureMode.Camera);
            var before = loop.Camera.transform.rotation;
            router.Handle(-1,Phase.Began,new Vector2(30,60),0);
            router.Handle(-1,Phase.Moved,new Vector2(90,60),.1);
            router.Handle(-1,Phase.Ended,new Vector2(90,60),.2);
            Assert.AreNotEqual(before,loop.Camera.transform.rotation);
        }

        [UnityTest]
        public IEnumerator LastPickupAndThreeRestarts() => Cycle(1,60);
        [UnityTest]
        public IEnumerator PartialLayoutAndThreeRestarts() => Cycle(424,30);

        IEnumerator Cycle(int count,int rate)
        {
            Time.captureDeltaTime = 1f/rate;
            yield return Load(count);
            for (int run = 0; run < 3; run++)
            {
                var s = loop.Session;
                int complete = 0;
                s.Completed += _ => ++complete;
                int id = loop.Layout[0].Id;
                Send(Phase.Began,id);
                for (int i = 0; i < rate*2 && s.Score == 0; i++) Steps(1);
                Assert.AreEqual(count-1,s.RemainingCount);
                Assert.AreEqual(count == 1 ? 1 : 0,complete);
                Assert.IsFalse(s.TryGetLoosePosition(id,out _));
                Send(Phase.Ended,id);
                Steps(14*rate/60);
                Assert.IsTrue(s.TryGetLoosePosition(id,out _));
                router.SelectTool(ToolKind.Tissue);
                var point = At(loop.Pore(id).Flight.Support);
                router.Handle(-1,Phase.Began,point,time+=.02);
                router.Handle(-1,Phase.Ended,point,time+=.02);
                Assert.AreEqual(1,s.CollectedCount);
                Assert.AreEqual(count-1,s.RemainingCount);
                Assert.IsFalse(loop.Pore(id).Carried);
                Steps(rate);
                Assert.IsTrue(loop.Pore(id).Carried);
                loop.RestartSession();
                yield return null;
                yield return null;
                Assert.AreNotSame(s,loop.Session);
                Assert.AreEqual(count,loop.Session.RemainingCount);
                Assert.AreEqual(0,loop.Session.CollectedCount);
                Assert.AreEqual(0,loop.Pore(id).Phase);
                Assert.AreEqual(0,tissue.Transfer.Count);
                Assert.AreEqual(1,Object.FindObjectsByType<TissueInput>(FindObjectsSortMode.None).Length);
                Assert.AreEqual(1,Object.FindObjectsByType<LoopDiagnostics>(FindObjectsSortMode.None).Length);
                Assert.AreEqual(0,loop.Dense.Bodies);
                Assert.AreEqual(count,loop.Dense.Caps);
            }
        }
    }
}
#endif
