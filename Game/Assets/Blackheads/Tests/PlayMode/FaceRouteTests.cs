#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    // Use the shipped profile, binary support and exported shapes, never the RouteFixture probe.
    public sealed class FaceRouteTests
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        MeshCollider rest;
        Camera camera;
        CharacterProfile profile;
        GestureInput input;
        ToolDriver driver;
        ExampleLayouts examples;
        string folder, previousFolder;
        TextAsset export;

        [OneTimeSetUp]
        public void Face()
        {
            profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            rest = new GameObject("V1 Face02").AddComponent<MeshCollider>();
            rest.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            camera = new GameObject("V1 perspective").AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = .001f;
            camera.farClipPlane = .4f;
            camera.transform.position = Vector3.back*.116f;
            camera.aspect = 9f/16;
            Physics.SyncTransforms();
            var source = profile.CreateSession(rest,new GestureRouter());
            Assert.AreEqual(0,source.Loop.InitialCount);
            Assert.AreEqual(61,source.Zones.Sum(z=>z.ControlPoints.Count));
            Assert.IsNull(source.Loop.LayoutSeed);
            export = AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json");
        }

        [OneTimeTearDown]
        public void CloseFace()
        {
            if (rest) Object.DestroyImmediate(rest.gameObject);
            if (camera) Object.DestroyImmediate(camera.gameObject);
        }

        [SetUp]
        public void Bind()
        {
            previousFolder = SessionSettingsView.EditorStorageDirectory;
            folder = Path.Combine(Application.temporaryCachePath,Guid.NewGuid().ToString("N"));
            SessionSettingsView.EditorStorageDirectory = folder;
            input = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Blackheads/Input/Tools.prefab")).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            var current = profile.CreateSession(rest,input.Router);
            driver.Bind(input,current,rest,camera,current.Layout.Support);
            examples = new ExampleLayouts(driver,profile,export,
                AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"Character.asset"),
                AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Blackheads/Face/Tissue/Sheet.bytes"));
        }

        [TearDown]
        public void Close()
        {
            if (input) Object.DestroyImmediate(input.gameObject);
            SessionSettingsView.EditorStorageDirectory = previousFolder;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        PreparedSession Start(string name, params int[] ids)
        {
            var result = examples.Open(name);
            Assert.IsTrue(result.Valid,$"{name} #{result.Id}: {result.Reason}");
            var prepared = examples.Prepared;
            Assert.AreSame(driver.Character,prepared.Session);
            Assert.AreSame(profile,prepared.Profile);
            Assert.AreEqual(prepared.Seed,driver.Character.Loop.LayoutSeed);
            Assert.AreEqual(prepared.Settings,driver.AppliedSettings);
            Assert.AreEqual(prepared.Run,driver.Current.Run);
            Assert.AreEqual(prepared.Limits.SupportHash,driver.Character.Layout.Support.SupportHash);
            Assert.AreEqual(64,prepared.ShapesHash.Length);
            CollectionAssert.AreEquivalent(ids,result.Proofs.Select(r=>r.Id));
            CollectionAssert.AreEquivalent(ids,prepared.Sites.Where(p=>p.Active).Select(p=>p.Id));
            var current = driver.Current;
            CollectionAssert.AreEquivalent(ids,current.Parts.Select(p=>p.Key.Id).Distinct());
            Assert.AreEqual(ids.Length,driver.Forecast(driver.AppliedSettings));
            Assert.AreEqual(ids.Length,driver.Character.Zones.Sum(z=>driver.Character.GetZoneProgress(z.Id).RemainingCount));
            Assert.AreEqual((0,0,ids.Length),(current.Score,current.CollectedCount,current.RemainingCount));
            Assert.IsEmpty(driver.Character.Loop.Transitions);
            Assert.IsTrue(current.Parts.All(p=>p.Linked && !p.AccessB));
            Assert.IsTrue(driver.LastPose == null);
            foreach (var route in result.Proofs)
            {
                Assert.IsTrue(route.Steps.Count>0);
                Assert.IsTrue(route.LastValidPose is {Valid:true});
                foreach (var step in route.Steps)
                {
                    Assert.That(step.Samples.Count,Is.GreaterThanOrEqualTo(2));
                    Assert.AreEqual(Phase.Began,step.Samples[0].Phase);
                    Assert.AreEqual(Phase.Ended,step.Samples[^1].Phase);
                    Assert.AreEqual(0,step.Frame.Projection.m33,"Expected gameplay perspective");
                    Assert.AreEqual(rest.transform.localToWorldMatrix,step.Frame.HeadToWorld);
                }
            }
            return prepared;
        }

        [TestCase("empty")]
        [TestCase("background")]
        public void ZeroTargetsCanBeInspectedWithoutCompleted(string name)
        {
            var prepared = Start(name);
            Assert.AreEqual(name=="empty",prepared.Sites.Count==0);
            Assert.IsTrue(prepared.Session.IsComplete);
            foreach (var zone in prepared.Session.Zones) Assert.IsTrue(prepared.Session.SelectZone(zone.Id));
            Assert.IsEmpty(prepared.Session.Loop.Transitions);
        }

        [TestCase("one-unreachable",7)]
        [TestCase("missing-beta",4)]
        [TestCase("no-finger-support",4)]
        [TestCase("deep-blade",4)]
        [TestCase("09-no-reserve",4)]
        [TestCase("hard-blade",4)]
        [TestCase("only-needle",4)]
        [TestCase("miss",4)]
        public void OnlyReachableInstancesStart(string name,int failedId)
        {
            var before = Start("mixed",4,7);
            var snapshot = driver.Current;
            var view = camera.worldToCameraMatrix;
            int events = 0;
            driver.SettingsApplied += _=>events++;
            var result = examples.Open(name);
            Assert.IsFalse(result.Valid,name);
            Assert.AreEqual(failedId,result.Id,result.Reason);
            Assert.IsNotEmpty(result.Reason);
            if (name=="no-finger-support") StringAssert.Contains("Fingers/0: support",result.Reason);
            if (name=="missing-beta") StringAssert.Contains("Tweezers/1: landing",result.Reason);
            if (name=="one-unreachable") StringAssert.Contains("Fingers/0: support",result.Reason);
            if (name=="only-needle") Assert.AreEqual("last link",result.Reason);
            Assert.IsEmpty(result.Proofs);
            Assert.AreSame(before.Session,driver.Character);
            Assert.AreSame(snapshot,driver.Current);
            Assert.AreEqual(view,camera.worldToCameraMatrix);
            Assert.Zero(events);
            Assert.IsEmpty(driver.Character.Loop.Transitions);
            TestContext.WriteLine($"{name} #{result.Id}: {result.Reason}");
        }

        [TestCase("01",1,ToolCode.Loop)]
        [TestCase("02",2,ToolCode.Loop)]
        [TestCase("03",3,ToolCode.Fingers)]
        [TestCase("04",4,ToolCode.Loop)]
        [TestCase("05",5,ToolCode.Fingers)]
        [TestCase("06",6,ToolCode.Fingers)]
        [TestCase("07",7,ToolCode.Tweezers)]
        [TestCase("08",8,ToolCode.Tweezers)]
        [TestCase("08-pair",8,ToolCode.Tweezers)]
        [TestCase("09",9,ToolCode.Vacuum)]
        [TestCase("10",10,ToolCode.Tweezers)]
        [TestCase("direct-blade",1,ToolCode.Spatula)]
        [TestCase("alternative",1,ToolCode.Loop)]
        [TestCase("strip",1,ToolCode.Strip)]
        [TestCase("collect",1,ToolCode.Tissue)]
        public void ActualInputEndsTheLastLink(string name,int kind,ToolCode finish)
        {
            var prepared = Start(name,4);
            var route = prepared.Proofs.Single();
            var current = driver.Current;
            Assert.AreEqual(finish,route.Steps.Last().Tool);
            if (kind==9) Assert.GreaterOrEqual(prepared.Sites.Single().RadiusM,.0021f);
            if (kind is 2 or 3) Assert.AreEqual(ToolCode.VidalNeedle,route.Steps[0].Tool);
            Assert.IsTrue(prepared.Probe.Replay(route,out var end));
            Assert.AreNotEqual(current.Run,end.Run);
            Assert.AreEqual((1,0),(end.Score,end.RemainingCount));
            Assert.IsTrue(end.Parts.All(p=>p.Kind==kind && !p.Linked && p.Owner is not (Owner.InFlight or Owner.Jaws)));
            Assert.AreEqual(name=="08-pair" ? 2 : 1,end.Parts.Count);
            if (kind is 2 or 3) Assert.IsTrue(end.Parts[0].AccessB);
            if (finish is ToolCode.Tweezers or ToolCode.Loop or ToolCode.Fingers)
                Assert.AreEqual(end.Parts.Count,end.Landings.Count);
            else Assert.AreEqual(1,end.CollectedCount);
            Assert.AreSame(current,driver.Current);
        }

        void SetView(RouteStep step)
        {
            var view = step.Frame;
            camera.transform.SetPositionAndRotation(view.View.inverse.GetColumn(3),
                Quaternion.LookRotation(-view.View.inverse.GetColumn(2),view.View.inverse.GetColumn(1)));
            camera.fieldOfView = 2*Mathf.Atan(1/view.Projection.m11)*Mathf.Rad2Deg;
            for (int i=0;i<16;i++)
                Assert.AreEqual(view.Projection[i],camera.projectionMatrix[i],1e-5f);
            input.Router.SetMode(GestureMode.Tool);
            input.Router.SelectTool(Enum.GetValues(typeof(ToolKind)).Cast<ToolKind>()
                .Single(t=>ToolDriver.Code(t)==step.Tool));
        }

        [TestCase("03",Owner.Target,0)]
        [TestCase("direct-blade",Owner.Tray,1)]
        [TestCase("09",Owner.Reservoir,1)]
        public void RefusalKeepsLiveAccessOrCargo(string name,Owner owner,int score)
        {
            var step = Start(name,4).Proofs.Single().Steps[0];
            SetView(step);
            foreach (var touch in step.Samples)
            {
                input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
                driver.AdvanceTo(touch.At);
            }
            var before = driver.Current;
            Assert.AreEqual((owner,score,score),(before.Parts.Single().Owner,before.Score,before.Mounts.Count));
            if (score>0)
            {
                var placed = before.Mounts.Single();
                var expected = driver.Prepared.Probe.Forward.Mounts.Single();
                Assert.AreEqual(expected.LocalM,placed.LocalM);
                Assert.AreEqual(expected.Rotation,placed.Rotation);
            }
            Assert.AreEqual(name=="03",before.Parts.Single().AccessB);
            var events = driver.Character.Loop.Transitions.Count;
            Assert.IsFalse(examples.Open("missing-beta").Valid);
            Assert.AreSame(before,driver.Current);
            Assert.AreEqual(events,driver.Character.Loop.Transitions.Count);
        }

        [TestCase("08-pair",Owner.Landed)]
        [TestCase("collect",Owner.Tissue)]
        [TestCase("direct-blade",Owner.Tray)]
        [TestCase("09",Owner.Reservoir)]
        public void AppliedRunUsesTheSameGripAndCarrier(string name,Owner expected)
        {
            var prepared = Start(name,4);
            int calls = 0;
            driver.SettingsApplied += _=>calls++;
            driver.Unbind();
            driver.Bind(input,prepared.Session,rest,camera,prepared.Session.Layout.Support);
            Assert.AreSame(prepared,driver.Prepared);
            Assert.Zero(calls);
            foreach (var step in prepared.Proofs.Single().Steps)
            {
                SetView(step);
                double start = driver.Character.Loop.Timeline.ActiveSeconds;
                foreach (var touch in step.Samples)
                {
                    input.Router.Handle(touch.Id,touch.Phase,touch.Px,start+touch.At);
                    driver.AdvanceTo(start+touch.At);
                }
                driver.AdvanceTo(start+step.Seconds+.35);
                if (step.Tool==ToolCode.Loop)
                {
                    Assert.AreEqual(1,driver.Current.Landings.Count);
                    Assert.AreEqual(Owner.Landed,driver.Current.Parts.Single().Owner);
                }
            }
            Assert.AreEqual((1,0),(driver.Current.Score,driver.Current.RemainingCount));
            Assert.IsTrue(driver.Current.Parts.All(p=>p.Owner==expected));
            if (expected!=Owner.Landed)
            {
                var model = prepared.Probe.Forward.Mounts.Single();
                var attached = driver.Current.Mounts.Single();
                // A reprojected tissue stroke can differ by a few float ULPs.
                Assert.Less(System.Numerics.Vector3.Distance(model.LocalM,attached.LocalM),1e-8f);
                Assert.Greater(Mathf.Abs(System.Numerics.Quaternion.Dot(model.Rotation,attached.Rotation)),.999999f);
            }
        }

        [Test]
        public void PairWithOccupiedNeighbourMustClearBothGroupOrders()
        {
            var candidate = Start("pair-neighbour",4,7);
            Assert.AreEqual(2,candidate.Proofs.Single(p=>p.Id==7).Steps.Count);
            Assert.AreEqual(3,candidate.Probe.Forward.Landings.Count);
            Assert.AreEqual(3,candidate.Probe.Reverse.Landings.Count);
        }

        [Test]
        public void FailedBladePassKeepsRequiredTarget()
        {
            var alternate = Start("alternative",4);
            Assert.AreEqual(1,alternate.Settings.Depth);
            Assert.AreEqual(.001,alternate.Pool.Single().Shape.DepthMeters,1e-10);
            Assert.AreEqual(.0015,alternate.Sites.Single().Shape.DepthMeters,1e-10);
            var pass = alternate.Sites.Single().Routes.First().Steps.Single();
            Assert.AreEqual(ToolCode.Spatula,pass.Tool);
            SetView(pass);
            foreach (var touch in pass.Samples) input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
            driver.AdvanceTo(1);
            Assert.AreEqual((0,1),(driver.Current.Score,driver.Current.RemainingCount));
            Assert.IsTrue(driver.Current.Parts.Single().Linked);
            Assert.IsFalse(driver.Character.IsComplete);
        }

        [Test]
        public void StartThroughMenuIgnoresOnlyTheTemporarySettingsOverlay()
        {
            var before = Start("01",4);
            var system = EventSystem.current ? null : new GameObject("V1 events",typeof(EventSystem));
            Button Control(string name) => input.GetComponentsInChildren<Button>().Single(b=>b.name==name);
            try
            {
                int calls = 0;
                driver.SettingsApplied += _=>calls++;
                Control("Session Settings").onClick.Invoke();
                Canvas.ForceUpdateCanvases();
                var button = Control("Start Session");
                driver.BladeProfile = (_,_,_)=>default;
                button.onClick.Invoke();
                Assert.AreSame(before,driver.Prepared);
                Assert.IsTrue(button.isActiveAndEnabled);
                Assert.Zero(calls);
                driver.BladeProfile = null;
                button.onClick.Invoke();
                Assert.AreEqual(1,calls);
                Assert.AreNotEqual(before.Run,driver.Current.Run);
                Assert.AreEqual(1,driver.Current.RemainingCount);
            }
            finally { if (system) Object.DestroyImmediate(system); }
        }

        [Test]
        public void MixedIncludesClosedTargetBeforeAccessAndBackgroundNeverScores()
        {
            var p = Start("mixed",4,7);
            CollectionAssert.AreEqual(new[]{1,3,9},p.Sites.Select(s=>(int)s.Kind));
            Assert.IsFalse(p.Sites[2].Active);
            foreach (var end in new[]{p.Probe.Forward,p.Probe.Reverse})
            {
                Assert.AreEqual((2,0),(end.Score,end.RemainingCount));
                Assert.IsTrue(end.Parts.Single(t=>t.Kind==3).AccessB);
            }
            Assert.AreNotEqual(p.Probe.Forward.Run,p.Probe.Reverse.Run);
            var original = driver.Current;
            Assert.IsTrue(driver.Character.SelectZone("jaw"));
            Assert.IsTrue(driver.Character.SelectZone("nose"));
            driver.HistoryLost(.3);
            CollectionAssert.AreEqual(original.Parts,driver.Current.Parts);
            Assert.Zero(driver.Current.Score);
        }

        [TestCase("wall-01",1)]
        [TestCase("wall-08",8)]
        [TestCase("wall-09",9)]
        public void SharedSiteKeepsOneWall(string name,int kind)
        {
            var p = Start(name,4);
            var active = p.Sites.Single(s=>s.Active);
            Assert.AreEqual(kind,active.Kind);
            if (kind==9) Assert.GreaterOrEqual(active.RadiusM,.0021f);
            var wall = p.Sites.Single(s=>s.Kind==11);
            Assert.AreEqual(active.Site,wall.Site);
            Assert.AreEqual(active.Anchor,wall.Anchor);
        }

        [Test]
        public void JawStopsHaveSeparateSideAndSameOwner()
        {
            var p = Start("jaw",4,7);
            Assert.IsTrue(p.Sites.All(s=>s.Zone=="jaw"));
            CollectionAssert.AreEquivalent(new[]{"left","right"},p.Proofs.Select(r=>r.Side));
            Assert.AreEqual(2,driver.Character.GetZoneProgress("jaw").InitialCount);
        }

        [Test]
        public void SamePoolOnEveryRestartAndNoDoubleScaling()
        {
            int applied = 0;
            driver.SettingsApplied += _=>applied++;
            var original = Start("capacity",4,7);
            var settings = SkinSettings.Default;
            foreach (var (density,size,expected) in new[]{(0f,.5f,0),(.5f,.5f,1),(1f,.5f,2),
                (1f,1f,1),(1f,0f,2),(.375f,.125f,1),(1f,.5f,2)})
            {
                settings.Density = density;
                settings.Size = size;
                settings.Depth = size;
                settings.Hardness = size;
                Assert.AreEqual(expected,driver.Forecast(settings));
                var old = driver.Current;
                int before = applied;
                Assert.IsTrue(driver.TryStart(settings,out var result),result.Reason);
                Assert.AreEqual(before+1,applied);
                Assert.AreNotEqual(old.Run,driver.Current.Run);
                Assert.AreEqual(expected,result.Proofs.Length);
                Assert.AreEqual(expected,driver.Current.RemainingCount);
                var accepted = driver.Prepared;
                Assert.AreEqual(2,accepted.Pool.Count);
                Assert.AreEqual(2-expected,accepted.Excluded.Count);
                foreach (var excluded in accepted.Excluded)
                {
                    Assert.IsTrue(excluded.Id is 4 or 7);
                    Assert.AreEqual(size==1f ? "clearance" : "density",excluded.Reason);
                }
                Assert.IsFalse(accepted.Probe.Replay(original.Proofs.First(),out _));
                Assert.AreEqual(original.Seed,driver.Character.Loop.LayoutSeed);
                foreach (var r in result.Proofs)
                    Assert.AreEqual(.0008*(.75+.5*size),driver.Character.Loop.ShapeFor(r.Id).MouthDiameterMeters,1e-10);
            }
        }

        [Test]
        public void LandingUsesBodyRadiusWhileClearanceKeepsTheLargerReserve()
        {
            var prepared = Start("capacity",4,7);
            var settings = prepared.Settings;
            settings.Density = .5f;
            Assert.IsTrue(driver.TryStart(settings,out var validation),validation.Reason);
            var point = driver.Prepared.Probe.Forward.Landings.Single().PointM;
            var target = driver.Character.Layout[0];
            var delta = new Vector3(point.X,point.Y,point.Z)-target.Position;
            var distance = Vector3.ProjectOnPlane(delta,target.Normal).magnitude;
            Assert.AreEqual(.0005f,driver.Prepared.Sites.Single().RadiusM);
            Assert.AreEqual(.000903369f+.0004f+.00008f,distance,.000001f);
        }

        [Test]
        public void RefusalDuringLiveGripDoesNotCancelItOrConsumeSettings()
        {
            var accepted = Start("01",4);
            var step = accepted.Proofs.Single().Steps[0];
            SetView(step);
            var touch = step.Samples[0];
            input.Router.Handle(touch.Id,Phase.Began,touch.Px,1);
            driver.AdvanceTo(1.6);
            var before = driver.Current;
            var pose = driver.LastPose;
            Assert.AreEqual(4,pose?.Key?.Id);
            Assert.That(before.Parts.Single().Path,Is.InRange(.01,.99));
            int signals = 0;
            driver.SettingsApplied += _=>signals++;
            var validation = examples.Prepare("mixed",out var candidate);
            Assert.IsTrue(validation.Valid,validation.Reason);
            Assert.IsTrue(candidate.Session.SelectZone("jaw"));
            Assert.AreSame(before,driver.Current);
            var denied = examples.Open("miss");
            Assert.IsFalse(denied.Valid);
            Assert.AreSame(before,driver.Current);
            Assert.AreEqual(pose,driver.LastPose);
            Assert.Zero(signals);
            driver.AdvanceTo(2.5);
            Assert.AreEqual(1,driver.Current.Score);
            input.Router.Handle(touch.Id,Phase.Ended,touch.Px,2.6);
            driver.AdvanceTo(2.6);
        }

        [TestCase("03")]
        [TestCase("09")]
        [TestCase("direct-blade")]
        public void PresentationVetoCannotBeIgnoredByStandaloneProbe(string name)
        {
            var before = driver.Character;
            if (name=="03") driver.NeedleClear = _=>false;
            else if (name=="09") driver.Vacuum.Carrier = _=>null;
            else driver.BladeCarrier = _=>null;
            var refusal = examples.Open(name);
            Assert.IsFalse(refusal.Valid);
            Assert.AreSame(before,driver.Character);
        }

        [Test]
        public void ReplacingAGripOnTheLiveRunInvalidatesItsProof()
        {
            var before = Start("08",4);
            driver.Tweezers.Profile = (_,_)=>default;
            Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
            Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
            Assert.AreSame(before,driver.Prepared);
        }

        sealed class NoContact : IToolHandler
        {
            public void Process(in ToolSpan span,ToolFrame output) { }
        }

        [TestCase("contact")]
        [TestCase("profile")]
        [TestCase("handler")]
        public void NewStripConstraintsAreNeverLostAcrossValidation(string change)
        {
            var before = Start("strip",4);
            if (change=="contact") driver.Strip.Contact = (_,_,_)=>(0,0);
            else if (change=="profile") driver.Strip.Profile = (_,_)=>default;
            else driver.SetHandler(ToolCode.Strip,new NoContact());
            var old = driver.Strip;
            Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
            Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
            Assert.AreSame(before,driver.Prepared);
            Assert.AreSame(old,driver.Strip);
            if (change=="contact") Assert.IsNotNull(driver.Strip.Contact);
            if (change=="profile") Assert.IsNotNull(driver.Strip.Profile);
        }

        [Test]
        public void RecordedCorrectionMatchesTheLivePointer()
        {
            var route = Start("01",4).Proofs.Single();
            var step = route.Steps.Single();
            SetView(step);
            var touch = step.Samples.First();
            input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
            Assert.AreEqual(step.Frame.OffsetPx,driver.View.OffsetPx);
            Assert.AreEqual(step.Frame.Gain,driver.View.Gain);
            driver.AdvanceTo(3);
            Assert.AreEqual(1,driver.Current.Score);
            input.Router.Handle(touch.Id,Phase.Ended,touch.Px,4);
            driver.AdvanceTo(4);
            driver.SetCorrection(new Vector2(5,6),.95f);
            Assert.IsFalse(driver.Prepared.Probe.Replay(route,out _));
            var adjusted = Start("01",4).Proofs.Single();
            Assert.AreEqual(new Vector2(5,6),adjusted.Steps.Single().Frame.OffsetPx);
            Assert.AreEqual(.95f,adjusted.Steps.Single().Frame.Gain);
            Assert.IsTrue(driver.Prepared.Probe.Replay(adjusted,out _));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DisableHeldBundle(bool canvasFirst)
        {
            var run = Start("08-pair",4).Session.Loop;
            var step = driver.Prepared.Proofs.Single().Steps[0];
            SetView(step);
            foreach (var touch in step.Samples.Take(step.Samples.Count-1))
            {
                input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
                driver.AdvanceTo(touch.At);
            }
            driver.AdvanceTo(1.48);
            Assert.AreEqual(Owner.Jaws,run.Current.Parts[0].Owner);
            Assert.IsTrue(run.Current.Parts[1].Linked);
            var canvas = input.SafeAreaPanel.GetComponentInParent<Canvas>();
            if (canvasFirst) canvas.enabled = false;
            input.enabled = false;
            if (!canvasFirst) canvas.enabled = false;
            driver.Unbind();
            Assert.Zero(run.Current.Score);
            Assert.IsTrue(run.Current.Parts[1].Linked);
            Assert.IsFalse(run.Current.Parts.Any(p=>p.Owner==Owner.Jaws));
            Assert.AreEqual(1,run.Current.SplitAfter.Count);
        }

        [TestCase("canvas")]
        [TestCase("image")]
        [TestCase("button")]
        public void UnavailableOverlayCannotStartAnotherContact(string removed)
        {
            var button = (Button)new SerializedObject(input).FindProperty("toolButton").objectReferenceValue;
            if (removed=="button") Object.DestroyImmediate(button);
            if (removed=="image") button.targetGraphic = null;
            if (removed=="canvas") button.image.canvas.enabled = false;
            Assert.IsTrue(input.CoversButton(Vector2.zero,Vector2.one));
            Assert.AreEqual(0,input.FirstButton(Vector2.zero,Vector2.one));
        }

        [Test]
        public void SceneWithoutPreparedEntryKeepsItsProtection()
        {
            var before = driver.Current;
            driver.BladeProfile = (_,_,_)=>default;
            var denied = examples.Open("mixed");
            Assert.IsFalse(denied.Valid);
            Assert.AreEqual("presentation owns layout",denied.Reason);
            Assert.AreSame(before,driver.Current);
        }

        [Test]
        public void SceneCanInspectVerifiedCandidateBeforeAnyReplacement()
        {
            var before = Start("01",4);
            int signals = 0;
            driver.SettingsApplied += _=>signals++;
            driver.BladeProfile = (_,_,_)=>default;
            var check = examples.Prepare("mixed",out var candidate);
            Assert.IsTrue(check.Valid,check.Reason);
            Assert.AreSame(before,driver.Prepared);
            Assert.AreSame(before.Session,driver.Character);
            Assert.AreNotEqual(before.Run,candidate.Run);
            Assert.AreEqual(candidate.Run,candidate.Session.Loop.Current.Run);
            Assert.AreEqual(0,signals);
            CollectionAssert.AreEqual(new[]{4,7,0},candidate.Sites.Select(s=>s.Id));
            CollectionAssert.AreEquivalent(new[]{4,7},candidate.Proofs.Select(r=>r.Id));
            Assert.AreEqual(.0002f,candidate.GapM);
            Assert.AreEqual(candidate.Sites.Count,candidate.Pool.Count);
            Assert.AreSame(export,candidate.Export);
            Assert.IsFalse(examples.Prepare("miss",out var rejected).Valid);
            Assert.IsNull(rejected);
            Assert.AreSame(before.Session,driver.Character);
            Assert.Zero(signals);
        }

        [Test]
        public void UnknownInputNeverReopensThePreviousProof()
        {
            var p = Start("01",4);
            var route = p.Proofs.Single();
            var snapshot = driver.Current;
            Assert.IsFalse(examples.Open("not-a-case").Valid);
            var oldFar = camera.farClipPlane;
            camera.farClipPlane -= .01f;
            try { Assert.IsFalse(p.Probe.Replay(route,out _)); }
            finally { camera.farClipPlane = oldFar; }
            rest.transform.position += Vector3.right*.003f;
            Physics.SyncTransforms();
            try
            {
                Assert.IsFalse(p.Probe.Replay(route,out _));
                Assert.AreSame(snapshot,driver.Current);
            }
            finally
            {
                rest.transform.position = Vector3.zero;
                Physics.SyncTransforms();
            }
        }

        [Test]
        public void MalformedExportDoesNotReachTheLiveSession()
        {
            var before = driver.Character;
            var invalid = new TextAsset("{");
            try
            {
                var result = new ExampleLayouts(driver,profile,invalid).Open("01");
                Assert.IsFalse(result.Valid);
                Assert.IsNotEmpty(result.Reason);
                Assert.AreSame(before,driver.Character);
            }
            finally { Object.DestroyImmediate(invalid); }
        }

        [Test]
        public void LostExportInvalidatesTheProofAndTheNextCandidate()
        {
            var copy = new TextAsset(export.text);
            try
            {
                var accepted = new ExampleLayouts(driver,profile,copy).Open("01");
                Assert.IsTrue(accepted.Valid,accepted.Reason);
                var before = driver.Prepared;
                Object.DestroyImmediate(copy);
                Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
                Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
                Assert.AreSame(before,driver.Prepared);
            }
            finally { if (copy) Object.DestroyImmediate(copy); }
        }

        static TextAsset WithoutControl25()
        {
            var source = AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"Tools/Bindings.json");
            return new TextAsset(System.Text.RegularExpressions.Regex.Replace(
                source.text,"\"id\"\\s*:\\s*25\\b","\"id\": 125"));
        }

        [TestCase("control",true)]
        [TestCase("control",false)]
        [TestCase("mask",true)]
        [TestCase("mask",false)]
        public void StaleFaceSourceCannotReuseProofOrPool(string change,bool replay)
        {
            var copy = Object.Instantiate(profile);
            var changed = WithoutControl25();
            try
            {
                var test = new ExampleLayouts(driver,copy,export);
                var opened = test.Open("01");
                Assert.IsTrue(opened.Valid,opened.Reason);
                var initial = test.Prepared;
                var route = initial.Proofs.Single();
                Assert.IsTrue(initial.Probe.Replay(route,out _));
                using var serialized = new SerializedObject(copy);
                if (change=="control") serialized.FindProperty("bindings").objectReferenceValue = changed;
                else
                {
                    var masks = serialized.FindProperty("masks");
                    masks.GetArrayElementAtIndex(0).objectReferenceValue = masks.GetArrayElementAtIndex(1).objectReferenceValue;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                int updates = 0;
                driver.SettingsApplied += _=>updates++;
                if (replay) Assert.IsFalse(initial.Probe.Replay(route,out _));
                else Assert.IsFalse(driver.TryStart(initial.Settings,out _));
                Assert.AreSame(initial,driver.Prepared);
                Assert.Zero(updates);
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(changed);
            }
        }

        [TestCase("01")]
        [TestCase("stress")]
        public void MissingFaceControlRefusesWithoutReplacingTheRun(string name)
        {
            var before = driver.Character;
            var copy = Object.Instantiate(profile);
            var changed = WithoutControl25();
            try
            {
                using var serialized = new SerializedObject(copy);
                serialized.FindProperty("bindings").objectReferenceValue = changed;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var result = new ExampleLayouts(driver,copy,export).Open(name);
                Assert.IsFalse(result.Valid);
                StringAssert.Contains("control 25",result.Reason);
                Assert.AreSame(before,driver.Character);
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(changed);
            }
        }

        [Test]
        public void SameMeshReferenceWithChangedUvsInvalidatesTheProof()
        {
            var original = rest.sharedMesh;
            var mesh = Object.Instantiate(original);
            var local = Object.Instantiate(profile);
            try
            {
                driver.Unbind();
                rest.sharedMesh = mesh;
                using var serialized = new SerializedObject(local);
                serialized.FindProperty("mesh").objectReferenceValue = mesh;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Physics.SyncTransforms();
                var session = local.CreateSession(rest,input.Router);
                driver.Bind(input,session,rest,camera,session.Layout.Support);
                var accepted = new ExampleLayouts(driver,local,export).Open("01");
                Assert.IsTrue(accepted.Valid,accepted.Reason);
                var before = driver.Prepared;
                var uv = mesh.uv;
                uv[0] += new Vector2(.0001f,0);
                mesh.uv = uv;
                Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
                Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
                Assert.AreSame(before,driver.Prepared);
            }
            finally
            {
                driver.Unbind();
                rest.sharedMesh = original;
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(local);
                Physics.SyncTransforms();
            }
        }

        [Test]
        public void CameraRefusalIdentifiesTheRequiredTarget()
        {
            var before = driver.Current;
            float previous = camera.farClipPlane;
            camera.farClipPlane = .05f;
            try
            {
                var refusal = examples.Open("01");
                Assert.IsFalse(refusal.Valid);
                Assert.AreEqual(4,refusal.Id);
                Assert.AreEqual("camera occlusion",refusal.Reason);
                Assert.AreSame(before,driver.Current);
            }
            finally { camera.farClipPlane = previous; }
        }

        [Test]
        public void FixedPerspectiveCannotReuseAnOrbitProof()
        {
            var before = Start("03",4);
            var fixedView = Matrix4x4.Perspective(90,camera.aspect,camera.nearClipPlane,camera.farClipPlane);
            camera.projectionMatrix = fixedView;
            try
            {
                Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
                Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
                Assert.AreSame(before,driver.Prepared);
                Assert.AreEqual(fixedView,camera.projectionMatrix);
            }
            finally { camera.ResetProjectionMatrix(); }
        }

        [Test]
        public void OrthographicCameraCannotUseAPerspectiveProof()
        {
            var before = Start("01",4);
            camera.orthographic = true;
            try
            {
                Assert.IsFalse(before.Probe.Replay(before.Proofs.Single(),out _));
                Assert.IsFalse(driver.TryStart(driver.AppliedSettings,out _));
                Assert.AreSame(before,driver.Prepared);
                Assert.IsTrue(camera.orthographic);
            }
            finally { camera.orthographic = false; }
        }

        [Test]
        public void LateToolSelectionDoesNotLoseQueuedFlight()
        {
            var step = Start("collect",4).Proofs.Single().Steps[0];
            SetView(step);
            foreach (var touch in step.Samples)
                input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
            input.Router.SelectTool(ToolKind.Tissue);
            driver.AdvanceTo(step.Seconds+.35);
            Assert.AreEqual(1,driver.Current.Score);
            Assert.AreEqual(Owner.Landed,driver.Current.Parts.Single().Owner);
        }

        [Test]
        public void DisconnectDrainsTheQueuedReleaseWithItsSurface()
        {
            var prepared = Start("collect",4);
            var step = prepared.Proofs.Single().Steps[0];
            SetView(step);
            foreach (var touch in step.Samples)
                input.Router.Handle(touch.Id,touch.Phase,touch.Px,touch.At);
            driver.Unbind();
            Assert.IsNull(driver.Character);
            driver.Bind(input,prepared.Session,rest,camera,prepared.Session.Layout.Support);
            driver.AdvanceTo(step.Seconds+.35);
            Assert.AreEqual(1,driver.Current.Score);
            Assert.AreEqual(Owner.Landed,driver.Current.Parts.Single().Owner);
        }

        [Test]
        public void DiagnosticV1KeepsItsTwentyTwoBindings()
        {
            var diagnostic = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"Character.asset");
            var old = diagnostic.CreateSession(rest,new GestureRouter());
            Assert.AreEqual(22,old.Layout.Count);
            var p = Start("diagnostic",Enumerable.Range(4,22).ToArray());
            TestContext.WriteLine(string.Join(" ",p.Proofs.Select(r=>$"{r.Id}/{r.Steps.Last().Tool}")));
            foreach (var site in p.Sites)
            {
                var point = Enumerable.Range(0,old.Layout.Count).Select(i=>old.Layout[i]).Single(t=>t.Id==site.Id);
                Assert.AreEqual(1,site.Kind);
                Assert.AreEqual(new Anchor(point.Triangle,point.Weights),site.Anchor);
            }
            var sparse = driver.AppliedSettings;
            sparse.Density = 0;
            Assert.AreEqual(22,driver.Forecast(sparse),"Authored bindings stay mandatory");
            Assert.IsTrue(driver.TryStart(sparse,out var restart),restart.Reason);
            CollectionAssert.AreEquivalent(p.Proofs.Select(r=>r.Id),restart.Proofs.Select(r=>r.Id));
        }

        [Test]
        public void AllSevenFieldsTravelWithTheSelectedRoster()
        {
            var start = Start("capacity",4,7);
            var settings = start.Settings;
            settings.Density = .375f;
            settings.Size = .125f;
            settings.Depth = .25f;
            settings.Hardness = .75f;
            settings.Elasticity = .625f;
            settings.Oil = .875f;
            settings.Tone = 1;
            int calls = 0;
            driver.SettingsApplied += applied=>
            {
                Assert.AreEqual(settings,applied);
                Assert.AreEqual(settings,driver.Prepared.Settings);
                Assert.AreSame(driver.Character,driver.Prepared.Session);
                Assert.AreEqual(driver.Current.Run,driver.Prepared.Run);
                calls++;
            };
            Assert.AreEqual(1,driver.Forecast(settings));
            Assert.IsTrue(driver.TryStart(settings,out var result),result.Reason);
            Assert.AreEqual(1,calls);
            Assert.AreEqual(4,result.Proofs.Single().Id);
            var shape = driver.Character.Loop.ShapeFor(4);
            Assert.AreEqual(.00065,shape.MouthDiameterMeters,1e-10);
            Assert.AreEqual(.00075,shape.DepthMeters,1e-10);
            Assert.AreEqual(.75,shape.Hardness,1e-10);
        }

        [TestCase("02",0f)]
        [TestCase("02",1f)]
        [TestCase("03",0f)]
        [TestCase("03",.375f)]
        [TestCase("03",1f)]
        public void ClosedProfilesReproveAccessAndExitFromRest(string name,float scale)
        {
            var initial = Start(name,4);
            var settings = initial.Settings;
            settings.Size = settings.Depth = settings.Hardness = settings.Density = scale;
            Assert.AreEqual(1,driver.Forecast(settings));
            Assert.IsTrue(driver.TryStart(settings,out var result),result.Reason);
            var route = result.Proofs.Single();
            Assert.IsFalse(initial.Probe.Replay(route,out _));
            Assert.IsTrue(driver.Prepared.Probe.Replay(route,out var end));
            Assert.AreEqual(1,end.Score);
            Assert.IsTrue(end.Parts.Single().AccessB);
            Assert.IsFalse(driver.Current.Parts.Single().AccessB);
        }

        [Test]
        public void StressCoversTheFaceAndBothJawStops()
        {
            var p = Start("stress",Enumerable.Range(1001,600).ToArray());
            TestContext.WriteLine(string.Join(" ",p.Sites.GroupBy(s=>s.Zone).Select(g=>$"{g.Key}={g.Count()}")));
            TestContext.WriteLine(string.Join(" ",p.Excluded.GroupBy(s=>s.Reason).Select(g=>$"{g.Key}={g.Count()}")));
            foreach (var item in p.Excluded) TestContext.WriteLine($"candidate {-item.Id}: {item.Reason}");
            CollectionAssert.IsSubsetOf(new[]{"nose","left-cheek","right-cheek","forehead","glabella","chin","jaw"},
                p.Sites.Select(s=>s.Zone).Distinct().ToArray());
            Assert.AreEqual(600,p.Probe.Forward.Score);
            CollectionAssert.AreEquivalent(new[]{"left","right"},p.Proofs.Where(r=>
                p.Sites.Any(s=>s.Id==r.Id && s.Zone=="jaw")).Select(r=>r.Side).Distinct());
            Assert.AreEqual(600,p.Probe.Reverse.Score);
            Assert.AreEqual(0,p.Probe.Forward.RemainingCount);
            Assert.IsTrue(p.Probe.Forward.Parts.All(t=>!t.Linked));
        }
    }
}
#endif
