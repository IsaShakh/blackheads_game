#if UNITY_EDITOR
using System;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;
using Tool = Blackheads.Session.ToolCode;

namespace Blackheads.Tests
{
    public abstract class RouteFixture : IPathProbe
    {
        Mesh mesh;
        protected MeshCollider surface;
        protected Camera camera;
        Texture2D mask;
        CharacterProfile profile;
        TextAsset bindings, support, eligibility;
        protected CharacterSession live;
        protected GestureRouter router;
        protected string version;
        protected ScrapeLimits limits;
        protected virtual CoveragePlane Exclusion => new(2, 2, new byte[1]);
        protected static readonly Anchor Tip = new(0, new Vector3(.5f, .25f, .25f));
        protected static readonly Anchor Other = new(0, new Vector3(.25f, .25f, .5f));
        protected static readonly Shape Plug = new(.001, .5, false, .0008);
        protected static readonly Shape Closed = Shape.Closed(.001, .5, .002, .1, .3);
        protected static readonly Shape Macro = Shape.Macro(.001, .5, .002, .1, .3, .5, 2, .2, .4);
        protected static readonly Shape Pair = Shape.Bundle(new[] { .003, .003, .003, .003, .003 }, .0005, .0001,
            new StrandGroup(.4, .001, .2, .3, 0, 1), new StrandGroup(.6, .001, .2, .4, 2, 3, 4));

        [SetUp]
        public void CreateProfile()
        {
            mesh = new Mesh
            {
                vertices = new[] { new Vector3(-.02f,-.02f), new Vector3(-.02f,.02f), new Vector3(.02f,-.02f) },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.right },
                triangles = new[] { 0, 1, 2 }
            };
            surface = new GameObject("K7 rest").AddComponent<MeshCollider>();
            surface.sharedMesh = mesh;
            camera = new GameObject("K7 view").AddComponent<Camera>();
            camera.transform.SetParent(surface.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = .05f;
            camera.nearClipPlane = .01f;
            camera.transform.localPosition = Vector3.back * .1f;
            Physics.SyncTransforms();
            var hash = new NoseLayout.Surface(mesh).Fingerprint();
            var header = new SurfaceHeader("mesh", "masks", "controls", hash, "42",
                new[] { "nose", "cheek" }, new[] { 0, 1 });
            var gates = new byte[] { 1, 0 };
            var all = new CoveragePlane(2, 2, new byte[] { 15 });
            var data = SurfacePackage.Encode(header, gates, new[] { -1, -1, -1 }, all, all, all, Exclusion);
            Assert.That(SurfacePackage.TryOpen(mesh, header, data, gates, out var package).Valid, Is.True);
            version = package.SupportHash;
            limits = new ScrapeLimits(version, .0008, .001, .5);
            mask = new Texture2D(2, 2);
            support = new TextAsset(data);
            eligibility = new TextAsset(gates);
            bindings = new TextAsset(@"{
              ""schemaVersion"":1, ""meshVersion"":""mesh"", ""unityMeshSha256"":""" + hash + @""",
              ""masksVersion"":""masks"", ""controlPointsVersion"":""controls"", ""generatorSeed"":""42"",
              ""zones"":[
                {""id"":""nose"", ""maskIndex"":0,
                 ""controlPoints"":[{""id"":1,""triangle"":0,""weights"":{""x"":1}}],""targets"":[]},
                {""id"":""cheek"", ""maskIndex"":1,
                 ""controlPoints"":[{""id"":2,""triangle"":0,""weights"":{""y"":1}}],""targets"":[]}
              ]
            }");
            profile = ScriptableObject.CreateInstance<CharacterProfile>();
            using var serialized = new SerializedObject(profile);
            serialized.FindProperty("mesh").objectReferenceValue = mesh;
            serialized.FindProperty("bindings").objectReferenceValue = bindings;
            serialized.FindProperty("support").objectReferenceValue = support;
            serialized.FindProperty("eligibility").objectReferenceValue = eligibility;
            serialized.FindProperty("masksVersion").stringValue = "masks";
            serialized.FindProperty("mode").enumValueIndex = (int)CharacterProfile.ProfileMode.ToolsV2;
            var masks = serialized.FindProperty("masks");
            masks.arraySize = 2;
            for (int i = 0; i < 2; i++) masks.GetArrayElementAtIndex(i).objectReferenceValue = mask;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            router = new GestureRouter();
            live = null;
            blocked = null;
            hidden = false;
        }

