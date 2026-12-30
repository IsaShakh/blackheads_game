#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
    public sealed class ProfileViewTests
    {
        const string Folder = "Assets/Blackheads/Face/Variant02/";
        const string Fingerprint = "33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59";
        const string SupportHash = "2d45965999ce63e567a54cfb1e1c357a8f39a6f4b2887f242d6084fa162e3e53";
        readonly List<Object> temporary = new();
        LoopView loop;
        GestureInput input;
        ToolDriver driver;
        GestureRouter Router => input.Router;
        Vector2 Center => loop.Camera.pixelRect.center;
        double time;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            input = Object.FindFirstObjectByType<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            Physics.SyncTransforms();
            time = Time.realtimeSinceStartupAsDouble + 1;
        }

        [TearDown]
        public void Clear()
        {
            LoopView.EditorLaunchForNextLoad = false;
            foreach (var item in temporary) Object.Destroy(item);
            temporary.Clear();
        }

        [Test]
        public void EmptyAndExtendedProfiles()
        {
            var session = loop.Session;
            int spuriousDetached = 0, completed = 0, sounds = 0;
            session.Completed += _ => completed++;
            session.TransitionRecorded += (e,_,_) => { if (e.Event == EventKind.Detached) spuriousDetached++; };
            session.FeedbackRequested += _ => sounds++;
            Assert.That((session.InitialCount, spuriousDetached), Is.EqualTo((0,0)));
            Assert.IsTrue(session.IsComplete);
            Assert.AreEqual(0,loop.Count);
            Assert.IsNull(loop.Dense);
            Assert.IsNull(loop.Blade);
            Assert.IsEmpty(input.GetComponentsInChildren<TissueInput>());
            Assert.IsEmpty(input.GetComponentsInChildren<SpatulaInput>());
            Assert.AreEqual(1,input.GetComponentsInChildren<VacuumInput>().Length);
            Assert.AreSame(session.Current,driver.Current);
            Assert.AreEqual("a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6",
                loop.Character.Layout.Support.SupportHash);
            var zones = loop.Character.Zones;
            CollectionAssert.AreEqual(new[] { "nose", "left-cheek", "right-cheek", "forehead", "glabella", "chin", "jaw" },
                zones.Select(z => z.Id));
            CollectionAssert.AreEqual(new[] {
                1,2,3,4,5,12,13,14,21,23, 6,7,8,9,10,11,22, 15,16,17,18,19,20,24,
                25,26,27,28,29,30,31, 32,33,34,35,36,37,38,39,40,41, 42,43,44,45,46,47,48,49,50,51,
                52,53,54,55,56,57,58,59,60,61
            },zones.SelectMany(z => z.ControlPoints).Select(p => p.Id));
            Assert.AreEqual(61,zones.Sum(z => z.ControlPoints.Count));
            // The synthetic extension below starts from the original three planes.
            // Keep its exact checks independent of the current production stage.
            Assert.IsTrue(loop.TryOpenTools(OriginalTools()),loop.ProfileError);
            session = loop.Session;
            session.Completed += _ => completed++;
            session.TransitionRecorded += (e,_,_) => { if (e.Event == EventKind.Detached) spuriousDetached++; };
            session.FeedbackRequested += _ => sounds++;
            Assert.AreEqual(SupportHash,loop.Character.Layout.Support.SupportHash);
            Assert.AreEqual(3,loop.Character.Zones.Count);
            Assert.AreEqual(24,loop.Character.Zones.Sum(z => z.ControlPoints.Count));
            var mesh = loop.Rest.sharedMesh;
            Assert.AreEqual(106137,mesh.vertexCount);
            Assert.AreEqual(208652,mesh.GetIndexCount(0)/3);
            Assert.AreEqual(Fingerprint,new NoseLayout.Surface(mesh).Fingerprint());
            Assert.AreNotSame(mesh,loop.Display);
            Assert.IsTrue(loop.Rest.enabled && !loop.Rest.convex);
            Assert.AreEqual(13407301,Asset<TextAsset>("Support.bytes").bytes.Length);
            Assert.AreEqual(2,System.BitConverter.ToInt32(Asset<TextAsset>("Support.bytes").bytes,0));
            Assert.AreEqual(22,Asset<CharacterProfile>("Character.asset").CreateSession(loop.Rest,new GestureRouter()).Loop.InitialCount);

            Pinch(2);
            float width = loop.Width;
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Settle();
            var view = driver.View;
            for (int i = 0; i < 2; i++)
            {
                loop.enabled = false;
                Assert.IsNull(driver.Current);
                loop.enabled = true;
                loop.Connect();
                Assert.AreEqual(view,driver.View);
                Assert.AreEqual(width,loop.Width);
                Assert.AreSame(session,loop.Session);
                Assert.AreSame(session.Current,loop.Presentation.Current);
                Assert.AreEqual(1,input.GetComponentsInChildren<VacuumInput>().Length);
            }
            Assert.That(session.Journal.Select(e => e.Kind),Is.EqualTo(new[]{SessionEventKind.Started}));
            Assert.That((spuriousDetached,completed,sounds,session.Score),Is.EqualTo((0,0,0,0)));

            Assert.IsTrue(loop.TryOpenTools(ExtendedProfile()),loop.ProfileError);
            Assert.AreEqual(4,loop.Character.Zones.Count);
            Assert.AreNotEqual(session.Current.Run,driver.Current.Run);
            Assert.AreSame(driver.Current,loop.Presentation.Current);
            Assert.IsTrue(loop.SelectZone("extra"));
            Settle();
            Assert.AreEqual("extra",loop.Character.ActiveZoneId);
            Assert.That(Vector3.Distance(FocusPoint(),loop.Control(101).Position),Is.LessThan(.00003f));
            Assert.AreSame(mesh,loop.Rest.sharedMesh);
            Assert.IsFalse(loop.SelectZone("missing"));
        }

        static T Asset<T>(string file) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Folder+file);
        T Keep<T>(T value) where T : Object { temporary.Add(value); return value; }

        CharacterProfile OriginalTools()
        {
            var profile = Keep(Object.Instantiate(Asset<CharacterProfile>("Character.asset")));
            using var data = new SerializedObject(profile);
            data.FindProperty("mode").intValue = (int)CharacterProfile.ProfileMode.ToolsV2;
            data.FindProperty("support").objectReferenceValue = Asset<TextAsset>("Support.bytes");
            data.FindProperty("eligibility").objectReferenceValue = Asset<TextAsset>("Eligibility.bytes");
            data.FindProperty("bindings").objectReferenceValue = Asset<TextAsset>("Bindings.json");
            data.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        CharacterProfile ExtendedProfile()
        {
            // A fourth camera anchor on the bridge. Synthetic one-texel planes are only for this fixture.
            var profile = OriginalTools();
            var data = new SerializedObject(profile);
            var zones = loop.Character.Zones;
            var ids = zones.Select(z => z.Id).Append("extra").ToArray();
            var masks = data.FindProperty("masks");
            masks.arraySize = 4;
            masks.GetArrayElementAtIndex(3).objectReferenceValue = zones[0].Mask;
            var c = loop.Character;
            var header = new SurfaceHeader(c.MeshVersion,c.MasksVersion,c.ControlPointsVersion,
                Fingerprint,"",ids,new[]{0,1,2,3});
            var gates = Asset<TextAsset>("Eligibility.bytes").bytes;
            var anchor = loop.Control(1);
            gates[anchor.Triangle] = 4;
            var twins = new int[gates.Length/2*3];
            System.Array.Fill(twins,-1);
            var white = new CoveragePlane(1,1,new byte[]{1});
            var black = new CoveragePlane(1,1,new byte[]{0});
            var package = SurfacePackage.Encode(header,gates,twins,white,white,white,white,white,black);
            var json = Asset<TextAsset>("Bindings.json").text;
            var marker = JsonUtility.ToJson(new NoseLayout.Binding { id=101, triangle=anchor.Triangle, weights=anchor.Weights });
            json = json.Insert(json.LastIndexOf(']'),
                ",{\"id\":\"extra\",\"maskIndex\":3,\"controlPoints\":[" + marker + "],\"targets\":[]}");
            data.FindProperty("support").objectReferenceValue = Keep(new TextAsset(package));
            data.FindProperty("eligibility").objectReferenceValue = Keep(new TextAsset(gates));
            data.FindProperty("bindings").objectReferenceValue = Keep(new TextAsset(json));
            data.ApplyModifiedPropertiesWithoutUndo();
            return profile;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InvalidProfileLeavesTheLiveRunAndInputIntact(bool stale)
        {
            var profile = Keep(Object.Instantiate(Asset<CharacterProfile>("ToolsProfile.asset")));
            var data = new SerializedObject(profile);
            if (stale)
                data.FindProperty("bindings").objectReferenceValue = Keep(new TextAsset(
                    Asset<TextAsset>("Tools/Bindings.json").text.Replace(Fingerprint,new string('0',64))));
            else
            {
                var bytes = Asset<TextAsset>("Tools/Support.bytes").bytes;
                bytes[700] ^= 1;
                data.FindProperty("support").objectReferenceValue = Keep(new TextAsset(bytes));
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            var session = loop.Session;
            var display = loop.Display;
            Assert.NotNull(driver.Current);
            var view = driver.View;
            Assert.IsFalse(loop.TryOpenTools(profile));
            StringAssert.Contains(stale ? "fingerprint" : "support-hash",loop.ProfileError);
            StringAssert.Contains("ID 0",loop.ProfileError);
            Assert.IsTrue(input.GetComponentsInChildren<Text>().Any(t => t.text.Contains(loop.ProfileError)));
            Assert.AreSame(session,loop.Session);
            Assert.AreSame(display,loop.Display);
            Assert.AreSame(session.Current,driver.Current);
            Assert.AreEqual(view,driver.View);
            Pinch(2);
            Assert.That(loop.Width,Is.LessThan(.016f));
            var width = loop.Width;
            loop.RestartSession();
            Assert.AreNotSame(session,loop.Session);
            Assert.AreEqual(width,loop.Width);
            Assert.IsTrue(string.IsNullOrEmpty(loop.ProfileError));
        }

        [Test]
        public void OrbitPinchFocusAndReturnKeepTheRestSurface()
        {
            var tip = loop.Control(2).Position;
            Assert.That(Vector3.Distance(FocusPoint(),tip),Is.LessThan(.00003f));
            var before = loop.Camera.transform.rotation;
            Drag(new Vector2(.31f,.08f));
            Settle();
            Assert.Greater(Quaternion.Angle(before,loop.Camera.transform.rotation),5);
            Assert.That(Vector3.Distance(FocusPoint(),tip),Is.LessThan(.00003f));
            Pinch(8);
            Assert.That(loop.Width,Is.EqualTo(LoopView.CloseWidth).Within(.00001f));
            var pixel = Center + Vector2.right * loop.Camera.pixelWidth * .19f;
            var local = Hit(pixel).point;
            for (int i = 0; i < 2; i++)
            {
                Send(1,Phase.Began,pixel);
                Send(1,Phase.Ended,pixel);
            }
            Settle();
            Assert.Greater(Vector3.Distance(tip,local),.001f);
            Assert.Less(Vector3.Distance(local,FocusPoint()),.00003f);
            Pinch(.08f);
            Assert.Greater(loop.Width,.012f);
            var wide = loop.Width;
            Pinch(.08f);
            Assert.That(loop.Width,Is.EqualTo(wide).Within(.00001f));
            foreach (var id in new[]{"left-cheek","right-cheek","nose"})
            {
                Assert.IsTrue(loop.SelectZone(id));
                Settle();
                Assert.AreEqual(id,loop.Character.ActiveZoneId);
                if (id != "nose") Assert.Greater(FocusPoint().x * (id == "left-cheek" ? 1 : -1),.020f);
                Drag(new Vector2(4,4));
                Settle();
                var hit = Hit(Center);
                Assert.That(Vector3.Dot(hit.normal,-loop.Camera.transform.forward),Is.GreaterThan(.55f));
            }
        }

        [Test]
        public void ContactFreezesViewAndCrossesOwnersUntilExplicitSelection()
        {
            Assert.NotNull(driver.Current);
            loop.Navigate(loop.Control(21).Position,.023f,true);
            var gates = Asset<TextAsset>("Eligibility.bytes").bytes;
            var start = loop.Control(21);
            var end = loop.Control(22);
            Assert.AreNotEqual(gates[start.Triangle],gates[end.Triangle]);
            var rest = loop.Rest.sharedMesh;
            Drag(new Vector2(.1f,0)); // still settling at the moment of capture
            Router.SetMode(GestureMode.Tool);
            loop.SetCorrection(new Vector2(2,1),1.1f);
            var frozen = driver.View;
            Vector2 a = loop.Camera.WorldToScreenPoint(start.Position);
            Vector2 b = loop.Camera.WorldToScreenPoint(end.Position);
            Vector2 origin = a - frozen.OffsetPx;
            int published = 0;
            driver.Posed += _ => published++;
            Send(1,Phase.Began,origin);
            driver.AdvanceTo(time);
            Assert.IsTrue(driver.LastPose?.Valid, "Start of pass");
            Assert.AreEqual(1,published);
            Assert.AreEqual(driver.LastPose,loop.Presentation.LastPose);
            Assert.AreEqual(frozen,loop.Presentation.View);
            for (int i=1;i<=8;i++)
            {
                var pixel = origin+(b-a)*i/(8*frozen.Gain);
                int previous = published;
                Send(1,Phase.Moved,pixel);
                driver.AdvanceTo(time);
                loop.Tick(1f/30);
                Assert.AreEqual(frozen,driver.View);
                Assert.AreEqual("nose",loop.Character.ActiveZoneId);
                Assert.AreSame(rest,loop.Rest.sharedMesh);
                // K6 can reject the rim at the mask seam. A continuing gesture still publishes
                // the next sample and reacquires support on the other side without another Began.
                Assert.Greater(published,previous,"Pass step "+i);
                Assert.That(driver.LastPose.Value.At,Is.EqualTo(time).Within(1e-8));
                Assert.AreEqual(driver.LastPose,loop.Presentation.LastPose);
                Assert.AreEqual(driver.LastPose.Value.Valid,loop.LoopVisible);
                if (!driver.LastPose.Value.Valid) continue;
                var actual = (Vector2)loop.Camera.WorldToScreenPoint(driver.LastPose.Value.Center);
                Assert.Less(Vector2.Distance(actual,frozen.WorkingPoint(origin,pixel)),.2f);
            }
            Assert.IsTrue(driver.LastPose?.Valid,"Supported again over the cheek");
            Assert.Less(Vector3.Distance(driver.LastPose.Value.Center,end.Position),.00003f);
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            driver.AdvanceTo(time+=.1);
            loop.Tick(1f/30);
            Assert.IsFalse(driver.LastPose?.Valid);
            Assert.IsFalse(loop.LoopVisible);
            Assert.AreEqual(0,loop.Session.Score);
            Assert.IsEmpty(loop.Session.Transitions);
        }

        [Test]
        public void PortraitTransitionsKeepTheProjectedScaleAndFocus()
        {
            var camera = loop.Camera;
            camera.aspect = 9f/16;
            Pinch(.2f);
            float width = loop.Width;
            foreach (var id in new[]{"left-cheek","right-cheek","nose"})
            {
                Assert.IsTrue(loop.SelectZone(id));
                for (int i=0;i<60;i++)
                {
                    loop.Tick(1f/30);
                    var p = Hit(Center).point;
                    float mm = Vector3.Distance(camera.WorldToScreenPoint(p),
                        camera.WorldToScreenPoint(p+.001f*camera.transform.right));
                    Assert.That(mm,Is.EqualTo(.001f*camera.pixelWidth/width).Within(.2f),id+" frame "+i);
                }
            }
            Assert.That(Vector3.Distance(FocusPoint(),loop.Control(2).Position),Is.LessThan(.00003f));
        }

        [Test]
        public void ToolSwitchMidTransitionKeepsAVisibleOrbitPivot()
        {
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            for (int i=0;i<9;i++) loop.Tick(1f/30);
            Router.SetMode(GestureMode.Tool);
            var view = driver.View;
            var center = FocusPoint();
            Settle();
            Assert.AreEqual(view,driver.View);
            Router.SetMode(GestureMode.Camera);
            var rotation = loop.Camera.transform.rotation;
            Drag(new Vector2(.16f,0));
            Settle();
            Assert.Greater(Quaternion.Angle(rotation,loop.Camera.transform.rotation),1);
            Assert.Less(Vector3.Distance(center,FocusPoint()),.00004f);
        }

        [UnityTest]
        public IEnumerator DriverInterruptionClearsTheHeldPoseAndRestoresWithoutReplay()
        {
            var session = loop.Session;
            Router.SetMode(GestureMode.Tool);
            loop.SetCorrection(Vector2.zero,1);
            Send(1,Phase.Began,Center);
            driver.AdvanceTo(time+=.1);
            loop.Tick(1f/30);
            Assert.IsTrue(loop.LoopVisible);
            Assert.IsFalse(loop.TryOpenTools(Asset<CharacterProfile>("Character.asset")));
            Assert.IsTrue(loop.LoopVisible);
            Assert.AreSame(session,loop.Session);
            driver.enabled = false;
            loop.Tick(1f/30);
            Assert.IsFalse(loop.LoopVisible);
            Assert.IsNull(loop.Presentation.LastPose);
            driver.enabled = true;
            loop.Tick(1f/30);
            Assert.AreSame(session.Current,loop.Presentation.Current);
            Assert.IsNull(driver.LastPose);
            Send(1,Phase.Ended,Center);
            Send(2,Phase.Began,Center);
            driver.AdvanceTo(time+=.1);
            loop.Tick(1f/30);
            Assert.IsTrue(loop.LoopVisible);
            Assert.AreEqual(0,session.Score);
            Assert.IsEmpty(session.Transitions);
            // Unload while the second finger is still down. The camera can go before Tools.
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            Assert.IsTrue(loop == null && driver == null);
            var replacement = Object.FindFirstObjectByType<LoopView>();
            Assert.AreNotSame(session,replacement.Session);
            Assert.AreEqual(0,replacement.Session.InitialCount);
            Assert.IsFalse(replacement.LoopVisible);
        }

        [Test]
        public void RestartWhileHeldAcceptsTheFirstNewFingerOnTheNewClock()
        {
            Router.SetMode(GestureMode.Tool);
            loop.SetCorrection(Vector2.zero,1);
            Router.Handle(1,Phase.Began,Center,10);
            driver.AdvanceTo(10);
            Assert.IsTrue(driver.LastPose?.Valid);
            var run = driver.Current.Run;
            loop.RestartSession();
            Assert.AreNotEqual(run,driver.Current.Run);
            Router.Handle(1,Phase.Ended,Center,.1);
            Router.Handle(2,Phase.Began,Center,.2);
            driver.AdvanceTo(.2);
            Assert.IsTrue(driver.LastPose?.Valid);
            Assert.AreEqual(driver.Current.Run,loop.Presentation.LastPose.Value.Run);
            Router.Handle(2,Phase.Ended,Center,.3);
            driver.AdvanceTo(.3);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReconnectFromPoseWaitsForTheDriverToFinishPublishing(bool restart)
        {
            var session = loop.Session;
            Router.SetMode(GestureMode.Tool);
            loop.SetCorrection(Vector2.zero,1);
            int requests = 0;
            driver.Posed += OnPose;
            void OnPose(ToolPose pose)
            {
                driver.Posed -= OnPose;
                requests++;
                if (restart) loop.RestartSession();
                else { loop.enabled = false; loop.enabled = true; }
            }
            Send(1,Phase.Began,Center);
            driver.AdvanceTo(time);
            loop.Tick(1f/30);
            Assert.AreEqual(1,requests);
            Assert.AreEqual(restart,loop.Session != session);
            Assert.AreSame(loop.Session.Current,driver.Current);
            Assert.AreSame(driver.Current,loop.Presentation.Current);
            Assert.IsFalse(loop.LoopVisible);
            Assert.IsNull(loop.Presentation.LastPose);
            Assert.AreEqual(1,input.GetComponentsInChildren<VacuumInput>().Length);
            Send(1,Phase.Ended,Center);
            Send(2,Phase.Began,Center);
            driver.AdvanceTo(time);
            loop.Tick(1f/30);
            Assert.IsTrue(loop.LoopVisible);
            Assert.AreEqual(driver.Current.Run,loop.Presentation.LastPose.Value.Run);
            Send(2,Phase.Ended,Center);
            driver.AdvanceTo(time);
        }

        [Test]
        public void JawStopsFollowBothIslandsInBothDirections()
        {
            var zones = input.GetComponentInChildren<LoopDiagnostics>().transform.parent.Find("Face Zones");
            Assert.IsTrue(loop.SelectZone("chin"));
            void Step(string button,int point)
            {
                zones.Find(button).GetComponent<Button>().onClick.Invoke();
                for (int i=0;i<60;i++) loop.Tick(1f/30);
                Assert.AreEqual("jaw",loop.Character.ActiveZoneId);
                var p = loop.transform.TransformPoint(loop.Control(point).Position);
                var uv = loop.Camera.WorldToViewportPoint(p);
                Assert.That(uv.x,Is.EqualTo(.5f).Within(.01f));
                Assert.That(uv.y,Is.EqualTo(.5f).Within(.01f));
            }
            Step("Next Zone",52);
            Step("Next Zone",57);
            Step("Previous Zone",52);
        }

        [Test]
        public void DiagnosticsRemainReadableAndZoneButtonsReturnAfterClosing()
        {
            var diagnostics = input.GetComponentInChildren<LoopDiagnostics>();
            var zones = diagnostics.transform.parent.Find("Face Zones").gameObject;
            var panel = diagnostics.transform.Find("Diagnostics Panel").gameObject;
            Assert.IsTrue(zones.activeInHierarchy);
            diagnostics.SendMessage("Toggle");
            loop.Tick(1f/30);
            Assert.IsTrue(panel.activeInHierarchy);
            Assert.IsFalse(zones.activeInHierarchy,"Zone controls obscure mode and FPS");
            diagnostics.SendMessage("Toggle");
            loop.Tick(1f/30);
            Assert.IsTrue(zones.activeInHierarchy);
            zones.transform.Find("Next Zone").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual("left-cheek",loop.Character.ActiveZoneId);
            zones.transform.Find("Previous Zone").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual("nose",loop.Character.ActiveZoneId);
        }

        void Send(int id,Phase phase,Vector2 pixel) => Router.Handle(id,phase,pixel,time+=.03);
        void Drag(Vector2 delta)
        {
            Send(1,Phase.Began,Center);
            Send(1,Phase.Moved,Center+delta*loop.Camera.pixelWidth);
            Send(1,Phase.Ended,Center+delta*loop.Camera.pixelWidth);
        }

        void Pinch(float ratio)
        {
            Vector2 d = Vector2.right * loop.Camera.pixelWidth * .05f;
            Send(1,Phase.Began,Center);
            Send(2,Phase.Began,Center+d);
            Send(2,Phase.Moved,Center+d*ratio);
            Send(2,Phase.Ended,Center+d*ratio);
            Send(1,Phase.Ended,Center);
            Settle();
        }

        RaycastHit Hit(Vector2 px)
        {
            Assert.IsTrue(loop.Rest.Raycast(loop.Camera.ScreenPointToRay(px),out var hit,.32f));
            return hit;
        }

        Vector3 FocusPoint() => loop.transform.InverseTransformPoint(Hit(Center).point);

        void Settle()
        {
            for (int i=0;i<100;i++)
            {
                var previous = loop.Camera.transform.rotation;
                loop.Tick(1f/60);
                Assert.That(Quaternion.Angle(previous,loop.Camera.transform.rotation),Is.LessThan(6f));
                Assert.Greater(Hit(Center).distance,.06f);
            }
        }
    }
}
#endif
