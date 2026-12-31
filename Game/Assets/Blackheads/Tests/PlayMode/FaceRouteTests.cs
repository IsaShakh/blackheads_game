#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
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
        Shape[] shapes;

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
            shapes = new SkinCatalog(export,source.MeshVersion,rest.sharedMesh).Shapes();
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
            examples = new ExampleLayouts(driver,profile,export,shapes,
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
            if (name=="missing-beta") StringAssert.Contains("Tweezers/1:",result.Reason);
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
            camera.projectionMatrix = view.Projection;
            driver.SetCorrection(view.OffsetPx,view.Gain);
            input.Router.SetMode(GestureMode.Tool);
            input.Router.SelectTool(Enum.GetValues(typeof(ToolKind)).Cast<ToolKind>()
                .Single(t=>ToolDriver.Code(t)==step.Tool));
        }

        [TestCase("03",Owner.Target,0)]
        [TestCase("direct-blade",Owner.Tray,1)]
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
            Assert.AreEqual(name=="03",before.Parts.Single().AccessB);
            var events = driver.Character.Loop.Transitions.Count;
            Assert.IsFalse(examples.Open("missing-beta").Valid);
            Assert.AreSame(before,driver.Current);
            Assert.AreEqual(events,driver.Character.Loop.Transitions.Count);
        }

        [TestCase("08-pair",Owner.Landed)]
        [TestCase("collect",Owner.Tissue)]
        public void AppliedRunUsesTheSameGripAndCarrier(string name,Owner expected)
        {
            var prepared = Start(name,4);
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
        }

        [Test]
        public void FailedBladePassKeepsRequiredTarget()
        {
            var alternate = Start("alternative",4);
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
            Assert.AreEqual(600,p.Probe.Reverse.Score);
            Assert.AreEqual(0,p.Probe.Forward.RemainingCount);
            Assert.IsTrue(p.Probe.Forward.Parts.All(t=>!t.Linked));
        }
    }
}
#endif
