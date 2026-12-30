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
    public sealed class SkinAppearanceTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        CharacterProfile profile;
        SkinCatalog catalog;
        Camera proof;
        Snapshot Now => driver.Current;
        SkinSite Site => loop.Site(4);
        ScrapeLimits Limits => new(loop.Layout.Support.SupportHash, .0008, .001, .5);
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));

        ToolDriver driver;
        string folder, previousFolder;

        [UnitySetUp]
        public IEnumerator Load()
        {
            previousFolder = SessionSettingsView.EditorStorageDirectory;
            folder = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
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
                loop.Character.MeshVersion, loop.Rest.sharedMesh);
            Physics.SyncTransforms();
            proof = new GameObject("F10 K7 proof").AddComponent<Camera>();
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            proof.orthographic = true;
            proof.orthographicSize = .090f;
            proof.aspect = 1;
            proof.transform.SetPositionAndRotation(new Vector3(0,0,-.116f), Quaternion.identity);
            proof.nearClipPlane = .001f;
            proof.farClipPlane = .4f;
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            // Finish any captured path while the Canvas is still registered. A
            // late T6 cancellation otherwise tests jaw clearance during unload.
            if (driver && driver.Current != null && loop)
            {
                double at = loop.Session.Timeline.ActiveSeconds+.001;
                foreach (int id in new[] {1,2,3,8}) router.Handle(id,Phase.Canceled,Vector2.zero,at);
                driver.AdvanceTo(at);
            }
            if (proof) Object.Destroy(proof.gameObject);
            SessionSettingsView.EditorStorageDirectory = previousFolder;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [TestCase("_SkinOil", .875f)]
        [TestCase("_SkinTone", 1f)]
        public void ConfirmedRunChangesPortrait(string property, float expected)
        {
            var settings = SkinSettings.Default;
            settings.Oil = .875f;
            settings.Tone = 1;
            var run = driver.Current.Run;
            Assert.IsTrue(driver.TryStart(settings, out var result), result.Reason);
            Assert.AreNotEqual(run, driver.Current.Run);
            Assert.AreSame(loop.Session.Current, driver.Current);
            Assert.IsTrue(loop.Skin.HasProperty(property), property);
            Assert.AreEqual(expected, loop.Skin.GetFloat(property));
        }

        void CheckAppearance(SkinSettings expected)
        {
            var a = loop.Appearance;
            Assert.AreEqual(driver.AppliedSettings, expected);
            Assert.AreSame(loop.Session.Current, Now);
            CollectionAssert.AreEqual(new[] {expected.Size,expected.Depth,expected.Hardness,
                expected.Elasticity,expected.Oil,expected.Tone},
                new[] {a.Size,a.Depth,a.Hardness,a.Elasticity,a.Oil,a.Tone});
            Assert.AreEqual(expected.Oil, loop.Skin.GetFloat("_SkinOil"));
            Assert.AreEqual(expected.Tone, loop.Skin.GetFloat("_SkinTone"));
        }

        // Re-applying identical values is otherwise invisible to a render assertion.
        int Subscriptions()
        {
            var field = typeof(ToolDriver).GetField(nameof(ToolDriver.SettingsApplied),
                BindingFlags.Instance | BindingFlags.NonPublic);
            var handlers = (System.Delegate)field.GetValue(driver);
            return handlers?.GetInvocationList().Length ?? 0;
        }

        [Test]
        public void RebindUsesAppliedSettingsExactlyOnce()
        {
            CheckAppearance(SkinSettings.Default);
            var s = new SkinSettings {Version=1,Density=.375f,Size=.125f,Depth=.25f,
                Hardness=.75f,Elasticity=.625f,Oil=.875f,Tone=1};
            Assert.IsTrue(driver.TryStart(s, out var result), result.Reason);
            CheckAppearance(s);
            var run = Now.Run;
            for (int i=0; i<3; ++i)
            {
                loop.enabled = false;
                Assert.Zero(Subscriptions());
                loop.Skin.SetFloat("_SkinTone", 0);
                loop.enabled = true;
                Assert.AreEqual(1, Subscriptions());
                Assert.AreEqual(run, Now.Run);
                CheckAppearance(s);
            }
            int applied = 0;
            driver.SettingsApplied += accepted =>
            {
                ++applied;
                Assert.AreEqual(SkinSettings.Default, accepted);
                Assert.AreNotEqual(run, Now.Run);
                Assert.AreSame(loop.Character, driver.Character);
            };
            Assert.IsTrue(driver.TryStart(SkinSettings.Default, out result), result.Reason);
            Assert.AreEqual(1, applied);
            CheckAppearance(SkinSettings.Default);
        }

        [Test]
        public void DraftFeedbackAndBackDoNotRepaint()
        {
            int applied = 0;
            driver.SettingsApplied += _ => ++applied;
            var old = Now;
            var menu = driver.GetComponent<SessionSettingsView>();
            void Click(string name) =>
                menu.GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();

            Click("Session Settings");
            Click("Advanced");
            foreach (var slider in menu.GetComponentsInChildren<Slider>()) slider.value = 1;
            Assert.AreEqual(1, menu.Draft.Oil);
            Assert.AreEqual(1, menu.Draft.Tone);
            CheckAppearance(SkinSettings.Default);
            Click("Sound");
            Click("Haptics");
            Assert.IsFalse(loop.Session.SoundEnabled);
            Assert.IsFalse(loop.Session.HapticsEnabled);
            Click("Back");
            Assert.AreSame(old, Now);
            Assert.Zero(applied);
            CheckAppearance(SkinSettings.Default);
        }

        [TestCase("Size")]
        [TestCase("Depth")]
        [TestCase("Hardness")]
        [TestCase("Elasticity")]
        [TestCase("Oil")]
        [TestCase("Tone")]
        public void OneSettingAtATime(string field)
        {
            var anchors = loop.Character.Zones.SelectMany(z => z.ControlPoints).ToArray();
            Assert.AreEqual(61, anchors.Length);
            var mesh = loop.Rest.sharedMesh;
            foreach (var value in new[] {0f, .5f, 1f})
            {
                var s = SkinSettings.Default;
                switch (field)
                {
                    case "Size": s.Size = value; break;
                    case "Depth": s.Depth = value; break;
                    case "Hardness": s.Hardness = value; break;
                    case "Elasticity": s.Elasticity = value; break;
                    case "Oil": s.Oil = value; break;
                    case "Tone": s.Tone = value; break;
                }
                Assert.IsTrue(driver.TryStart(s, out var result), result.Reason);
                CheckAppearance(s);
                Assert.AreSame(mesh, loop.Rest.sharedMesh);
                CollectionAssert.AreEqual(anchors, loop.Character.Zones.SelectMany(z => z.ControlPoints));
                Assert.IsEmpty(Now.Parts, "The stage 7 launch remains empty.");
            }
            if (field is "Depth" or "Hardness") CheckLoopTravel(field);
        }

        void CheckLoopTravel(string field)
        {
            var pool = new[] {Place(loop.Control(2))};
            double previous = 1;
            foreach (float value in new[] {0f,.5f,1f})
            {
                var s = SkinSettings.Default;
                s.Density = 1;
                if (field=="Depth") s.Depth = value;
                else s.Hardness = value;
                var accepted = Prepare(pool,s);
                Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
                loop.SetCorrection(Vector2.zero,1);
                loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
                var body = loop.Parts.Bodies.Single();
                var rest = body.Mesh.bounds.max.z;
                StartLoop();
                Show(2.66);
                var part = Now.Parts.Single();
                Assert.IsTrue(part.Linked);
                Assert.That(part.Path,Is.GreaterThan(0).And.LessThan(previous));
                previous = part.Path;
                Assert.AreEqual(part,body.State);
                Assert.AreEqual(part.Volume*Site.Shape.DepthMeters,body.Mesh.bounds.max.z-rest,.000005);
                var vertices = body.Mesh.vertices;
                loop.Tick(.5f);
                CollectionAssert.AreEqual(vertices,body.Mesh.vertices,"Rendering alone cannot advance extraction.");
                router.Handle(1,Phase.Ended,Pixel(Site.Position),2.67);
                Show(2.68);
                Assert.Zero(Now.Score);
            }
        }

        // K7 only. All displayed gestures below use the live Tools prefab.
        public bool Replay(in RouteStep step, in PartState part, Snapshot state, out Drive drive, out Mount? mount)
        {
            drive = new Drive(part.Key,step.Tool,p:1,t:1,c:1,
                action:step.Tool==ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = step.Tool == ToolCode.Strip
                ? new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX)
                : step.Tool == ToolCode.Vacuum ? new Mount(part.Key,0,default,System.Numerics.Quaternion.Identity) : null;
            return part.Linked;
        }

        Placement Place(NoseLayout.Target target, int kind=1, int id=4, float radius=0, bool strip=false)
        {
            var anchor = new Anchor(target.Triangle,target.Weights);
            var u = Vector3.Cross(target.Normal,Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(target.Normal,u);
            var p = target.Position;
            Vector3[] Box(Vector3 c) => new[] {c+u+v,c+u-v,c-u-v,c-u+v};
            var area = new Footprint(anchor,new[] {Box(p)},.0002f);
            var opposed = new Footprint(anchor,new[] {Box(p+u*1.6f), Box(p-u*1.6f)},.0002f);
            var route = kind switch
            {
                2 or 3 => new Route(id,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                    new RouteStep(kind == 3 ? ToolCode.Fingers : ToolCode.Loop,0,3,proof,kind == 3 ? opposed : area,area)),
                8 => new Route(id,new RouteStep(ToolCode.Strip,0,3,proof,area),
                    new RouteStep(ToolCode.Strip,1,3,proof,area)),
                1 when strip => new Route(id,new RouteStep(ToolCode.Strip,0,3,proof,area)),
                _ => new Route(id,new RouteStep(ToolCode.Vacuum,0,3,proof,area))
            };
            string zone = kind switch {1 when strip => "chin", 8 => "forehead", 2 or 3 => "left-cheek", _ => "nose"};
            return new Placement(id,zone,anchor,id,radius>0 ? radius : (float)catalog[kind].radiusM,
                loop.Layout.Support.SupportHash,catalog.Profile(kind),route);
        }

        void Open(Placement site)
        {
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,new[]{site},Limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
        }

        [Test]
        public void RejectedLayoutPreservesActiveContactAndAppearance()
        {
            var site = Place(loop.Control(2));
            Open(site);
            StartLoop();
            Show(2.68);
            var old = Now;
            var parts = loop.Parts;
            var pose = driver.LastPose;
            var settings = driver.AppliedSettings;
            int applied = 0;
            driver.SettingsApplied += _ => ++applied;
            Assert.IsFalse(loop.TryOpenTools(profile,catalog,new[] {site,site},Limits,0,this));
            var other = settings;
            other.Oil = 0;
            Assert.IsFalse(driver.TryStart(other, out var result));
            Assert.AreEqual("presentation owns layout", result.Reason);
            Assert.AreSame(parts,loop.Parts);
            Assert.AreSame(old,Now);
            Assert.AreEqual(pose,driver.LastPose);
            Assert.Zero(applied);
            CheckAppearance(settings);
        }

        NoseLayout.Target OnFace(Vector3 point, Vector3 normal, int id)
        {
            var ray = new Ray(loop.transform.TransformPoint(point+normal*.116f),loop.transform.TransformDirection(-normal));
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.3f));
            return new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding
                {id=id,triangle=hit.triangleIndex,weights=hit.barycentricCoordinate});
        }

        // T10 owns the pool. Run its real validator independently of the scene,
        // whose filled F3 catalogue deliberately refuses an in-place restart.
        // The staging code only forwards accepted IDs, shapes and route proofs.
        Placement[] Prepare(Placement[] pool,SkinSettings s)
        {
            CharacterSession start = null;
            var check = profile.TryStart(loop.Rest,router,pool,Limits,.0002f,this,ref start);
            Assert.IsTrue(check.Valid,check.Reason);
            loop.Disconnect();
            driver.Bind(driver.GetComponent<GestureInput>(),start,loop.Rest,loop.Camera,start.Layout.Support);
            try
            {
                int forecast = driver.Forecast(s);
                Assert.IsTrue(driver.TryStart(s,out var result),result.Reason);
                Assert.AreEqual(s,driver.AppliedSettings);
                Assert.AreEqual(forecast,result.Proofs.Length);
                return result.Proofs.Select(route =>
                {
                    var p = pool.Single(site => site.Id==route.Id);
                    var shape = driver.Character.Loop.ShapeFor(p.Id);
                    float radius = p.RadiusM*(.75f+.5f*s.Size);
                    return new Placement(p.Id,p.Zone,p.Anchor,p.Site,radius,p.SupportHash,shape,route);
                }).ToArray();
            }
            finally
            {
                driver.Unbind();
                loop.Connect();
            }
        }

        [Test]
        public void T10CapacityKeepsTheOriginalGenerationOrderOnFace02()
        {
            var tip = loop.Control(2);
            var tangent = Vector3.Cross(tip.Normal,Vector3.up).normalized;
            var other = tip;
            float dx = .00131f;
            for (int i=0; i<4; ++i)
            {
                other = OnFace(tip.Position+tangent*dx,tip.Normal,7);
                dx += .00131f-Vector3.Distance(tip.Position,other.Position);
            }
            Assert.AreEqual(.00131f,Vector3.Distance(tip.Position,other.Position),1e-6f);
            var pool = new[] {Place(tip,radius:.0005f),Place(other,id:7,radius:.0005f)};
            foreach (var (density,size,depth,hardness,elasticity,oil,tone,count) in new[]
            {
                (.5f,.5f,.5f,.5f,.5f,.5f,.5f,1),
                (.375f,.125f,.25f,.75f,.625f,.875f,1f,1),
                (0f,.5f,.5f,.5f,.5f,.5f,.5f,0),
                (1f,0f,0f,0f,.5f,.5f,.5f,2),
                (1f,1f,1f,1f,.5f,.5f,.5f,1),
                (1f,1f,.5f,.5f,.5f,.5f,.5f,1),
                (1f,.5f,.5f,.5f,.5f,.5f,.5f,2)
            })
            {
                var s = new SkinSettings {Version=1,Density=density,Size=size,Depth=depth,
                    Hardness=hardness,Elasticity=elasticity,Oil=oil,Tone=tone};
                var accepted = Prepare(pool,s);
                CollectionAssert.AreEqual(new[]{4,7}.Take(count),accepted.Select(p => p.Id));
                Assert.IsEmpty(Now.Parts);
                CheckAppearance(SkinSettings.Default);
            }
        }

        [Test]
        public void DensityPreservesBakedReliefVellusAndAcceptedAnchors()
        {
            var pool = new[] {Place(loop.Control(2)),Place(loop.Control(3),id:7)};
            string[] maps = {"_Albedo","_Normal","_Film","_MicroHeight","_Central","_Edges","_Zones","_Surface"};
            var textures = maps.Select(m => loop.Skin.GetTexture(m)).ToArray();
            Assert.IsTrue(textures.All(t => t));
            var fuzz = loop.GetComponentsInChildren<MeshRenderer>()
                .Single(r => r.enabled && r.sharedMaterial && r.sharedMaterial.shader.name=="Blackheads/Vellus");
            foreach (var (density,count) in new[] {(0f,0),(.5f,1),(1f,2)})
            {
                var s = SkinSettings.Default;
                s.Density = density;
                var accepted = Prepare(pool,s);
                Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
                Assert.AreEqual(count,Now.Parts.Count);
                CollectionAssert.AreEqual(textures,maps.Select(m => loop.Skin.GetTexture(m)));
                Assert.IsTrue(fuzz.enabled && fuzz.GetComponent<MeshFilter>().sharedMesh.vertexCount>0);
                if (count==0) continue;
                var before = Now;
                var positions = loop.Parts.Bodies.Select(b => b.Renderer.localToWorldMatrix).ToArray();
                var anchors = accepted.Select(p => (loop.Site(p.Id).Position,loop.Site(p.Id).Normal)).ToArray();
                var vertices = loop.Parts.Surface.vertices;
                var normals = loop.Parts.Surface.normals;
                var uv = loop.Parts.Surface.uv;
                foreach (var (oil,tone) in new[] {(0f,.5f),(1f,.5f),(.5f,0f),(.5f,1f)})
                {
                    loop.Appearance.Apply(.5f,.5f,.5f,.5f,oil,tone);
                    loop.Tick(0);
                    Assert.AreSame(before,Now);
                    CollectionAssert.AreEqual(anchors,accepted.Select(p => (loop.Site(p.Id).Position,loop.Site(p.Id).Normal)));
                    CollectionAssert.AreEqual(positions,loop.Parts.Bodies.Select(b => b.Renderer.localToWorldMatrix));
                    Assert.IsTrue(vertices.SequenceEqual(loop.Parts.Surface.vertices));
                    Assert.IsTrue(normals.SequenceEqual(loop.Parts.Surface.normals));
                    Assert.IsTrue(uv.SequenceEqual(loop.Parts.Surface.uv));
                }
            }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void GeometryUsesConfirmedDimensionsOnce(int kind)
        {
            var target = kind==1 ? loop.Control(2) : OnFace(new Vector3(.028f,.008f,0),Vector3.back,4);
            var pool = new[] {Place(target,kind)};
            var data = catalog[kind];
            Vector3 neutral = default;
            foreach (var value in new[] {.5f,0f,1f})
            {
                var s = SkinSettings.Default;
                s.Density = 1;
                s.Size = s.Depth = s.Hardness = value;
                var accepted = Prepare(pool,s);
                Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
                var shape = accepted.Single().Shape;
                Assert.AreEqual(shape.DepthMeters,Site.Shape.DepthMeters);
                Assert.AreEqual(shape.Hardness,Site.Shape.Hardness);
                Assert.AreEqual(shape.Delay,Site.Shape.Delay);
                Assert.AreEqual(shape.SecondDelay,Site.Shape.SecondDelay);
                Assert.AreEqual(shape.FirstSeconds,Site.Shape.FirstSeconds);
                float scale = .75f+.5f*value;
                Assert.AreEqual(data.mouthDiameterM*scale,Site.Data.mouthDiameterM,1e-9);
                Assert.AreEqual(data.radiusM*scale,Site.Data.radiusM,1e-9);
                Assert.AreEqual(data.depthM*(.5f+value),Site.Data.depthM,1e-9);
                if (kind!=1) continue;
                var bounds = loop.Parts.Bodies.Single().Mesh.bounds.size;
                if (value==.5f) neutral = bounds;
                Assert.Greater(neutral.x,0);
                Assert.Greater(neutral.z,0);
                Assert.AreEqual(neutral.x*scale,bounds.x,1e-6f);
                Assert.AreEqual(neutral.z*(.5f+value),bounds.z,1e-6f);
            }
            var before = Now;
            Assert.IsFalse(loop.TryOpenTools(profile,catalog,pool,Limits,.0002f,this,
                new SkinSettings {Version=1,Density=1,Size=1,Depth=1,Hardness=1}));
            Assert.AreSame(before,Now);
        }

        [TestCase(2,0f)]
        [TestCase(2,.5f)]
        [TestCase(2,1f)]
        [TestCase(3,0f)]
        [TestCase(3,.5f)]
        [TestCase(3,1f)]
        public void ConfirmedNeedleAccessSurvivesDetailChange(int kind,float size)
        {
            var site = Place(OnFace(new Vector3(.028f,.008f,0),Vector3.back,4),kind);
            if (size == .5f) Open(site);
            else
            {
                var s = SkinSettings.Default;
                s.Size = size;
                var accepted = Prepare(new[]{site},s);
                Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
                loop.SetCorrection(Vector2.zero,1);
                loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            }
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            loop.Navigate(Site.Position,.008f,true);
            for (int i=0; i<60; i++) loop.Tick(1f/30);
            Select(ToolKind.VidalNeedle);
            var offset = kind==3 ? .000125f*Site.Right-.000372f*Site.Down : .00024f*Site.Right-.00015f*Site.Down;
            var point = Pixel(Site.Position+offset);
            router.Handle(1,Phase.Began,point,.05);
            Show(.36);
            Assert.IsFalse(Now.Parts.Single().AccessB);
            router.Handle(1,Phase.Ended,point,.38);
            Show(.45);
            var before = Now.Parts.Single();
            Assert.IsTrue(before.AccessB);
            var texture = (Texture2D)loop.Skin.GetTexture("_VidalResponse");
            var pixels = texture.GetPixels();
            Assert.AreEqual(2,texture.height);
            foreach (bool low in new[] {true,false})
            {
                loop.SetLowDetail(low);
                Assert.AreEqual(before,loop.Parts.Bodies.Single().State);
                Assert.AreSame(texture,loop.Skin.GetTexture("_VidalResponse"));
                CollectionAssert.AreEqual(pixels,texture.GetPixels());
                Assert.AreEqual(1,loop.Session.Transitions.Count(t => t.Event==EventKind.AccessConfirmed));
                Assert.Zero(Now.Score);
            }
        }

        [Test]
        public void LaterRunWinsWhenAnEarlierSubscriberRestartsTheScene()
        {
            void Restart(SkinSettings _) => loop.RestartSession();
            driver.SettingsApplied += Restart;
            try
            {
                var s = SkinSettings.Default;
                s.Tone = 1;
                Assert.IsTrue(driver.TryStart(s,out var result),result.Reason);
                Assert.AreEqual(SkinSettings.Default,driver.AppliedSettings);
                CheckAppearance(driver.AppliedSettings);
            }
            finally { driver.SettingsApplied -= Restart; }
        }

        [TestCase(0f)]
        [TestCase(1f)]
        public void StripCompressesTheConfirmedTipToTheSameClearance(float depth)
        {
            var site = Place(OnFace(new Vector3(-.0045f,-.056f,0),Vector3.back,4),strip:true);
            var s = SkinSettings.Default;
            s.Depth = depth;
            var accepted = Prepare(new[]{site},s);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            Assert.IsTrue(loop.SelectZone("chin"));
            var center = OnFace(new Vector3(0,-.057f,0),Vector3.back,7).Position;
            loop.Navigate(center+Vector3.right*.0035f,.046f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            Select(ToolKind.Strip);
            var along = loop.transform.InverseTransformVector(loop.Camera.transform.right);
            router.Handle(1,Phase.Began,Pixel(center),.01);
            Show(.01);
            router.Handle(1,Phase.Ended,Pixel(center+along*.001f),.1);
            Show(1);
            Assert.AreEqual(1,driver.Strip.Sheet.Ready);
            Assert.Zero(Now.Parts.Single().Volume);
            var body = loop.Parts.Bodies.Single();
            foreach (bool low in new[] {false,true,false})
            {
                loop.SetLowDetail(low);
                Assert.AreEqual(.000016f,body.Mesh.bounds.max.z*body.Renderer.transform.localScale.z,.000001f);
            }
        }

        [Test]
        public void WideShoulderKeepsItsTweezerGapOnLowDetail()
        {
            var site = Place(OnFace(new Vector3(.028f,.008f,0),Vector3.back,4),3);
            var s = SkinSettings.Default;
            s.Size = 1;
            var accepted = Prepare(new[]{site},s);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,accepted,Limits,.0002f,this,s),loop.ProfileError);
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            loop.Navigate(Site.Position,.008f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            var key = Now.Parts.Single().Key;
            var clock = loop.Session.Timeline;
            clock.Push(.01,new Drive(key,ToolCode.VidalNeedle,action:ActionKind.Confirm));
            clock.Push(.1,new Drive(key,ToolCode.Fingers,p:1));
            clock.Push(1.225,new Drive(key,ToolCode.Fingers,action:ActionKind.Release));
            Show(1.3);
            var current = Now;
            var part = current.Parts.Single();
            var shape = loop.Session.ShapeFor(4);
            Assert.IsTrue(part.Linked && part.AccessB);
            Assert.AreEqual(.875,part.Path,1e-6);
            var high = driver.Tweezers.Profile(part,shape);
            Assert.Greater(Vector3.Distance(high.Left,high.Right),.0016f);
            // Test the visibility boundary as well as the cut. The low polygon
            // silhouette must not expose a tip behind this same shoulder.
            bool[] VisibleTips()
            {
                var samples = new bool[2*81];
                var mid = (high.Left+high.Right)*.5f;
                for (int i=0;i<samples.Length;i++)
                {
                    var p = i<81 ? high.Left : high.Right;
                    p += (p-mid).normalized*((i%81-40)*.000005f);
                    samples[i] = driver.Tweezers.PadClear(key,Site.Position+Site.Rotation*p);
                }
                return samples;
            }
            var visible = VisibleTips();
            CollectionAssert.Contains(visible,true);
            CollectionAssert.Contains(visible,false);
            foreach (bool low in new[] {true,false})
            {
                loop.SetLowDetail(low);
                var actual = driver.Tweezers.Profile(part,shape);
                Assert.AreEqual(Vector3.Distance(high.Left,high.Right),
                    Vector3.Distance(actual.Left,actual.Right),1e-9f);
                Assert.AreEqual(high,actual);
                CollectionAssert.AreEqual(visible,VisibleTips());
                Assert.AreSame(current,Now);
            }
        }

        [Test]
        public void ElasticityChangesDeflectionAndReturnButNotTheInput()
        {
            var point = OnFace(new Vector3(.032f,-.038f,0),Vector3.back,4);
            var right = Vector3.Cross(point.Normal,Vector3.up).normalized;
            float pressure = 0, priorDeflection = float.MaxValue, priorReturn = float.MaxValue;
            foreach (float elasticity in new[] {0f,.5f,1f})
            {
                var s = SkinSettings.Default;
                s.Elasticity = elasticity;
                Assert.IsTrue(driver.TryStart(s, out var result),result.Reason);
                loop.SetCorrection(Vector2.zero,1);
                Assert.IsTrue(loop.SelectZone("jaw"));
                loop.Camera.aspect = 9f/16;
                loop.Navigate(point.Position,.024f,true);
                for (int i=0; i<60; i++) loop.Tick(1f/30);
                Select(ToolKind.Fingers);
                void Pair(Phase phase,double at,float radius)
                {
                    router.Handle(8,phase,Pixel(point.Position-right*radius),at);
                    router.Handle(2,phase,Pixel(point.Position+right*radius),at);
                    Show(at);
                }
                Pair(Phase.Began,.01,.004f);
                for (int i=1;i<=6;++i)
                    Pair(Phase.Moved,.01+i/30d,Mathf.Lerp(.004f,.0033f,i/6f));
                Show(.45);
                Assert.IsTrue(driver.LastPose?.Valid,driver.Fingers.LastRejection);
                float load = driver.LastPose.Value.Factors[0];
                if (elasticity==0) pressure = load;
                Assert.AreEqual(pressure,load,.002f);
                Assert.Positive(load);
                loop.Tick(.5f);
                float depth = loop.Skin.GetVector("_PadA").w;
                Assert.Positive(depth);
                Assert.Less(depth,priorDeflection);
                Pair(Phase.Ended,.46,.0033f);
                loop.Tick(.04f);
                float remaining = loop.Skin.GetVector("_PadA").w/depth;
                Assert.That(remaining,Is.InRange(0f,.99f));
                Assert.Less(remaining,priorReturn);
                loop.Tick(1.5f);
                Assert.Zero(loop.Skin.GetVector("_PadA").w);
                Assert.Zero(loop.Skin.GetVector("_PadB").w);
                Assert.Zero(loop.Skin.GetVector("_PadMid").w);
                Assert.Zero(Now.Score);
                priorDeflection = depth;
                priorReturn = remaining;
            }
        }

        void Select(ToolKind tool)
        {
            router.SelectTool(tool);
            router.SetMode(GestureMode.Tool);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        void StartLoop()
        {
            Select(ToolKind.Loop);
            router.Handle(1,Phase.Began,Pixel(Site.Position),2);
        }

        void SplitBundle()
        {
            Assert.IsTrue(loop.SelectZone("forehead"));
            loop.Navigate(Site.Position,.016f,true);
            for (int i=0; i<60; i++) loop.Tick(1f/30);
            var grip = driver.Tweezers.Profile(Now.Parts[0],loop.Session.ShapeFor(4));
            var start = Site.Position + Site.Rotation*((grip.Left+grip.Right)*.5f);
            var up = loop.transform.InverseTransformDirection(loop.Camera.transform.up);
            Select(ToolKind.Tweezers);
            void Move(Phase phase, double at, float rise)
            {
                router.Handle(1,phase,Pixel(start+up*rise),at);
                Show(at);
            }
            Move(Phase.Began,.1,0);
            for (int i=1; i<=6; ++i)
            {
                Move(Phase.Moved,.1+i/30d,0);
                Capture("08",i-1);
            }
            Move(Phase.Moved,.60,.0009f);
            Capture("08",6);
            Move(Phase.Moved,.72,.002f);
            Capture("08",7);
            Show(1.48);
            Assert.AreEqual(Owner.Jaws,Now.Parts[0].Owner);
            Assert.IsTrue(Now.Parts[1].Linked);
            Assert.AreEqual(Now.Parts[0].Key,Now.SplitAfter.Single());
            Assert.Zero(Now.Score);
        }

        [TestCase(1)]
        [TestCase(8)]
        public void SameAnchorsThroughDetailChange(int kind)
        {
            Open(Place(loop.Control(kind==1 ? 2 : 25),kind));
            if (kind==1)
            {
                StartLoop();
                for (int i=0; i<8; ++i)
                {
                    Show(2.05+.08*i);
                    Capture("01",i);
                }
                Show(2.68);
                Assert.IsTrue(loop.LoopVisible);
                Assert.That(Now.Parts.Single().Path,Is.InRange(.47,.53));
            }
            else SplitBundle();
            CompareLevels(kind==1 ? "01" : "08");
            if (kind!=1) return;

            router.Handle(1,Phase.Ended,Pixel(Site.Position),2.69);
            Show(2.7);
            Assert.IsFalse(loop.LoopVisible);
            var retained = Now.Parts.Single();
            Assert.IsTrue(retained.Linked && retained.Path is >0 and <1);
            loop.enabled = false;
            loop.enabled = true;
            loop.Tick(0);
            Assert.AreEqual(retained,Now.Parts.Single());
            Assert.IsTrue(loop.Parts.Bodies.Single().Renderer.enabled);
            CompareLevels("held");
        }

        [Test]
        public void TissueCargoKeepsTheSameTriangleAfterDetailAndZoneChange()
        {
            Open(Place(loop.Control(2)));
            StartLoop();
            router.Handle(1,Phase.Ended,Pixel(Site.Position),2.95);
            Show(2.95);
            var seat = loop.Session.ScheduledLandings.Single();
            var point = new Vector3(seat.PointM.X,seat.PointM.Y,seat.PointM.Z);
            Show(seat.At);
            Select(ToolKind.Tissue);
            router.Handle(2,Phase.Began,Pixel(point),seat.At+.1);
            Show(seat.At+.1);
            Assert.AreEqual(Owner.Tissue,Now.Parts.Single().Owner);
            var mount = Now.Mounts.Single();
            Assert.GreaterOrEqual(mount.Triangle,0);
            Assert.AreEqual(Now.Parts.Single().Key,mount.Key);
            Assert.AreEqual((1,1),(Now.Score,Now.CollectedCount));
            // The score changes on pickup. Wait for the short transfer to the
            // actual triangle of the cloth before changing its mesh quality.
            Show(seat.At+.4);
            CompareLevels("cargo");
            router.Handle(2,Phase.Ended,Pixel(point),seat.At+.5);
            Show(seat.At+.5);
            Show(seat.At+4.45);
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Show(seat.At+4.7);
            loop.SetLowDetail(true);
            Assert.IsFalse(loop.Parts.Bodies.Single().Renderer.enabled);
            Assert.IsTrue(loop.SelectZone("nose"));
            Select(ToolKind.Tissue);
            router.Handle(3,Phase.Began,Pixel(point),seat.At+5);
            Show(seat.At+5.1);
            loop.SetLowDetail(false);
            Assert.IsTrue(loop.Parts.Bodies.Single().Renderer.enabled);
            Assert.AreEqual(mount,Now.Mounts.Single());
            CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.Landed,EventKind.Collected},
                loop.Session.Transitions.Select(t => t.Event));
        }

        void CompareLevels(string series)
        {
            var before = Now;
            var keysBefore = before.Parts.Select(p => p.Key).ToArray();
            var anchors = (Site.Position,Site.Normal,Site.Target.Triangle,Site.Target.Weights);
            var events = loop.Session.Transitions.ToArray();
            var mounts = before.Mounts.ToArray();
            var original = loop.Parts.Bodies.ToDictionary(b => b.State.Key);
            var positions = original.ToDictionary(kv => kv.Key, kv => kv.Value.Renderer.localToWorldMatrix);
            var high = original.Values.Sum(b => b.Mesh.vertexCount);
            var pose = driver.LastPose;
            var material = loop.Parts.Material;
            int emitted = 0;
            void Observe(Transition change, Snapshot current, Feedback cue) => ++emitted;
            loop.Session.TransitionRecorded += Observe;
            try
            {
                int frame = series is "01" or "08" ? 8 : 0;
                foreach (bool low in new[] {false,true,false,true,true,false})
                {
                    loop.SetLowDetail(low);
                    Assert.AreEqual(low,loop.Appearance.LowDetail);
                    Assert.AreSame(before,Now);
                    Assert.AreSame(Now,loop.Presentation.Current);
                    Assert.AreEqual(pose,driver.LastPose);
                    Assert.AreEqual(anchors,(Site.Position,Site.Normal,Site.Target.Triangle,Site.Target.Weights));
                    Assert.AreSame(material,loop.Parts.Material);
                    var bodies = loop.Parts.Bodies.OrderBy(b => b.State.Key.Part).ToArray();
                    var keysAfter = bodies.Select(b => b.State.Key).ToArray();
                    CollectionAssert.AreEqual(keysBefore,keysAfter);
                    CollectionAssert.AreEqual(before.Parts,bodies.Select(b => b.State));
                    CollectionAssert.AreEqual(mounts,Now.Mounts);
                    CollectionAssert.AreEqual(events,loop.Session.Transitions);
                    Assert.Zero(emitted);
                    var visible = loop.GetComponentsInChildren<MeshRenderer>()
                        .Where(r => r.enabled && r.name.StartsWith($"Skin {Now.Run}/")).ToArray();
                    CollectionAssert.AreEquivalent(bodies.Select(b => b.Renderer),visible);
                    foreach (var b in bodies)
                    {
                        Assert.AreSame(original[b.State.Key],b);
                        Assert.Greater(b.Mesh.GetIndexCount(0),0);
                        Assert.AreSame(b.Mesh,b.Renderer.GetComponent<MeshFilter>().sharedMesh);
                        Assert.AreEqual(positions[b.State.Key],b.Renderer.localToWorldMatrix);
                    }
                    int vertices = bodies.Sum(b => b.Mesh.vertexCount);
                    if (low) Assert.Less(vertices,high);
                    else Assert.AreEqual(high,vertices);
                    Capture(series,frame++);
                }
            }
            finally { loop.Session.TransitionRecorded -= Observe; }
        }

        // Optional capture in PlayMode. The proof and gameplay cameras keep their
        // original projection. Each frame has one CSV row per part (two for 08).
        void Capture(string series,int frame)
        {
            string root = System.Environment.GetEnvironmentVariable("F10_CAPTURE");
            if (string.IsNullOrEmpty(root)) return;
            Directory.CreateDirectory(root);
            const int width = 540, height = 960;
            var inspection = new GameObject("F10 inspection").AddComponent<Camera>();
            inspection.CopyFrom(loop.Camera);
            inspection.enabled = false;
            var buffer = RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var active = RenderTexture.active;
            var pixels = new Texture2D(width,height,TextureFormat.RGB24,false);
            try
            {
                var n = Quaternion.AngleAxis(45,Site.Right)*Site.Normal;
                inspection.transform.SetPositionAndRotation(loop.transform.TransformPoint(Site.Position+n*.116f),
                    loop.transform.rotation*Quaternion.LookRotation(-n,-Vector3.Cross(n,Site.Right)));
                inspection.targetTexture = buffer;
                inspection.aspect = 9f/16;
                inspection.orthographic = true;
                inspection.orthographicSize = .0038f/inspection.aspect;
                inspection.nearClipPlane = .001f;
                inspection.farClipPlane = .4f;
                inspection.ResetProjectionMatrix();
                inspection.Render();
                RenderTexture.active = buffer;
                pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
                var api = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
                var bytes = (byte[])api.GetMethod("EncodeToPNG",new[]{typeof(Texture2D)}).Invoke(null,new object[]{pixels});
                string name = $"detail-{series}-{frame:D3}.png";
                File.WriteAllBytes(Path.Combine(root,name),bytes);
                string csv = Path.Combine(root,"detail.csv");
                if (!File.Exists(csv)) File.WriteAllText(csv,
                    "file,time,widthMm,angle,run,sequence,id,part,kind,tool,low,score,path,volume,owner,density,size,depth,hardness,elasticity,oil,tone,zone,seed\n");
                var s = driver.AppliedSettings;
                foreach (var p in Now.Parts)
                    File.AppendAllText(csv,System.FormattableString.Invariant(
                        $"{name},{loop.Session.Timeline.ActiveSeconds:R},7.6,45,{Now.Run},{Now.Sequence},{p.Key.Id},{p.Key.Part},{p.Kind},{router.SelectedTool},{loop.Appearance.LowDetail},{Now.Score},{p.Path:R},{p.Volume:R},{p.Owner},{s.Density},{s.Size},{s.Depth},{s.Hardness},{s.Elasticity},{s.Oil},{s.Tone},{p.Origin},{loop.Session.LayoutSeed}\n"));
            }
            finally
            {
                RenderTexture.active = active;
                inspection.targetTexture = null;
                RenderTexture.ReleaseTemporary(buffer);
                Object.Destroy(pixels);
                Object.Destroy(inspection.gameObject);
            }
        }
    }
}
#endif