        [TearDown]
        public void DestroyProfile()
        {
            foreach (var asset in new Object[] { profile, bindings, support, eligibility, mask, surface.gameObject, mesh })
                Object.DestroyImmediate(asset);
        }

        protected Func<PartState, Snapshot, bool> blocked;
        protected bool hidden;

        // Model only the tool input. The validator must check coverage and actually run K1–K5.
        public bool Replay(in RouteStep step, in PartState part, Snapshot state, out Drive drive, out Mount? mount)
        {
            var tool = step.Tool;
            bool blade = tool == Tool.Spatula && part.Kind == 1;
            var action = blade ? ActionKind.Cross : tool == Tool.VidalNeedle ? ActionKind.Confirm :
                tool == Tool.Tissue ? ActionKind.Pickup : ActionKind.Load;
            drive = new Drive(part.Key, tool, p: part.Kind == 10 ? 0 : 1, t: 1, c: 1, action: action,
                centerCrossed: blade, edgeReachable: blade && !hidden, jawOpeningMeters: .005,
                distanceM: .01, distanceAfterBM: .01, intervalSeconds: step.Seconds, freeCorner: true);
            bool sheet = tool is Tool.Strip or Tool.Tissue;
            mount = sheet || tool is Tool.Spatula or Tool.Vacuum
                ? new Mount(part.Key, 1, default, System.Numerics.Quaternion.Identity,
                    sheet ? 0 : -1, sheet ? V3.UnitX : default) : null;
            return blocked == null || !blocked(part, state);
        }

        protected Footprint Patch(Anchor a, bool pair = false, bool outside = false)
        {
            Vector3 p = mesh.vertices[0]*a.Weights.x + mesh.vertices[1]*a.Weights.y + mesh.vertices[2]*a.Weights.z;
            Vector3 d = Vector3.right * (outside ? .1f : .001f);
            Vector3[] Box(Vector3 center) => new[] { center + Vector3.up*.0002f, center - Vector3.up*.0002f,
                center + Vector3.right*.0002f };
            return new Footprint(a, pair ? new[] { Box(p-d), Box(p+d) } : new[] { Box(outside ? p+d : p) }, .0001f);
        }

        protected RouteStep Step(Tool tool, double seconds = 2, int part = 0, Anchor? at = null,
            bool one = false, bool outside = false, bool seat = true)
        {
            var a = at ?? Tip;
            bool pair = !one && tool is Tool.Fingers or Tool.Tweezers;
            return new RouteStep(tool, part, seconds, camera, Patch(a, pair, outside), seat ? Patch(a) : null);
        }

        protected Placement Target(Shape shape, params RouteStep[] steps) => new(4, "nose", Tip, 1, .0005f,
            version, shape, new Route(4, steps));

        protected Validation Start(params Placement[] sites) =>
            profile.TryStart(surface, router, sites, limits, .0002f, this, ref live);

    }

    public sealed class RouteValidatorTests : RouteFixture
    {
        void Reject(Placement target)
        {
            var previous = live;
            var result = Start(target);
            Assert.That(result.Valid, Is.False);
            Assert.That(result.Id, Is.EqualTo(target.Id));
            Assert.That(result.Reason, Is.Not.Empty);
            Assert.That(live, Is.SameAs(previous));
        }

