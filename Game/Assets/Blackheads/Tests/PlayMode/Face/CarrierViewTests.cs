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

        void Baseline(string name)
        {
            if (!System.Environment.GetCommandLineArgs().Contains("-f4Baseline")) return;
            var target = RenderTexture.GetTemporary(900,1600,24);
            var active = RenderTexture.active;
            var previous = loop.Camera.targetTexture;
            var texture = new Texture2D(900,1600,TextureFormat.RGB24,false);
            try
            {
                loop.Camera.targetTexture = target;
                loop.Camera.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0,0,900,1600),0,0);
                System.IO.File.WriteAllBytes(Application.dataPath+"/../TestResults/F4/base-shots/"+name+".jpg",
                    (byte[])System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true)
                        .GetMethod("EncodeToJPG",new[]{typeof(Texture2D),typeof(int)})
                        .Invoke(null,new object[]{texture,95}));
            }
            finally
            {
                loop.Camera.targetTexture = previous;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(texture);
            }
        }

        [Test]
        public void LoopRestsOnAllDriverSamples()
        {
            Select(ToolKind.Loop);
            Send(Phase.Began,2,tip.Position);
            Show(2.4);
            Baseline("base-loop");
            var pose = driver.LastPose.Value;
            Assert.IsTrue(pose.Valid && loop.LoopVisible);
            Assert.AreEqual(96,pose.Points.Length);
            Assert.AreEqual(pose.Factors[2],loop.Skin.GetVector("_Contact").w,1e-6f);
            Assert.Less(pose.Points.Select((p,i) => Vector3.Distance(p,loop.Rim.Contacts[i])).Max(),1e-7f);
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
            Baseline("base-tissue");
            Assert.IsTrue(Tissue.Visible);
            Assert.IsFalse(Tissue.enabled);
            Assert.IsEmpty(driver.GetComponentsInChildren<TissueInput>());
        }

        [Test]
        public void LastBladeSectionSurvivesReleaseInOneFrame()
        {
            Select(ToolKind.Spatula);
            var poses = new List<ToolPose>();
            driver.Posed += poses.Add;
            Send(Phase.Began,2,tip.Position-Vector3.right*.001f);
            Send(Phase.Ended,2.08,tip.Position+Vector3.right*.001f);
            Show(2.08);
            Assert.IsTrue(poses.Any(p => p.Blade.HasValue && p.Valid));
            Baseline("base-blade");
            Assert.IsTrue(loop.Blade != null && loop.Blade.Visible);
            Assert.IsEmpty(driver.GetComponentsInChildren<SpatulaInput>());
        }

        // Synthetic K7 proof on the real rest mesh. Player gestures below always go through ToolDriver.
        sealed class Probe : IPathProbe
        {
            public bool Replay(in RouteStep step,in PartState part,Snapshot snapshot,out Drive drive,out Mount? mount)
            {
                drive = new Drive(part.Key,step.Tool,p:part.Kind == 10 ? 0 : 1,t:1,c:1,freeCorner:true);
                mount = new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity);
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
            var route = new Route(id,new RouteStep(tool,0,3,loop.Camera,area));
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
            int extraViews = loop.GetComponentsInChildren<MeshRenderer>().Count(r => r.enabled &&
                r.name.StartsWith("Skin "))-1;
            Assert.AreEqual((0,0,0),(staleAccepts,duplicateSteps,extraViews));
        }

        [Test]
        public void BladeShowsOnlyCommittedParts()
        {
            Open(Site(9,loop.Control(21),"nose",new Shape(.001,.8,false,.0008)),
                Site(10,loop.Control(22),"left-cheek",catalog.Shapes()[0]));
            Select(ToolKind.Spatula);
            var begin = loop.Control(21).Position-Vector3.right*.001f;
            var end = loop.Control(22).Position+Vector3.right*.003f;
            Send(Phase.Began,2,begin);
            Send(Phase.Ended,2.08,end);
            Show(2.08);
            CollectionAssert.AreEqual(new[]{10},Now.Mounts.Select(m => m.Key.Id));
            Assert.IsTrue(Part(9).Linked && Body(9).Renderer.enabled);
            Assert.AreEqual(Owner.Tray,Body(10).State.Owner);
            Assert.AreEqual(1,loop.Blade.Count);
            Assert.AreEqual(10,loop.Blade.Id(0));
        }
    }
}
#endif
