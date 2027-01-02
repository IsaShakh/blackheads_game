#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Blackheads.Face;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;
using System.Linq;
using Object = UnityEngine.Object;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Blackheads.Tests
{
    // All PlayMode fixtures that load Tools must be independent of the player's preferences.
    [SetUpFixture]
    public sealed class PlayModePreferences
    {
        [OneTimeSetUp]
        public void SetUp()
        {
            SessionSettingsView.EditorStorageDirectory =
                Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            var folder = SessionSettingsView.EditorStorageDirectory;
            SessionSettingsView.EditorStorageDirectory = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    public sealed class SessionSettingsTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        string folder;
        string FileName => Path.Combine(folder, "skin-settings.json");
        SessionSettingsView View => input.GetComponent<SessionSettingsView>();
        Slider Slider(string name) => input.GetComponentsInChildren<Slider>().Single(s => s.name == name);
        static SkinSettings Full
        {
            get
            {
                var s = SkinSettings.Default;
                s.Density = 1;
                return s;
            }
        }

        [SetUp]
        public void SetUpTools()
        {
            folder = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            CreateTools();
        }

        void CreateTools()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            View.StorageDirectory = folder;
        }

        [TearDown]
        public void TearDownTools()
        {
            if (input) Object.DestroyImmediate(input.gameObject);
            Directory.Delete(folder, true);
        }

        void Bind(params Placement[] sites)
        {
            var result = Start(sites);
            Assert.That(result.Valid, Is.True, result.Reason);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
        }

        Button Control(string name)
        {
            var control = input.GetComponentsInChildren<Button>().SingleOrDefault(b => b.name == name);
            Assert.That(control, Is.Not.Null, name);
            return control;
        }

        [Test]
        public void SettingsStayOutsideActiveRun()
        {
            Bind(Target(Plug, Step(ToolCode.Loop)));
            var loop = live.Loop;
            loop.Timeline.Push(0, new Drive(driver.Current.Parts[0].Key, ToolCode.Loop, 1));
            driver.AdvanceTo(.48);
            var before = driver.Current;
            Assert.That(before.Parts[0].Path, Is.EqualTo(.5).Within(1e-6));
            Control("Session Settings").onClick.Invoke();
            var density = input.GetComponentsInChildren<Slider>().Single();
            Assert.That(density.wholeNumbers, Is.False);
            density.value = .375f;
            Control("Advanced").onClick.Invoke();
            Assert.That(input.GetComponentsInChildren<Slider>(), Has.Length.EqualTo(7));
            Control("Back").onClick.Invoke();
            Assert.That(driver.Current, Is.SameAs(before));
        }

        [Test]
        public void NewRunRequiresAllRoutes()
        {
            Bind(Target(Plug, Step(ToolCode.Loop)));
            var before = driver.Current;
            blocked = (_, _) => true;
            Control("Session Settings").onClick.Invoke();
            input.GetComponentsInChildren<Slider>().Single().value = 1;
            Control("Start Session").onClick.Invoke();
            Assert.That(driver.Current, Is.SameAs(before));
            blocked = null;
            Control("Start Session").onClick.Invoke();
            Assert.That(driver.Current.Run, Is.Not.EqualTo(before.Run));
            Assert.That(driver.Current.RemainingCount, Is.EqualTo(1));
        }

        [Test]
        public void FeedbackSwitchesActImmediately()
        {
            Bind();
            var before = driver.Current;
            Control("Session Settings").onClick.Invoke();
            Control("Sound").onClick.Invoke();
            Assert.That((live.Loop.SoundEnabled,live.Loop.HapticsEnabled), Is.EqualTo((false,true)));
            Control("Haptics").onClick.Invoke();
            Assert.That((live.Loop.SoundEnabled,live.Loop.HapticsEnabled), Is.EqualTo((false,false)));
            Assert.That(driver.Current, Is.SameAs(before));
        }

        [Test]
        public void RebindingSessionRetainsIndependentFeedbackChoice()
        {
            Bind();
            Control("Session Settings").onClick.Invoke();
            Control("Sound").onClick.Invoke();
            Control("Back").onClick.Invoke();
            driver.Unbind();
            Bind();
            Assert.That((live.Loop.SoundEnabled,live.Loop.HapticsEnabled), Is.EqualTo((false,true)));
        }

        [Test]
        public void RestartRestoresChoicesAndIndependentSwitchesButNotRun()
        {
            Bind();
            var before = driver.Current;
            Control("Session Settings").onClick.Invoke();
            Slider("Density").value = .375f;
            Control("Advanced").onClick.Invoke();
            Slider("Size").value = .125f;
            Slider("Depth").value = .25f;
            Slider("Hardness").value = .75f;
            Slider("Elasticity").value = .625f;
            Slider("Oil").value = .875f;
            Slider("Tone").value = 1;
            Control("Sound").onClick.Invoke();
            Control("Back").onClick.Invoke();
            Assert.That(driver.Current, Is.SameAs(before));
            Assert.That(File.Exists(FileName), Is.True);
            Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1));
            Object.DestroyImmediate(input.gameObject);
            CreateTools();
            Bind();
            Assert.That(driver.Current.Run, Is.Not.EqualTo(before.Run));
            Assert.That((live.Loop.SoundEnabled,live.Loop.HapticsEnabled), Is.EqualTo((false,true)));
            Control("Session Settings").onClick.Invoke();
            Control("Advanced").onClick.Invoke();
            Assert.That(View.Draft, Is.EqualTo(new SkinSettings {
                Version = 1, Density = .375f, Size = .125f, Depth = .25f, Hardness = .75f,
                Elasticity = .625f, Oil = .875f, Tone = 1
            }));
            Assert.That(Slider("Oil").value, Is.EqualTo(.875f));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("{")]
        [TestCase("{\"Version\":1,\"Size\":0.1}")]
        [TestCase("{\"Version\":99,\"Size\":0.1,\"Tone\":1,\"Hardness\":1,\"Oil\":1,\"Elasticity\":1,\"Depth\":1,\"Density\":1}")]
        [TestCase("{\"Version\":1,\"Size\":NaN,\"Tone\":1,\"Hardness\":1,\"Oil\":1,\"Elasticity\":1,\"Depth\":1,\"Density\":1}")]
        [TestCase("{\"Version\":1,\"Size\":1e999,\"Tone\":1,\"Hardness\":1,\"Oil\":1,\"Elasticity\":1,\"Depth\":1,\"Density\":1}")]
        public void BrokenOrMissingFileDoesNotPreventStart(string text)
        {
            if (text != null) File.WriteAllText(FileName, text);
            Bind();
            Assert.That(View.Draft, Is.EqualTo(SkinSettings.Default));
            Assert.That(driver.TryStart(View.Draft, out var result), Is.True, result.Reason);
        }

        [Test]
        public void CompatibleFileIgnoresAdditionalFieldsAndUnfinishedWrite()
        {
            var settings = Full;
            settings.Size = .77f;
            string json = JsonUtility.ToJson(settings).TrimEnd('}') + ",\"Extra\":123}";
            File.WriteAllText(FileName, json);
            File.WriteAllText(FileName + ".tmp", "{");
            Bind();
            Assert.That(View.Draft, Is.EqualTo(settings));
            settings.Size = .12f;
            Assert.That(driver.TryStart(settings, out _), Is.True);
            Object.DestroyImmediate(input.gameObject);
            CreateTools();
            Bind();
            Assert.That(View.Draft.Size, Is.EqualTo(.12f).Within(1e-6));
        }

        [Test]
        public void FailedWritePreservesLastGoodFileAndAllowsPlay()
        {
            File.WriteAllText(FileName, JsonUtility.ToJson(Full));
            Directory.CreateDirectory(FileName + ".tmp");
            Bind();
            Assert.That(driver.TryStart(SkinSettings.Default, out _), Is.True);
            Assert.That(JsonUtility.FromJson<SkinSettings>(File.ReadAllText(FileName)), Is.EqualTo(Full));
            Assert.That(View.Saved, Is.False);
        }

        [TestCase("Back")]
        [TestCase("Start Session")]
        public void FailedSaveIsVisibleOutsideMenuUntilRetry(string exit)
        {
            Directory.CreateDirectory(FileName + ".tmp");
            Bind();
            var before = driver.Current.Run;
            var button = Control("Session Settings");
            button.onClick.Invoke();
            Slider("Density").value = .375f;
            Control(exit).onClick.Invoke();
            Assert.That(driver.Current.Run != before, Is.EqualTo(exit == "Start Session"));
            var label = button.GetComponentInChildren<Text>();
            Assert.That(label.isActiveAndEnabled, Is.True);
            Assert.That(label.text, Does.Contain("Не сохранено"));
            Directory.Delete(FileName + ".tmp");
            button.onClick.Invoke();
            Control("Back").onClick.Invoke();
            Assert.That(label.text, Is.EqualTo("Настройки"));
            Assert.That(JsonUtility.FromJson<SkinSettings>(File.ReadAllText(FileName)).Density, Is.EqualTo(.375f));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(-.01f)]
        [TestCase(1.01f)]
        public void InvalidSettingDoesNotPublishOrReplace(float bad)
        {
            Bind(Target(Plug, Step(ToolCode.Loop)));
            var before = driver.Current;
            driver.SettingsApplied += _ => Assert.Fail("Unexpected publication");
            var s = Full;
            s.Oil = bad;
            Assert.That(driver.TryStart(s, out var result), Is.False);
            Assert.That(result.Valid, Is.False);
            Assert.That(driver.Current, Is.SameAs(before));
            Assert.That(File.Exists(FileName), Is.False);
        }

        [Test]
        public void FailedStartRetainsAccessProgressAndCargo()
        {
            var dome = new Placement(5, "nose", Other, 2, .0005f, version, Closed,
                new Route(5, Step(ToolCode.VidalNeedle, at:Other), Step(ToolCode.Loop, at:Other)));
            Bind(Target(Plug, Step(ToolCode.Spatula)), dome);
            var timeline = live.Loop.Timeline;
            var key = driver.Current.Parts[0].Key;
            var closed = driver.Current.Parts[1].Key;
            var tray = new Mount(key, 0, default, System.Numerics.Quaternion.Identity);
            timeline.Push(0, new Drive(key, ToolCode.Spatula, action:ActionKind.Cross, centerCrossed:true), tray);
            timeline.Push(.01, new Drive(closed, ToolCode.VidalNeedle, action:ActionKind.Confirm));
            timeline.Push(.02, new Drive(closed, ToolCode.Loop, 1));
            timeline.Push(.45, new Drive(closed, ToolCode.Loop, action:ActionKind.Release));
            driver.AdvanceTo(.5);
            var before = driver.Current;
            Assert.That(before.Parts[1].AccessB, Is.True);
            Assert.That(before.Parts[1].Path, Is.InRange(.01, .99));
            Assert.That((before.Score,before.Mounts.Count), Is.EqualTo((1,1)));
            Control("Session Settings").onClick.Invoke();
            Control("Back").onClick.Invoke();
            Assert.That(driver.Current, Is.SameAs(before));
            var changed = Full;
            changed.Hardness = 1;
            driver.SettingsApplied += _ => Assert.Fail("Blade-only route should fail");
            Assert.That(driver.TryStart(changed, out var result), Is.False);
            Assert.That(result.Id, Is.EqualTo(4));
            Assert.That(driver.Current, Is.SameAs(before));
            Assert.That(driver.Character, Is.SameAs(live));
        }

        [TestCase(1f, .5f, .5f, false)]
        [TestCase(.5f, 1f, .5f, false)]
        [TestCase(.5f, .5f, 1f, false)]
        [TestCase(.5f, .5f, .5f, true)]
        [TestCase(0f, 0f, 0f, true)]
        [TestCase(1f, 1f, 1f, false)]
        public void RebuildsBladeEligibilityBeforeChoosingRoute(float size, float depth, float hardness, bool eligible)
        {
            var site = new Placement(4,"nose",Tip,1,.0005f,version,Plug,
                new Route(4,Step(ToolCode.Spatula)), new Route(4,Step(ToolCode.Loop)));
            Bind(site);
            var s = Full;
            (s.Size,s.Depth,s.Hardness) = (size,depth,hardness);
            int delivered = 0;
            long old = driver.Current.Run;
            driver.SettingsApplied += applied =>
            {
                ++delivered;
                Assert.That(applied, Is.EqualTo(s));
                Assert.That(driver.Current.Run, Is.Not.EqualTo(old));
                Assert.That(driver.Character.Loop.ShapeFor(4).CanScrapeFromRest, Is.EqualTo(eligible));
            };
            Assert.That(driver.TryStart(s, out var result), Is.True, result.Reason);
            Assert.That(result.Proofs.Single().Steps[0].Tool, Is.EqualTo(eligible ? ToolCode.Spatula : ToolCode.Loop));
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(live.Loop.ShapeFor(4).CanScrapeFromRest, Is.True);
        }

        Placement Second(float distanceMm)
        {
            var anchor = new Anchor(0, Tip.Weights + new Vector3(-1,0,1) * (distanceMm/40));
            return new Placement(7, "nose", anchor, 7, .0005f, version, Plug,
                new Route(7, Step(ToolCode.Loop, at:anchor)));
        }

        [Test]
        public void MandatoryPlugsThatNoLongerFitCannotBeOfferedAsPlayable()
        {
            Placement Dome(int id, Anchor a) => new(id,"nose",a,id,.0005f,version,Closed,
                new Route(id,Step(ToolCode.VidalNeedle,at:a), Step(ToolCode.Fingers,at:a)));
            Bind(Dome(4, Tip), Dome(7, Second(1.31f).Anchor));
            var before = driver.Current;
            var settings = Full;
            Assert.That(driver.Forecast(settings), Is.EqualTo(2));
            settings.Size = 1;
            Assert.That(driver.Forecast(settings), Is.LessThan(0));
            Control("Session Settings").onClick.Invoke();
            Control("Advanced").onClick.Invoke();
            Slider("Size").value = 1;
            Assert.That(Control("Start Session").IsInteractable(), Is.False);
            Assert.That(driver.TryStart(settings, out var error), Is.False);
            Assert.That(error.Reason, Is.EqualTo("clearance"));
            Assert.That(driver.Current, Is.SameAs(before));
        }

        [Test]
        public void AppliedSettingsBelongToTheirRun()
        {
            Bind();
            Assert.That(driver.TryStart(Full, out _), Is.True);
            Assert.That(driver.AppliedSettings, Is.EqualTo(Full));
            var accepted = driver.Character;
            driver.Unbind();
            driver.Bind(input, accepted, surface, camera, accepted.Layout.Support);
            Assert.That(driver.AppliedSettings, Is.EqualTo(Full));
            driver.Unbind();
            Bind();
            Assert.That(driver.AppliedSettings, Is.EqualTo(SkinSettings.Default));
            Assert.That(View.Draft, Is.EqualTo(Full));
        }

        [Test]
        public void CountsAreBoundedByCapacityAndRestartUsesOriginalShapes()
        {
            Bind(Target(Plug, Step(ToolCode.Loop)), Second(1.31f));
            var s = Full;
            foreach (var choice in new[] { (0f, .5f, 0), (.5f, .5f, 1), (1f, .5f, 2), (1f, 1f, 1), (1f, .5f, 2) })
            {
                (s.Density,s.Size) = (choice.Item1,choice.Item2);
                var before = driver.Current;
                Assert.That(driver.Forecast(s), Is.EqualTo(choice.Item3));
                Assert.That(driver.Current, Is.SameAs(before));
                Assert.That(driver.TryStart(s, out var result), Is.True, result.Reason);
                Assert.That(driver.Current.RemainingCount, Is.EqualTo(choice.Item3));
                Assert.That(driver.Character.Loop.LayoutSeed, Is.EqualTo(42));
                foreach (var part in driver.Current.Parts)
                    Assert.That(driver.Character.Loop.ShapeFor(part.Key.Id).CanScrapeFromRest, Is.EqualTo(s.Size <= .5f));
            }
        }

        [TestCase("Tone")]
        [TestCase("Oil")]
        [TestCase("Elasticity")]
        public void CosmeticChangesKeepAnchorsAndAllTools(string cosmetic)
        {
            Bind(Target(Plug, Step(ToolCode.Loop)), Second(4));
            var s = driver.AppliedSettings;
            Assert.That(driver.Forecast(s), Is.EqualTo(live.Layout.Count));
            Assert.That(View.Draft, Is.EqualTo(s));
            if (cosmetic=="Tone") s.Tone = 1;
            if (cosmetic=="Oil") s.Oil = 0;
            if (cosmetic=="Elasticity") s.Elasticity = .65f;
            Assert.That(driver.TryStart(s, out var result), Is.True, result.Reason);
            Assert.That(driver.Character.Layout.Count, Is.EqualTo(live.Layout.Count));
            for (int i=0; i<live.Layout.Count; i++)
            {
                var p = live.Layout[i];
                var other = driver.Character.Layout[i];
                Assert.That((p.Id,p.Position,p.Normal), Is.EqualTo((other.Id,other.Position,other.Normal)));
            }
            foreach (ToolKind tool in Enum.GetValues(typeof(ToolKind)))
                Assert.That(Control(tool + " Tool").IsInteractable(), Is.True);
        }

        [Test]
        public void FirstMenuUsesTheCurrentPoolAfterTheEmptyLaunch()
        {
            Bind();
            Assert.That(View.Draft, Is.EqualTo(SkinSettings.Default));
            driver.Unbind();
            Bind(Target(Plug, Step(ToolCode.Loop)), Second(4));
            Control("Session Settings").onClick.Invoke();
            Assert.That(Slider("Density").value, Is.EqualTo(1));
            Control("Advanced").onClick.Invoke();
            Slider("Oil").value = 0;
            Control("Start Session").onClick.Invoke();
            Assert.That(driver.Current.RemainingCount, Is.EqualTo(2));
        }

        [TestCase(2)]
        [TestCase(3)]
        public void ClosedPlugKeepsItsOwnTimingAndNeedleRoute(int kind)
        {
            var original = kind == 2 ? Closed : Macro;
            Bind(Target(original, Step(ToolCode.VidalNeedle), Step(ToolCode.Fingers, 4)));
            var s = Full;
            s.Depth = s.Hardness = s.Size = 1;
            Assert.That(driver.TryStart(s, out var result), Is.True, result.Reason);
            var shape = driver.Character.Loop.ShapeFor(4);
            Assert.That(shape.DepthMeters, Is.GreaterThan(original.DepthMeters));
            Assert.That(shape.Delay, Is.GreaterThan(original.Delay));
            Assert.That(shape.FirstSeconds, Is.GreaterThan(original.FirstSeconds));
            if (kind == 3)
            {
                Assert.That(shape.SecondDelay, Is.GreaterThan(original.SecondDelay));
                Assert.That(shape.SecondSeconds, Is.GreaterThan(original.SecondSeconds));
                Assert.That(shape.Split, Is.EqualTo(original.Split));
            }
            Assert.That(driver.Current.Parts[0].AccessB, Is.False);
            Assert.That(result.Proofs[0].Steps[0].Tool, Is.EqualTo(ToolCode.VidalNeedle));
        }

        [Test]
        public void OnlyBlackheadsFollowDensityAndOtherShapesKeepTheirDimensions()
        {
            var drop = Shape.Drop(.1, .1, .4, .2, .3);
            Bind(Target(drop, Step(ToolCode.Fingers)),
                new Placement(12, "nose", Other, 2, 0, version));
            var s = Full;
            s.Size = s.Depth = s.Hardness = 1;
            s.Density = 0;
            Assert.That(driver.Forecast(s), Is.EqualTo(1));
            Assert.That(driver.TryStart(s, out var result), Is.True, result.Reason);
            Assert.That(driver.Character.Loop.ShapeFor(4), Is.EqualTo(drop));
            Assert.That(driver.Current.RemainingCount, Is.EqualTo(1));
        }

        [Test]
        public void SceneOwnedBackgroundCannotBeDetachedFromItsCatalog()
        {
            Bind(new Placement(12, "nose", Other, 2, 0, version));
            var before = driver.Current;
            driver.BladeProfile = (_, _, _) => default;
            Assert.That(driver.TryStart(Full, out var error), Is.False);
            Assert.That(error.Reason, Is.EqualTo("presentation owns layout"));
            Assert.That(driver.Current, Is.SameAs(before));
        }

        [Test]
        public void StaleSurfaceAndUnknownVersionKeepExistingSession()
        {
            Bind();
            var before = driver.Current;
            var unknown = Full;
            unknown.Version++;
            Assert.That(driver.TryStart(unknown, out _), Is.False);
            surface.sharedMesh = null;
            Assert.That(driver.TryStart(Full, out _), Is.False);
            Assert.That(driver.Current, Is.SameAs(before));
        }
    }

    public sealed class FaceSessionSettingsTests : TouchInputFixture
    {
        string folder;

        // The F8 launch switch is internal to the separate graphics test assembly.
        static void SetLaunch(bool value) => typeof(LoopView).GetProperty("EditorLaunchForNextLoad",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).SetValue(null, value);

        [TearDown]
        public void Restore()
        {
            SetLaunch(false);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [UnityTest]
        public IEnumerator DeviceLayoutRequiresACompleteTapAndCanReturnToEmpty()
        {
            SetLaunch(true);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var driver = Object.FindFirstObjectByType<ToolDriver>();
            var diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            folder = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            driver.GetComponent<SessionSettingsView>().StorageDirectory = folder;
            diagnostics.enabled = false;
            diagnostics.PerformanceConfig = "{\"targetFps\":60}";
            diagnostics.enabled = true;
            try
            {
                yield return TapButton(1,"Session Settings");
                var point = ButtonCenter("V4 v4-jaw");
                Send(3,Phase.Began,point);
                yield return null;
                Send(3,Phase.Canceled,point);
                yield return null;
                Assert.IsEmpty(driver.Current.Parts);
                yield return TapButton(4,"V4 v4-jaw");
                Assert.AreEqual("v4-jaw",driver.Prepared?.CaseId);
                yield return TapButton(5,"Session Settings");
                yield return TapButton(6,"V4 empty");
                Assert.AreEqual("empty",driver.Prepared?.CaseId);
                Assert.IsEmpty(driver.Current.Parts);
                yield return TapButton(7,"Session Settings");
                Assert.IsFalse(diagnostics.ShortWindow);
                yield return TapButton(8,"V4 Window");
                Assert.IsTrue(diagnostics.ShortWindow);
                Assert.IsNull(GameObject.Find("V4 Window"));
                Assert.IsEmpty(driver.Current.Parts);
            }
            finally { diagnostics.enabled = false; }
        }

        [UnityTest]

        public IEnumerator StageSevenUsesTheSameRunAndRequiresAnIntentionalTap()
        {
            // Calibration is not a ToolsV2 profile.
            Assert.That(GameObject.Find("Session Settings"), Is.Null);
            SetLaunch(true);
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var face = Object.FindFirstObjectByType<LoopView>();
            var driver = Object.FindFirstObjectByType<ToolDriver>();
            var settings = driver.GetComponent<SessionSettingsView>();
            folder = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            settings.StorageDirectory = folder;
            Assert.That(driver.Character.Layout.Support.SupportHash,
                Is.EqualTo("a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6"));
            var old = driver.Current.Run;
            Assert.That(driver.Current.Parts, Is.Empty);
            yield return TapButton(1, "Session Settings");
            yield return TapButton(2, "Advanced");
            Assert.That(settings.GetComponentsInChildren<Slider>(), Has.Length.EqualTo(7));
            var size = settings.GetComponentsInChildren<Slider>().Single(s => s.name == "Size");
            var rect = (RectTransform)size.transform;
            Vector2 start = rect.TransformPoint(rect.rect.center);
            Vector2 end = rect.TransformPoint(rect.rect.center + Vector2.right * 55);
            Send(8, Phase.Began, start);
            yield return null;
            Send(8, Phase.Moved, end);
            yield return null;
            Send(8, Phase.Ended, end);
            yield return null;
            Assert.That(settings.Draft.Size, Is.GreaterThan(.75f));
            Assert.That(driver.Current.Run, Is.EqualTo(old));
            var point = ButtonCenter("Start Session");
            Send(3, Phase.Began, point);
            yield return null;
            Send(3, Phase.Canceled, point);
            yield return null;
            Assert.That(driver.Current.Run, Is.EqualTo(old));
            int applied = 0;
            var requested = settings.Draft;
            driver.SettingsApplied += _ => ++applied;
            yield return TapButton(4, "Start Session");
            Assert.That(applied, Is.EqualTo(1));
            Assert.That(driver.AppliedSettings, Is.EqualTo(requested));
            Assert.That(driver.Current.Run, Is.Not.EqualTo(old));
            Assert.That(driver.Current, Is.SameAs(face.Session.Current));
            Assert.That(driver.Character, Is.SameAs(face.Character));
            Assert.That(face.Session.InitialCount, Is.Zero);
            var router = driver.GetComponent<GestureInput>().Router;
            router.SelectTool(ToolKind.Vacuum);
            router.SetMode(GestureMode.Tool);
            face.SetCorrection(Vector2.zero, 1);
            var tip = face.Character.Zones[0].ControlPoints.Single(p => p.Id == 2);
            var px = face.Camera.WorldToScreenPoint(face.transform.TransformPoint(tip.Position));
            double at = driver.Current.At + 1;
            router.Handle(11, Phase.Began, px, at);
            driver.AdvanceTo(at + .2);
            yield return null;
            Assert.That(driver.LastPose?.Valid, Is.True);
            Assert.That(face.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled &&
                r.sharedMaterial && r.sharedMaterial.shader.name == "Blackheads/Nozzle"), Is.True,
                "The empty launch profile needs a nozzle bound to the new run");
            router.Handle(11, Phase.Ended, px, at + .3);
            driver.AdvanceTo(at + .4);
            Assert.That(face.SelectZone("jaw"), Is.True);
            yield return TapButton(5, "Fingers Tool");
            Assert.That(driver.GetComponent<GestureInput>().Router.SelectedTool, Is.EqualTo(ToolKind.Fingers));
        }
    }
}
#endif
