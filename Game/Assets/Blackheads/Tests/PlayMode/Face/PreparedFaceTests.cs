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
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    // K7 fixture only. It does not certify the V1 gestures.
    public sealed class PreparedFaceTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        CharacterProfile profile;
        SkinCatalog catalog;
        Camera proof;
        ToolDriver driver;
        int replays, restarts;
        string folder, previousFolder;
        Snapshot Now => driver.Current;
        string Hash => loop.Layout.Support.SupportHash;
        ScrapeLimits Limits => new(Hash,.0008,.001,.5);
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));

        [UnitySetUp]
        public IEnumerator Load()
        {
            previousFolder = SessionSettingsView.EditorStorageDirectory;
            folder = Path.Combine(Application.temporaryCachePath,System.Guid.NewGuid().ToString("N"));
            SessionSettingsView.EditorStorageDirectory = folder;
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            router = driver.GetComponent<GestureInput>().Router;
            profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            catalog = new SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),
                loop.Character.MeshVersion,loop.Rest.sharedMesh);
            Physics.SyncTransforms();
            proof = new GameObject("Prepared face K7 fixture").AddComponent<Camera>();
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            proof.orthographic = true;
            proof.orthographicSize = .090f;
            proof.aspect = 1;
            proof.transform.SetPositionAndRotation(new Vector3(0,0,-.116f),Quaternion.identity);
            proof.nearClipPlane = .001f;
            proof.farClipPlane = .4f;
            restarts = replays = 0;
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            if (driver && Now != null && loop)
            {
                double at = loop.Session.Timeline.ActiveSeconds+.001;
                foreach (int id in new[] {1,2,8}) router.Handle(id,Phase.Canceled,Vector2.zero,at);
                driver.AdvanceTo(at);
            }
            if (proof) Object.Destroy(proof.gameObject);
            SessionSettingsView.EditorStorageDirectory = previousFolder;
            if (folder != null && Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        public bool Replay(in RouteStep step,in PartState part,Snapshot state,out Drive drive,out Mount? mount)
        {
            ++replays;
            drive = part.Kind==7
                ? new Drive(part.Key,step.Tool,t:1,c:1,distanceM:.002,intervalSeconds:.6,distanceAfterBM:.004)
                : new Drive(part.Key,step.Tool,p:part.Kind==10 ? 0 : 1,t:1,c:1,freeCorner:true,
                action:step.Tool==ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = step.Tool switch
            {
                ToolCode.Strip => new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX),
                ToolCode.Spatula => new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity),
                ToolCode.Vacuum => new Mount(part.Key,0,default,System.Numerics.Quaternion.Identity),
                _ => null
            };
            return part.Linked;
        }

        NoseLayout.Target Cheek()
        {
            var ray = new Ray(loop.transform.TransformPoint(new Vector3(.028f,.008f,-.116f)),loop.transform.forward);
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.3f));
            return new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding
                {id=4,triangle=hit.triangleIndex,weights=hit.barycentricCoordinate});
        }

        string Zone(int control) => control == 0 ? "left-cheek" :
            loop.Character.Zones.Single(z => z.ControlPoints.Any(p => p.Id == control)).Id;

        Placement Background(byte kind,int control,bool flat=false,int? site=null)
        {
            var t = loop.Control(control);
            return new Placement(kind,Zone(control),new Anchor(t.Triangle,t.Weights),site ?? control,
                flat ? 0 : (float)catalog[kind].radiusM,Hash);
        }

        Placement Place(int kind=1,int control=2,int id=4,Shape? form=null,float? radius=null)
        {
            var t = control == 0 ? Cheek() : loop.Control(control);
            var anchor = new Anchor(t.Triangle,t.Weights);
            var u = Vector3.Cross(t.Normal,Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(t.Normal,u);
            Vector3[] Box(Vector3 c) => new[] {c+u+v,c+u-v,c-u-v,c-u+v};
            var area = new Footprint(anchor,new[] {Box(t.Position)},.0002f);
            var pair = new Footprint(anchor,new[] {Box(t.Position+u*1.6f), Box(t.Position-u*1.6f)},.0002f);
            var shape = form ?? catalog.Profile(kind);
            RouteStep Step(ToolCode tool,int part=0) => new(tool,part,3,proof,
                tool is ToolCode.Fingers or ToolCode.Tweezers ? pair : area,area);
            var route = kind switch
            {
                2 or 3 => new Route(id,Step(ToolCode.VidalNeedle),Step(kind==3 ? ToolCode.Fingers : ToolCode.Loop)),
                4 => new Route(id,Step(ToolCode.Loop)),
                5 or 6 => new Route(id,Step(ToolCode.Fingers)),
                7 => new Route(id,Step(ToolCode.Tweezers)),
                8 when shape.Groups.Count==2 => new Route(id,Step(ToolCode.Strip),Step(ToolCode.Strip,1)),
                10 => new Route(id,Step(ToolCode.Spatula)),
                8 => new Route(id,Step(ToolCode.Strip)),
                _ => new Route(id,Step(ToolCode.Vacuum))
            };
            return new Placement(id,Zone(control),anchor,id,radius ?? (kind==9 ? .0021f : (float)catalog[kind].radiusM),
                Hash,shape,route);
        }

        CharacterSession Accept(params Placement[] places)
        {
            CharacterSession session = null;
            var check = profile.TryStart(loop.Rest,router,places,Limits,.0002f,this,ref session);
            Assert.IsTrue(check.Valid,$"K7 fixture {check.Id} {check.Reason}");
            return session;
        }

        bool CanBind(CharacterSession session,GestureRouter destination,MeshCollider rest) =>
            session != null && destination == router && rest == loop.Rest;

        bool Restart() { ++restarts; return false; }

        PreparedFacePresentation Stage(CharacterSession session,params Placement[] places)
        {
            int before = replays;
            Assert.IsTrue(loop.TryPrepareSession(session,session.Loop.Current.Run,profile,places,Limits,.0002f,
                CanBind,Restart,out var result,out int id,out string reason),$"{id} {reason}");
            Assert.AreEqual(before,replays,"Face replayed K7");
            return result;
        }

        void Install(params Placement[] places)
        {
            var next = Accept(places);
            using var prepared = Stage(next,places);
            prepared.Commit();
            Assert.AreSame(next,loop.Character);
            Assert.AreSame(next,driver.Character);
            Assert.AreSame(next.Loop.Current,loop.Presentation.Current);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
        }

        [Test]
        public void BothBundlesKeepTheirGripsAcrossPreparedAndTrialViews()
        {
            var pair = catalog.Profile(8);
            var whole = Shape.Bundle(pair.LengthsM.ToArray(),catalog[8].visibleM,pair.SeamSlackM,
                new StrandGroup(1,.001,.25,.4,0,1,2,3,4));
            var sites = new[]{Place(8,25,4,whole),Place(8,26,7,pair)};
            Install(sites);
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            Assert.IsTrue(loop.TryCreateGeometry(loop.ShapesExport,sites,driver.AppliedSettings,proof,
                out var geometry,out _,out var reason),reason);
            using var owned = geometry;
            Assert.IsTrue(geometry.Reset(Now,FaceGeometryTests.Grips(geometry,proof,loop,profile)));
            Assert.AreEqual(3,Now.Parts.Count);
            foreach (var part in Now.Parts)
            {
                var shape = loop.Session.ShapeFor(part.Key.Id);
                var actual = geometry.Profile(part,shape);
                Assert.Positive(actual.LandingRadiusM);
                Assert.AreEqual(driver.Tweezers.Profile(part,shape),actual);
            }
        }

        [Test]
        public void TrialAndLiveGripsAgreeOnTheUncommittedT6Preview()
        {
            var sites = new[]{Place(8,25)};
            Install(sites);
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            Assert.IsTrue(loop.TryCreateGeometry(loop.ShapesExport,sites,driver.AppliedSettings,proof,
                out var geometry,out _,out var reason),reason);
            using var owned = geometry;
            Assert.IsTrue(geometry.Reset(Now,FaceGeometryTests.Grips(geometry,proof,loop,profile)));
            var key = Now.Parts[0].Key;
            var timeline = loop.Session.Timeline;
            timeline.Push(0,new Drive(key,ToolCode.Tweezers,t:1,c:1));
            timeline.Flush(0);
            Assert.IsTrue(geometry.Restore(Now,0));
            var part = Now.Parts[0];
            timeline.PreviewTweezers(0,.1,null,ref part);
            Assert.Greater(part.Path,Now.Parts[0].Path);
            var expected = driver.Tweezers.Profile(part,sites[0].Shape);
            Assert.Positive(expected.LandingRadiusM);
            Assert.AreEqual(expected,geometry.Profile(part,sites[0].Shape));
            Assert.AreSame(Now,geometry.Current);
        }

        [Test]
        public void OwnerCanInvalidateAnAlreadyPreparedCandidate()
        {
            bool valid = true;
            var site = Place();
            var session = Accept(site);
            var current = Now;
            Assert.IsTrue(loop.TryPrepareSession(session,session.Loop.Current.Run,profile,new[]{site},Limits,.0002f,
                (s,r,m) => valid && CanBind(s,r,m),Restart,out var ready,out _,out var reason),reason);
            valid = false;
            Assert.Throws<System.InvalidOperationException>(() => ready.Commit());
            ready.Dispose();
            Assert.AreSame(current,Now);
            Assert.AreSame(current,loop.Presentation.Current);
        }

        [UnityTest]
        public IEnumerator UnloadingNoseRetiresPreparedAndTrialResources()
        {
            var site = Place();
            var pending = Stage(Accept(site),site);
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            Assert.IsTrue(loop.TryCreateGeometry(loop.ShapesExport,new[]{site},driver.AppliedSettings,proof,
                out var geometry,out _,out var reason),reason);
            var trial = LoopSession.CreateTools(new[]{new SessionTarget(4,1,site.Zone,1,site.Shape)},42);
            Assert.IsTrue(geometry.Reset(trial.Current));
            var scene = loop.gameObject.scene;
            var spare = SceneManager.CreateScene("Unload prepared Face02");
            SceneManager.SetActiveScene(spare);
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
            Assert.IsFalse(loop);
            Assert.IsNull(geometry.Current);
            Assert.Throws<System.InvalidOperationException>(() => pending.Commit());
            geometry.Dispose();
            pending.Dispose();
        }

        [UnityTest]
        public IEnumerator UnloadingAnotherSceneKeepsTheWholePreparedView()
        {
            var active = SceneManager.GetActiveScene();
            var temp = SceneManager.CreateScene("Temporary additive scene");
            var p = Place();
            var next = Accept(p);
            SceneManager.SetActiveScene(temp);
            using var prepared = Stage(next,p);
            SceneManager.SetActiveScene(active);
            yield return SceneManager.UnloadSceneAsync(temp);
            yield return null;
            prepared.Commit();
            Assert.AreSame(next,driver.Character);
            Assert.AreSame(next.Loop.Current,loop.Presentation.Current);
        }

        [UnityTest]
        public IEnumerator LostPreparedRendererCannotRetireTheLiveDriver()
        {
            var p = Place();
            var live = Now;
            var old = Resources.FindObjectsOfTypeAll<MeshRenderer>();
            using var prepared = Stage(Accept(p),p);
            var wall = Resources.FindObjectsOfTypeAll<MeshRenderer>().Except(old)
                .Single(r => r.name == "Vacuum window");
            Object.Destroy(wall.gameObject);
            yield return null;
            Assert.Throws<System.InvalidOperationException>(() => prepared.Commit());
            Assert.AreSame(live,driver.Current);
            Assert.AreSame(live,loop.Presentation.Current);
        }

        [UnityTest]
        public IEnumerator LosingOnlyRendererComponentsStillReleasesBothStagedObjects()
        {
            var p = Place();
            var live = Now;
            var old = Resources.FindObjectsOfTypeAll<MeshRenderer>();
            using var prepared = Stage(Accept(p),p);
            var created = Resources.FindObjectsOfTypeAll<MeshRenderer>().Except(old).ToArray();
            var wall = created.Single(r => r.name == "Vacuum window");
            var body = created.Single(r => r.name.StartsWith("Skin "));
            var nozzleObject = wall.gameObject;
            var bodyObject = body.gameObject;
            Object.Destroy(wall);
            Object.Destroy(body);
            yield return null;
            Assert.Throws<System.InvalidOperationException>(() => prepared.Commit());
            yield return null;
            Assert.IsFalse(nozzleObject);
            Assert.IsFalse(bodyObject);
            Assert.AreSame(live,driver.Current);
            Assert.AreSame(live,loop.Presentation.Current);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BrokenCatalogCannotReachTheDriver(bool duplicate)
        {
            var p = Place();
            var next = Accept(p);
            var live = Now;
            string source = loop.ShapesExport.text;
            int first = source.IndexOf('[',source.IndexOf("\"grips\"",System.StringComparison.Ordinal))+1;
            int end = source.IndexOf(']',first);
            string sample = JsonUtility.ToJson(catalog[1].grips[0]);
            var broken = new TextAsset(source.Substring(0,first)+(duplicate ? sample+","+sample : "")+
                source.Substring(end));
            var field = typeof(LoopView).GetField("shapesExport",BindingFlags.NonPublic|BindingFlags.Instance);
            var good = loop.ShapesExport;
            try
            {
                field.SetValue(loop,broken);
                bool ok = loop.TryPrepareSession(next,next.Loop.Current.Run,profile,new[]{p},Limits,.0002f,
                    CanBind,Restart,out var pending,out _,out var reason);
                pending?.Dispose();
                Assert.IsFalse(ok);
                StringAssert.Contains("grip",reason);
                Assert.AreSame(live,Now);
            }
            finally
            {
                field.SetValue(loop,good);
                Object.Destroy(broken);
            }
        }

        [Test]
        public void DirectCreationCannotCoverTheInstalledField()
        {
            var p = Place();
            Install(p);
            var active = loop.Parts;
            var live = Now;
            Assert.Throws<System.InvalidOperationException>(() =>
            {
                SkinParts.TryCreate(loop,catalog,profile,router,new[]{p},Limits,.0002f,this,out var duplicate);
                duplicate?.Dispose();
            });
            Assert.AreSame(live,Now);
            Assert.AreSame(active,loop.Parts);
            Assert.IsTrue(loop.GetComponentsInChildren<MeshFilter>().Any(f => f.sharedMesh==active.Surface));
        }

        [Test]
        public void SceneSuppliesTheRuntimeCatalog()
        {
            Assert.AreSame(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),loop.ShapesExport);
            Assert.IsEmpty(Now.Parts);
        }

        [Test]
        public void PreparedSessionUsesTheSameRunAndBindsOnce()
        {
            var p = Place();
            var next = Accept(p);
            var expected = next.Loop.Current;
            long run = expected.Run;
            int events = 0;
            driver.SettingsApplied += _ => ++events;
            var ready = Stage(next,p);
            ready.Commit();
            Assert.Throws<System.InvalidOperationException>(() => ready.Commit());
            ready.Dispose();
            ready.Dispose();
            Assert.AreSame(next,driver.Character);
            Assert.AreSame(next,loop.Parts.Session);
            Assert.AreSame(next.Loop,loop.Session);
            Assert.AreSame(expected,Now);
            Assert.AreEqual(run,Now.Run);
            Assert.AreEqual(run,loop.Parts.Bodies.Single().State.Key.Run);
            Assert.Zero(events);
            for (int i=0;i<2;++i)
            {
                loop.enabled = false;
                Assert.AreEqual(1,Subscriptions());
                loop.enabled = true;
                Assert.AreEqual(2,Subscriptions());
                Assert.AreSame(next,driver.Character);
            }
            Assert.IsTrue(loop.Parts.Surface);
        }

        int Subscriptions() => ((System.Delegate)typeof(ToolDriver).GetField(nameof(ToolDriver.SettingsApplied),
            BindingFlags.Instance|BindingFlags.NonPublic).GetValue(driver))?.GetInvocationList().Length ?? 0;

        [Test]
        public void PrepareDoesNotChangeLiveSessionMeshesMaterialsOrCamera()
        {
            Install(Place(2,0));
            var current = Now;
            var old = loop.Parts;
            var character = loop.Character;
            var camera = loop.Camera.worldToCameraMatrix;
            var renderers = loop.GetComponentsInChildren<MeshRenderer>();
            var materials = renderers.Select(r => r.sharedMaterial).ToArray();
            var filters = loop.GetComponentsInChildren<MeshFilter>();
            var meshes = filters.Select(f => f.sharedMesh).ToArray();
            var skin = EditorJsonUtility.ToJson(loop.Skin);
            var p = Place(3,0);
            using var ready = Stage(Accept(p),p);
            Assert.AreSame(current,Now);
            Assert.AreSame(old,loop.Parts);
            Assert.AreSame(character,loop.Character);
            Assert.AreEqual(camera,loop.Camera.worldToCameraMatrix);
            CollectionAssert.AreEqual(renderers,loop.GetComponentsInChildren<MeshRenderer>());
            CollectionAssert.AreEqual(materials,renderers.Select(r => r.sharedMaterial));
            CollectionAssert.AreEqual(meshes,filters.Select(f => f.sharedMesh));
            Assert.AreEqual(skin,EditorJsonUtility.ToJson(loop.Skin));
        }

        [Test]
        public void StaleCandidateCannotReplaceNewerRun()
        {
            var p = Place();
            using var first = Stage(Accept(p),p);
            var next = Accept(p);
            using var second = Stage(next,p);
            second.Commit();
            Assert.Throws<System.InvalidOperationException>(() => first.Commit());
            Assert.AreSame(next,driver.Character);
            Assert.AreSame(next,loop.Parts.Session);
        }

        [Test]
        public void RestartDelegatesToThePoolOwnerEvenWithOnlyBackground()
        {
            Install(Background(9,17));
            int calls = replays;
            var before = Now;
            loop.RestartSession();
            Assert.AreEqual(1,restarts);
            Assert.AreSame(before,Now);
            Assert.AreEqual(calls,replays);
            Assert.IsFalse(driver.TryStart(SkinSettings.Default,out var result));
            Assert.AreEqual("presentation owns layout",result.Reason);
        }

        [Test]
        public void BackgroundPlacementsArePreservedAndCanBeReplacedByEmpty()
        {
            Install(Background(4,25),Background(9,26),Background(10,27),Background(11,8),
                Background(12,17,true),Background(12,42));
            Assert.IsEmpty(Now.Parts);
            Assert.AreEqual(6,loop.Parts.PatchCount);
            Install();
            Assert.IsNull(loop.Parts);
            Assert.IsEmpty(Now.Parts);
            Assert.IsNotNull(loop.SkinFilter());
        }

        [TestCase(1,25)]
        [TestCase(2,0)]
        [TestCase(3,0)]
        [TestCase(4,25)]
        [TestCase(5,0)]
        [TestCase(6,0)]
        [TestCase(7,25)]
        [TestCase(8,25)]
        [TestCase(9,25)]
        [TestCase(10,25)]
        public void ConfirmedFormsBindWithOriginalKeys(int kind,int control)
        {
            var p = Place(kind,control);
            if (kind is 1 or 8 or 9) Install(p,Background(11,control,site:p.Site));
            else Install(p);
            Assert.AreEqual(1,loop.Parts.PatchCount);
            Assert.AreEqual(kind,loop.Site(p.Id).Kind);
            Assert.AreEqual(p.RadiusM,loop.PlacementRadius(p.Id));
            CollectionAssert.AreEquivalent(Now.Parts.Select(x => x.Key),loop.Parts.Bodies.Select(x => x.State.Key));
        }

        [Test]
        public void MixedLayoutKeepsGeneratorOrderAndBackground()
        {
            var a = Place(1,25,7);
            var b = Place(3,0,4);
            Install(a,Background(9,17),b);
            Assert.AreEqual(3,loop.Parts.PatchCount);
            Assert.AreEqual(7,loop.Layout[0].Id);
            Assert.AreEqual(4,loop.Layout[1].Id);
            Assert.AreEqual(2,Now.RemainingCount);
        }

        [TestCase("run")]
        [TestCase("hash")]
        [TestCase("limits")]
        [TestCase("dimensions")]
        [TestCase("shape")]
        [TestCase("anchor")]
        [TestCase("site")]
        [TestCase("zone")]
        [TestCase("missing")]
        [TestCase("router")]
        [TestCase("catalog")]
        [TestCase("camera")]
        [TestCase("version")]
        [TestCase("support")]
        public void InvalidInputKeepsTheOldRun(string fault)
        {
            var current = Now;
            var p = Place();
            var next = Accept(p);
            var limits = Limits;
            long run = next.Loop.Current.Run;
            switch (fault)
            {
                case "run": ++run; break;
                case "limits": limits = new ScrapeLimits("invalid",.0008,.001,.5); break;
                case "dimensions": p = Place(radius:.00001f); break;
                case "shape": p = Place(form:new Shape(.001,.9,false,.0008)); break;
                case "anchor": p = Place(control:1); break;
                case "hash": p = new Placement(p.Id,p.Zone,p.Anchor,p.Site,p.RadiusM,"bad",p.Shape); break;
                case "site": p = new Placement(p.Id,p.Zone,p.Anchor,-1,p.RadiusM,Hash,p.Shape); break;
                case "zone": p = new Placement(p.Id,"jaw",p.Anchor,p.Site,p.RadiusM,Hash,p.Shape); break;
                case "catalog": typeof(LoopView).GetField("shapesExport",BindingFlags.NonPublic|BindingFlags.Instance)
                    .SetValue(loop,null); break;
                case "camera": loop.Camera.farClipPlane = .005f; break;
                case "version": typeof(CharacterSession).GetField("<MeshVersion>k__BackingField",
                    BindingFlags.NonPublic|BindingFlags.Instance).SetValue(next,"invalid"); break;
                case "support": loop.Rest.enabled = false; break;
            }
            var sites = fault=="missing" ? System.Array.Empty<Placement>() : new[] {p};
            Assert.IsFalse(loop.TryPrepareSession(next,run,profile,sites,limits,.0002f,
                (s,r,m) => fault!="router" && CanBind(s,r,m),Restart,out var ready,out int id,out string reason));
            Assert.IsNull(ready);
            Assert.IsNotEmpty(reason);
            if (fault is "hash" or "dimensions" or "shape" or "anchor" or "site" or "zone") Assert.AreEqual(4,id);
            Assert.AreSame(current,Now);
            Assert.IsNull(loop.ProfileError);
        }

        [Test]
        public void ConfirmedDimensionsAreNotScaledTwice()
        {
            // Profile.TryStart in dev only publishes InitialSettings. Simulate the
            // owner's post-K7 assignment from T10 before handing the result to Face.
            var settings = new SkinSettings {Version=1,Density=.375f,Size=.125f,Depth=.25f,
                Hardness=.75f,Elasticity=.625f,Oil=.875f,Tone=1};
            var shape = catalog.Profile(1).WithPlugProperties(.8125,.75,.75);
            var p = Place(form:shape,radius:.00040625f);
            var next = Accept(p);
            typeof(CharacterSession).GetProperty(nameof(CharacterSession.AppliedSettings)).SetValue(next,settings);
            using var ready = Stage(next,p);
            loop.SetLowDetail(true);
            ready.Commit();
            Assert.IsTrue(loop.Parts.LowDetail);
            Assert.AreEqual(settings,driver.AppliedSettings);
            Assert.AreEqual(settings.Tone,loop.Appearance.Tone);
            Assert.AreEqual(settings.Oil,loop.Skin.GetFloat("_SkinOil"));
            Assert.AreEqual(.00065,loop.Site(4).Data.mouthDiameterM,1e-10);
            Assert.AreEqual(.00075,loop.Site(4).Data.depthM,1e-10);
            Assert.AreEqual(p.RadiusM,loop.PlacementRadius(4));
            Assert.AreEqual(shape.DepthMeters,driver.Character.Loop.ShapeFor(4).DepthMeters);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedPreparationPreservesContactCameraCargoAndScore(bool cargo)
        {
            Install(Place());
            var p = Place(3,0);
            var next = Accept(p);
            Vector2 point = Pixel(loop.Site(4).Position);
            router.SelectTool(ToolKind.Loop);
            router.SetMode(GestureMode.Tool);
            router.Handle(1,Phase.Began,point,2);
            void Show(double at) { driver.AdvanceTo(at); loop.Tick(1f/60); }
            if (cargo)
            {
                router.Handle(1,Phase.Ended,point,2.95);
                Show(2.95);
                var seat = loop.Session.ScheduledLandings.Single();
                Show(seat.At);
                router.SelectTool(ToolKind.Tissue);
                router.SetMode(GestureMode.Tool);
                router.Handle(2,Phase.Began,Pixel(new Vector3(seat.PointM.X,seat.PointM.Y,seat.PointM.Z)),seat.At+.1);
                Show(seat.At+.1);
                Show(seat.At+.4);
                Assert.AreEqual(Owner.Tissue,Now.Parts.Single().Owner);
                Assert.AreEqual(1,Now.Score);
                Assert.AreEqual(1,Now.Mounts.Count);
            }
            else
            {
                Show(2.68);
                Assert.IsTrue(loop.LoopVisible);
                Assert.That(Now.Parts.Single().Path,Is.InRange(.47,.53));
            }
            var before = Now;
            var view = loop.Camera.worldToCameraMatrix;
            var pose = driver.LastPose;
            var zone = loop.Character.ActiveZoneId;
            var events = loop.Session.Transitions.ToArray();
            using (var pending = Stage(next,p)) { }
            Assert.IsFalse(loop.TryPrepareSession(next,next.Loop.Current.Run,profile,new[] {p,p},Limits,
                .0002f,CanBind,Restart,out _,out _,out var reason));
            Assert.IsNotEmpty(reason);
            Assert.AreSame(before,Now);
            Assert.AreEqual(pose,driver.LastPose);
            Assert.AreEqual(view,loop.Camera.worldToCameraMatrix);
            Assert.AreEqual(zone,loop.Character.ActiveZoneId);
            CollectionAssert.AreEqual(events,loop.Session.Transitions);
            Assert.AreEqual(!cargo,loop.LoopVisible);
        }

        [UnityTest]
        public IEnumerator DisposingBeforeCommitAndDestroyingOwnerRetireOnlyPendingResources()
        {
            var p = Place(2,0);
            var next = Accept(p);
            var before = Resources.FindObjectsOfTypeAll<Mesh>();
            var ready = Stage(next,p);
            var created = Resources.FindObjectsOfTypeAll<Mesh>().Except(before).ToArray();
            Assert.IsNotEmpty(created);
            ready.Dispose();
            ready.Dispose();
            Assert.Throws<System.InvalidOperationException>(() => ready.Commit());
            yield return null;
            Assert.IsTrue(created.All(m => !m));
            var other = Stage(next,p);
            var orphaned = Resources.FindObjectsOfTypeAll<Mesh>().Except(before).ToArray();
            Assert.IsNotEmpty(orphaned);
            Object.Destroy(loop.gameObject);
            yield return null;
            yield return null;
            Assert.IsTrue(orphaned.All(m => !m));
            Assert.Throws<System.InvalidOperationException>(() => other.Commit());
            other.Dispose();
        }
    }
}
#endif
