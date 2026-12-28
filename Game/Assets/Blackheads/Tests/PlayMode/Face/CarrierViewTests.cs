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
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class CarrierViewTests
    {
        const string Folder = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;
        SkinCatalog catalog;
        CharacterProfile source;
        NoseLayout.Target tip;
        SkinParts skin;
        Mesh rest;
        int finger;
        Camera proofCamera;
        readonly List<ToolPose> poses = new();
        Snapshot Now => driver.Current;
        TissueView Tissue => loop.GetComponent<TissueView>();
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));
        PartState Part(int id) => Now.Parts.Single(p => p.Key.Id == id);
        SkinParts.Body Body(int id) => skin.Bodies.Single(b => b.State.Key.Id == id);

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            router = driver.GetComponent<GestureInput>().Router;
            rest = loop.Rest.sharedMesh;
            source = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Folder+"ToolsProfile.asset");
            catalog = new SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"SkinShapes.json"),
                loop.Character.MeshVersion,rest);
            tip = loop.Control(2);
            Physics.SyncTransforms();
            Assert.IsEmpty(Now.Parts);
            loop.SetCorrection(Vector2.zero,1);
            proofCamera = new GameObject("K7 rest view").AddComponent<Camera>();
            proofCamera.CopyFrom(loop.Camera);
            proofCamera.enabled = false;
            proofCamera.aspect = 1;
            Aim(proofCamera,Vector3.zero,Vector3.back,.150f);
        }

        [TearDown]
        public void Close()
        {
            if (proofCamera) Object.Destroy(proofCamera.gameObject);
            if (driver) driver.Posed -= Trace;
            StopRecording();
            poses.Clear();
            sequences.Clear();
        }

        // Calibrated test ray. The separate inspection camera never reaches T1.
        void Aim(Camera camera,Vector3 center,Vector3 normal,float width)
        {
            camera.orthographic = true;
            camera.orthographicSize = width*.5f/camera.aspect;
            camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(center+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,Vector3.up));
            camera.nearClipPlane = .001f;
            camera.farClipPlane = .4f;
        }

        void Send(Phase phase,double at,Vector3 position)
        {
            if (phase == Phase.Began) ++finger;
            router.Handle(finger,phase,Pixel(position),at);
        }

        void Show(double at,float dt = 1f/60)
        {
            driver.AdvanceTo(at);
            loop.Tick(dt);
        }

        void Select(ToolKind kind)
        {
            router.SelectTool(kind);
            router.SetMode(GestureMode.Tool);
        }

        [Test]
        public void LoopRestsOnAllDriverSamples()
        {
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.4);
            var pose = driver.LastPose.Value;
            Assert.IsTrue(pose.Valid && loop.LoopVisible);
            Assert.AreEqual(96,pose.Points.Length);
            Assert.AreEqual(pose.Factors[2],loop.Skin.GetVector("_Contact").w,1e-6f);
            Assert.Less(pose.Points.Select((p,i) => Vector3.Distance(p,loop.Rim.Contacts[i])).Max(),1e-7f);
            var mesh = loop.Rim.Mesh;
            var anchors = new List<Vector3>();
            mesh.GetUVs(1,anchors);
            var vertices = mesh.vertices;
            for (int i = 0; i < 96; i++)
            {
                Assert.Less(Vector3.Distance(vertices[16*i+12],pose.Points[i]),1e-7f);
                Assert.Less(Vector3.Distance(anchors[16*i+12],pose.Points[i]),1e-7f);
            }
            Send(Phase.Ended,2.5,tip.Position);
            Show(2.5);
            Assert.IsFalse(loop.LoopVisible);
            Assert.Zero(loop.Pressure);
        }

        [Test]
        public void TissueShowsOnAValidContactWithoutLegacyInput()
        {
            Select(ToolKind.Tissue);
            Send(Phase.Began,2,tip.Position);
            Show(2.2);
            Assert.IsTrue(driver.LastPose?.Valid);
            Assert.IsTrue(Tissue.Visible);
            Assert.IsFalse(Tissue.enabled);
            Assert.IsEmpty(driver.GetComponentsInChildren<TissueInput>());
        }

        [Test]
        public void LastBladeSectionSurvivesReleaseInOneFrame()
        {
            Select(ToolKind.Spatula);
            driver.Posed += Trace;
            Send(Phase.Began,2,tip.Position-Vector3.right*.001f);
            Send(Phase.Ended,2.08,tip.Position+Vector3.right*.001f);
            Show(2.08);
            Assert.IsTrue(poses.Any(p => p.Blade.HasValue && p.Valid));
            Assert.IsTrue(loop.Blade != null && loop.Blade.Visible);
            Assert.IsEmpty(driver.GetComponentsInChildren<SpatulaInput>());
        }

        // Synthetic K7 proof on the real rest mesh. Player gestures below always go through ToolDriver.
        sealed class Probe : IPathProbe
        {
            public bool Replay(in RouteStep step,in PartState part,Snapshot snapshot,out Drive drive,out Mount? mount)
            {
                drive = new Drive(part.Key,step.Tool,p:part.Kind == 10 ? 0 : 1,t:1,c:1,freeCorner:true);
                mount = step.Tool == ToolCode.Strip
                    ? new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX)
                    : new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity);
                return part.Linked;
            }
        }

        Placement Site(int id,NoseLayout.Target target,string zone,Shape shape)
        {
            var a = new Anchor(target.Triangle,target.Weights);
            var x = Vector3.Cross(target.Normal,Vector3.up).normalized*.0004f;
            var y = Vector3.Cross(target.Normal,x);
            var p = target.Position;
            var area = new Footprint(a,new[]{new[]{p+x+y,p+x-y,p-x-y,p-x+y}},.0002f);
            var tool = shape.Kind == 1 ? ToolCode.Vacuum : ToolCode.Spatula;
            var route = shape.Kind == 8 ? new Route(id,new RouteStep(ToolCode.Strip,0,3,proofCamera,area),
                new RouteStep(ToolCode.Strip,1,3,proofCamera,area)) : new Route(id,new RouteStep(tool,0,3,proofCamera,area));
            return new Placement(id,zone,a,id,.0004f,loop.Layout.Support.SupportHash,shape,route);
        }

        void Open(params Placement[] sites)
        {
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(source,catalog,sites,limits,0,new Probe()),
                loop.ProfileError ?? "No binding between verified F3 placements and the active ToolsV2 driver.");
            skin = loop.Parts;
            Assert.AreSame(skin.Session,loop.Character);
            Assert.AreSame(driver.Current,loop.Session.Current);
            Assert.AreSame(rest,loop.Rest.sharedMesh);
            loop.SetCorrection(Vector2.zero,1);
            poses.Clear();
            sequences.Clear();
            driver.Posed += Trace;
            StartRecording();
        }

        Vector3 Pos(int id) => loop.Site(id).Position;
        Vector3 X(float mm) => tip.Position + Vector3.Cross(tip.Normal,Vector3.up).normalized*(mm*.001f);
        static Vector3 Local(System.Numerics.Vector3 p) => new(p.X,p.Y,p.Z);

        void Sweep(Vector3 from,Vector3 to,double at,double duration)
        {
            Select(ToolKind.Spatula);
            Send(Phase.Began,at,from);
            Send(Phase.Ended,at+duration,to);
            Show(at+duration);
        }

        [Test]
        public void OneStepOneOwnerAfterRestart()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.68);
            var progress = Part(4).Path;
            Assert.That(progress,Is.InRange(.47,.53));
            loop.Tick(.25f);
            int duplicateSteps = Part(4).Path == progress ? 0 : 1;
            Show(2.96);
            Assert.AreEqual(Owner.InFlight,Part(4).Owner);
            Assert.IsTrue(Body(4).Renderer.enabled);
            var stale = loop.Session.ScheduledLandings.Single();
            loop.RestartSession();
            Assert.AreNotEqual(stale.Key.Run,Now.Run);
            int staleAccepts = driver.Register(stale) ? 1 : 0;
            Send(Phase.Ended,.1,tip.Position);
            Show(.2);
            Assert.IsEmpty(Now.Landings);
            Assert.Zero(Now.Score);
            Assert.IsNotNull(driver.BladeProfile);
            Assert.IsNotNull(driver.BladeCarrier);
            Assert.IsNotNull(driver.TissueCarrier);
            Assert.AreEqual(Owner.Target,Now.Parts.Single().Owner);
            int extraViews = loop.GetComponentsInChildren<MeshRenderer>().Count(r => r.enabled &&
                r.name.StartsWith("Skin "))-1;
            Assert.AreEqual((0,0,0),(staleAccepts,duplicateSteps,extraViews));
        }

        [Test]
        public void LandingPrecedesFirstPickupEvenAfterCompleted()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Ended,2.95,tip.Position);
            Show(2.95);
            Assert.AreEqual(Owner.InFlight,Part(4).Owner);
            Assert.AreEqual((1,0,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            var seat = loop.Session.ScheduledLandings.Single();
            double at = seat.At;
            var point = Local(seat.PointM);
            var target = new NoseLayout.Surface(rest).Resolve(new NoseLayout.Binding
                { id=4,triangle=seat.Triangle,weights=Local(seat.Weights) });
            Assert.Less(Vector3.Distance(point,target.Position),1e-6f);
            Assert.AreEqual(catalog.Landing(1).Count,seat.FootprintM.Count);
            var sequence = Now.Sequence;
            loop.enabled = false;
            loop.enabled = true;
            driver.Posed += Trace;
            Assert.AreEqual(sequence,Now.Sequence);
            Assert.AreEqual(1,loop.Session.ScheduledLandings.Count());
            Select(ToolKind.Tissue);
            Send(Phase.Began,at-.14,point);
            Send(Phase.Ended,at-.1,point);
            Show(at-.1);
            Shot("early");
            Assert.IsEmpty(Now.Mounts);
            Assert.AreEqual(Owner.InFlight,Part(4).Owner);
            Show(at-.00001);
            var before = Body(4).Renderer.transform.localPosition;
            Show(at);
            Assert.AreEqual(Owner.Landed,Part(4).Owner);
            Assert.AreEqual(at,Now.Landings.Single().At,1e-9);
            Assert.Less(Vector3.Distance(before,Body(4).Renderer.transform.localPosition),.00001f);
            Shot("settled");
            Assert.IsFalse(driver.Register(seat));
            Assert.IsFalse(driver.TissueCarrier(Part(4).Key,new Vector2(.01f,0),out _));
            Assert.IsEmpty(Now.Mounts);
            Send(Phase.Began,at+.1,point);
            Show(at+.1);
            Assert.AreEqual(Owner.Tissue,Part(4).Owner);
            Assert.AreEqual(1,Now.CollectedCount);
            var mount = Now.Mounts.Single();
            Assert.AreEqual(0,mount.Slot);
            Assert.GreaterOrEqual(mount.Triangle,0);
            Assert.AreEqual(1,mount.Weights.X+mount.Weights.Y+mount.Weights.Z,1e-5);
            Assert.IsTrue(Body(4).Renderer.enabled);
            Shot("accepted");
            var pickup = poses.Single(p => p.PickupKeys.Length == 1);
            Assert.AreEqual(17,pickup.Points.Length);
            Assert.AreEqual(mount.Key,pickup.PickupKeys.Single());
            Assert.AreEqual(loop.Session.Transitions.Last().At,pickup.At,1e-9);
            Send(Phase.Ended,at+.2,point);
            Show(at+.2);
            Show(at+4.45);
            Assert.IsTrue(Tissue.Visible && Body(4).Renderer.enabled);
            Send(Phase.Began,at+4.5,point);
            Send(Phase.Ended,at+4.6,point);
            Show(at+4.6);
            Assert.AreEqual(1,Now.CollectedCount);
            Assert.AreEqual(mount,Now.Mounts.Single());
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            skin.SetLowDetail(true);
            Show(at+4.7);
            Assert.IsFalse(Body(4).Renderer.enabled);
            Assert.IsTrue(loop.SelectZone("nose"));
            skin.SetLowDetail(false);
            loop.enabled = false;
            loop.enabled = true;
            driver.Posed += Trace;
            Select(ToolKind.Tissue);
            Send(Phase.Began,at+5,point);
            Show(at+5.1);
            Assert.IsTrue(Body(4).Renderer.enabled);
            Assert.AreEqual(mount,Now.Mounts.Single());
            CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.Landed,EventKind.Collected},
                loop.Session.Transitions.Select(t => t.Event));
        }

        [TestCase(-.001,0)]
        [TestCase(0,0)]
        [TestCase(.001,1)]
        public void CancelOnLoopLimitWithNoIntermediateFrame(double offset,int score)
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Canceled,2.93+offset,tip.Position);
            Show(3);
            Assert.AreEqual(score,Now.Score);
            Assert.AreEqual(score == 0,Part(4).Linked);
            Assert.IsFalse(loop.LoopVisible);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReenterFromCommittedGroup(bool restart)
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            var session = loop.Session;
            session.GroupCommitted += Rebind;
            void Rebind(Snapshot current)
            {
                session.GroupCommitted -= Rebind;
                if (restart) loop.RestartSession();
                else { loop.enabled = false; loop.enabled = true; }
            }
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.97);
            Assert.AreSame(loop.Session.Current,Now);
            Assert.AreEqual(restart,loop.Session != session);
            Assert.AreEqual(restart ? 0 : 1,Now.Score);
            Assert.IsFalse(loop.LoopVisible);
            Assert.AreEqual(1,driver.GetComponentsInChildren<VacuumInput>().Length);
            Show(3.3);
            Assert.AreEqual(restart ? 0 : 1,Now.Landings.Count);
        }

        Placement[] Roster(int denied = 0,Shape? blocked = null)
        {
            var diagnostic = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Folder+"Character.asset")
                .CreateSession(loop.Rest,new GestureRouter());
            var result = new List<Placement>();
            for (int i = 0; i < diagnostic.Layout.Count; i++)
            {
                var t = diagnostic.Layout[i];
                Assert.IsTrue(diagnostic.TryGetPoreZone(t.Id,out var zone));
                result.Add(Site(t.Id,t,zone,t.Id == denied ? blocked ?? new Shape(.001,.8,false,.0008) : catalog.Shapes()[0]));
            }
            return result.ToArray();
        }

        Vector3 Cheek(int side,float x) => new(side*x*.001f,.00808f,-.0045f);

        void FaceCheek(int side)
        {
            Select(ToolKind.Spatula);
            Aim(loop.Camera,Cheek(side,19),Vector3.back,.030f);
        }

        int ShadowCount() => loop.GetComponentsInChildren<MeshFilter>()
            .Single(f => f.sharedMesh == loop.Blade.Geometry.Mesh).GetComponent<MeshRenderer>()
            .sharedMaterial.GetVectorArray("_Tray").Count(v => v.z > 0 && v.w > 0);

        int[] TrayIds() => Enumerable.Range(0,loop.Blade.Count).Select(loop.Blade.Id).ToArray();

        [TestCase(1,false)]
        [TestCase(-1,true)]
        [TestCase(1,true)]
        [TestCase(-1,false)]
        public void BladeShowsOnlyCommittedParts(int side,bool reverse)
        {
            int stopped = side == 1 ? 9 : 19;
            Open(Roster(stopped));
            FaceCheek(side);
            var begin = Cheek(side,reverse ? 25 : 13);
            var end = Cheek(side,reverse ? 13 : 25);
            Sweep(begin,end,2,.08);
            CollectionAssert.AreEqual(new[]{stopped+1},TrayIds());
            Assert.IsTrue(Part(stopped).Linked && Body(stopped).Renderer.enabled);
            Assert.AreEqual(ResidueKind.None,Part(stopped).Residue);
            Assert.AreEqual(Owner.Tray,Body(stopped+1).State.Owner);
            Assert.AreEqual((1,1,21),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Sweep(end,begin,2.2,.08);
            Assert.AreEqual((1,1,21),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Select(ToolKind.Loop);
            Aim(loop.Camera,Pos(stopped),loop.Site(stopped).Normal,.016f);
            Send(Phase.Began,3,Pos(stopped));
            Send(Phase.Ended,3.8,Pos(stopped));
            Show(3.8);
            Assert.That(Part(stopped).Path,Is.InRange(.29,.99));
            Assert.IsTrue(Part(stopped).Linked);
            FaceCheek(side);
            Sweep(begin,end,4,.08);
            CollectionAssert.AreEqual(new[]{stopped+1,stopped},TrayIds());
            Assert.AreEqual((2,2,20),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsTrue(Body(stopped).Renderer.enabled);
            Assert.IsEmpty(Now.Landings);
            Assert.IsFalse(loop.Session.Transitions.Any(t => t.After == Owner.InFlight));
        }

        [Test]
        public void FourTrayBodiesSurviveHidingAndRebind()
        {
            Open(Roster());
            FaceCheek(1);
            Sweep(Cheek(1,13),Cheek(1,25),2,.08);
            FaceCheek(-1);
            Sweep(Cheek(-1,13),Cheek(-1,25),2.2,.08);
            var ids = new[]{9,10,19,20};
            CollectionAssert.AreEqual(ids,TrayIds());
            CollectionAssert.AreEqual(new[]{0,1,2,3},Now.Mounts.Select(m => m.Slot));
            Assert.AreEqual(4,ids.Select(id => Body(id).Renderer.transform.localPosition).Distinct().Count());
            Show(2.45,.16f);
            Shot("four",19,Body(19).Renderer.transform.localPosition);
            Assert.AreEqual(4,ShadowCount());
            var mounts = Now.Mounts.ToArray();
            Select(ToolKind.Loop);
            Show(2.5);
            Assert.IsTrue(ids.All(id => !Body(id).Renderer.enabled));
            loop.enabled = false;
            loop.enabled = true;
            driver.Posed += Trace;
            Sweep(Cheek(-1,25),Cheek(-1,13),3,.08);
            Assert.IsTrue(ids.All(id => Body(id).Renderer.enabled));
            CollectionAssert.AreEqual(mounts,Now.Mounts);
            Assert.AreEqual(4,Now.Score);
        }

        Placement Background(byte kind)
        {
            var ray = loop.Camera.ScreenPointToRay(Pixel(X(2.6f)));
            Assert.IsTrue(loop.Rest.Raycast(ray,out var sample,loop.Camera.farClipPlane));
            return new Placement(kind,"nose",new Anchor(sample.triangleIndex,sample.barycentricCoordinate),
                98,.00045f,loop.Layout.Support.SupportHash);
        }

        [Test]
        public void ActiveFilamentNeckAndResidue()
        {
            var shape = catalog.Shapes()[8];
            Open(Site(4,tip,"nose",shape),Background(9));
            Assert.AreEqual(Vector3.zero,driver.BladeProfile(Part(4),shape,loop.Site(4).Right).CenterOffsetM);
            Shot("portion");
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.55);
            Shot("flow");
            Show(2.95);
            Assert.That(Part(4).Neck,Is.InRange(.1,.8));
            Shot("neck");
            double stop = 2.95 + shape.SecondSeconds*(1-Part(4).Neck)-.001;
            Send(Phase.Ended,stop,tip.Position);
            Show(stop);
            Assert.IsTrue(Part(4).Linked);
            Shot("thread");
            Sweep(X(-.4f),X(.4f),4,.008);
            Assert.AreEqual(Owner.Tray,Part(4).Owner);
            Assert.AreEqual(ResidueKind.FaintFill,Part(4).Residue);
            Show(4.22,.16f);
            Shot("portion-tray",4,Body(4).Renderer.transform.localPosition);
            Show(4.75,.7f);
            Shot("faint");
            Sweep(X(-.4f),X(.4f),5,.016);
            Assert.AreEqual((1,1,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.AreEqual(1,loop.Blade.Count);
        }

        [Test]
        public void FlakeRequiresOpeningAndLeavesTexture()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[9]),Background(10));
            // All three strokes start at the exported free edge. A rejected stroke leaves it in place.
            float edge = FlakeCenter(0).x*1000;
            Shot("flake");
            Select(ToolKind.Spatula);
            Send(Phase.Began,2,X(edge+.08f));
            Send(Phase.Moved,2.15,X(edge));
            Show(2.15);
            Assert.Greater(loop.Skin.GetVector("_Blade").w,0);
            Shot("against");
            Send(Phase.Ended,2.3,X(edge-.08f));
            Show(2.3);
            Assert.AreEqual(.2,Part(4).Path,1e-7);
            Send(Phase.Began,2.4,X(edge-.08f));
            Send(Phase.Moved,2.4005,X(edge));
            Show(2.4005);
            Assert.AreEqual(1,loop.Skin.GetVector("_Blade").w,1e-5f);
            Shot("force");
            Send(Phase.Ended,2.401,X(edge+.08f));
            Show(2.401);
            Assert.AreEqual(.2,Part(4).Path,1e-7);
            Send(Phase.Began,2.5,X(edge-.08f));
            Send(Phase.Moved,2.85,X(edge+.01333333f));
            Show(2.85);
            Assert.IsTrue(Part(4).Linked && Part(4).Path > .2);
            Shot("curl");
            Send(Phase.Ended,3.1,X(edge+.08f));
            Show(3.1);
            Show(3.32,.16f);
            Shot("open",4,Body(4).Renderer.transform.localPosition);
            Show(4,.7f);
            Shot("texture");
            Sweep(X(2.5f),X(2.7f),4.1,.4);
            Assert.AreEqual(Owner.Tray,Part(4).Owner);
            Assert.AreEqual(ResidueKind.Texture,Part(4).Residue);
            Assert.AreEqual((1,1,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
        }
        // Only the unavailable T6 gesture is synthetic. K3 decides the release.
        PartKey[] ReleasePair()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[7]));
            var keys = Now.Parts.Select(p => p.Key).ToArray();
            Assert.AreEqual(2,keys.Length);
            foreach (var key in keys)
            {
                loop.Session.Timeline.Push(.1,new Drive(key,ToolCode.Tweezers,p:1,t:1,c:1,distanceM:.01,
                    distanceAfterBM:.01,intervalSeconds:2));
                loop.Session.Timeline.Push(2.1,new Drive(key,ToolCode.Tweezers,action:ActionKind.Release));
            }
            Show(2);
            Assert.IsTrue(Now.Parts.All(p => p.Owner == Owner.Jaws));
            Assert.IsEmpty(Now.Landings);
            return keys;
        }

        [Test]
        public void RetryAfterTheSupportReturnsWithoutAnotherInput()
        {
            ReleasePair();
            Aim(loop.Camera,tip.Position,tip.Normal,.0004f);
            Show(2.15);
            Assert.IsTrue(Now.Parts.All(p => p.Owner == Owner.InFlight));
            Assert.IsEmpty(loop.Session.ScheduledLandings);
            Show(2.9);
            Assert.IsEmpty(Now.Landings);
            Aim(loop.Camera,tip.Position,tip.Normal,.03f);
            Show(3);
            var seats = loop.Session.ScheduledLandings.ToArray();
            Assert.AreEqual(2,seats.Length);
            foreach (var seat in seats) Assert.AreEqual(3+14d/60,seat.At,1e-9);
            Show(3.21);
            Assert.IsEmpty(Now.Landings);
            Show(3.4);
            Assert.AreEqual(2,Now.Landings.Count);
            Assert.IsTrue(Now.Parts.All(p => p.Owner == Owner.Landed));
            Select(ToolKind.Tissue);
            Send(Phase.Began,4,Local(seats[0].PointM));
            Send(Phase.Moved,4.1,Local(seats[1].PointM));
            Show(4.1);
            Assert.AreEqual((1,2,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
        }

        [Test]
        public void LandingShadowFollowsTheBodyAndClearsOnPickup()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Ended,2.95,tip.Position);
            Show(3.3);
            var point = Local(Now.Landings.Single().PointM);
            var restPoints = new List<Vector3>();
            var finish = new List<Vector4>();
            skin.Surface.GetUVs(1,restPoints);
            float Occlusion()
            {
                skin.Surface.GetUVs(3,finish);
                float max = 0;
                for (int i = 0; i < restPoints.Count; ++i)
                    if ((restPoints[i]-point).sqrMagnitude < 4.9e-7f)
                        max = Mathf.Max(max,finish[i].z);
                return max;
            }
            float onSkin = Occlusion();
            TestContext.WriteLine(System.FormattableString.Invariant($"Contact shade {onSkin:R}"));
            Assert.Greater(onSkin,.1f);
            Show(3.5);
            Assert.AreEqual(onSkin,Occlusion(),1e-5f);
            Select(ToolKind.Tissue);
            Send(Phase.Began,4,point);
            Show(4.32);
            Assert.AreEqual(Owner.Tissue,Part(4).Owner);
            Assert.Less(Occlusion(),.03f);
        }

        // Synthetic T6 release only. K3 schedules real flights and T3 performs one live sweep.
        [TestCase(false)]
        [TestCase(true)]
        public void PairOfGroupsIsCollectedInOrderWithoutDuplicatingTheId(bool samePoint)
        {
            var keys = ReleasePair();
            Show(2.15);
            Assert.IsTrue(Now.Parts.All(p => p.Owner == Owner.InFlight));
            Show(2.5);
            Assert.AreEqual(2,Now.Landings.Count);
            var first = Local(Now.Landings[0].PointM);
            var second = Local(Now.Landings[1].PointM);
            Select(ToolKind.Tissue);
            Shot("pair-landing");
            // Stress geometry only in the second case. Both pickup decisions still belong to T3.
            var bind = driver.TissueCarrier;
            if (samePoint) driver.TissueCarrier = (PartKey key,Vector2 uv,out Mount mount) =>
                bind(key,Vector2.zero,out mount);
            Send(Phase.Began,3,first);
            Send(Phase.Moved,3.05,second);
            Show(3.05);
            Assert.AreEqual((1,2,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            CollectionAssert.AreEqual(keys,Now.Mounts.Select(m => m.Key));
            CollectionAssert.AreEqual(keys,poses.SelectMany(p => p.PickupKeys));
            Assert.AreEqual(samePoint ? 1 : 2,Now.Mounts.Select(m => m.LocalM).Distinct().Count());
            Send(Phase.Ended,3.4,second);
            Show(3.4);
            Show(7.65);
            Assert.AreEqual(2,skin.Bodies.Count(b => b.Renderer.enabled));
            Shot("pair-cloth",4,skin.Bodies.First().Renderer.transform.localPosition);
            Assert.AreEqual(2,skin.Bodies.Select(b => b.Renderer.transform.localPosition).Distinct().Count());
            if (samePoint)
            {
                var anchor = Now.Mounts[0];
                Tissue.Resolve(new TissueAnchor(anchor.Triangle,Local(anchor.Weights)),out var normal);
                var depths = skin.Bodies.Select(b => b.Mesh.vertices.Select(v => Vector3.Dot(normal,
                    loop.transform.InverseTransformPoint(b.Renderer.transform.TransformPoint(v)))).ToArray()).ToArray();
                float gap = Mathf.Max(depths[1].Min()-depths[0].Max(),depths[0].Min()-depths[1].Max());
                TestContext.WriteLine(System.FormattableString.Invariant($"Stack clearance {gap*1000:R} mm"));
                Assert.Greater(gap,0);
            }
            loop.enabled = false;
            loop.enabled = true;
            driver.Posed += Trace;
            Show(7.8);
            Assert.AreEqual(2,Now.Mounts.Count);
            Assert.IsTrue(skin.Bodies.All(b => !b.Renderer.enabled));
        }

        [Test]
        public void RejectedLayoutKeepsTheBoundSurfaceAndHeldGesture()
        {
            var site = Site(4,tip,"nose",catalog.Shapes()[0]);
            Open(site);
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.2);
            var session = loop.Session;
            Assert.IsFalse(loop.TryOpenTools(source,catalog,new[]{site,site},default,0,new Probe()));
            Assert.AreSame(session,loop.Session);
            Assert.AreSame(skin,loop.Parts);
            Assert.IsTrue(loop.GetComponentsInChildren<MeshFilter>().Any(f => f.sharedMesh == skin.Surface));
            Show(2.7);
            Assert.That(Part(4).Path,Is.GreaterThan(.49));
        }

        // Derive the probe from the exported jaws independently of the blade profile.
        Vector3 FlakeCenter(double travel)
        {
            var g = catalog.Grips(10).Single(g => g.Part == 0 && g.Travel == travel);
            return (g.Left+g.Right)*.5f;
        }

        void PrepareFlake(double u)
        {
            var shape = catalog.Shapes()[9];
            Open(Site(4,tip,"nose",shape));
            Select(ToolKind.Spatula);
            // Synthetic K3 preparation only. The probe itself uses the actual ToolDriver.
            var key = Part(4).Key;
            double path = shape.InitialFree + u*(1-shape.InitialFree);
            double release = .01 + (path-shape.InitialFree)*shape.FirstSeconds;
            loop.Session.Timeline.Push(.01,new Drive(key,ToolCode.Spatula,t:1,c:1,freeCorner:true),
                driver.BladeCarrier(key));
            loop.Session.Timeline.Push(release,new Drive(key,ToolCode.Spatula,action:ActionKind.Release));
            Show(1);
            Assert.AreEqual(path,Part(4).Path,1e-6);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FlakeProfileInterpolatesBetweenGrips(bool sparse)
        {
            // In the synthetic variant only the in-memory grip table skips one sample.
            if (sparse) catalog[10].grips = catalog[10].grips.Where(g => g.u != .625).ToArray();
            PrepareFlake(.5625);
            var site = loop.Site(4);
            var section = driver.BladeProfile(Part(4),site.Shape,site.Right);
            var expected = sparse ? (3*FlakeCenter(.5)+FlakeCenter(.75))*.25f
                                  : (FlakeCenter(.5)+FlakeCenter(.625))*.5f;
            Assert.Less(Vector3.Distance(site.Rotation*expected,section.CenterOffsetM),1e-9f);
        }

        // A missing grip must not silently restore contact at the anchor.
        [Test]
        public void FlakeWithoutGripHasNoBladeContact()
        {
            catalog[10].grips = System.Array.Empty<Grip>();
            PrepareFlake(.5);
            Sweep(X(-.08f),X(.08f),2,.004);
            Assert.IsTrue(poses.Any(p => p.Valid && p.Blade.HasValue));
            Assert.IsFalse(poses.Any(p => p.Blade.HasValue && p.Points.Length > 2));
            Assert.AreEqual(.6,Part(4).Path,1e-6);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FlakeGripProbe(bool atCorner)
        {
            PrepareFlake(.5);
            var grip = FlakeCenter(.5);
            float x = grip.x*1000;
            Assert.AreEqual(-.626628f,x,.0001f);
            var key = Part(4).Key;
            float center = atCorner ? x : 0;
            var section = driver.BladeProfile(Part(4),loop.Session.ShapeFor(4),loop.Site(4).Right);
            Assert.Greater(Vector3.Dot(section.Opening,loop.Site(4).Right),.99f);
            Shot("half");
            Sweep(X(center-.08f),X(center+.08f),2,.004);
            Shot("probe");
            var hits = poses.Count(p => p.Blade.HasValue && p.Points.Length > 2);
            TestContext.WriteLine(System.FormattableString.Invariant(
                $"Grip x={center:R} mm, radius={section.RadiusM*1000:R}, hits={hits}, path={Part(4).Path:R}"));
            Assert.IsTrue(poses.Any(p => p.Valid && p.Blade.HasValue));
            Assert.AreEqual(atCorner,hits > 0);
            if (atCorner) Assert.Greater(Part(4).Path,.600001);
            else Assert.AreEqual(.6,Part(4).Path,1e-6);
            Assert.Less(Vector3.Distance(loop.Site(4).Rotation*grip,section.CenterOffsetM),1e-9f);
            Assert.AreEqual(key,Part(4).Key);
            Assert.Zero(Now.Score);
            Assert.AreEqual(Owner.Target,Body(4).State.Owner);
            Assert.AreEqual(Part(4).Path,Body(4).State.Path);
            Assert.IsEmpty(Now.Mounts);
        }
        [Test]
        public void LoopReleaseAndTissueSequence()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Shot("rest");
            Send(Phase.Began,2,tip.Position);
            Show(2);
            Shot("aim");
            Show(2.4);
            Shot("press");
            Show(2.68);
            Shot("partial");
            Send(Phase.Ended,2.681,tip.Position);
            Show(2.681);
            Shot("retained");
            Assert.IsTrue(Part(4).Linked && Part(4).Volume > .4);
            Select(ToolKind.Tissue);
            Send(Phase.Began,2.7,tip.Position);
            Show(2.79);
            Shot("denied");
            Assert.IsEmpty(Now.Mounts);
            Send(Phase.Ended,2.9,tip.Position);
            Show(2.9);
            Select(ToolKind.Loop);
            Send(Phase.Began,3,tip.Position);
            Show(3.2);
            double t = 3.2;
            while (Part(4).Linked && t < 4.5)
            {
                if (Part(4).Path > .97) break;
                Show(t += .005);
            }
            Assert.IsTrue(Part(4).Linked && Part(4).Path > .97);
            // The last linked sample on the same held ray, one millisecond before release.
            while (Part(4).Path < .998 && t < 4.5) Show(t += .001);
            Assert.IsTrue(Part(4).Linked);
            Shot("linked");
            while (Part(4).Linked && t < 4.5) Show(t += .001);
            Assert.AreEqual(Owner.InFlight,Part(4).Owner);
            Shot("free");
            var landing = loop.Session.ScheduledLandings.Single();
            var point = Local(landing.PointM);
            var at = landing.At;
            Send(Phase.Ended,t+.001,tip.Position);
            Show(at-.13);
            Shot("flight");
            Show(at-.001);
            Shot("before-L");
            Show(at);
            Assert.AreEqual(Owner.Landed,Part(4).Owner);
            Shot("L");
            Show(at+.001);
            Shot("after-L");
            Select(ToolKind.Tissue);
            Send(Phase.Began,at+.1,point);
            Show(at+.1);
            Shot("pickup");
            Assert.AreEqual(Owner.Tissue,Part(4).Owner);
            Send(Phase.Moved,at+.32,point+Vector3.right*.0008f);
            Show(at+.32);
            Shot("wipe");
            Send(Phase.Ended,at+.34,point+Vector3.right*.0008f);
            Show(at+.34);
            Show(at+.48);
            Shot("lift");
            Show(at+1.26);
            Shot("peel");
            Show(at+2.55);
            Shot("turn",4,Body(4).Renderer.transform.localPosition);
            Show(at+4.59);
            Shot("cloth",4,Body(4).Renderer.transform.localPosition);
            Send(Phase.Began,at+4.61,point);
            Show(at+4.72);
            Shot("next");
            Send(Phase.Ended,at+4.74,point);
            Show(at+4.74);
            Select(ToolKind.Loop);
            Show(at+4.85);
            Shot("hidden");
            skin.SetLowDetail(true);
            loop.enabled = false;
            loop.enabled = true;
            driver.Posed += Trace;
            Select(ToolKind.Tissue);
            // Unbind drains real active time. Rendering all twenty views of every
            // stage can take longer than the gesture itself on a slower machine.
            double again = System.Math.Max(at+5,loop.Session.Timeline.ActiveSeconds+.15);
            Send(Phase.Began,again,point);
            Show(again+.25);
            Shot("return");
            Send(Phase.Ended,again+.3,point);
            Show(again+.3);
            Show(again+4.55);
            Shot("restored",4,Body(4).Renderer.transform.localPosition);
            Assert.AreEqual((1,1,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsTrue(Body(4).Renderer.enabled);
        }

        [Test]
        public void MixedBladeSequence()
        {
            Open(Roster(9));
            FaceCheek(1);
            Shot("rest",9);
            Send(Phase.Began,2,Cheek(1,13));
            Show(2);
            Shot("aim",9);
            Send(Phase.Moved,2.0067,Cheek(1,14));
            Show(2.0067);
            Shot("contact",9);
            Assert.Greater(loop.Skin.GetVector("_Blade").w,0);
            Send(Phase.Moved,2.023,Cheek(1,16.45f));
            Show(2.023);
            Shot("refusal",9);
            Assert.AreEqual(0,loop.Blade.Count);
            Assert.IsEmpty(Now.Mounts);
            Assert.IsTrue(Body(9).Renderer.enabled);
            Assert.AreEqual(ResidueKind.None,Body(9).State.Residue);
            Assert.IsTrue(Part(9).Linked && Now.Score == 0);
            Send(Phase.Moved,2.064,Cheek(1,22.6f));
            Show(2.064);
            Shot("other",10);
            Assert.AreEqual(1,ShadowCount());
            Send(Phase.Ended,2.08,Cheek(1,25));
            Show(2.08);
            Show(2.83,.7f);
            Shot("behind",9);
            Assert.Zero(loop.Skin.GetVector("_Blade").w);
            Assert.IsTrue(Body(9).Renderer.enabled && !Body(10).Renderer.enabled);
            CollectionAssert.AreEqual(new[]{10},TrayIds());
            Select(ToolKind.Loop);
            Aim(loop.Camera,Pos(9),loop.Site(9).Normal,.016f);
            Send(Phase.Began,3,Pos(9));
            Show(3.78);
            Shot("partial",9);
            Send(Phase.Ended,3.8,Pos(9));
            Show(3.8);
            Shot("side",9);
            FaceCheek(1);
            Send(Phase.Began,4,Cheek(1,13));
            Send(Phase.Moved,4.004,Cheek(1,13.6f));
            Show(4.004);
            Shot("hook-before",9);
            Send(Phase.Moved,4.009,Cheek(1,14.35f));
            Show(4.009);
            Shot("hook",9);
            Send(Phase.Ended,4.02,Cheek(1,16));
            Show(4.02);
            Shot("tray",9,Body(9).Renderer.transform.localPosition);
            Assert.AreEqual(2,ShadowCount());
            Show(4.21,.16f);
            Shot("metal",9,Body(9).Renderer.transform.localPosition);
            CollectionAssert.AreEqual(new[]{10,9},TrayIds());
            Select(ToolKind.Loop);
            Show(4.3);
            Shot("hidden",9);
            Select(ToolKind.Spatula);
            skin.SetLowDetail(true);
            Send(Phase.Began,5,Cheek(1,13));
            Send(Phase.Moved,5.04,Cheek(1,16));
            Show(5.04);
            Show(5.2);
            Shot("return",9,Body(9).Renderer.transform.localPosition);
            Assert.AreEqual((2,2,20),(Now.Score,Now.CollectedCount,Now.RemainingCount));
        }

        [Test]
        public void CarrierRefusalPreservesTheTargetAndScore()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            var bind = driver.BladeCarrier;
            Assert.IsTrue(bind(Part(4).Key).HasValue);
            Assert.IsEmpty(Now.Mounts);
            int refused = 0;
            driver.BladeCarrier = key => { ++refused; return null; };
            Sweep(X(-1),X(1),2,.08);
            Assert.AreEqual(1,refused);
            Assert.AreEqual(Owner.Target,Body(4).State.Owner);
            Assert.AreEqual((0,0,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsEmpty(Now.Mounts);
            driver.BladeCarrier = bind;
            Sweep(X(-1),X(1),3,.08);
            Assert.AreEqual((1,1,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.AreEqual(Owner.Tray,Body(4).State.Owner);
            CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.Collected},
                loop.Session.Transitions.Select(t => t.Event));
        }

        [TestCase(-.1f,0)]
        [TestCase(0f,0)]
        [TestCase(.1f,1)]
        public void HookCancelAtTheRetainedEdge(float delta,int score)
        {
            Open(Site(4,tip,"nose",new Shape(.001,.8,false,.0008)));
            Aim(loop.Camera,tip.Position,tip.Normal,.015f);
            Sweep(X(-2),X(2),2,.05);
            Assert.Zero(Now.Score);
            Select(ToolKind.Loop);
            Send(Phase.Began,3,tip.Position);
            Send(Phase.Ended,3.8,tip.Position);
            Show(3.8);
            var prior = Part(4);
            var profile = driver.BladeProfile(prior,loop.Session.ShapeFor(4),loop.Site(4).Right);
            Assert.AreEqual(Vector3.zero,profile.CenterOffsetM);
            Assert.Greater(profile.ClearanceM,.0001f);
            // A tangent-plane offset misses the crossing timestamp on a curved face.
            // Solve the distance on the last (shorter than one T4 step) rest chord.
            Vector3 RestPoint(float mm)
            {
                var ray = loop.Camera.ScreenPointToRay(Pixel(X(mm)));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,loop.Camera.farClipPlane));
                return loop.transform.InverseTransformPoint(ray.GetPoint(hit.distance));
            }
            float stop = -profile.RadiusM*1000;
            float priorX = stop-.05f;
            var a = RestPoint(priorX);
            for (int i = 0; i < 4; ++i)
            {
                var b = RestPoint(stop);
                stop += 1000*(Vector3.Dot((b-a).normalized,Pos(4)-b)-profile.RadiusM);
            }
            var edge = X(stop + delta);
            Select(ToolKind.Spatula);
            Send(Phase.Began,4,X(-2));
            if (delta == 0) Send(Phase.Moved,4.019,X(priorX));
            Send(Phase.Moved,4.02,edge);
            Send(Phase.Canceled,4.02,edge);
            Show(4.2);
            Assert.AreEqual((score,score,score),(Now.Score,Now.CollectedCount,loop.Blade.Count));
            if (score == 0) Assert.AreEqual(prior,Part(4));
            else Assert.AreEqual(Owner.Tray,Body(4).State.Owner);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LastOfTwentyTwo(bool direct)
        {
            Open(Roster(direct ? 0 : 4));
            // Synthetic R11 prelude. K3 commits the other 21 crossings before the live gesture at ID 4.
            foreach (var p in Now.Parts.Where(p => p.Key.Id != 4))
                loop.Session.Timeline.Push(.5,new Drive(p.Key,ToolCode.Spatula,action:ActionKind.Cross,
                    centerCrossed:true),driver.BladeCarrier(p.Key));
            Show(1);
            Assert.AreEqual((21,21,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Sweep(X(-2),X(2),2,.05);
            if (direct)
            {
                Assert.AreEqual((22,22,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            }
            else
            {
                Assert.AreEqual((21,21,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
                Assert.IsFalse(loop.Session.Transitions.Any(t => t.Event == EventKind.Completed));
                Select(ToolKind.Loop);
                Send(Phase.Began,3,tip.Position);
                Send(Phase.Ended,4.6,tip.Position);
                Show(4.6);
                Assert.AreEqual((22,21,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
                var seat = Now.Landings.Single();
                Select(ToolKind.Tissue);
                Send(Phase.Began,5,Local(seat.PointM));
                Send(Phase.Ended,5.3,Local(seat.PointM));
                Show(5.3);
            }
            Sweep(X(-2),X(2),6,.05);
            Assert.AreEqual((22,22,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.AreEqual(1,loop.Session.Transitions.Count(t => t.Event == EventKind.Completed));
            Show(6.8,.7f);
            Shot("cleared");
            loop.RestartSession();
            Assert.AreEqual((0,0,22),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsEmpty(Now.Mounts);
            Assert.Zero(loop.Blade.Count);
        }

        // Synthetic K7 dimension variants. F3 only exports one mesh size per kind.
        // T4 uses its built-in gauge on Face02, without feeding mismatched shapes to F3.
        [TestCase(1,false,true)]
        [TestCase(-1,true,true)]
        [TestCase(1,true,false)]
        [TestCase(-1,false,false)]
        public void MixedDimensionsAtTheDriverBoundary(int side,bool reverse,bool deep)
        {
            int id = side == 1 ? 9 : 19;
            var shape = deep ? new Shape(.0014,.5,false,.0008) : new Shape(.001,.5,false,.001);
            var gauges = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            CharacterSession session = null;
            var result = source.TryStart(loop.Rest,router,Roster(id,shape),gauges,0,new Probe(),ref session);
            Assert.IsTrue(result.Valid,result.Reason);
            loop.enabled = false;
            driver.Bind(driver.GetComponent<GestureInput>(),session,loop.Rest,loop.Camera,session.Layout.Support);
            driver.SetCorrection(Vector2.zero,1);
            try
            {
                FaceCheek(side);
                var a = Cheek(side,reverse ? 25 : 13);
                var b = Cheek(side,reverse ? 13 : 25);
                Send(Phase.Began,2,a);
                Send(Phase.Ended,2.08,b);
                driver.AdvanceTo(2.08);
                Assert.AreEqual((1,1,21),(Now.Score,Now.CollectedCount,Now.RemainingCount));
                Assert.AreEqual(id+1,Now.Mounts.Single().Key.Id);
                Assert.AreEqual(Owner.Target,Part(id).Owner);
                Send(Phase.Began,2.2,b);
                Send(Phase.Ended,2.28,a);
                driver.AdvanceTo(2.28);
                Assert.AreEqual((1,1,21),(Now.Score,Now.CollectedCount,Now.RemainingCount));
                Select(ToolKind.Loop);
                var layout = session.Layout;
                var t = Enumerable.Range(0,layout.Count).Select(i => layout[i]).Single(x => x.Id == id);
                Aim(loop.Camera,t.Position,t.Normal,.016f);
                Send(Phase.Began,3,t.Position);
                Send(Phase.Ended,3.8,t.Position);
                driver.AdvanceTo(3.8);
                Assert.IsTrue(Part(id).Linked && Part(id).Path > 0);
                FaceCheek(side);
                Send(Phase.Began,4,a);
                Send(Phase.Ended,4.08,b);
                driver.AdvanceTo(4.08);
                CollectionAssert.AreEqual(new[]{id+1,id},Now.Mounts.Select(m => m.Key.Id));
                Assert.AreEqual((2,2,20),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            }
            finally { driver.Unbind(); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReenterFromPoseWithMovingCamera(bool restart)
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            loop.Tick(.02f);
            var view = loop.Camera.worldToCameraMatrix;
            Select(ToolKind.Spatula);
            var old = Now.Run;
            driver.Posed += Rebind;
            void Rebind(ToolPose pose)
            {
                driver.Posed -= Rebind;
                if (restart) loop.RestartSession();
                else { loop.enabled = false; loop.enabled = true; }
            }
            Send(Phase.Began,2,tip.Position);
            Show(2.1);
            Assert.AreEqual(restart,old != Now.Run);
            driver.Posed += Trace;
            Assert.AreSame(loop.Session.Current,Now);
            Assert.IsNotNull(driver.BladeProfile);
            Assert.IsNotNull(driver.TissueCarrier);
            Assert.IsNotNull(driver.BladeCarrier);
            Assert.IsFalse(loop.Blade.Visible);
            Select(ToolKind.Spatula);
            loop.Tick(.1f);
            Assert.AreEqual(view,loop.Camera.worldToCameraMatrix);
            Aim(loop.Camera,tip.Position,tip.Normal,.02f);
            Sweep(X(-1),X(1),3,.08);
            Assert.AreEqual((1,1,1),(loop.Blade.Count,Now.Score,Now.CollectedCount));
        }

        [Test]
        public void TissueCrossesTheStopInOneLongFrame()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Ended,2.96,tip.Position);
            Show(2.96);
            var seat = loop.Session.ScheduledLandings.Single();
            var point = Local(seat.PointM);
            Select(ToolKind.Tissue);
            Send(Phase.Began,seat.At-.08,point);
            Send(Phase.Moved,seat.At+.08,point);
            Show(seat.At+.09);
            Assert.AreEqual(Owner.Tissue,Part(4).Owner);
            Assert.AreEqual(1,Now.Mounts.Count);
            var landing = loop.Session.Transitions.Single(t => t.Event == EventKind.Landed);
            var pickup = loop.Session.Transitions.Single(t => t.Event == EventKind.Collected);
            Assert.AreEqual(seat.At,landing.At,1e-9);
            Assert.Greater(pickup.Sequence,landing.Sequence);
            Assert.GreaterOrEqual(pickup.At,landing.At);
            Assert.IsTrue(Body(4).Renderer.enabled);
        }

        [TestCase(-.001,0)]
        [TestCase(0,1)]
        [TestCase(.001,1)]
        public void ReleaseOnLoopLimitWithNoIntermediateFrame(double offset,int score)
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Ended,2.93+offset,tip.Position);
            Show(3);
            Assert.AreEqual(score,Now.Score);
            Assert.AreEqual(score == 0,Part(4).Linked);
            Assert.IsFalse(loop.LoopVisible);
        }

        // Synthetic geometry. Exercise the solver's two longitudinal contact bands
        // using the actual free F3 vertices and the orientation of a T3 mount.
        [Test]
        public void TissuePitchUsesBothEndsOfTheMeasuredBody()
        {
            Open(Site(4,tip,"nose",catalog.Shapes()[0]));
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Send(Phase.Ended,2.95,tip.Position);
            Show(3.3);
            var landing = Now.Landings.Single();
            Assert.IsTrue(driver.TissueCarrier(landing.Key,Vector2.zero,out var proposal));
            Assert.IsEmpty(Now.Mounts);
            var rotation = proposal.Rotation;
            var q = new Quaternion(rotation.X,rotation.Y,rotation.Z,rotation.W);
            var vertices = new List<Vector3>(Body(4).Mesh.vertices);
            var plug = new TissueDrape.Plug();
            var pivot = Tissue.Sheet.FitBody(0,q,vertices,ref plug);
            Assert.Less(vertices.Min(v => v.x)-pivot.x,.14f*plug.span);
            Assert.Greater(vertices.Max(v => v.x)-pivot.x,.85f*plug.span);
        }

        // Synthetic K6 restriction: the camera sees the anchor, not the entire free shape.
        [TestCase(5)]
        [TestCase(7)]
        [TestCase(10)]
        public void ValidCenterCannotAuthorizeAnInvisibleEdge(int kind)
        {
            var site = new SkinSite(catalog,tip,4,kind,4);
            Aim(loop.Camera,tip.Position,tip.Normal,.0004f);
            var origin = new Anchor(tip.Triangle,tip.Weights);
            var area = new Footprint(origin,new[]{new[]{tip.Position}},.0002f);
            Assert.IsTrue(new SupportQuery(loop.Rest,loop.Layout.Support).Check(area,loop.Camera).Valid);
            Assert.IsFalse(PartLanding.TrySeat(loop,site,new PartKey(Now.Run,4,0),Now,1,
                tip.Position,site.Right,out _));
        }
        // Opt in with -f4Album <new directory name> -f4Sha <commit>. No output on a normal suite run.
        string album,caseId;
        LoopSession recorded;
        readonly List<long> sequences = new();

        void Trace(ToolPose pose)
        {
            poses.Add(pose);
            sequences.Add(Now.Sequence);
        }
        Camera inspection;
        RenderTexture buffer;
        Texture2D pixels;
        System.Func<Texture2D,int,byte[]> encode;
        LoopDiagnostics diagnostics;
        EpisodeLog log;
        const int W = 900, H = 1600;
        static string Arg(string option)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args,option);
            return i < 0 ? null : args[i+1];
        }

        void StartRecording()
        {
            var folder = Arg("-f4Album");
            if (string.IsNullOrEmpty(folder)) return;
            Assert.IsTrue(folder.All(c => char.IsLetterOrDigit(c) || c == '-'));
            album = System.IO.Path.GetFullPath(Application.dataPath+"/../TestResults/F4/"+folder);
            System.IO.Directory.CreateDirectory(album);
            caseId = TestContext.CurrentContext.Test.Name.Replace("(","-").Replace(",","-").Replace(")","");
            recorded = loop.Session;
            diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            log = diagnostics.BeginEpisode(caseId,"F4-Face02",Arg("-f4Sha"),loop.Character);
            inspection = new GameObject("F4 inspection").AddComponent<Camera>();
            inspection.CopyFrom(loop.Camera);
            inspection.enabled = false;
            inspection.aspect = (float)W/H;
            buffer = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            inspection.targetTexture = buffer;
            pixels = new Texture2D(W,H,TextureFormat.RGB24,false);
            var conversion = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
            encode = (System.Func<Texture2D,int,byte[]>)conversion.GetMethod("EncodeToJPG",
                new[]{typeof(Texture2D),typeof(int)}).CreateDelegate(typeof(System.Func<Texture2D,int,byte[]>));
        }

        void StopRecording()
        {
            if (!inspection) return;
            diagnostics.EndEpisode();
            inspection.targetTexture = null;
            RenderTexture.ReleaseTemporary(buffer);
            Object.Destroy(pixels);
            Object.Destroy(inspection.gameObject);
            inspection = null;
            System.IO.File.Move(log.FilePath,album+"/"+caseId+".jsonl");
            Assert.IsFalse(log.Incomplete);
            using var events = System.IO.File.CreateText(album+"/"+caseId+".events.tsv");
            events.WriteLine("caseId\trun\tsequence\tat\tid\tpart\tevent\towner\tscore\tcollected\tremaining");
            foreach (var e in recorded.Transitions)
                events.WriteLine(System.FormattableString.Invariant(
                    $"{caseId}\t{e.Key.Run}\t{e.Sequence}\t{e.At:R}\t{e.Key.Id}\t{e.Key.Part}\t{e.Event}\t{e.After}\t{e.Score}\t{e.CollectedCount}\t{e.RemainingCount}"));
            Assert.AreEqual(poses.Count,sequences.Count);
            using var trace = System.IO.File.CreateText(album+"/"+caseId+".poses.tsv");
            trace.WriteLine("run\tat\ttool\tvalid\tid\tpart\tpoints\tpickups\tids\tcenter\tfactors\tcaseId\tgroupSequence");
            int index = 0;
            foreach (var p in poses)
            {
                string pickups = string.Join(",",p.PickupKeys.Select(k => k.Id+"/"+k.Part));
                string ids = p.Blade.HasValue ? string.Join(",",p.Blade.Value.Ids) : "";
                trace.WriteLine(System.FormattableString.Invariant(
                    $"{p.Run}\t{p.At:R}\t{p.Tool}\t{p.Valid}\t{p.Key?.Id}\t{p.Key?.Part}\t{p.Points.Length}\t{pickups}\t{ids}\t{p.Center:F8}\t{string.Join(",",p.Factors.Select(f => f.ToString("R",System.Globalization.CultureInfo.InvariantCulture)))}\t{caseId}\t{sequences[index++]}"));
            }
        }

        static string Matrix(Matrix4x4 m) => string.Join(",",Enumerable.Range(0,16).Select(i =>
            m[i].ToString("R",System.Globalization.CultureInfo.InvariantCulture)));

        void Shot(string stage,int id = 4,Vector3? focus = null)
        {
            if (!inspection) return;
            log.Flush();
            var site = loop.Site(id);
            var state = Now;
            var center = focus ?? site.Position;
            var active = RenderTexture.active;
            var parts = string.Join("|",skin.Bodies.Select(b =>
            {
                var p = b.State;
                return System.FormattableString.Invariant(
                    $"{p.Key.Id}/{p.Key.Part}/{p.Kind}/{p.Owner}/{p.CarrierId}/{p.Path:R}/{p.Volume:R}/{p.Neck:R}/{p.Linked}/{b.Renderer.enabled}");
            }));
            var transforms = string.Join("|",skin.Bodies.Where(b => b.Renderer.enabled).Select(b =>
                b.State.Key.Id+"/"+b.State.Key.Part+":"+Matrix(b.Renderer.transform.localToWorldMatrix)));
            var live = driver.View;
            bool preview = Arg("-f4Album").StartsWith("preview");
            using var trace = System.IO.File.AppendText(album+"/frames.tsv");
            if (trace.BaseStream.Length == 0)
                trace.WriteLine("file\tcaseId\tstage\tid\tmm\tangle\tlight\tpxX\tpxY\texposureEV\trun\tsequence\tactive\tAt\tscore\tcollected\tremaining\tparts\thead\tview\tprojection\tinputView\tinputProjection\tbodies\tloaded\tloop\ttissue\tblade\tbladeLoad");
            try
            {
                foreach (float mm in new[]{7.6f,46f})
                foreach (int angle in preview ? new[]{0,45} : new[]{0,-45,45,-60,60})
                foreach (int light in preview ? new[]{0} : new[]{0,12})
                {
                    var turn = Quaternion.AngleAxis(angle,-site.Down);
                    var normal = turn*site.Normal;
                    Aim(inspection,center,normal,mm*.001f);
                    inspection.transform.rotation = loop.transform.rotation*Quaternion.LookRotation(-normal,-site.Down);
                    inspection.ResetProjectionMatrix();
                    Vector3 OnScreen(Vector3 p) => inspection.WorldToScreenPoint(loop.transform.TransformPoint(p));
                    float Scale(Vector3 axis) => ((Vector2)(OnScreen(center+.001f*axis)-OnScreen(center))).magnitude;
                    float x = Scale(site.Right), y = Scale(site.Down);
                    Assert.AreEqual(W/mm,Mathf.Max(x,y),.08f);
                    Assert.AreEqual(W/mm*Mathf.Cos(angle*Mathf.Deg2Rad),Mathf.Min(x,y),.08f);
                    loop.Skin.SetFloat("_Diagnostic",light);
                    skin.SetDiagnostic(light);
                    inspection.Render();
                    RenderTexture.active = buffer;
                    pixels.ReadPixels(new Rect(0,0,W,H),0,0,false);
                    string name = $"{caseId}_{state.Run}_{state.Sequence}_{id}_{stage}_{(mm < 10 ? "macro" : "wide")}_{angle}_{light}.jpg";
                    System.IO.File.WriteAllBytes(album+"/"+name,encode(pixels,96));
                    trace.WriteLine(System.FormattableString.Invariant(
                        $"{name}\t{caseId}\t{stage}\t{id}\t{mm}\t{angle}\t{light}\t{x:R}\t{y:R}\t0\t{state.Run}\t{state.Sequence}\t{loop.Session.Timeline.ActiveSeconds:R}\t{state.At:R}\t{state.Score}\t{state.CollectedCount}\t{state.RemainingCount}\t{parts}\t{Matrix(loop.transform.localToWorldMatrix)}\t{Matrix(inspection.worldToCameraMatrix)}\t{Matrix(inspection.projectionMatrix)}\t{Matrix(live.View)}\t{Matrix(live.Projection)}\t{transforms}\t{loop.Pressure:R}\t{loop.LoopVisible}\t{Tissue.Visible}\t{loop.Blade?.Visible == true}\t{loop.Skin.GetVector("_Blade").w:R}"));
                }
            }
            finally
            {
                RenderTexture.active = active;
                loop.Skin.SetFloat("_Diagnostic",0);
                skin.SetDiagnostic(0);
            }
            Assert.AreEqual(live,driver.View);
        }
    }
}
#endif
