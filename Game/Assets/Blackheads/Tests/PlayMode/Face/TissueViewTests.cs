#if UNITY_EDITOR
using System.Collections;
using Blackheads.Face;
using Blackheads.Gestures;
using NUnit.Framework;
using Unity.Profiling;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class TissueViewTests
    {
        LoopView loop;
        GestureRouter router;
        TissueView view;
        TissueInput tissue;
        float previous;
        static readonly int[] Rates = { 30, 60 };

        [UnitySetUp]
        public IEnumerator Load()
        {
            previous = Time.captureDeltaTime;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            view = loop.GetComponent<TissueView>();
            tissue = Object.FindFirstObjectByType<TissueInput>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Physics.SyncTransforms();
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Tissue);
        }

        [TearDown]
        public void Restore() => Time.captureDeltaTime = previous;

        Vector2 Screen(Vector3 local) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(local));

        [Test]
        public void SingleBindingAndNoPickupVisualOrMarkerByDefault()
        {
            Assert.IsFalse(view.Visible);
            Assert.IsFalse(view.ShowRegistration);
            Assert.AreEqual(1,Object.FindObjectsByType<TissueInput>(FindObjectsSortMode.None).Length);
            Assert.AreEqual(1,Object.FindObjectsByType<TissueRustle>(FindObjectsSortMode.None).Length);
            Assert.IsTrue(view.TryBind(new Vector2(.0013f,-.00075f),out var a));
            Assert.That(a.Weights.x+a.Weights.y+a.Weights.z,Is.EqualTo(1).Within(1e-5f));
            Assert.IsFalse(view.TryBind(new Vector2(.03f,0),out _));
            Assert.IsFalse(view.TryBind(new Vector2(float.NaN,0),out _));
        }

        [Test]
        public void PressedSheetFollowsTheSlopesOutsideThePickupRadius()
        {
            var skin = loop.GetComponentInChildren<MeshCollider>();
            // Same fibres at every pose, 7–9 mm from the centre. This is
            // outside the pickup pad, where a flat flap used to hide the nose.
            var anchors = new TissueAnchor[24];
            for (int i = 0; i < anchors.Length; i++)
            {
                float a = i*Mathf.PI/6;
                var uv = new Vector2(Mathf.Cos(a),Mathf.Sin(a))*(i < 12 ? .007f : .009f);
                Assert.IsTrue(view.TryBind(uv,out anchors[i]));
            }
            foreach (int id in new[]{1,2,3})
            {
                var pore = loop.Pore(id);
                loop.Frame(pore.Target.Position,0,.05f);
                var start = Screen(pore.Target.Position);
                router.Handle(-1,Phase.Began,start,0);
                for (int k = 1; k <= 60; k++)
                {
                    if (k > 30)
                        router.Handle(-1,Phase.Moved,Screen(pore.Target.Position+
                            pore.Right*((k-30)*.00007f)),k/60d);
                    view.Tick(1/60f);
                    if (k < 30 || k%10 != 0) continue;
                    int close = 0;
                    foreach (var anchor in anchors)
                    {
                        var p = view.Resolve(anchor,out _);
                        var ray = new Ray(loop.transform.TransformPoint(p),
                            loop.transform.TransformDirection(-view.Axis));
                        if (skin.Raycast(ray,out _,.0015f)) close++;
                    }
                    Assert.That(close,Is.GreaterThanOrEqualTo(12),$"Slope {id}, step {k}");
                }
                router.Handle(-1,Phase.Ended,start,1);
                router.SelectTool(ToolKind.Loop);
                view.Tick(1/60f);
                router.SelectTool(ToolKind.Tissue);
            }
        }

        [Test]
        public void PadMeetsColliderAtAllNineViewsAndSwitchCancelsIt()
        {
            var skin = loop.GetComponentInChildren<MeshCollider>();
            var rest = skin.sharedMesh;
            Assert.IsTrue(view.TryBind(Vector2.zero,out var centre));
            for (int id = 1; id <= 3; id++)
            foreach (int angle in new[] {0,45,60})
            {
                var target = loop.Pore(id).Target;
                loop.Frame(target.Position,angle,.04f);
                var p = Screen(target.Position);
                router.SelectTool(ToolKind.Tissue);
                router.Handle(-1,Phase.Began,p,0);
                for (int i = 0; i < 30; i++) view.Tick(1/60f);
                Assert.IsTrue(view.Visible);
                Assert.IsFalse(loop.LoopVisible);
                var contact = view.Resolve(centre,out var normal);
                Assert.That(Vector3.Dot(normal,target.Normal),Is.LessThan(-.90f));
                Assert.That(Vector3.Distance(contact,tissue.Pose.Value.Center),Is.LessThan(.0001f));
                Assert.That(Vector3.Dot(contact-target.Position,target.Normal),Is.GreaterThan(0));
                var fixedMark = view.Resolve(view.Registration,out _);
                view.Tick(.1f);
                Assert.AreEqual(fixedMark,view.Resolve(view.Registration,out _));
                router.SelectTool(ToolKind.Loop);
                view.Tick(1/60f);
                Assert.IsFalse(view.Visible);
                Assert.IsNull(tissue.Pose);
                router.Handle(-1,Phase.Ended,p,1);
                Assert.AreSame(rest,skin.sharedMesh);
            }
            Assert.AreEqual(0,loop.Session.Score);
        }

        [UnityTest]
        public IEnumerator TurnAndCameraReturn([ValueSource(nameof(Rates))] int rate)
        {
            Time.captureDeltaTime = 1f/rate;
            var target = loop.Pore(3).Target;
            loop.Frame(target.Position,45,.038f);
            var position = loop.Camera.transform.position;
            float near = loop.Camera.nearClipPlane;
            var p = Screen(target.Position);
            var ink = view.Registration;
            router.Handle(-1,Phase.Began,p,0);
            for (int k = 0; k < rate; k++)
            {
                if (k == rate/2) router.Handle(-1,Phase.Moved,p+Vector2.right*5,.5);
                yield return null;
            }
            Assert.IsTrue(view.Visible);
            router.Handle(-1,Phase.Ended,p,1);
            Vector3 still = default;
            for (int k = 0; k < 6*rate; k++)
            {
                yield return null;
                if (k < 4.3f*rate || k > 5*rate) continue;
                Assert.IsTrue(view.Visible);
                Assert.AreEqual(ink.Triangle,view.Registration.Triangle);
                var mark = view.Resolve(ink,out var normal);
                if (still != default) Assert.That(Vector3.Distance(still,mark),Is.LessThan(1e-7f));
                still = mark;
                Assert.That(Vector3.Dot(normal,loop.Camera.transform.forward),Is.LessThan(-.65f));
                var screen = loop.Camera.WorldToViewportPoint(mark);
                Assert.That(screen.x, Is.InRange(.05f,.95f));
                Assert.That(screen.y, Is.InRange(.05f,.95f));
            }
            Assert.IsFalse(view.Visible);
            Assert.AreEqual(near,loop.Camera.nearClipPlane);
            Assert.That(Vector3.Distance(position,loop.Camera.transform.position),Is.LessThan(1e-6f));
        }

        [Test]
        public void CancellationAndSwitchAtEveryPoseAndRate()
        {
            float near = loop.Camera.nearClipPlane;
            foreach (int rate in Rates)
            foreach (int angle in new[] {0,45,60})
            for (int id = 1; id <= 3; id++)
            {
                float dt = 1f/rate;
                loop.Frame(loop.Pore(id).Target.Position,angle,.04f);
                var p = Screen(loop.Pore(id).Target.Position);
                router.SetMode(GestureMode.Tool);
                router.SelectTool(ToolKind.Tissue);
                router.Handle(-1,Phase.Began,p,0);
                view.Tick(dt);
                Assert.IsTrue(view.Visible);
                router.Handle(-1,Phase.Canceled,p,dt);
                for (int f = 0; f < 2*rate; f++) view.Tick(dt);
                Assert.IsFalse(view.Visible);
                Assert.AreEqual(near,loop.Camera.nearClipPlane);

                router.Handle(-1,Phase.Began,p,3);
                for (int f = 0; f < rate/2; f++) view.Tick(dt);
                Assert.IsTrue(view.Visible);
                router.SelectTool(ToolKind.Loop);
                view.Tick(dt);
                Assert.IsNull(tissue.Pose);
                Assert.IsFalse(view.Visible || loop.LoopVisible);
                router.Handle(-1,Phase.Ended,p,4);
                router.Handle(-1,Phase.Began,p,5);
                Assert.IsTrue(loop.LoopVisible);
                router.SelectTool(ToolKind.Tissue);
                router.Handle(-1,Phase.Ended,p,6);
                Assert.IsFalse(loop.LoopVisible);
                router.Handle(-1,Phase.Began,p,7);
                for (int f = 0; f < rate/2; f++) view.Tick(dt);
                router.Handle(-1,Phase.Canceled,p,8);
                view.Tick(dt);
                Assert.IsNull(tissue.Pose);
                router.SetMode(GestureMode.Camera);
                view.Tick(dt);
                Assert.IsFalse(view.Visible);
                Assert.AreEqual(near,loop.Camera.nearClipPlane);
            }
            Assert.AreEqual(1,Object.FindObjectsByType<TissueInput>(FindObjectsSortMode.None).Length);
            Assert.AreEqual(0,loop.Session.Score);
        }

        [UnityTest]
        public IEnumerator CancelAndInterruptInspection()
        {
            var p = Screen(loop.Pore(2).Target.Position);
            router.Handle(-1,Phase.Began,p,0);
            yield return null;
            router.Handle(-1,Phase.Canceled,p,.1);
            yield return null;
            Assert.IsNull(tissue.Pose);
            router.SetMode(GestureMode.Camera);
            yield return null;
            Assert.IsFalse(view.Visible);
            router.SetMode(GestureMode.Tool);
            router.Handle(-1,Phase.Began,p,1);
            for (int k = 0; k < 30; k++) view.Tick(1/60f);
            router.Handle(-1,Phase.Ended,p,2);
            for (int k = 0; k < 80; k++) view.Tick(1/30f);
            router.SelectTool(ToolKind.Loop);
            yield return null;
            Assert.IsFalse(view.Visible);
            router.Handle(-1,Phase.Began,p,5);
            Assert.IsTrue(loop.LoopVisible);
        }

        [UnityTest]
        public IEnumerator MeasureMovingPad()
        {
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            var point = loop.Pore(2).Target.Position;
            loop.Frame(point,0,.043f);
            for (int i = 0; i < 12; i++) yield return null;
            long baseline = calls.Valid ? calls.LastValue : -1;
            var watch = new System.Diagnostics.Stopwatch();
            var ms = new double[240];
            long bytes = 0, draws = 0, gpuNs = 0;
            router.Handle(-1,Phase.Began,Screen(point),0);
            for (int i = -30; i < ms.Length; i++)
            {
                var p = point + Vector3.right*(.006f*Mathf.Sin(.06f*i));
                router.Handle(-1,Phase.Moved,Screen(p),1+i/60d);
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                watch.Restart();
                view.Tick(1f/60);
                watch.Stop();
                long cost = System.GC.GetAllocatedBytesForCurrentThread()-before;
                if (i >= 0)
                {
                    bytes += cost;
                    ms[i] = watch.Elapsed.TotalMilliseconds;
                    if (calls.Valid) draws += calls.LastValue;
                    if (gpu.Valid) gpuNs += gpu.LastValue;
                }
                yield return null;
            }
            router.Handle(-1,Phase.Ended,Screen(point),6);
            System.Array.Sort(ms);
            Debug.Log($"A2.1 CPU ms median {ms[120]:F4} p95 {ms[227]:F4} max {ms[239]:F4}, " +
                $"allocated {bytes} B / 240 ticks, draws {baseline} -> {draws/240f:F2}, GPU ns {gpuNs/240f:F0}");
            Assert.IsTrue(view.Visible);
        }
    }
}
#endif
