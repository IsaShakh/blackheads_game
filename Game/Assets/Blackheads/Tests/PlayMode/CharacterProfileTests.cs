#if UNITY_EDITOR
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class CharacterProfileTests
    {
        private const string MeshHash = "1a1a8b0f735009aaa70c3409ce929c693f7e658b0b66bec44f0a083a5d6a08a7";
        private const string NoseTarget = @"{""id"":41,""triangle"":1,""weights"":{""x"":0.05,""y"":0.45,""z"":0.5}}";
        private const string CheekTarget = @"{""id"":42,""triangle"":3,""weights"":{""x"":0.3,""y"":0.2,""z"":0.5}}";
        private Mesh mesh;
        private Texture2D mask;
        private TextAsset bindings;
        private GameObject head;
        private MeshCollider surface;
        private CharacterProfile profile;

        [SetUp]
        public void BuildSurface()
        {
            mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-.02f, -.01f, 0), new Vector3(-.02f, .01f, 0),
                    new Vector3(0, -.01f, 0), new Vector3(0, .01f, 0),
                    new Vector3(.02f, -.01f, 0), new Vector3(.02f, .01f, 0)
                },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                uv = new[]
                {
                    Vector2.zero, Vector2.up, new Vector2(.5f, 0), new Vector2(.5f, 1),
                    Vector2.right, Vector2.one
                },
                triangles = new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 }
            };
            head = new GameObject("Two adjacent zones");
            surface = head.AddComponent<MeshCollider>();
            surface.sharedMesh = mesh;
            mask = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            profile = ScriptableObject.CreateInstance<CharacterProfile>();
            Physics.SyncTransforms();
        }

        [TearDown]
        public void DestroySurface()
        {
            Object.DestroyImmediate(profile);
            Object.DestroyImmediate(bindings);
            Object.DestroyImmediate(mask);
            Object.DestroyImmediate(head);
            Object.DestroyImmediate(mesh);
        }

        [Test]
        public void BorderPoreKeepsOneScoreAndItsOriginalZoneAfterMovingAndChangingTools()
        {
            var router = new GestureRouter();
            var session = Load(router);
            var loop = session.Loop;
            Assert.That(loop.LayoutSeed, Is.Zero);
            Assert.That(session.Zones[1].Mask, Is.SameAs(mask));
            Assert.That(session.Zones[1].ControlPoints[0].Position, Is.EqualTo(new Vector3(0, -.01f, 0)));
            head.transform.position = new Vector3(.25f, .125f, .5f);
            Physics.SyncTransforms();
            var camera = new GameObject("Profile Camera").AddComponent<Camera>();
            camera.transform.SetParent(head.transform);
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = .05f;
            camera.nearClipPlane = .01f;
            camera.aspect = 1;
            var tissue = new TissueStroke(loop, head.transform, surface, camera, .003f);

            void Visit(string id)
            {
                Assert.That(session.SelectZone(id), Is.True);
                var zone = session.Zones.Single(candidate => candidate.Id == id);
                camera.transform.localPosition = zone.ControlPoints[0].Position + Vector3.back * .2f;
            }

            int selected = 0;
            int cancelled = 0;
            var border = new Vector2(.00025f, 0); // Ray hits the cheek, but the closest pore is on the nose.
            var cheek = new Vector2(.014f, 0);
            var landing = new Vector2(.002f, 0);
            double time = 0;
            void Touch(Phase phase, Vector2 point)
            {
                var screen = camera.WorldToScreenPoint(head.transform.TransformPoint(new Vector3(point.x, point.y, 0)));
                router.Handle(1, phase, screen, time += .02);
            }
            System.Numerics.Vector3 Local(Vector2 point) => new(point.x, point.y, 0);

            router.ToolContact += (finger, phase, point) =>
            {
                if (router.SelectedTool == ToolKind.Tissue)
                {
                    if (phase is Phase.Began or Phase.Moved) tissue.Move(point, out _);
                    else tissue.Release();
                    return;
                }
                if (phase is Phase.Ended or Phase.Canceled)
                {
                    if (phase == Phase.Canceled) cancelled++;
                    loop.Step(selected, 0, 0, true);
                    selected = 0;
                }
                else if (session.Layout.TryPick(surface, camera.ScreenPointToRay(point), .003f, out var target))
                    selected = target.Id;
            };

            Visit("nose");
            router.SetMode(GestureMode.Tool);
            Touch(Phase.Began, border);
            Assert.That(selected, Is.EqualTo(41));
            Assert.That(loop.Step(selected, 1, .35f, false).Progress, Is.InRange(.01f, .99f));
            Visit("cheek");
            Assert.That(cancelled, Is.EqualTo(1));
            Assert.That(loop.GetPlugState(41), Is.EqualTo(PlugState.PartiallyExtracted));
            Touch(Phase.Moved, cheek);
            Assert.That(selected, Is.Zero, "The held finger must not start a new contact.");
            Touch(Phase.Ended, cheek);

            Touch(Phase.Began, border);
            Assert.That(selected, Is.EqualTo(41));
            loop.Step(selected, 1, 1, false);
            loop.Step(selected, 1, 1, false);
            Assert.That(loop.Score, Is.EqualTo(1));
            Assert.That(loop.TryTrackPlug(41, Local(landing)), Is.True);
            router.SelectTool(ToolKind.Tissue);
            Touch(Phase.Ended, border);
            Touch(Phase.Began, landing);
            Touch(Phase.Ended, landing);
            Touch(Phase.Began, landing);
            Touch(Phase.Ended, landing);

            Assert.That(session.TryGetPoreZone(41, out var owner), Is.True);
            Assert.That(owner, Is.EqualTo("nose"));
            Assert.That((session.GetZoneProgress("nose").Score, session.GetZoneProgress("cheek").Score),
                Is.EqualTo((1, 0)));
            Assert.That(session.GetZoneProgress("nose").CollectedCount, Is.EqualTo(1));
            Assert.That(session.Loop, Is.SameAs(loop));
            Visit("nose");
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Tissue));

            int completed = 0;
            loop.Completed += _ => completed++;
            router.SelectTool(ToolKind.Loop);
            Touch(Phase.Began, cheek);
            Assert.That(selected, Is.EqualTo(42));
            loop.Step(selected, 1, 1, false);
            loop.Step(selected, 1, 1, false);
            Touch(Phase.Ended, cheek);
            var nose = session.GetZoneProgress("nose");
            var cheekProgress = session.GetZoneProgress("cheek");
            Assert.That(nose.InitialCount + cheekProgress.InitialCount, Is.EqualTo(loop.InitialCount));
            Assert.That(nose.Score + cheekProgress.Score, Is.EqualTo(loop.Score));
            Assert.That(nose.RemainingCount + cheekProgress.RemainingCount, Is.EqualTo(loop.RemainingCount));
            Assert.That(nose.LooseCount + cheekProgress.LooseCount, Is.EqualTo(loop.LooseCount));
            Assert.That(nose.CollectedCount + cheekProgress.CollectedCount, Is.EqualTo(loop.CollectedCount));
            Assert.That(loop.Score, Is.EqualTo(2));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(session.IsComplete, Is.True);

            var next = profile.CreateSession(surface, new GestureRouter());
            Assert.That(next.Loop.Score, Is.Zero);
            Assert.That(next.GetZoneProgress("nose").CollectedCount, Is.Zero);
            Assert.That(loop.Score, Is.EqualTo(2));
        }

        [Test]
        public void PoreOnSharedEdgeCanBePickedFromEitherTriangle()
        {
            var center = new Ray(new Vector3(0, 0, -.2f), Vector3.forward);
            Assert.That(surface.Raycast(center, out var hit, 1), Is.True);
            Assert.That(new[] { 1, 2 }, Does.Contain(hit.triangleIndex));
            // PhysX may report either triangle for the exact edge. Bind the pore to the other.
            string target = hit.triangleIndex == 1
                ? @"{""id"":41,""triangle"":2,""weights"":{""x"":0.5,""y"":0.5,""z"":0}}"
                : @"{""id"":41,""triangle"":1,""weights"":{""x"":0,""y"":0.5,""z"":0.5}}";
            var session = Load(new GestureRouter(), target, "");
            foreach (float x in new[] { -.0005f, .0005f })
            {
                var side = new Ray(new Vector3(x, 0, -.2f), new Vector3(0, 0, 1));
                Assert.That(session.Layout.TryPick(surface, side, .003f, out var picked), Is.True);
                Assert.That(picked.Id, Is.EqualTo(41));
            }
            Assert.That(session.Layout.TryPick(surface, center, .003f, out var middle), Is.True);
            Assert.That(middle.Id, Is.EqualTo(41));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EmptyZonesAreSelectableAndDoNotPreventCompletion(bool allEmpty)
        {
            var session = Load(new GestureRouter(), allEmpty ? "" : NoseTarget, "");
            Assert.That(session.SelectZone("cheek"), Is.True);
            Assert.That(session.ActiveZoneId, Is.EqualTo("cheek"));
            Assert.That(session.GetZoneProgress("cheek").InitialCount, Is.Zero);
            Assert.That(session.IsComplete, Is.EqualTo(allEmpty));
            if (!allEmpty) session.Loop.Step(41, 1, 1, false);
            Assert.That(session.IsComplete, Is.True);
        }

        [Test]
        public void DuplicateIdInDifferentZonesIsRejected() =>
            Assert.Throws<InvalidDataException>(() => Load(new GestureRouter(), NoseTarget,
                CheekTarget.Replace("42", "41")));

        [Test]
        public void SameVertexOnBothSidesCannotCountAsTwoPores() =>
            Assert.Throws<InvalidDataException>(() => Load(new GestureRouter(),
                @"{""id"":41,""triangle"":1,""weights"":{""x"":0,""y"":0,""z"":1}}",
                @"{""id"":42,""triangle"":2,""weights"":{""x"":1,""y"":0,""z"":0}}"));

        [Test]
        public void StaleMaskRevisionIsRejected()
        {
            var error = Assert.Throws<InvalidDataException>(() => Load(new GestureRouter(), masksVersion: "2"));
            Assert.That(error.Message, Does.Contain("masksVersion"));
        }

        [Test]
        public void ChangedMeshWithSameAssetReferenceIsRejected()
        {
            var vertices = mesh.vertices;
            vertices[0].z = .001f;
            mesh.vertices = vertices;
            var error = Assert.Throws<InvalidDataException>(() => Load(new GestureRouter()));
            Assert.That(error.Message, Does.Contain("unityMeshSha256"));
        }

        private CharacterSession Load(GestureRouter router, string nose = NoseTarget, string cheek = CheekTarget,
            string masksVersion = "1")
        {
            bindings = new TextAsset(@"{
              ""schemaVersion"":1, ""meshVersion"":""test-1"", ""unityMeshSha256"":""" + MeshHash + @""",
              ""masksVersion"":""1"", ""controlPointsVersion"":""1"", ""generatorSeed"":""0"",
              ""zones"":[
                {""id"":""nose"", ""maskIndex"":0,
                 ""controlPoints"":[{""id"":1,""triangle"":0,""weights"":{""x"":1,""y"":0,""z"":0}}],
                 ""targets"":[" + nose + @"]},
                {""id"":""cheek"", ""maskIndex"":0,
                 ""controlPoints"":[{""id"":2,""triangle"":2,""weights"":{""x"":1,""y"":0,""z"":0}}],
                 ""targets"":[" + cheek + @"]}
              ]
            }");
            using var serialized = new SerializedObject(profile);
            serialized.FindProperty("mesh").objectReferenceValue = mesh;
            serialized.FindProperty("bindings").objectReferenceValue = bindings;
            serialized.FindProperty("masksVersion").stringValue = masksVersion;
            var masks = serialized.FindProperty("masks");
            masks.arraySize = 1;
            masks.GetArrayElementAtIndex(0).objectReferenceValue = mask;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return profile.CreateSession(surface, router);
        }
    }
}
#endif
