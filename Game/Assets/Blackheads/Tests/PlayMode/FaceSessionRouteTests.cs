#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    // Full scene, real K7 routes. No fixture probe or second session for the presentation.
    public sealed class FaceSessionRouteTests
    {
        LoopView loop;
        ToolDriver driver;
        ExampleLayouts examples;
        int signals;
        string folder, previousFolder;

        static void SetLaunch(bool value) => typeof(LoopView).GetProperty("EditorLaunchForNextLoad",
            BindingFlags.NonPublic | BindingFlags.Static).SetValue(null,value);

        [UnitySetUp]
        public IEnumerator Load()
        {
            previousFolder = SessionSettingsView.EditorStorageDirectory;
            folder = Path.Combine(Application.temporaryCachePath,System.Guid.NewGuid().ToString("N"));
            SessionSettingsView.EditorStorageDirectory = folder;
            SetLaunch(true);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            Physics.SyncTransforms();
            Assert.Zero(loop.Session.InitialCount);
            Assert.IsNotNull(loop.ShapesExport);
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>("Assets/Blackheads/Face/Variant02/ToolsProfile.asset");
            examples = new ExampleLayouts(driver,profile,loop.ShapesExport,
                sheet:AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Blackheads/Face/Tissue/Sheet.bytes"));
            signals = 0;
            driver.SettingsApplied += Applied;
        }

        void Applied(SkinSettings settings)
        {
            signals++;
            var p = driver.Prepared;
            Assert.IsNotNull(p);
            Assert.AreSame(p.Session,driver.Character);
            Assert.AreSame(p.Session,loop.Character);
            Assert.AreSame(p.Session.Loop,loop.Session);
            Assert.AreSame(driver.Current,loop.Session.Current);
            Assert.AreEqual(p.Run,loop.Session.Current.Run);
            Assert.AreEqual(p.Settings,settings);
            Assert.AreEqual(settings,driver.AppliedSettings);
        }

        [TearDown]
        public void Close()
        {
            SetLaunch(false);
            if (driver) driver.SettingsApplied -= Applied;
            SessionSettingsView.EditorStorageDirectory = previousFolder;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        PreparedSession Start(string name)
        {
            var result = examples.Open(name);
            Assert.IsTrue(result.Valid,$"{name} #{result.Id}: {result.Reason}");
            var p = driver.Prepared;
            CollectionAssert.AreEquivalent(p.Sites.Where(s=>s.Active).Select(s=>s.Id),p.Proofs.Select(r=>r.Id));
            Assert.AreEqual(p.Proofs.Count,driver.Forecast(p.Settings));
            Assert.AreEqual(p.Proofs.Count,driver.Current.RemainingCount);
            Assert.AreEqual(0,p.Probe.Forward.RemainingCount);
            Assert.AreEqual(0,p.Probe.Reverse.RemainingCount);
            return p;
        }

        [TestCase("mixed")]
        [TestCase("empty")]
        [TestCase("background")]
        [TestCase("04")]
        [TestCase("05")]
        [TestCase("06")]
        [TestCase("07")]
        [TestCase("10")]
        [TestCase("alternative")]
        [TestCase("wall-01")]
        [TestCase("wall-08")]
        [TestCase("wall-09")]
        [TestCase("jaw")]
        [TestCase("08-both")]
        [TestCase("direct-blade")]
        [TestCase("02")]
        [TestCase("collect")]
        [TestCase("strip")]
        [TestCase("09")]
        public void SameRunWithRealGeometry(string name)
        {
            var p = Start(name);
            Assert.AreEqual(1,signals);
            var before = driver.Current;
            foreach (var route in p.Proofs)
            {
                Assert.IsTrue(p.Probe.Replay(route,out var end),name);
                Assert.AreEqual(1,end.Score);
                Assert.AreNotEqual(before.Run,end.Run);
            }
            Assert.AreSame(before,driver.Current);
            Assert.AreEqual(1,signals);
        }

        [Test]
        public void DeviceDiagnosticsFollowInputBeforeCamera()
        {
            static int Order(MonoBehaviour component)
            {
                var value = MonoImporter.GetExecutionOrder(MonoScript.FromMonoBehaviour(component));
                return value != 0 ? value : component.GetType().GetCustomAttribute<DefaultExecutionOrder>()?.order ?? 0;
            }
            int diagnostics = Order(driver.GetComponentInChildren<LoopDiagnostics>());
            Assert.Greater(diagnostics,Order(driver));
            Assert.Less(diagnostics,Order(loop));
        }

        [Test]
        public void DeviceDiagnosticsIdentifyRunsEvenBeforeFirstContact()
        {
            var diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            diagnostics.enabled = false;
            diagnostics.PerformanceConfig = "{\"targetFps\":60}";
            var lines = new System.Collections.Generic.List<string>();
            void Capture(string message,string trace,LogType type)
            {
                if (message.StartsWith("[V4] run=")) lines.Add(message);
            }
            Application.logMessageReceived += Capture;
            try
            {
                var first = driver.Current.Run;
                diagnostics.enabled = true;
                var next = Start("v4-jaw");
                Assert.AreNotEqual(first,next.Run);
                CollectionAssert.AreEqual(new[] { $"[V4] run={first} targets=0",
                    $"[V4] run={next.Run} targets=2" },lines);
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                diagnostics.enabled = false;
            }
        }

        [TestCase("v4-face",1)]
        [TestCase("v4-vacuum",1)]
        [TestCase("v4-needle",2)]
        public void DeviceZonesProveBothSidesAndEveryTarget(string name,int kind)
        {
            var p = Start(name);
            CollectionAssert.AreEquivalent(new[] { "nose", "left-cheek", "right-cheek", "forehead",
                "glabella", "chin", "jaw", "jaw" },p.Sites.Select(s=>s.Zone));
            Assert.IsTrue(p.Sites.All(s=>s.Kind==kind));
            if (name=="v4-face")
            {
                Assert.IsTrue(p.Sites.All(s=>s.RadiusM*1.25f < .0015f),"Fingers must fit at maximum size");
                Assert.IsTrue(p.Proofs.Any(r=>r.Steps[0].Tool==ToolCode.Fingers));
            }
            if (name=="v4-vacuum")
            {
                Assert.IsTrue(p.Sites.All(s=>s.RadiusM>=.0013f),"Reserve the full 01 envelope for F5");
                foreach (var site in p.Sites)
                    Assert.AreEqual(site.Zone=="glabella" ? ToolCode.Loop : ToolCode.Vacuum,
                        p.Proofs.Single(r=>r.Id==site.Id).Steps.Single().Tool);
            }
            CollectionAssert.AreEquivalent(new[]{"left","right"},p.Proofs.Where(r=>
                p.Sites.Any(s=>s.Id==r.Id && s.Zone=="jaw")).Select(r=>r.Side));
            if (kind==2)
                Assert.IsTrue(p.Proofs.All(r=>r.Steps.Count>1 && r.Steps[0].Tool==ToolCode.VidalNeedle));
        }

        [Test]
        public void DeviceMenuIsAbsentFromOrdinaryStageSeven()
        {
            driver.GetComponentsInChildren<Button>().Single(b=>b.name=="Session Settings").onClick.Invoke();
            Assert.IsFalse(driver.GetComponentsInChildren<Button>().Any(b=>b.name.StartsWith("V4 ")));
            Assert.IsEmpty(driver.Current.Parts);
        }

        [TestCase(30,"left",true,true)]
        [TestCase(30,"right",false,false)]
        [TestCase(60,"left",false,true)]
        [TestCase(60,"right",true,false)]
        public void DeviceMenuVacuumKeepsOnePointAfterReturn(int fps,string side,bool sound,bool haptics)
        {
            var diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            diagnostics.enabled = false;
            diagnostics.PerformanceConfig = "{\"targetFps\":"+fps+"}";
            diagnostics.enabled = true;
            try
            {
                Button Control(string name) => driver.GetComponentsInChildren<Button>().FirstOrDefault(b=>b.name==name);
                Control("Session Settings").onClick.Invoke();
                Assert.IsEmpty(driver.Current.Parts);
                if (loop.Session.SoundEnabled!=sound) Control("Sound").onClick.Invoke();
                if (loop.Session.HapticsEnabled!=haptics) Control("Haptics").onClick.Invoke();
                var select = Control("V4 v4-jaw");
                Assert.IsNotNull(select,"Measurement build must offer an explicit jaw layout");
                select.onClick.Invoke();
                Assert.AreEqual("v4-jaw",driver.Prepared?.CaseId);
                Assert.AreSame(loop.Session,diagnostics.Session);
                Assert.AreEqual((sound,haptics),(loop.Session.SoundEnabled,loop.Session.HapticsEnabled));
                var route = driver.Prepared.Proofs.Single(r=>r.Side==side);
                Assert.AreEqual(ToolCode.Vacuum,route.Steps.Single().Tool);
                Assert.IsTrue(driver.Prepared.Sites.All(s=>s.Zone=="jaw" && s.Kind==1));
                Assert.IsTrue(driver.Prepared.Probe.Replay(route,out var expected));
                var label = diagnostics.transform.parent.Find("Face Zones/Label").GetComponent<Text>();
                void ToJaw()
                {
                    Assert.AreEqual("nose",driver.Character.ActiveZoneId);
                    Control("Previous Zone").onClick.Invoke();
                    if (side=="left") Control("Previous Zone").onClick.Invoke();
                    Assert.AreEqual(side=="left" ? "Челюсть слева" : "Челюсть справа",label.text);
                }
                ToJaw();
                PlayCurrentZone(route.Steps.Single(),fps:fps);
                Assert.AreEqual(1,driver.Current.Score,driver.LastRejection);
                Assert.Greater(Mathf.Abs(System.Numerics.Quaternion.Dot(expected.Mounts.Single().Rotation,
                    driver.Current.Mounts.Single().Rotation)),.999999f);
                if (side=="left") Control("Next Zone").onClick.Invoke();
                Control("Next Zone").onClick.Invoke();
                Assert.AreEqual("nose",driver.Character.ActiveZoneId);
                driver.Input.Router.SelectTool(ToolKind.Loop,driver.Now);
                Assert.AreEqual(ToolKind.Loop,driver.Input.Router.SelectedTool);
                ToJaw();
                Assert.AreEqual(1,driver.Current.Score);
                Assert.AreEqual(1,signals);
                var current = driver.Current;
                var smaller = driver.AppliedSettings;
                smaller.Size = 0;
                Assert.IsFalse(driver.TryStart(smaller,out var refused),"Insufficient vacuum clearance");
                StringAssert.Contains("mount",refused.Reason);
                Assert.AreSame(current,driver.Current);
            }
            finally { diagnostics.enabled = false; }
        }

        void Play(RouteStep step,string zone,bool hold = false)
        {
            Assert.IsTrue(loop.SelectZone(zone));
            PlayCurrentZone(step,hold);
        }

        void PlayCurrentZone(RouteStep step,bool hold = false,int fps = 0)
        {
            var camera = loop.Camera;
            var frame = step.Frame;
            camera.transform.SetPositionAndRotation(frame.View.inverse.GetColumn(3),
                Quaternion.LookRotation(-frame.View.inverse.GetColumn(2),frame.View.inverse.GetColumn(1)));
            camera.fieldOfView = 2*Mathf.Atan(1/frame.Projection.m11)*Mathf.Rad2Deg;
            var router = driver.Input.Router;
            double start = driver.Now;
            router.SetMode(GestureMode.Tool,start);
            router.SelectTool((ToolKind)((int)step.Tool-1),start);
            int tick = 1;
            foreach (var group in step.Samples.GroupBy(t=>t.At))
            {
                if (hold && group.Any(t=>t.Phase == Phase.Ended)) break;
                while (fps>0 && (double)tick/fps < group.Key)
                    driver.AdvanceTo(start+(double)tick++/fps);
                foreach (var touch in group)
                    router.Handle(touch.Id,touch.Phase,touch.Px,start+touch.At);
                driver.AdvanceTo(start+group.Key);
            }
            driver.AdvanceTo(start+step.Seconds+(hold ? 0 : .35));
        }

        [TestCase("mixed")]
        [TestCase("08-both")]
        public void LiveRunEndsOnlyAfterTheLastLink(string name)
        {
            var candidate = Start(name);
            if (name=="08-both")
            {
                var previous = candidate;
                Button Control(string control) => driver.GetComponentsInChildren<Button>().Single(b=>b.name==control);
                Control("Session Settings").onClick.Invoke();
                Canvas.ForceUpdateCanvases();
                Control("Start Session").onClick.Invoke();
                candidate = driver.Prepared;
                Assert.AreNotEqual(previous.Run,candidate.Run);
                CollectionAssert.AreEqual(previous.Pool,candidate.Pool);
                Assert.AreEqual(2,signals);
            }
            int score = 0;
            foreach (var route in candidate.Proofs)
            {
                var site = candidate.Sites.Single(s=>s.Id==route.Id);
                var neighbours = driver.Current.Parts.Where(p=>p.Key.Id!=site.Id).ToArray();
                for (int i=0;i<route.Steps.Count;i++)
                {
                    var step = route.Steps[i];
                    Play(step,site.Zone);
                    var now = driver.Current;
                    var part = now.Parts.Single(p=>p.Key.Id==site.Id && p.Key.Part==step.Part);
                    if (step.Tool==ToolCode.VidalNeedle)
                    {
                        Assert.IsTrue(part.AccessB,driver.LastRejection);
                        Assert.IsTrue(part.Linked);
                    }
                    else Assert.AreEqual(Owner.Landed,part.Owner,driver.LastRejection);
                    if (i==route.Steps.Count-1) score++;
                    Assert.AreEqual((score,2-score),(now.Score,now.RemainingCount));
                    Assert.AreEqual(score==2,loop.Character.IsComplete);
                    CollectionAssert.AreEqual(neighbours,now.Parts.Where(s=>s.Key.Id!=site.Id));
                    Assert.AreSame(now,loop.Session.Current);
                }
            }
            Assert.AreEqual(name=="mixed" ? 2 : 3,driver.Current.Landings.Count);
            Assert.AreEqual(name=="mixed" ? 1 : 2,signals);
        }

        [Test]
        public void TissuePickupUsesTheSameMaterialCoordinates()
        {
            var candidate = Start("collect");
            foreach (var step in candidate.Proofs.Single().Steps) Play(step,"forehead");
            var expected = candidate.Probe.Forward.Mounts.Single();
            var actual = driver.Current.Mounts.Single();
            Assert.AreEqual(Owner.Tissue,driver.Current.Parts.Single().Owner);
            Assert.AreEqual((1,1,0),(driver.Current.Score,driver.Current.CollectedCount,driver.Current.RemainingCount));
            Assert.AreEqual((expected.CarrierId,expected.Slot,expected.Triangle),
                (actual.CarrierId,actual.Slot,actual.Triangle));
            // The live camera is reconstructed from the recorded view matrix.
            Assert.Less(System.Numerics.Vector3.Distance(expected.LocalM,actual.LocalM),1e-6f);
            Assert.Less(System.Numerics.Vector3.Distance(expected.Weights,actual.Weights),.002f);
            Assert.Greater(Mathf.Abs(System.Numerics.Quaternion.Dot(expected.Rotation,actual.Rotation)),.999999f);
        }

        void WithTissueTrial(PreparedSession candidate,System.Action<IFaceTrial> check)
        {
            var camera = new GameObject("Tissue trial").AddComponent<Camera>();
            try
            {
                camera.enabled = false;
                camera.nearClipPlane = .001f;
                Assert.IsTrue(driver.FaceScene.TryCreateGeometry(driver.Rest,loop.ShapesExport,
                    candidate.Sites.ToArray(),candidate.Settings,camera,out var trial,out _,out var reason),reason);
                using (trial) check(trial);
            }
            finally { Object.DestroyImmediate(camera.gameObject); }
        }

        [Test]
        public void TrialTissueMountKeepsPositiveSheetYAboveCenter()
        {
            var candidate = Start("collect");
            var state = candidate.Probe.Forward;
            var part = state.Parts.Single();
            var mount = new Mount(part.Key,part.CarrierId,new System.Numerics.Vector3(0,.001f,0),
                System.Numerics.Quaternion.Identity);
            WithTissueTrial(candidate,trial=>
            {
                trial.Observe(new ToolPose(candidate.Run,state.At,ToolCode.Tissue,part.Key,Vector3.zero,
                    Vector3.back,Vector3.right,null,null,0,part.CarrierId,true));
                var method = trial.GetType().GetMethod("MountedPose",BindingFlags.NonPublic | BindingFlags.Instance);
                var pose = (Pose)method.Invoke(trial,new object[] { part,mount });
                Assert.Less(Vector3.Distance(Vector3.up*.001f,pose.position),1e-7f);
                Assert.Less(Vector3.Distance(Vector3.back,pose.rotation*Vector3.forward),1e-6f);
                Assert.Less(Vector3.Distance(Vector3.right,pose.rotation*Vector3.right),1e-6f);
            });
        }

        [Test]
        public void TrialTissueDoesNotWipeThroughALandedBody()
        {
            var candidate = Start("collect");
            WithTissueTrial(candidate,trial=>
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var geometry = (FaceGeometry)trial.GetType().GetField("geometry",flags).GetValue(trial);
                var covers = trial.GetType().GetMethod("TissueCovers",flags);
                Assert.IsTrue(geometry.Reset(driver.Current));
                var steps = candidate.Proofs.Single().Steps;
                Play(steps[0],"forehead");
                var seat = driver.Current.Landings.Single().PointM;
                var center = new Vector3(seat.X,seat.Y,seat.Z);
                bool Press()
                {
                    Assert.IsTrue(geometry.Restore(driver.Current,driver.Now));
                    trial.Observe(new ToolPose(candidate.Run,driver.Now,ToolCode.Tissue,null,center,
                        Vector3.back,Vector3.right,null,new float[]{1,0,0,0},0,0,true));
                    return (bool)covers.Invoke(trial,new object[] { center });
                }
                Assert.IsFalse(Press());
                Play(steps[1],"forehead");
                Assert.AreEqual(Owner.Tissue,driver.Current.Parts.Single().Owner);
                Assert.IsTrue(Press());
            });
        }

        [TestCase("missing-beta",4)]
        [TestCase("one-unreachable",7)]
        [TestCase("no-finger-support",4)]
        [TestCase("09-no-reserve",4)]
        public void ImpossibleSceneCannotDropARequiredId(string name,int failedId)
        {
            var initial = driver.Current;
            var denied = examples.Open(name);
            Assert.IsFalse(denied.Valid);
            Assert.AreEqual(failedId,denied.Id,denied.Reason);
            Assert.IsNotEmpty(denied.Reason);
            if (name=="missing-beta") StringAssert.Contains("Tweezers/1: landing",denied.Reason);
            if (name is "no-finger-support" or "one-unreachable")
                StringAssert.Contains("Fingers/0: support",denied.Reason);
            Assert.AreSame(initial,loop.Session.Current);
            Assert.AreSame(initial,driver.Current);
            Assert.Zero(signals);
            TestContext.WriteLine($"{name} #{denied.Id}: {denied.Reason}");
        }

        [TestCase("direct-blade",Owner.Tray)]
        [TestCase("02",Owner.Target)]
        [TestCase("01",Owner.Landed)]
        [TestCase("09",Owner.Reservoir)]
        public void RefusalPreservesAccessAndCargo(string name,Owner owner)
        {
            var before = Start(name);
            Play(before.Proofs.Single().Steps[0],before.Sites.Single().Zone);
            var snapshot = driver.Current;
            Assert.AreEqual(owner,snapshot.Parts.Single().Owner,driver.LastRejection);
            Assert.AreEqual(name=="02",snapshot.Parts.Single().AccessB);
            Assert.AreEqual(owner == Owner.Target ? 0 : 1,snapshot.Score);
            if (owner == Owner.Landed) Assert.AreEqual(1,snapshot.Landings.Count);
            if (owner is Owner.Tray or Owner.Reservoir)
            {
                var placed = snapshot.Mounts.Single();
                var expected = before.Probe.Forward.Mounts.Single();
                Assert.AreEqual(expected.LocalM,placed.LocalM);
                Assert.AreEqual(expected.Rotation,placed.Rotation);
                Assert.AreEqual(expected.CarrierId,placed.CarrierId);
                Assert.AreEqual(expected.Slot,placed.Slot);
            }
            var matrix = loop.Camera.worldToCameraMatrix;
            var materials = loop.GetComponentsInChildren<MeshRenderer>().Select(r=>r.sharedMaterial).ToArray();
            var failed = examples.Open("miss");
            Assert.IsFalse(failed.Valid);
            Assert.AreEqual(4,failed.Id,failed.Reason);
            Assert.AreSame(snapshot,driver.Current);
            Assert.AreSame(snapshot,loop.Session.Current);
            Assert.AreEqual(matrix,loop.Camera.worldToCameraMatrix);
            CollectionAssert.AreEqual(materials,loop.GetComponentsInChildren<MeshRenderer>().Select(r=>r.sharedMaterial));
            Assert.AreEqual(1,signals);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HeldBundleSurvivesRefusalAndCancelsOnUnload(bool canvasFirst)
        {
            var before = Start("08-pair");
            Play(before.Proofs.Single().Steps[0],"forehead",true);
            var snapshot = driver.Current;
            var pose = driver.LastPose;
            Assert.AreEqual(Owner.Jaws,snapshot.Parts[0].Owner,driver.LastRejection);
            Assert.IsTrue(snapshot.Parts[1].Linked);
            Assert.Zero(snapshot.Score);
            Assert.IsFalse(examples.Open("miss").Valid);
            Assert.AreSame(snapshot,driver.Current);
            Assert.AreEqual(pose,driver.LastPose);
            Assert.AreEqual(1,signals);
            var input = driver.Input;
            var canvas = input.SafeAreaPanel.GetComponentInParent<Canvas>();
            if (canvasFirst) canvas.enabled = false;
            input.enabled = false;
            if (!canvasFirst) canvas.enabled = false;
            driver.Unbind();
            var end = before.Session.Loop.Current;
            Assert.IsTrue(end.Parts[1].Linked);
            Assert.IsFalse(end.Parts.Any(p=>p.Owner==Owner.Jaws));
            Assert.Zero(end.Score);
            Assert.AreEqual(1,end.SplitAfter.Count);
        }

        [Test]
        public void ExplicitCorrectionSurvivesSceneCommit()
        {
            var offset = new Vector2(5,6);
            driver.SetCorrection(offset,.95f);
            driver.SettingsApplied += _=>Assert.AreEqual((true,offset,.95f),driver.Correction);
            var first = Start("01");
            Assert.IsTrue(first.Probe.Replay(first.Proofs.Single(),out _));
            loop.RestartSession();
            Assert.AreEqual(2,signals);
            Assert.IsTrue(driver.Prepared.Probe.Replay(driver.Prepared.Proofs.Single(),out _));
        }

        [Test]
        public void ReconnectedSceneCanReplayWithoutWaitingAFrame()
        {
            var first = Start("02");
            loop.enabled = false;
            loop.enabled = true;
            Assert.AreSame(first.Session,driver.Character);
            Assert.IsTrue(first.Probe.Replay(first.Proofs.Single(),out _));
            Assert.IsTrue(driver.TryStart(first.Settings,out var result),result.Reason);
            Assert.AreEqual(2,signals);
        }

        [UnityTest]
        public IEnumerator ReconnectNeverAdoptsAReplacementNeedle()
        {
            var first = Start("02");
            loop.enabled = false;
            loop.enabled = true;
            driver.NeedleClear = _=>false;
            yield return null;
            yield return null;
            Assert.IsFalse(first.Probe.Replay(first.Proofs.Single(),out _));
            Assert.IsFalse(driver.TryStart(first.Settings,out _));
            Assert.AreSame(first.Session,driver.Character);
            Assert.AreEqual(1,signals);
        }

        [Test]
        public void InitialSceneCannotBypassCustomGeometry()
        {
            var old = driver.Current;
            driver.NeedleClear = _=>false;
            var refusal = examples.Open("02");
            Assert.IsFalse(refusal.Valid);
            Assert.AreSame(old,driver.Current);
            Assert.Zero(signals);
        }

        [Test]
        public void CapacityRechecksOriginalReservationsAtEachScale()
        {
            var first = Start("capacity");
            var settings = first.Settings;
            foreach (float size in new[]{1f,0f,.5f})
            {
                settings.Size = settings.Depth = settings.Hardness = size;
                int count = size==1 ? 1 : 2;
                Assert.AreEqual(count,driver.Forecast(settings));
                Assert.IsTrue(driver.TryStart(settings,out var result),result.Reason);
                var accepted = driver.Prepared;
                Assert.AreEqual(count,driver.Current.RemainingCount);
                Assert.AreEqual(count,accepted.Proofs.Count);
                Assert.AreEqual(2-count,accepted.Excluded.Count);
                Assert.AreEqual(.0005f*(.75f+.5f*size),accepted.Sites[0].RadiusM,1e-8f);
                CollectionAssert.AreEqual(first.Pool,accepted.Pool);
            }
            Assert.AreEqual(4,signals);
        }

        [Test]
        public void MenuRefusalKeepsDraftAndLiveRun()
        {
            var first = Start("direct-blade");
            Button Control(string name) => driver.GetComponentsInChildren<Button>().Single(b=>b.name==name);
            Control("Session Settings").onClick.Invoke();
            Control("Advanced").onClick.Invoke();
            driver.GetComponentsInChildren<Slider>().Single(s=>s.name=="Depth").value = 1;
            var button = Control("Start Session");
            button.onClick.Invoke();
            Assert.IsTrue(button.isActiveAndEnabled);
            Assert.AreEqual(1,driver.GetComponent<SessionSettingsView>().Draft.Depth);
            Assert.AreEqual(first.Settings,driver.AppliedSettings);
            Assert.AreSame(first.Session,driver.Character);
            Assert.AreSame(first.Session,loop.Character);
            Assert.AreEqual(1,signals);
        }

        [Test]
        public void CannotAuthorizeStaleOrForeignCandidate()
        {
            var old = Start("01");
            var now = driver.Current;
            var result = examples.Prepare("01",out var inspected);
            Assert.IsTrue(result.Valid,result.Reason);
            Assert.IsFalse(driver.CanBindCandidate(inspected,driver.Input.Router,driver.Rest));
            Assert.IsFalse(driver.FaceScene.TryPrepareSession(inspected,out var presentation,out _,out var reason));
            Assert.IsNull(presentation);
            Assert.IsNotEmpty(reason);
            var copy = new TextAsset(loop.ShapesExport.text);
            try
            {
                var invalid = new ExampleLayouts(driver,old.Profile,copy);
                var refusal = invalid.Open("01");
                Assert.IsFalse(refusal.Valid);
                StringAssert.Contains("export",refusal.Reason);
            }
            finally { Object.Destroy(copy); }
            driver.Tweezers.PadClear = (_,_)=>false;
            Assert.IsFalse(old.Probe.Replay(old.Proofs.Single(),out _));
            Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
            Assert.AreSame(now,driver.Current);
            Assert.AreEqual(1,signals);
        }

        [UnityTest]
        public IEnumerator RestartInsideContactWaitsForPublication()
        {
            var first = Start("01");
            bool called = false;
            driver.Posed += _=>
            {
                if (called) return;
                called = true;
                loop.RestartSession();
                Assert.AreSame(first.Session,driver.Character);
            };
            Play(first.Proofs.Single().Steps[0],first.Sites.Single().Zone);
            Assert.IsTrue(called);
            yield return null;
            yield return null;
            Assert.AreNotEqual(first.Run,driver.Current.Run);
            Assert.AreEqual(2,signals);
            CollectionAssert.AreEqual(first.Pool,driver.Prepared.Pool);
        }

        [Test]
        public void MenuReplacesOnlyOnSuccessAndRestartsFromPool()
        {
            var first = Start("mixed");
            var snapshot = driver.Current;
            var camera = loop.Camera.worldToCameraMatrix;
            var denied = examples.Open("miss");
            Assert.IsFalse(denied.Valid);
            Assert.AreEqual(4,denied.Id,denied.Reason);
            Assert.AreSame(snapshot,driver.Current);
            Assert.AreSame(first.Session,loop.Character);
            Assert.AreEqual(camera,loop.Camera.worldToCameraMatrix);
            Assert.AreEqual(1,signals);

            Button Control(string name) => driver.GetComponentsInChildren<Button>().Single(b=>b.name==name);
            foreach (float density in new[]{0f,1f})
            {
                var old = driver.Current.Run;
                Control("Session Settings").onClick.Invoke();
                driver.GetComponentsInChildren<Slider>().Single(s=>s.name=="Density").value = density;
                Canvas.ForceUpdateCanvases();
                Control("Start Session").onClick.Invoke();
                Assert.AreNotEqual(old,driver.Current.Run);
                Assert.AreEqual(1+(int)density,driver.Current.RemainingCount);
                Assert.AreEqual(1,driver.Prepared.Sites.Count(s=>!s.Active));
                CollectionAssert.AreEqual(first.Pool,driver.Prepared.Pool);
                Assert.AreEqual(density,driver.AppliedSettings.Density);
            }
            Assert.AreEqual(3,signals);
            loop.RestartSession();
            Assert.AreEqual(4,signals);
            Assert.AreEqual(2,driver.Current.RemainingCount);
            CollectionAssert.AreEqual(first.Pool,driver.Prepared.Pool);
        }
    }
}
#endif