        [Test]
        public void AllRequiredOrNoStart()
        {
            var result = Start(Target(Plug, Step(Tool.Loop)));
            Assert.That(result.Valid, Is.True, result.Reason);
            var loop = live.Loop;
            var key = loop.Current.Parts[0].Key;
            loop.Timeline.Push(0, new Drive(key, Tool.Loop, 1));
            loop.Timeline.Flush(.48);
            var snapshot = loop.Current;
            Assert.That(snapshot.Parts[0].Path, Is.EqualTo(.5).Within(1e-6));
            Reject(Target(Plug, Step(Tool.Tweezers)));
            Reject(Target(Closed, Step(Tool.VidalNeedle)));
            Reject(Target(Macro, Step(Tool.VidalNeedle), Step(Tool.Fingers, one:true)));
            Reject(Target(Macro, Step(Tool.VidalNeedle), Step(Tool.Loop)));
            Reject(Target(Closed, Step(Tool.VidalNeedle), Step(Tool.VidalNeedle), Step(Tool.Loop)));
            Reject(Target(Plug, Step(Tool.Loop, .01), Step(Tool.Vacuum, .01), Step(Tool.Loop)));
            Reject(Target(Plug, Step(Tool.Loop, .4)));
            Reject(Target(Plug, Step(Tool.Loop, outside:true)));
            Reject(Target(Plug, Step(Tool.Loop, seat:false)));
            Reject(Target(Pair, Step(Tool.Strip)));
            Assert.That(live.Loop.Current, Is.SameAs(snapshot));
            loop.Timeline.Push(.49, new Drive(key, Tool.Loop, valid:false));
            loop.Timeline.Flush(1);
            Assert.That((loop.RemainingCount, loop.Current.Parts[0].Key.Id), Is.EqualTo((1,4)));
        }

        [Test]
        public void EmptyAndBackgroundStayNavigableWithoutCompletion()
        {
            foreach (var input in new[] { Array.Empty<Placement>(), new[] {
                new Placement(4, "nose", Tip, 1, .0005f, version),
                new Placement(12, "nose", Other, 2, 0, version) } })
            {
                var result = Start(input);
                Assert.That(result.Valid, Is.True, result.Reason);
                Assert.That(result.Proofs, Is.Empty);
                Assert.That(live.SelectZone("cheek"), Is.True);
                Assert.That(live.Loop.InitialCount, Is.Zero);
                Assert.That(live.Loop.IsComplete, Is.True);
                Assert.That(live.Loop.CreateRestarted().Transitions, Is.Empty);
                Assert.That(live.Loop.Transitions, Is.Empty);
            }
            var grain = Shape.Grain(false, V3.One*.0001f, System.Numerics.Vector2.One*.001f, .1, .1, .3);
            Reject(Target(grain, Step(Tool.Loop)));
        }

        [TestCase(.00079, .00099, .49, true)]
        [TestCase(.0008,  .001,   .5,  true)]
        [TestCase(.00081, .001,   .5,  false)]
        [TestCase(.0008,  .00101, .5,  false)]
        [TestCase(.0008,  .001,   .51, false)]
        [TestCase(0,      .001,   .5,  false)]
        public void BladeLimitsAreRecomputedBeforeReplay(double diameter, double depth, double hardness, bool allowed)
        {
            var plug = new Shape(depth, hardness, !allowed, diameter);
            var result = Start(Target(plug, Step(Tool.Spatula)));
            Assert.That(result.Valid, Is.EqualTo(allowed), result.Reason);
            if (!allowed) Assert.That(result.Id, Is.EqualTo(4));
        }

