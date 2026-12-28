using System;
using System.Linq;
using System.IO;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public sealed class SupportQueryTests
    {
        Mesh mesh;
        GameObject root;
        MeshCollider rest;
        Camera view;
        SurfaceHeader header;
        byte[] gates;
        int[] twins;
        CoveragePlane[] maps;

        static Vector3 M(float x, float y, float z = 0) => new Vector3(x, y, z) * .001f;
        static readonly Anchor Start = new Anchor(0, new Vector3(.4f, .3f, .3f));
        static Vector3[] Box(float x, float y, float right, float top) =>
            new[] { M(x, y), M(right, y), M(right, top), M(x, top) };
        static Footprint Area() => new Footprint(Start, new[] { Box(-5, -5, 6, 4) }, .0001f);

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("K6 synthetic rest");
            rest = root.AddComponent<MeshCollider>();
            view = new GameObject("K6 camera").AddComponent<Camera>();
            view.transform.SetParent(root.transform);
            view.enabled = false;
            view.orthographic = true;
            view.orthographicSize = .02f;
            view.nearClipPlane = .01f;
            view.farClipPlane = 1;
            view.aspect = 1;
            view.transform.localPosition = M(0, 0, -100);
            mesh = new Mesh();
            Build();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(mesh);
        }

        static CoveragePlane Grid(int w, int h, bool on) =>
            new CoveragePlane(w, h, Enumerable.Repeat((byte)(on ? 255 : 0), (w*h+7)/8).ToArray());

        void Build(params Vector3[] blocker)
        {
            // Two triangles, distinct Unity indices on both sides of the original diagonal.
            var v = new[] { M(-10,-10), M(-10,10), M(10,-10), M(10,-10), M(-10,10), M(10,10) };
            var uv = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.right, Vector2.zero, Vector2.one };
            rest.sharedMesh = null;
            mesh.Clear();
            mesh.vertices = v.Concat(blocker).ToArray();
            mesh.normals = Enumerable.Repeat(Vector3.back, mesh.vertexCount).ToArray();
            mesh.uv = uv.Concat(Enumerable.Repeat(Vector2.one * .5f, blocker.Length)).ToArray();
            mesh.triangles = Enumerable.Range(0, mesh.vertexCount).ToArray();
            rest.sharedMesh = mesh;
            Physics.SyncTransforms();
            twins = Enumerable.Repeat(-1, mesh.vertexCount).ToArray();
            twins[1] = 3;
            twins[3] = 1;
            gates = new byte[mesh.vertexCount / 3 * 2];
            gates[0] = 1;
            gates[1] = 2;
            for (int i = 2; i < gates.Length/2; i++) gates[i] = 1;
            header = new SurfaceHeader("mesh", "masks", "controls", new NoseLayout.Surface(mesh).Fingerprint(),
                "42", new[] { "nose", "cheek" }, new[] { 0, 1 });
            maps = new[] { Grid(8, 8, true), Grid(8, 8, true), Grid(16, 8, true), Grid(128, 64, false) };
        }

        byte[] Pack() => SurfacePackage.Encode(header, gates, twins, maps);

        SupportResult Check(Footprint area, byte[] bytes = null)
        {
            var opened = SurfacePackage.TryOpen(mesh, header, bytes ?? Pack(), gates, out var package);
            return opened.Valid ? new SupportQuery(rest, package).Check(area, view) : opened;
        }

        static void Reject(SupportResult result, string reason, int triangle)
        {
            Assert.That(result.Valid, Is.False);
            Assert.That((result.Reason, result.Triangle), Is.EqualTo((reason, triangle)));
            Assert.That(result.Supports, Is.Empty);
        }

        [Test]
        public void HiddenEdgeAndUvSeam()
        {
            var result = Check(Area());
            Assert.That(result.Valid, Is.True, result.Reason);
            Assert.That(result.Supports.Select(s => s.Triangle).Distinct(), Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(result.Supports.All(s => s.Normal.z < -.99f && s.GapM < 1e-7f), Is.True);
            gates[1] = 0;
            gates[3] = 2;
            Reject(Check(Area()), "excluded:2", 1);
            gates[1] = 2;
            Reject(Check(Area()), "eligibility", 1);
            gates[3] = 0;
            gates[1] = 3;
            Reject(Check(Area()), "eligibility", 1);
            gates[1] = 2;
            maps[1] = Grid(8, 8, false);
            Reject(Check(Area()), "owner-mask", 1);
            maps[1] = Grid(8, 8, true);
            var bytes = Pack();
            bytes[bytes.Length - 33] ^= 1;
            Reject(Check(Area(), bytes), "support-hash", -1);
            Reject(Check(new Footprint(new Anchor(0, new Vector3(.4f, .3f, .29f)), Area().ContoursM, 0)),
                "weights", 0);
            Build(M(2,-3,-1), M(2,-2,-1), M(3,-3,-1));
            Reject(Check(Area()), "occluded", 2);
        }

        [Test]
        public void NarrowForbiddenCellBetweenValidRays()
        {
            // At x=-1.8 mm, y=-3.6 mm. The centre, corners and perimeter are clear.
            maps[3].Bits[20 * 16 + 6] |= 1 << 4;
            Reject(Check(Area()), "exclude", 0);
        }

        [TestCase(-.1f, .5f, .6f)]
        [TestCase(float.NaN, 0, 1)]
        [TestCase(0, float.PositiveInfinity, 1)]
        [TestCase(.5f, .500002f, 0)]
        public void InvalidBarycentricsFailBeforeInterpolation(float a, float b, float c)
        {
            var origin = new Anchor(0, new Vector3(a, b, c));
            Reject(Check(new Footprint(origin, Area().ContoursM, .001f)), "weights", 0);
        }

        [Test]
        public void EveryVersionAndFullGeometryMustMatch()
        {
            var bytes = Pack();
            CollectionAssert.AreEqual(bytes, Pack());
            SurfaceHeader Change(string version, string masks, string controls, string seed) =>
                new SurfaceHeader(version, masks, controls, header.UnityMeshSha256, seed, header.ZoneIds, header.MaskIndices);
            foreach (var other in new[] { Change("old","masks","controls","42"), Change("mesh","x","controls","42"),
                Change("mesh","masks","v0","42"), Change("mesh","masks","controls","24") })
                Reject(SurfacePackage.TryOpen(mesh, other, bytes, gates, out _), "version", -1);
            var normals = mesh.normals;
            normals[5] = Vector3.down;
            mesh.normals = normals;
            Reject(Check(Area(), bytes), "fingerprint", -1);
        }

        [Test]
        public void PackageRejectsTruncationDuplicateZonesAndWrongPlaneLengths()
        {
            var bytes = Pack();
            Array.Resize(ref bytes, bytes.Length - 1);
            Reject(Check(Area(), bytes), "support-hash", -1);
            var shortGates = new byte[3];
            Reject(SurfacePackage.TryOpen(mesh, header, Pack(), shortGates, out _), "eligibility-size", -1);
            var changedGates = new byte[] { 1, 1, 0, 0 };
            Reject(SurfacePackage.TryOpen(mesh, header, Pack(), changedGates, out _), "eligibility-mismatch", 1);
            header.ZoneIds[1] = "nose";
            Reject(Check(Area()), "zone-table", -1);
            header.ZoneIds[1] = "cheek";
            header.MaskIndices[1] = 0;
            Reject(Check(Area()), "zone-table", -1);
            header.MaskIndices[1] = 1;
            maps[0] = new CoveragePlane(8, 8, new byte[7]);
            Reject(Check(Area()), "coverage-size", -1);
        }

        [Test]
        public void DisconnectedAndMismatchedSeamsCannotBridgeAir()
        {
            twins[1] = -1;
            Reject(Check(Area()), "adjacency", 1);
            twins[3] = -1;
            Reject(Check(Area()), "boundary", 0);
            twins[1] = 3;
            twins[3] = 1;
            var vertices = mesh.vertices;
            vertices[3].z += .0000001f;
            mesh.vertices = vertices;
            header = new SurfaceHeader("mesh", "masks", "controls", new NoseLayout.Surface(mesh).Fingerprint(),
                "42", header.ZoneIds, header.MaskIndices);
            Reject(Check(Area()), "adjacency", 0);
        }

        [Test]
        public void SweptStripCannotSkipAnInteriorCellAndWorksInBothDirections()
        {
            var left = new[] { new[] { M(-6,-6), M(-6,-3) } };
            var right = new[] { new[] { M(1,-6), M(1,-3) } };
            maps[3].Bits[17 * 16 + 6] |= 1 << 4;
            Assert.That(Check(new Footprint(Start, left, .001f)).Valid, Is.True);
            Assert.That(Check(new Footprint(Start, right, .001f)).Valid, Is.True);
            Reject(Check(new Footprint(Start, left, .001f, right)), "exclude", 0);
            Reject(Check(new Footprint(Start, right, .001f, left)), "exclude", 0);
        }

        [Test]
        public void ZonesAndBothSidesOfCellBoundariesUseNativeResolutions()
        {
            maps[2] = Grid(16, 8, false);
            Reject(Check(Area()), "zones", 0);
            maps[2] = Grid(16, 8, true);
            var edge = new Footprint(Start, new[] { new[] { M(0,-6), M(0,-2) } }, .001f);
            foreach (int x in new[] { 63, 64 })
            {
                maps[3] = Grid(128, 64, false);
                maps[3].Bits[19 * 16 + x/8] |= (byte)(1 << (x%8));
                Reject(Check(edge), "exclude", 0);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FirstSurfaceIncludesTinyInteriorBlockersButNotGeometryBehind(bool orthographic)
        {
            view.orthographic = orthographic;
            root.transform.SetPositionAndRotation(new Vector3(.25f,.125f,.1f), Quaternion.Euler(7,30,8));
            Build(M(2,-3,1), M(2,-2,1), M(3,-3,1));
            Assert.That(Check(Area()).Valid, Is.True);
            Build(M(2,-3,-1), M(2,-2.95f,-1), M(2.05f,-3,-1));
            Reject(Check(Area()), "occluded", 2);
        }

        [Test]
        public void SpatiallyInterleavedBlockersKeepOriginalFaceOrder()
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            for (int i = 0; i < 80; i++)
            {
                float x = i == 17 ? 2 : i == 75 ? -3 : (i%2 == 0 ? 1 : -1)*(13+i*.1f);
                vertices.Add(M(x,-3,-1));
                vertices.Add(M(x,-2.95f,-1));
                vertices.Add(M(x+.05f,-3,-1));
            }
            Build(vertices.ToArray());
            Reject(Check(Area()), "occluded", 19);
        }

        [Test]
        public void FootprintMustFitViewportAndStayOnRestWithFiniteLocalGaps()
        {
            var lifted = new[] { new[] { M(-2,-2,-.25f) } };
            var result = Check(new Footprint(Start, lifted, .0003f));
            Assert.That(result.Valid, Is.True);
            Assert.That(result.Supports.Max(sample => sample.GapM), Is.EqualTo(.00025f).Within(1e-8f));
            Reject(Check(new Footprint(Start, lifted, .0001f)), "gap", 0);
            Reject(Check(new Footprint(Start, new[] { Box(-5,-5,12,4) }, .001f)), "boundary", 1);
            Reject(Check(new Footprint(Start, new[] { new[] { M(float.NaN,0) } }, .001f)), "contour", 0);
            view.orthographicSize = .0045f;
            Reject(Check(Area()), "viewport", 0);
        }

        [Test]
        public void ProfileV2VerifiesTargetsButKeepsExcludedControlsAndTheLiveSession()
        {
            var profile = ScriptableObject.CreateInstance<CharacterProfile>();
            var mask = new Texture2D(2, 2);
            var json = new TextAsset(@"{
              ""schemaVersion"":1, ""meshVersion"":""mesh"", ""unityMeshSha256"":""" + header.UnityMeshSha256 + @""",
              ""masksVersion"":""masks"", ""controlPointsVersion"":""controls"", ""generatorSeed"":""42"",
              ""zones"":[
                {""id"":""nose"", ""maskIndex"":0,
                 ""controlPoints"":[{""id"":1,""triangle"":1,""weights"":{""x"":1,""y"":0,""z"":0}}],
                 ""targets"":[{""id"":4,""triangle"":0,""weights"":{""x"":0.4,""y"":0.3,""z"":0.3}}]},
                {""id"":""cheek"", ""maskIndex"":1,
                 ""controlPoints"":[{""id"":2,""triangle"":1,""weights"":{""x"":0,""y"":0,""z"":1}}],
                 ""targets"":[]}
              ]
            }");
            try
            {
                using var serialized = new SerializedObject(profile);
                serialized.FindProperty("mesh").objectReferenceValue = mesh;
                serialized.FindProperty("bindings").objectReferenceValue = json;
                serialized.FindProperty("masksVersion").stringValue = "masks";
                var masks = serialized.FindProperty("masks");
                masks.arraySize = 2;
                for (int i = 0; i < 2; i++) masks.GetArrayElementAtIndex(i).objectReferenceValue = mask;
                var mode = serialized.FindProperty("mode");
                mode.enumValueIndex = (int)CharacterProfile.ProfileMode.DiagnosticV1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var router = new GestureRouter();
                Assert.That(profile.CreateSession(rest, router).Layout.Support, Is.Null);
                mode.enumValueIndex = (int)CharacterProfile.ProfileMode.ToolsV2;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<InvalidDataException>(() => profile.CreateSession(rest, router));
                gates[1] = 0;
                gates[3] = 1;
                var live = profile.OpenSupported(rest, router, Pack(), gates);
                Assert.That(live.Layout.Support, Is.Not.Null);
                Assert.That(live.Zones[1].ControlPoints[0].Triangle, Is.EqualTo(1));
                var bytes = Pack();
                bytes[0] ^= 1;
                var stale = Assert.Throws<InvalidDataException>(() => profile.OpenSupported(rest, router, bytes, gates));
                Assert.That(stale.Message, Does.Contain("support-hash"));
                gates[0] = 2;
                var owner = Assert.Throws<InvalidDataException>(() => profile.OpenSupported(rest, router, Pack(), gates));
                Assert.That(owner.Message, Does.Contain("owner"));
                gates[0] = 1;
                maps[0] = Grid(8, 8, false);
                var coverage = Assert.Throws<InvalidDataException>(() => profile.OpenSupported(rest, router, Pack(), gates));
                Assert.That(coverage.Message, Does.Contain("owner-mask"));
                Assert.That(live.Loop.RemainingCount, Is.EqualTo(1));
                var query = new SupportQuery(rest, live.Layout.Support);
                Assert.That(query.Check(new Footprint(Start, new[] { Box(-6,-6,-2,-2) }, .001f), view).Valid, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(json);
                Object.DestroyImmediate(mask);
            }
        }

        [Test]
        public void CoincidentSliceProjectionsCannotHideAnAirGap()
        {
            var previous = Box(-6,-6,-2,-2);
            previous[2].z = -.002f;
            var current = Box(-6,-6,-2,-2);
            Reject(Check(new Footprint(Start, new[] { current }, .0001f, new[] { previous })), "gap", 0);
            Reject(Check(new Footprint(Start, new[] { previous }, .0001f, new[] { current })), "gap", 0);
        }

        [Test]
        public void SlopedSupportReturnsTrueGapAndHiddenAnchorIsRejected()
        {
            var v = mesh.vertices;
            v[5].z = .002f;
            mesh.vertices = v;
            header = new SurfaceHeader("mesh","masks","controls", new NoseLayout.Surface(mesh).Fingerprint(),
                "42", header.ZoneIds, header.MaskIndices);
            Reject(Check(Area()), "gap", 1);
            var result = Check(new Footprint(Start, Area().ContoursM, .0011f));
            Assert.That(result.Valid, Is.True, result.Reason);
            Assert.That(result.Supports.Max(p => p.GapM), Is.EqualTo(.001f).Within(1e-7f));
            Build(M(-5,-5,-1), M(-5,-2,-1), M(-2,-5,-1));
            var point = new Footprint(Start, new[] { new[] { M(-4,-4) } }, .0001f);
            Reject(Check(point), "occluded", 2);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExactSeamTouchChecksBothOwners(bool segment)
        {
            var points = segment ? new[] { M(-1,-1), M(0,0) } : new[] { M(0,0) };
            var footprint = new Footprint(Start, new[] { points }, .001f);
            gates[1] = 0;
            gates[3] = 2;
            Reject(Check(footprint), "excluded:2", 1);
            gates[1] = 2;
            gates[3] = 0;
            maps[1] = Grid(8, 8, false);
            Reject(Check(footprint), "owner-mask", 1);
            maps[1] = Grid(8, 8, true);
            var result = Check(footprint);
            Assert.That(result.Valid, Is.True, result.Reason);
            Assert.That(result.Supports.Select(s => s.Triangle).Distinct(), Is.EquivalentTo(new[] { 0, 1 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CellBoundarySurvivesProjectionFromAnOffsetOrigin(bool horizontal)
        {
            var origin = new Anchor(0, new Vector3(.2f,.4f,.4f));
            var points = horizontal ? new[] { M(-6,-5), M(-2,-5) } : new[] { M(-5,-6), M(-5,-2) };
            var footprint = new Footprint(origin, new[] { points }, .001f);
            foreach (int side in new[] { -1, 0 })
            {
                int x = horizontal ? 38 : 32 + side;
                int y = horizontal ? 16 + side : 19;
                maps[3] = Grid(128, 64, false);
                maps[3].Bits[y*16 + x/8] |= (byte)(1 << (x%8));
                Reject(Check(footprint), "exclude", 0);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FirstSweptFailureFollowsMotionRatherThanAnchorOrder(bool reverse)
        {
            // At y=0 the two UV islands map x=-3 and +3 mm to different rows.
            maps[3].Bits[31*16+5] |= 1 << 4;
            maps[3].Bits[32*16+5] |= 1 << 4;
            maps[3].Bits[9*16+10] |= 1 << 3;
            var left = new[] { new[] { M(-6,0) } };
            var right = new[] { new[] { M(6,0) } };
            var footprint = new Footprint(Start, reverse ? left : right, .001f, reverse ? right : left);
            Reject(Check(footprint), "exclude", reverse ? 1 : 0);
        }

        [Test]
        public void ForeignCoplanarPatchIsAmbiguousEvenWithAnUnobstructedPerimeter()
        {
            Build(M(1,-4), M(1,-3.5f), M(1.5f,-4));
            gates[2] = 0;
            gates[5] = 2;
            Reject(Check(Area()), "ambiguous", 2);
        }

        [Test]
        public void ReturnedSmoothNormalsMustPointOutOfTheRestSurface()
        {
            mesh.normals = Enumerable.Repeat(Vector3.forward, mesh.vertexCount).ToArray();
            header = new SurfaceHeader("mesh","masks","controls", new NoseLayout.Surface(mesh).Fingerprint(),
                "42", header.ZoneIds, header.MaskIndices);
            Reject(Check(Area()), "normal", 0);
        }
    }
}
