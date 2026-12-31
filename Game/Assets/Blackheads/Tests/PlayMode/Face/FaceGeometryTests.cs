#if UNITY_EDITOR
using System.Collections;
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
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class FaceGeometryTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        Camera trial, secondCamera;
        TextAsset export;
        ToolDriver driver;
        CharacterProfile profile;
        SkinCatalog catalog;
        GestureRouter router;
        string Hash => loop.Layout.Support.SupportHash;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            export = AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json");
            trial = new GameObject("K7 geometry camera").AddComponent<Camera>();
            trial.CopyFrom(loop.Camera);
            trial.enabled = false;
            router = driver.GetComponent<GestureInput>().Router;
            profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            catalog = new SkinCatalog(export,loop.Character.MeshVersion,loop.Rest.sharedMesh);
            Physics.SyncTransforms();
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            if (trial) Object.Destroy(trial.gameObject);
            if (secondCamera) Object.Destroy(secondCamera.gameObject);
        }

        FaceGeometry Create(params Placement[] sites)
        {
            Assert.IsTrue(loop.TryCreateGeometry(export,sites,SkinSettings.Default,trial,
                out var geometry,out int failedId,out var reason),$"{failedId}: {reason}");
            return geometry;
        }

        FaceGeometry Second(params Placement[] sites)
        {
            secondCamera = new GameObject("Independent K7 trial").AddComponent<Camera>();
            secondCamera.CopyFrom(trial);
            secondCamera.enabled = false;
            Assert.IsTrue(loop.TryCreateGeometry(export,sites,SkinSettings.Default,secondCamera,
                out var geometry,out int failedId,out var reason),$"{failedId}: {reason}");
            return geometry;
        }

        [Test]
        public void CamerasCannotBeSharedBetweenConcurrentReplays()
        {
            using var first = Create();
            var a = AnchorOf(loop.Control(25));
            Assert.IsTrue(first.TryAim(a,.016f,Vector2.zero));
            var projection = trial.projectionMatrix;
            var view = trial.worldToCameraMatrix;
            Assert.IsFalse(loop.TryCreateGeometry(export,System.Array.Empty<Placement>(),SkinSettings.Default,trial,
                out _,out _,out var reason));
            Assert.IsNotEmpty(reason);
            using var other = Second();
            Assert.IsTrue(other.TryAim(AnchorOf(loop.Control(52)),.024f,Vector2.zero));
            Assert.AreEqual(view,trial.worldToCameraMatrix);
            Assert.AreEqual(projection,trial.projectionMatrix);
            first.Dispose();
            using var reuse = Create();
            Assert.IsTrue(reuse.TryAim(a,.016f,Vector2.zero));
        }

        [Test]
        public void RejectsProbeUnderLiveHeadOrWithClippedSupport()
        {
            trial.transform.SetParent(loop.SkinFilter().transform,false);
            var view = trial.worldToCameraMatrix;
            Assert.IsFalse(loop.TryCreateGeometry(export,System.Array.Empty<Placement>(),SkinSettings.Default,trial,
                out _,out _,out _));
            Assert.AreEqual(view,trial.worldToCameraMatrix);
            trial.transform.SetParent(null);
            trial.nearClipPlane = .2f;
            Assert.IsFalse(loop.TryCreateGeometry(export,System.Array.Empty<Placement>(),SkinSettings.Default,trial,
                out _,out _,out _));
        }

        static Anchor AnchorOf(NoseLayout.Target target) => new(target.Triangle,target.Weights);

        [Test]
        public void ProbeDoesNotChangeLiveState()
        {
            var initial = driver.Current;
            var view = driver.View;
            var jaw = loop.Control(52);
            var anchor = AnchorOf(jaw);
            using var geometry = Create();
            Assert.IsTrue(geometry.TryAim(anchor,.024f,Vector2.zero));
            Assert.AreSame(initial,driver.Current);
            Assert.AreEqual(view,driver.View);
            Assert.Less(Vector3.Distance(trial.transform.position,
                loop.transform.TransformPoint(jaw.Position+jaw.Normal*.116f)),.00001f);
        }

        [Test]
        public void CameraLimitsMatchLiveView()
        {
            Assert.IsTrue(loop.SelectZone("jaw"));
            using var g = Create();
            foreach (var id in new[]{52,57})
            {
                var target = loop.Control(id);
                var a = AnchorOf(target);
                var area = new Footprint(a,new[]{new[]{target.Position}},.0002f);
                foreach (float width in new[]{.0076f,.024f,.046f})
                {
                    loop.Navigate(target.Position,width,true);
                    Assert.IsTrue(g.TryAim(a,width,Vector2.zero));
                    Assert.IsTrue(g.Check(area).Valid);
                    Assert.Less(Vector3.Distance(loop.Camera.transform.position,trial.transform.position),.00001f);
                    Assert.AreEqual(loop.Camera.fieldOfView,trial.fieldOfView,.01f);
                }
                Assert.IsTrue(g.TryAim(a,.024f,new Vector2(25,0)));
                Assert.IsTrue(g.Check(area).Valid);
                var before = trial.worldToCameraMatrix;
                Assert.IsFalse(g.TryAim(a,.0461f,Vector2.zero));
                Assert.IsFalse(g.TryAim(a,.0075f,Vector2.zero));
                Assert.IsFalse(g.TryAim(a,.024f,new Vector2(40,0)));
                Assert.IsFalse(g.TryAim(AnchorOf(loop.Control(id+3)),.024f,Vector2.zero));
                Assert.AreEqual(before,trial.worldToCameraMatrix);
            }
        }

        [Test]
        public void RejectsLiveCameraAndInvalidLayout()
        {
            var old = driver.View;
            var a = AnchorOf(loop.Control(25));
            var shape = catalog.Shapes()[0];
            var p = new Placement(4,"forehead",a,4,.0004f,Hash,shape);
            var settings = SkinSettings.Default;
            Assert.IsFalse(loop.TryCreateGeometry(export,new[]{p},settings,loop.Camera,out _,out _,out _));
            Assert.IsFalse(loop.TryCreateGeometry(null,new[]{p},settings,trial,out _,out _,out _));
            var projection = trial.projectionMatrix;
            projection.m02 = .2f;
            trial.projectionMatrix = projection;
            Assert.IsFalse(loop.TryCreateGeometry(export,new[]{p},settings,trial,out _,out _,out _));
            trial.ResetProjectionMatrix();
            foreach (var bad in new[]{
                new Placement(4,"forehead",a,4,.0004f,"stale",shape),
                new Placement(4,"jaw",a,4,.0004f,Hash,shape),
                new Placement(4,"forehead",new Anchor(-1,Vector3.zero),4,.0004f,Hash,shape),
                new Placement(4,"forehead",a,4,.0004f,Hash,new Shape(.0007,.5))})
            {
                Assert.IsFalse(loop.TryCreateGeometry(export,new[]{bad},settings,trial,out var g,out int id,out var reason));
                Assert.IsNull(g);
                Assert.AreEqual(4,id);
                Assert.IsNotEmpty(reason);
            }
            Assert.AreEqual(old,driver.View);
        }

        // These drives only open the control layout. Input below uses the real T6 and T9 handlers.
        public bool Replay(in RouteStep step,in PartState part,Snapshot current,out Drive drive,out Mount? mount)
        {
            drive = new Drive(part.Key,step.Tool,p:1,c:1,t:1,
                action:step.Tool==ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = null;
            return part.Linked;
        }

        Placement Open(int kind)
        {
            var target = loop.Control(25);
            var zone = "forehead";
            if (kind is 2 or 3)
            {
                zone = "left-cheek";
                Assert.IsTrue(loop.Rest.Raycast(new Ray(new Vector3(.028f,.008f,-.065f),Vector3.forward),out var hit,.2f));
                target = new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding{
                    triangle=hit.triangleIndex,weights=hit.barycentricCoordinate });
            }
            var a = AnchorOf(target);
            var u = Vector3.Cross(target.Normal,Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(target.Normal,u);
            Vector3[] Box(Vector3 p) => new[]{p+u+v,p+u-v,p-u-v,p-u+v};
            var area = new Footprint(a,new[]{Box(target.Position)},.0002f);
            var opposed = new Footprint(a,new[]{Box(target.Position+u*1.6f),Box(target.Position-u*1.6f)},.0002f);
            trial.orthographic = true;
            trial.orthographicSize = .090f;
            trial.aspect = 1;
            trial.transform.SetPositionAndRotation(new Vector3(0,.033f,-.116f),Quaternion.identity);
            trial.nearClipPlane = .001f;
            trial.farClipPlane = .4f;
            var route = kind == 1
                ? new Route(4,new RouteStep(ToolCode.Loop,0,3,trial,area,area))
                : new Route(4,new RouteStep(ToolCode.VidalNeedle,0,3,trial,area),
                    new RouteStep(kind == 3 ? ToolCode.Fingers : ToolCode.Loop,0,3,trial,kind == 3 ? opposed : area,area));
            var site = new Placement(4,zone,a,4,(float)catalog[kind].radiusM,Hash,catalog.Shapes()[kind-1],route);
            var limits = new ScrapeLimits(Hash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,new[]{site},limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(zone));
            loop.Navigate(target.Position,.018f,true);
            router.SelectTool(kind == 1 ? ToolKind.Loop : ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            loop.Tick(1f/60);
            CopyView();
            return site;
        }

        void CopyView()
        {
            trial.CopyFrom(loop.Camera);
            trial.enabled = false;
            trial.transform.SetPositionAndRotation(loop.Camera.transform.position,loop.Camera.transform.rotation);
        }

        void Touch(Phase phase,double at,Vector3 position)
        {
            var pixel = loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(position));
            router.Handle(1,phase,pixel,at);
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        // Obtain the very same UseGrips implementation that the isolated T6
        // handler supplies before it installs the Face callbacks.
        System.Func<PartState,Shape,JawSection> Grips(FaceGeometry g) => Grips(g,trial,loop,profile);

        internal static System.Func<PartState,Shape,JawSection> Grips(FaceGeometry g,Camera trial,
            LoopView loop,CharacterProfile profile)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            trial.gameObject.SetActive(false);
            var temp = Object.Instantiate(prefab,trial.transform).GetComponent<ToolDriver>();
            try
            {
                var input = temp.GetComponent<GestureInput>();
                var control = profile.CreateSession(loop.Rest,input.Router);
                temp.Bind(input,control,loop.Rest,trial,control.Layout.Support);
                temp.Tweezers.UseGrips(g.Catalog.Grips,g.Catalog.LandingRadius);
                return temp.Tweezers.Profile;
            }
            finally
            {
                temp.Unbind();
                temp.gameObject.SetActive(false);
                trial.gameObject.SetActive(true);
                Object.Destroy(temp.gameObject);
            }
        }

        [TestCase(2)]
        [TestCase(3)]
        public void NeedleVisibilityMatchesLiveView(int kind)
        {
            var placement = Open(kind);
            var site = loop.Site(4);
            var point = site.Position+(kind == 3 ? .000125f*site.Right-.000372f*site.Down :
                .00024f*site.Right-.00015f*site.Down);
            using var g = Create(placement);
            Assert.IsTrue(g.Reset(driver.Current,Grips(g)));
            Touch(Phase.Began,.01,point);
            driver.AdvanceTo(.11);
            loop.Tick(1f/60);
            var pose = driver.LastPose.Value;
            Assert.AreEqual(4,pose.Key?.Id);
            Assert.IsTrue(g.Restore(driver.Current,.11));
            Assert.IsTrue(SkinParts.NeedleClear(loop,pose,driver.Current,out float gap));
            Assert.IsTrue(g.NeedleClear(pose,out float trialGap));
            Assert.AreEqual(gap,trialGap,1e-8f);
            trial.transform.Rotate(0,180,0);
            Assert.IsFalse(g.NeedleClear(pose));
            Assert.IsTrue(driver.NeedleClear(pose));
            CopyView();
            Touch(Phase.Ended,.42,point);
            var part = driver.Current.Parts[0];
            Assert.IsTrue(part.AccessB);
            Assert.IsTrue(g.Restore(driver.Current,.42));
            Assert.IsFalse(g.NeedleClear(pose));
            Assert.IsFalse(driver.NeedleClear(pose));
            var tool = kind == 2 ? ToolCode.Loop : ToolCode.Fingers;
            loop.Session.Timeline.Push(.5,new Drive(part.Key,tool,1));
            loop.Session.Timeline.Push(kind == 2 ? .95 : 1,new Drive(part.Key,tool,action:ActionKind.Release));
            driver.AdvanceTo(1.2);
            loop.Tick(1f/60);
            Assert.IsTrue(g.Restore(driver.Current,1.2));
            part = driver.Current.Parts[0];
            Assert.Positive(part.Path);
            var section = g.Profile(part,placement.Shape);
            Assert.Positive(section.LandingRadiusM);
            Assert.AreEqual(driver.Tweezers.Profile(part,placement.Shape),section);
        }

        [Test]
        public void TweezerGripAndLandingMatchLiveView()
        {
            var placement = Open(1);
            var site = loop.Site(4);
            using var g = Create(placement);
            var initial = driver.Current;
            var grips = Grips(g);
            Assert.IsTrue(g.Reset(initial,grips));
            var rot = Quaternion.AngleAxis(8,-site.Down)*Quaternion.AngleAxis(-35,site.Right);
            var n = rot*site.Normal;
            loop.Camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(site.Position+n*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-n,rot*(-site.Down)));
            CopyView();
            Touch(Phase.Began,0,site.Position);
            Touch(Phase.Ended,.68,site.Position);
            var now = driver.Current;
            var part = now.Parts[0];
            Assert.That(part.Path,Is.InRange(.42,.60));
            Assert.IsTrue(g.Restore(now,.68));
            var section = driver.Tweezers.Profile(part,placement.Shape);
            Assert.Positive(section.LandingRadiusM);
            Assert.AreEqual(section,g.Profile(part,placement.Shape));
            Assert.AreEqual(default(JawSection),g.Profile(initial.Parts[0],placement.Shape));
            var offset = (section.Right-section.Left).normalized*.000060f;
            var left = site.Position+site.Rotation*(section.Left-offset);
            var right = site.Position+site.Rotation*(section.Right+offset);
            Assert.IsTrue(driver.Tweezers.PadClear(part.Key,left));
            Assert.IsTrue(driver.Tweezers.PadClear(part.Key,right));
            Assert.IsTrue(g.PadClear(part.Key,left));
            Assert.IsTrue(g.PadClear(part.Key,right));
            Assert.IsTrue(PartLanding.Find(loop,site,part.Key,now,1,out var live));
            Assert.IsTrue(g.TryFindLanding(part.Key,1,out var seat));
            Assert.AreEqual(live.Triangle,seat.Triangle);
            Assert.AreEqual(live.PointM,seat.PointM);
            CollectionAssert.AreEqual(live.FootprintM,seat.FootprintM);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            int accepted = 0;
            for (int i=0;i<100;i++)
                if (g.PadClear(part.Key,left) && g.PadClear(part.Key,right)) accepted++;
            timer.Stop();
            Assert.AreEqual(100,accepted);
            TestContext.WriteLine($"100 pairs of PadClear on forehead 25, path={part.Path}: {timer.Elapsed.TotalMilliseconds:F3} ms");
            var normal = Quaternion.AngleAxis(-24,-site.Down)*site.Normal;
            loop.Camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(site.Position+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,-site.Down));
            CopyView();
            Assert.IsFalse(g.PadClear(part.Key,left));
            Assert.IsTrue(g.PadClear(part.Key,right));
            Assert.AreEqual(driver.Tweezers.PadClear(part.Key,left),g.PadClear(part.Key,left));
            Assert.IsTrue(g.Reset(initial,grips));
            Assert.IsFalse(g.PadClear(part.Key,left));
            Assert.IsTrue(g.Restore(now,.68));
            Assert.AreEqual(section,g.Profile(part,placement.Shape));
            Assert.IsFalse(g.PadClear(part.Key,left));
            Assert.IsTrue(g.PadClear(part.Key,right));
            Assert.AreSame(now,driver.Current);
        }

        [Test]
        public void GeometryQueriesRespectNeighbourAndScheduledSeat()
        {
            var target = loop.Control(25);
            var sibling = loop.Control(26);
            var a = AnchorOf(target);
            var free = new Placement(4,"forehead",a,4,.0004f,Hash,catalog.Shapes()[0]);
            var occupied = new Placement(7,"forehead",AnchorOf(sibling),7,.00034f,Hash,catalog.Shapes()[7]);
            using var alone = Create(free);
            using var pair = Second(occupied,free);
            var t = new SessionTarget(4,1,"forehead",1,free.Shape);
            var single = LoopSession.CreateTools(new[]{t},42);
            var both = LoopSession.CreateTools(new[]{t,new SessionTarget(7,8,"forehead",2,occupied.Shape)},42);
            var original = both.Current;
            var key = both.Current.Parts[0].Key;
            var singleKey = single.Current.Parts[0].Key;
            Assert.IsTrue(alone.Reset(single.Current));
            Assert.IsTrue(pair.Reset(both.Current));
            Assert.IsTrue(alone.TryAim(a,.024f,Vector2.zero));
            Assert.IsTrue(pair.TryAim(a,.024f,Vector2.zero));
            var x = Vector3.Cross(sibling.Normal,Vector3.up).normalized*.00025f;
            var y = Vector3.Cross(sibling.Normal,x);
            Vector3[] Square(Vector3 p) => new[]{p+x,p+y,p-x,p-y};
            var start = Square(sibling.Position+sibling.Normal*.00003f);
            var sweep = new Footprint(a,new[]{start},.0002f,new[]{start});
            Assert.IsTrue(alone.SeatClear(singleKey,sweep));
            Assert.IsFalse(pair.SeatClear(key,sweep));
            Assert.IsTrue(alone.SeatClear(singleKey,sweep));
            Assert.IsFalse(pair.SeatClear(singleKey,sweep));
            Assert.IsFalse(pair.SeatClear(key,default));
            Assert.IsTrue(pair.TryFindLanding(key,2,out var seat));
            both.Timeline.Push(0,new Drive(key,ToolCode.Loop,p:1,c:1));
            both.Timeline.Flush(1.5);
            Assert.AreEqual(Owner.InFlight,both.Current.Parts[0].Owner);
            Assert.IsTrue(both.TryLand(seat));
            Assert.IsTrue(pair.Restore(both.Current,1.5,both.ScheduledLandings));
            Assert.IsFalse(pair.TryFindLanding(key,2,out _));
            Assert.IsFalse(pair.Restore(both.Current,1.5,new[]{default(LandingData)}));
            Assert.IsFalse(pair.TryFindLanding(key,2,out _),"An invalid restore must preserve the reservation.");
            both.Timeline.Flush(2);
            Assert.IsTrue(pair.Restore(both.Current,2));
            Assert.AreEqual(Owner.Landed,pair.Current.Parts[0].Owner);
            Assert.IsFalse(pair.TryFindLanding(key,3,out _));
            Assert.IsTrue(pair.Reset(original));
            Assert.IsTrue(pair.TryFindLanding(key,2,out var replay));
            Assert.AreEqual(seat.PointM,replay.PointM);
            CollectionAssert.AreEqual(seat.FootprintM,replay.FootprintM);
            Assert.AreEqual(Owner.Target,pair.Current.Parts[0].Owner);
            pair.Dispose();
            Assert.IsFalse(pair.SeatClear(key,sweep));
            Assert.IsFalse(pair.TryAim(a,.024f,Vector2.zero));
        }

        [Test]
        public void InvalidKnotOrReleaseDoesNotOverwritePoseHistory()
        {
            var a = AnchorOf(loop.Control(25));
            var p = new Placement(4,"forehead",a,4,.00034f,Hash,catalog.Shapes()[7]);
            var t = new SessionTarget(4,8,"forehead",2,p.Shape);
            var first = LoopSession.CreateTools(new[]{t},42);
            var second = LoopSession.CreateTools(new[]{t},42);
            using var g = Create(p);
            var initial = first.Current;
            Assert.IsTrue(g.Reset(initial));
            var key = initial.Parts[0].Key;
            ToolPose Knot(PartKey k,double at,int count) => new(k.Run,at,ToolCode.Tweezers,k,Vector3.zero,
                Vector3.back,Vector3.right,new Vector3[count],new[]{.5f,.2f,.3f,.0005f},0,0,true);
            g.Observe(Knot(key,.8,1));
            Assert.IsTrue(g.Restore(initial,.1),"Malformed pose advanced the clock.");
            g.Observe(Knot(key,.2,4));
            Assert.IsFalse(g.Restore(initial,.15));
            Assert.IsFalse(g.Restore(initial,.2,null,Knot(second.Current.Parts[0].Key,.2,4)));
            Assert.IsTrue(g.Restore(initial,.2));
            Assert.IsTrue(g.Reset(initial));
            Assert.IsTrue(g.Restore(initial,.05));
        }

        [Test]
        public void ProbeContextsAreIndependent()
        {
            var a = AnchorOf(loop.Control(25));
            var p = new Placement(4,"forehead",a,4,.00034f,Hash,catalog.Shapes()[7]);
            var t = new SessionTarget(4,8,"forehead",2,p.Shape);
            var first = LoopSession.CreateTools(new[]{t},42);
            var second = LoopSession.CreateTools(new[]{t},42);
            var live = driver.Current;
            var renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            var filter = loop.SkinFilter();
            var mesh = filter.sharedMesh;
            using var g = Create(p);
            using var other = Second(p);
            Assert.IsTrue(g.TryAim(a,.016f,Vector2.zero));
            var grips = Grips(g);
            var initial = first.Current;
            Assert.IsTrue(g.Reset(initial,grips));
            Assert.IsTrue(other.Reset(second.Current,grips));
            Assert.IsFalse(g.Restore(second.Current,0));
            Assert.IsFalse(other.Restore(initial,0));
            var one = initial.Parts[0];
            var two = second.Current.Parts[1];
            var section = g.Profile(one,p.Shape);
            Assert.Positive(section.LandingRadiusM);
            var sibling = other.Profile(two,p.Shape);
            Assert.Positive(sibling.LandingRadiusM);
            Assert.AreNotEqual(section.Left,sibling.Left);
            Assert.IsFalse(g.PadClear(two.Key,loop.Control(25).Position));
            first.Timeline.Push(0,new Drive(one.Key,ToolCode.Tweezers,t:1,c:1));
            first.Timeline.Flush(.8);
            Assert.AreEqual(Owner.Jaws,first.Current.Parts[0].Owner);
            Assert.IsTrue(g.Restore(first.Current,.8));
            Assert.AreEqual(default(JawSection),g.Profile(one,p.Shape));
            Assert.AreEqual(sibling,g.Profile(first.Current.Parts[1],p.Shape));
            Assert.AreEqual(sibling,other.Profile(two,p.Shape));
            Assert.IsTrue(g.Reset(initial,grips));
            Assert.AreEqual(section,g.Profile(one,p.Shape));
            Assert.AreSame(live,driver.Current);
            Assert.AreSame(mesh,filter.sharedMesh);
            CollectionAssert.AreEquivalent(renderers,Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None));
        }
    }
}
#endif