        [Test]
        public void BladeRouteNeedsProof()
        {
            var deep = new Shape(.002, .5, true, .0007);
            Reject(Target(deep, Step(Tool.Spatula), Step(Tool.Spatula)));
            hidden = true;
            Reject(Target(deep, Step(Tool.Loop, .6), Step(Tool.Spatula)));
            hidden = false;
            var result = Start(Target(deep, Step(Tool.Loop, .6), Step(Tool.Spatula)));
            Assert.That(result.Valid, Is.True, result.Reason);
            foreach (var loop in new[] { live.Loop, live.Loop.CreateRestarted() })
            {
                Assert.That(loop.TryScrape(4), Is.False);
                var key = loop.Current.Parts[0].Key;
                var tray = new Mount(key, 0, default, System.Numerics.Quaternion.Identity);
                loop.Timeline.Push(0, new Drive(key, Tool.Spatula, action:ActionKind.Cross, centerCrossed:true), tray);
                loop.Timeline.Flush(0);
                Assert.That(loop.Score, Is.Zero);
                loop.Timeline.Push(.1, new Drive(key, Tool.Loop, 1));
                loop.Timeline.Push(.7, new Drive(key, Tool.Loop, action:ActionKind.Release));
                loop.Timeline.Push(.8, new Drive(key, Tool.Spatula, action:ActionKind.Cross, edgeReachable:true), tray);
                loop.Timeline.Flush(1);
                Assert.That((loop.Score, loop.CollectedCount), Is.EqualTo((1,1)));
            }
        }

        [Test]
        public void RealMotionReachesEachKindAndReturnsOnlyWorkingAlternatives()
        {
            var grain = Shape.Grain(true, V3.One*.0001f, System.Numerics.Vector2.One*.001f, .1, .1, .3);
            var cases = new[]
            {
                new Placement(4, "nose", Tip, 1, .0005f, version, Plug,
                    new Route(4, Step(Tool.Tweezers)), new Route(4, Step(Tool.Loop, .48), Step(Tool.Tweezers))),
                Target(Closed, Step(Tool.VidalNeedle), Step(Tool.Loop)),
                Target(Macro, Step(Tool.VidalNeedle), Step(Tool.Fingers)),
                Target(grain, Step(Tool.Loop)),
                Target(Shape.Drop(.2, .1, .5, .4, .25), Step(Tool.Fingers)),
                Target(Shape.Funnel(.002, .1, .3, .1, .4, .4, .5, .001), Step(Tool.Fingers)),
                Target(Shape.Hair(.005, .002, .001, .2, .2), Step(Tool.Tweezers)),
                Target(Pair, Step(Tool.Strip), Step(Tool.Tweezers, part:1)),
                Target(Shape.Filament(.001, .0002, .2, .4, .8, .5), Step(Tool.Vacuum)),
                Target(Shape.Flake(.2, .1, .8), Step(Tool.Spatula))
            };
            foreach (var placement in cases)
            {
                var result = Start(placement);
                Assert.That(result.Valid, Is.True, $"Kind {placement.Kind}: {result.Reason}");
                Assert.That(result.Proofs.Single().Id, Is.EqualTo(4));
                Assert.That(live.Loop.Current.Parts.All(p => p.Linked && p.Kind == placement.Kind), Is.True);
                Assert.That(live.Loop.Transitions, Is.Empty);
                Assert.That(live.Loop.LayoutSeed, Is.EqualTo(42));
            }
        }

        [Test]
        public void ReachableReverseOrderCannotStrandTheFirstGroup()
        {
            // Alpha then beta succeeds. Taking beta first would hide alpha.
            blocked = (part, state) => part.Key.Part == 0 && !state.Parts[1].Linked;
            Reject(Target(Pair, Step(Tool.Strip), Step(Tool.Tweezers, part:1)));
        }

        [Test]
        public void MixedLayoutNeedsSharedPassAndCanClearSeatWithTissue()
        {
            var second = new Placement(5, "nose", Other, 2, .0005f, version, Macro,
                new Route(5, Step(Tool.VidalNeedle, at:Other), Step(Tool.Fingers, at:Other)));
            var background = new Placement(9, "nose", new Anchor(0, new Vector3(.25f,.5f,.25f)), 3, .0005f, version);
            blocked = (part, state) => part.Key.Id == 5 && state.Landings.Count != 0;
            var failed = Start(Target(Plug, Step(Tool.Loop)), second, background);
            Assert.That(failed.Valid, Is.False);
            Assert.That(failed.Id, Is.EqualTo(5));
            Assert.That(live, Is.Null);
            var result = Start(Target(Plug, Step(Tool.Loop), Step(Tool.Tissue)), second, background);
            Assert.That(result.Valid, Is.True, result.Reason);
            CollectionAssert.AreEquivalent(new[] {4,5}, result.Proofs.Select(r => r.Id));
            Assert.That((live.Layout.Count, live.Loop.RemainingCount), Is.EqualTo((2,2)));
            Assert.That(live.GetZoneProgress("nose").RemainingCount, Is.EqualTo(2));
            Assert.That(live.Loop.Current.Parts[1].AccessB, Is.False);
            Assert.That(live.Layout.TryCreateSession(out var fresh), Is.True);
            Assert.That(fresh.Current.Parts[1].Kind, Is.EqualTo(3));
            Assert.That(fresh.TryScrape(4), Is.False);
        }

        [Test]
        public void OccupiedSeatNeedsPickupOrDifferentCarrier()
        {
            // Both geometrically sound landings refer to the same free site, away from either pore.
            var seat = Patch(new Anchor(0, new Vector3(.25f,.5f,.25f)));
            var first = new RouteStep(Tool.Loop, 0, 1, camera, Patch(Tip), seat);
            var second = new RouteStep(Tool.Loop, 0, 1, camera, Patch(Other), seat);
            var next = new Placement(5, "nose", Other, 2, .0005f, version, Plug, new Route(5, second));
            var failed = Start(Target(Plug, first), next);
            Assert.That(failed.Valid, Is.False);
            Assert.That(failed.Id, Is.EqualTo(5));
            var pickup = new RouteStep(Tool.Tissue, 0, .1, camera, seat);
            Assert.That(Start(Target(Plug, first, pickup), next).Valid, Is.True);
            var alternate = new Placement(4, "nose", Tip, 1, .0005f, version, Plug,
                new Route(4, first), new Route(4, Step(Tool.Vacuum)));
            var result = Start(alternate, next);
            Assert.That(result.Valid, Is.True, result.Reason);
            Assert.That(result.Proofs[0].Steps[0].Tool, Is.EqualTo(Tool.Vacuum));
            Reject(Target(Plug, new RouteStep(Tool.Loop, 0, 1, camera, Patch(Tip), Patch(Tip, outside:true))));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OtherWorkingToolMustNotMaskAStrandedBundle(bool afterVacuum)
        {
            // Beta first hides alpha either before the neighbor is taken or after it occupies a slot.
            blocked = (part, state) => part.Kind == 8 && part.Key.Part == 0 &&
                (state.Mounts.Count > 0) == afterVacuum && !state.Parts[2].Linked;
            var next = new Placement(5, "nose", Other, 2, .0005f, version, Pair,
                new Route(5, Step(Tool.Strip, at:Other), Step(Tool.Tweezers, part:1, at:Other)));
            var result = Start(Target(Plug, Step(Tool.Vacuum)), next);
            Assert.That(result.Valid, Is.False);
            Assert.That(result.Id, Is.EqualTo(5));
        }

        [Test]
        public void AFailedPickupCannotHideAnAlreadyReleasedGroup()
        {
            blocked = (part, state) => part.Key.Part == 0 && !state.Parts[1].Linked ||
                part.Owner == Owner.Landed && state.Parts[0].Linked;
            Reject(Target(Pair, Step(Tool.Strip), Step(Tool.Tweezers, part:1), Step(Tool.Tissue, part:1)));
            // When the pickup is possible, it can release the seat and enable the other grip.
            blocked = (part, state) => part.Key.Part == 0 && state.Landings.Count > 0;
            Assert.That(Start(Target(Pair, Step(Tool.Strip), Step(Tool.Tweezers, part:1),
                Step(Tool.Tissue, part:1))).Valid, Is.True);
        }

        [Test]
        public void LandingMustCoverTheFinalPointAfterFlight()
        {
            var moving = new Footprint(Tip, Patch(Other).ContoursM, .0001f, Patch(Tip).ContoursM);
            Reject(Target(Plug, new RouteStep(Tool.Loop, 0, 1, camera, Patch(Tip), moving), Step(Tool.Tissue)));
        }

        [Test]
        public void PublicTransfersCannotBypassToolsBeforeOrAfterRestart()
        {
            Assert.That(Start(Target(new Shape(.002,.8), Step(Tool.Loop))).Valid, Is.True);
            foreach (var loop in new[] { live.Loop, live.Loop.CreateRestarted() })
            {
                var part = loop.Current.Parts[0];
                var tray = new Mount(part.Key, 1, default, System.Numerics.Quaternion.Identity);
                loop.CommitGroup(0, new[] { new PartChange(part, Owner.Tray, tray) });
                Assert.That(loop.Current.Parts[0].Linked, Is.True);
                Assert.That(loop.Score, Is.Zero);
                Assert.That(loop.Transitions, Is.Empty);
            }
        }

        [Test]
        public void ProbeWeightsGuideSamplingWithoutBanningAnAuthoredExample()
        {
            Assert.That(Placement.FirstSampleWeight(7, "nose"), Is.Zero);
            Assert.That(Placement.FirstSampleWeight(7, "chin"), Is.EqualTo(3));
            Assert.That(Placement.FirstSampleWeight(3, "left-cheek"), Is.EqualTo(3));
            Assert.That(Placement.FirstSampleWeight(3, "right-cheek"), Is.EqualTo(3));
            Assert.That(Placement.FirstSampleWeight(8, "jaw"), Is.Zero);
            Assert.That(Placement.FirstSampleWeight(12, "glabella"), Is.Zero);
            Assert.That(Start(Target(Shape.Hair(.005,.002,.001,.2,.2), Step(Tool.Tweezers))).Valid, Is.True);
        }

        [Test]
        public void DetachedContourAndStaleVersionsCannotProveContact()
        {
            var wrongPatch = new Footprint(Tip, Patch(Other).ContoursM, .0001f);
            Reject(Target(Plug, new RouteStep(Tool.Loop, 0, 2, camera, wrongPatch, Patch(Tip))));
            var stale = Target(Plug, Step(Tool.Loop));
            camera.transform.position += Vector3.right*.001f;
            Reject(stale);
            limits = new ScrapeLimits("old", .001, .002, .8);
            Reject(Target(Plug, Step(Tool.Spatula)));
        }

        [Test]
        public void StaleWrongOrOverlappingPlacementsNeverReplaceTheRun()
        {
            var plug = Target(Plug, Step(Tool.Loop));
            var pore = new Placement(11, "nose", Tip, 1, .0005f, version);
            Assert.That(Start(pore, plug).Valid, Is.True);
            var before = live;
            Reject(new Placement(4, "nose", Tip, 1, .0005f, "old", Plug, new Route(4, Step(Tool.Loop))));
            Reject(new Placement(4, "cheek", Tip, 1, .0005f, version, Plug, new Route(4, Step(Tool.Loop))));
            Reject(Target(Plug, Step(Tool.Loop, at:Other)));
            Assert.That(Start(plug, plug).Valid, Is.False);
            Assert.That(Start(pore, Target(Macro, Step(Tool.VidalNeedle), Step(Tool.Fingers))).Valid, Is.False);
            Assert.That(Start(plug, new Placement(9, "nose", Tip, 1, .0005f, version)).Valid, Is.False);
            var neighbor = new Anchor(0, new Vector3(.473f,.25f,.277f));
            Assert.That(Start(plug, new Placement(9, "nose", neighbor, 2, .0005f, version)).Valid, Is.False);
            limits = default;
            Reject(Target(Plug, Step(Tool.Spatula)));
            Assert.That(live, Is.SameAs(before));
        }
    }
}
#endif
