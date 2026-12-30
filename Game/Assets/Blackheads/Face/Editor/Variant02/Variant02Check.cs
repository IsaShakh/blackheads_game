using System;
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    internal sealed class Variant02Importer : AssetPostprocessor
    {
        internal const string Root = "Assets/Blackheads/Face/Variant02/";
        internal const string Model = Root + "Face02.fbx";

        void OnPreprocessModel()
        {
            if (assetPath != Model) return;
            var m = (ModelImporter)assetImporter;
            m.globalScale = 1;
            m.useFileScale = m.isReadable = true;
            m.bakeAxisConversion = m.importAnimation = m.importBlendShapes = false;
            m.animationType = ModelImporterAnimationType.None;
            m.materialImportMode = ModelImporterMaterialImportMode.None;
            m.importNormals = ModelImporterNormals.Import;
            m.importTangents = ModelImporterTangents.CalculateMikk;
            m.meshCompression = ModelImporterMeshCompression.Off;
            m.optimizeMeshPolygons = m.optimizeMeshVertices = m.weldVertices = false;
            m.indexFormat = ModelImporterIndexFormat.UInt32;
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root, StringComparison.Ordinal)) return;
            string name = Path.GetFileNameWithoutExtension(assetPath);
            bool mask = name is "nose" or "left-cheek" or "right-cheek" or "forehead" or "glabella" or "chin" or "jaw" or "Exclude";
            // Tools/Zones retains the soft G and B channels, but its R channel is a binary gate.
            bool point = mask || assetPath == Root + "Tools/Zones.png";
            bool height = name is "MicroHeight" or "Central" or "Macro" or "Edges";
            var m = (TextureImporter)assetImporter;
            m.textureType = name == "Normal" ? TextureImporterType.NormalMap :
                mask || height ? TextureImporterType.SingleChannel : TextureImporterType.Default;
            if (height || mask)
            {
                var settings = new TextureImporterSettings();
                m.ReadTextureSettings(settings);
                settings.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
                m.SetTextureSettings(settings);
            }
            m.sRGBTexture = name == "Albedo";
            m.convertToNormalmap = m.flipGreenChannel = m.alphaIsTransparency = false;
            m.maxTextureSize = name == "Macro" ? 8192 : 4096;
            m.textureCompression = TextureImporterCompression.Uncompressed;
            m.wrapMode = TextureWrapMode.Clamp;
            m.filterMode = point ? FilterMode.Point : FilterMode.Trilinear;
            m.mipmapEnabled = !point;
            if (height || mask)
            {
                var defaults = m.GetDefaultPlatformTextureSettings();
                defaults.format = height ? TextureImporterFormat.R16 : TextureImporterFormat.R8;
                m.SetPlatformTextureSettings(defaults);
            }
        }
    }

    public static class Variant02Check
    {
        const string Root = Variant02Importer.Root;
        const string Model = Variant02Importer.Model;
        const string Work = "../experiments/nose/face/game/";
        static readonly string[] Ids = { "nose", "left-cheek", "right-cheek" };

#pragma warning disable CS0649
        [Serializable] internal sealed class Point
        {
            public int id, triangle;
            public string name, zone;
            public bool available;
            public Vector3 position, normal, weights;
            public Vector2 uv;
        }

        [Serializable] internal sealed class Source
        {
            public string meshVersion, masksVersion, controlPointsVersion;
            public Point[] anchors;
        }
#pragma warning restore CS0649

        [Serializable] sealed class Zone
        {
            public string id;
            public int maskIndex;
            public NoseLayout.Binding[] controlPoints, targets = Array.Empty<NoseLayout.Binding>();
        }

        [Serializable] sealed class Table
        {
            public int schemaVersion = 1;
            public string meshVersion, unityMeshSha256, masksVersion, controlPointsVersion, generatorSeed = "";
            public Zone[] zones;
        }

        [Serializable] sealed class Evidence
        {
            public string unity = Application.unityVersion, hash, indexFormat;
            public int vertices, triangles, controls, winding;
            public float scaleM, maxDeltaM, maxUV, minNormal = 1, minTangent = 1;
            public string[] maps;
            public string[] rejectedRim;
            public int passSamples, upperProbes, seamPairs;
            public float maxRouteStepMm, maxRingStepMm;
            public int denseEmptyVertices, denseEmptyTriangles, denseEmptyStride, baseStride;
            public float maxSeamGap;
        }

        static T Load<T>(string path) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new FileNotFoundException(path);

        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        static Vector3 Read(BinaryReader reader) =>
            new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        static Mesh Skin()
        {
            var obj = Load<GameObject>(Model);
            var child = obj.transform.Find("Face02");
            Check(child && child.localToWorldMatrix.isIdentity, "Local frame");
            return child.GetComponent<MeshFilter>().sharedMesh;
        }

        // Match every corner, without assuming which corner Unity puts first.
        static int[] Corners(Mesh mesh, Evidence report, string corners)
        {
            int[] indices = mesh.triangles;
            var v = mesh.vertices;
            var n = mesh.normals;
            var uv = mesh.uv;
            var tg = mesh.tangents;
            int[] order = new int[3];
            using var file = File.OpenRead(corners);
            using var reader = new BinaryReader(file);
            Check(file.Length == indices.Length * 44L, "Indices");
            for (int i = 0; i < indices.Length; i++)
            {
                var p = Read(reader);
                int start = i - i % 3;
                if (i < 3)
                {
                    order[i] = Array.FindIndex(indices, 0, 3, k => (v[k] - p).sqrMagnitude < 1e-14f);
                    Check(order[i] >= 0, "First triangle");
                }
                int j = indices[start + order[i % 3]];
                report.maxDeltaM = Mathf.Max(report.maxDeltaM, Vector3.Distance(v[j], p));
                report.minNormal = Mathf.Min(report.minNormal, Vector3.Dot(n[j], Read(reader)));
                report.maxUV = Mathf.Max(report.maxUV, Vector2.Distance(uv[j], new Vector2(reader.ReadSingle(), reader.ReadSingle())));
                report.minTangent = Mathf.Min(report.minTangent, Vector3.Dot(tg[j], Read(reader)));
                // The XZY permutation reverses the orientation of the Blender tangent frame.
                Check(tg[j].w == -1, "Unexpected tangent sign " + tg[j].w);
            }
            report.winding = order[0] * 100 + order[1] * 10 + order[2];
            Debug.Log(JsonUtility.ToJson(report));
            Check(order.Distinct().Count() == 3 && report.maxDeltaM < 1e-6f && report.minNormal > .9999f &&
                report.minTangent > .995f && report.maxUV < .00001f, "Corner mismatch");
            return order;
        }

        // Exercise the real 96-ray rim without creating a tool or editing a scene.
        static void Probe(Source src, Mesh mesh, Evidence report, MeshCollider collider)
        {
            var rim = new LoopRim(collider);
            try
            {
                report.rejectedRim = src.anchors.Where(p => !rim.Fit(p.position, p.normal))
                    .Select(p => p.name).ToArray();
                var bytes = Load<TextAsset>(Root + "Eligibility.bytes").bytes;
                Check(bytes.Length == report.triangles * 2, "Eligibility length");
                for (int i = 0; i < report.triangles; i++)
                {
                    byte owner = bytes[i], exclusion = bytes[i + report.triangles];
                    Check(owner <= 3 && exclusion <= 3 && (owner == 0) == (exclusion != 0), "Triangle mask");
                }
                Check(report.rejectedRim.SequenceEqual(new[] { "AfterL" }), "Changed rim fit");
                RaycastHit Seat(float x, float y, int side)
                {
                    var ray = new Ray(new Vector3(x * side, y, -65) * .001f, Vector3.forward);
                    Check(collider.Raycast(ray, out var hit, .2f), "Path ray");
                    int owner = bytes[hit.triangleIndex];
                    Check((owner == 1 || owner == (side > 0 ? 2 : 3)) &&
                        rim.Fit(hit.point, rim.Normal(hit)), "Pass at " + x);
                    return hit;
                }

                foreach (int side in new[] { -1, 1 })
                {
                    Seat(12, 3, side);
                    Seat(14.7f, 2.2f, side);
                    Seat(19.7f, 5, side);
                    report.upperProbes += 3;
                    var previousRim = new Vector3[rim.Contacts.Length];
                    foreach (int direction in new[] { -1, 1 })
                    {
                        Vector3 previous = default;
                        int transitions = 0, lastOwner = 0;
                        for (int i = 0; i <= 120; i++)
                        {
                            var hit = Seat(19 + direction * (i - 60) * .1f, 8, side);
                            int owner = bytes[hit.triangleIndex];
                            if (i > 0)
                            {
                                if (lastOwner != owner) transitions++;
                                report.maxRouteStepMm = Mathf.Max(report.maxRouteStepMm,
                                    1000 * Vector3.Distance(hit.point, previous));
                                for (int j = 0; j < previousRim.Length; j++)
                                    report.maxRingStepMm = Mathf.Max(report.maxRingStepMm,
                                        1000 * Vector3.Distance(rim.Contacts[j], previousRim[j]));
                            }
                            previous = hit.point;
                            lastOwner = owner;
                            rim.Contacts.CopyTo(previousRim, 0);
                            report.passSamples++;
                        }
                        Check(transitions == 1 && report.maxRouteStepMm < .12f, "Discontinuous transition");
                    }
                }
                // Compare positions of the same rest vertex on either side of a UV seam
                // as the pressure centre moves across it. UV1 cavity data is separate.
                var v = mesh.vertices;
                var n = mesh.normals;
                var seen = new System.Collections.Generic.Dictionary<Vector3, int>();
                for (int i = 0; i < v.Length; i++)
                {
                    if (!seen.TryGetValue(v[i], out int a)) { seen.Add(v[i], i); continue; }
                    report.seamPairs++;
                    var tangent = Vector3.Cross(n[i], Mathf.Abs(n[i].y) < .95f ? Vector3.up : Vector3.right).normalized;
                    for (int step = -16; step <= 16; step++)
                    {
                        var center = v[i] + tangent * (step * .00025f);
                        Vector3 Moved(int j)
                        {
                            var d = (v[j] - center) * 1000;
                            if (d.sqrMagnitude >= 16 || Vector3.Dot(n[i], n[j]) < .7f) return v[j];
                            float r = Vector3.ProjectOnPlane(d, n[i]).magnitude;
                            float e = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.85f, 1.5f, r)) *
                                Mathf.SmoothStep(1, 0, Mathf.InverseLerp(3.35f, 4, r));
                            return v[j] - .00032f * e * Mathf.Exp(-Mathf.Pow((r - 2.12f) / .91f, 2)) * n[j];
                        }
                        report.maxSeamGap = Mathf.Max(report.maxSeamGap, Vector3.Distance(Moved(i), Moved(a)));
                    }
                }
                Check(report.seamPairs > 0 && report.maxSeamGap < 1e-8f, "Split seam gap");
            }
            finally { Object.DestroyImmediate(rim.Mesh); }
        }

        internal static string Bind(Source src, Mesh mesh, MeshCollider collider, string[] ids, int[] order)
        {
            var geo = new NoseLayout.Surface(mesh);
            var table = new Table
            {
                meshVersion = src.meshVersion, masksVersion = src.masksVersion,
                controlPointsVersion = src.controlPointsVersion, unityMeshSha256 = geo.Fingerprint(),
                zones = ids.Select((id, i) => new Zone { id = id, maskIndex = i,
                    controlPoints = src.anchors.Where(p => p.zone == id).Select(Resolve).ToArray() }).ToArray()
            };
            Check(table.zones.Sum(z => z.controlPoints.Length) == src.anchors.Length, "Unbound anchor");
            return JsonUtility.ToJson(table, true) + "\n";

            NoseLayout.Binding Resolve(Point p)
            {
                Vector3 weights = default;
                for (int i = 0; i < 3; i++) weights[order[i]] = p.weights[i];
                var binding = new NoseLayout.Binding { id = p.id, triangle = p.triangle, weights = weights };
                var point = geo.Resolve(binding);
                Check(Vector3.Distance(point.Position, p.position) < 1e-6f && Vector3.Dot(point.Normal, p.normal) > .9999f &&
                    Vector2.Distance(point.UV, p.uv) < .00001f, p.name);
                var ray = new Ray(new Vector3(p.position.x, p.position.y, -.065f), Vector3.forward);
                Check(collider.Raycast(ray, out var hit, .2f) && hit.triangleIndex == p.triangle &&
                    Vector3.Distance(hit.point, point.Position) < .000002f, "First hit " + p.name);
                return binding;
            }
        }

        public static void Run() => Validate(false);
        public static void Recheck() => Validate(true);

        static void Validate(bool verifyOnly)
        {
            Check(Application.isBatchMode && Application.unityVersion == "6000.3.31f1", "Use project editor in batch mode");
            var mesh = Skin();
            var report = new Evidence { hash = new NoseLayout.Surface(mesh).Fingerprint() };
            var tangents = mesh.tangents;
            var guid = AssetDatabase.AssetPathToGUID(Model);
            AssetDatabase.ImportAsset(Model, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            mesh = Skin();
            Check(guid == AssetDatabase.AssetPathToGUID(Model) && report.hash == new NoseLayout.Surface(mesh).Fingerprint()
                && tangents.SequenceEqual(mesh.tangents), "Reimport");
            report.vertices = mesh.vertexCount;
            report.triangles = mesh.triangles.Length / 3;
            report.indexFormat = mesh.indexFormat.ToString();
            Check(mesh.isReadable && mesh.subMeshCount == 1 && mesh.vertices.Distinct().Count() == 104328 &&
                report.triangles == 208652 && report.indexFormat == "UInt32", "Readable indexed rest surface");
            report.baseStride = mesh.GetVertexBufferStride(0);
            // Isolate the global cost of Edge() in dense mode, independent of any layout.
            // Neutral visibility exists only in memory. No lighting asset or profile is baked.
            var white = Enumerable.Repeat((byte)255, report.hash.Length + 4 * mesh.vertexCount).ToArray();
            System.Text.Encoding.ASCII.GetBytes(report.hash).CopyTo(white, 0);
            var refined = ContactSurface.Create(mesh, Array.Empty<PoreMotion>(), white, report.hash, true);
            try
            {
                report.denseEmptyVertices = refined.vertexCount;
                report.denseEmptyTriangles = (int)refined.GetIndexCount(0) / 3;
                report.denseEmptyStride = refined.GetVertexBufferStride(0);
                Check(refined.indexFormat == UnityEngine.Rendering.IndexFormat.UInt32 &&
                      refined.vertexBufferCount == 1 && mesh.vertexBufferCount == 1, "Memory layout");
            }
            finally { Object.DestroyImmediate(refined); }
            var model = Load<GameObject>(Model).transform;
            Vector3 delta = model.Find("ScaleB").position - model.Find("ScaleA").position;
            report.scaleM = delta.magnitude;
            Check((delta - .01f * Vector3.right).magnitude < .00001f, "Scale or handedness");
            report.maps = Directory.GetFiles(Root, "*.png").OrderBy(p => p, StringComparer.Ordinal).Select(path =>
            {
                string name = Path.GetFileNameWithoutExtension(path);
                var tex = Load<Texture2D>(Root + name + ".png");
                var importer = (TextureImporter)AssetImporter.GetAtPath(Root + name + ".png");
                int h = name is "Surface" or "Film" ? 2048 : 4096;
                Check(tex.height == h && tex.width == (name == "Macro" ? 8192 : name == "Edges" ? 2048 : h) &&
                    importer.sRGBTexture == (name == "Albedo"), name);
                Check(importer.wrapMode == TextureWrapMode.Clamp && !importer.isReadable, name);
                if (name == "Exclude" || Ids.Contains(name))
                    Check(tex.mipmapCount == 1 && tex.format == TextureFormat.R8 && tex.filterMode == FilterMode.Point, name);
                else
                    Check(tex.mipmapCount > 1 && tex.filterMode == FilterMode.Trilinear, name);
                if (name is "Macro" or "Central" or "MicroHeight" or "Edges") Check(tex.format == TextureFormat.R16, name + tex.format);
                return name + " " + tex.format + " " + tex.width + "x" + h + " mips=" + tex.mipmapCount;
            }).ToArray();
            Check(report.maps.Length == 13, "Texture count");
            var src = JsonUtility.FromJson<Source>(Load<TextAsset>(Root + "Anchors.json").text);
            var go = new GameObject("A415 isolated collider") { hideFlags = HideFlags.HideAndDontSave };
            var profile = ScriptableObject.CreateInstance<CharacterProfile>();
            TextAsset bindings = null;
            try
            {
                var col = go.AddComponent<MeshCollider>();
                col.sharedMesh = mesh;
                Physics.SyncTransforms();
                var order = Corners(mesh, report, verifyOnly ? "Logs/A416/corners.bin" : Work + "cache/corners.bin");
                var json = Bind(src, mesh, col, Ids, order);
                report.controls = src.anchors.Length;
                Probe(src, mesh, report, col);
                bindings = new TextAsset(json);
                var data = new SerializedObject(profile);
                data.FindProperty("mesh").objectReferenceValue = mesh;
                var masks = data.FindProperty("masks");
                masks.arraySize = Ids.Length;
                for (int i = 0; i < Ids.Length; i++)
                    masks.GetArrayElementAtIndex(i).objectReferenceValue = Load<Texture2D>(Root + Ids[i] + ".png");
                data.FindProperty("masksVersion").stringValue = src.masksVersion;
                data.FindProperty("bindings").objectReferenceValue = bindings;
                data.ApplyModifiedPropertiesWithoutUndo();
                var session = profile.CreateSession(col, new GestureRouter());
                Check(session.IsComplete && session.Loop == null && session.Layout.Count == 0 &&
                    session.Zones.Count == 3 && session.ActiveZoneId == Ids[0], "Empty profile");
                foreach (string id in Ids) Check(session.SelectZone(id), id);
                if (verifyOnly)
                {
                    Check(File.ReadAllText(Root + "Bindings.json") == json, "Bindings changed");
                    File.WriteAllText("../experiments/nose/face/unity/reports/import.json",
                        JsonUtility.ToJson(report, true) + "\n");
                    Debug.Log("A416 Reimport PASS " + report.hash);
                    return;
                }
                File.WriteAllText(Work + "export/Bindings.json", json);
                if (!File.Exists(Root + "Bindings.json") || File.ReadAllText(Root + "Bindings.json") != json)
                {
                    File.WriteAllText(Root + "Bindings.json", json);
                    AssetDatabase.ImportAsset(Root + "Bindings.json", ImportAssetOptions.ForceSynchronousImport);
                }
                data.FindProperty("bindings").objectReferenceValue = Load<TextAsset>(Root + "Bindings.json");
                data.ApplyModifiedPropertiesWithoutUndo();
                Check(profile.CreateSession(col, new GestureRouter()).IsComplete, "Imported bindings");
                File.WriteAllText(Work + "reports/unity.json", JsonUtility.ToJson(report, true) + "\n");
                Debug.Log("A415 PASS " + report.hash);
            }
            finally
            {
                Object.DestroyImmediate(profile);
                if (bindings) Object.DestroyImmediate(bindings);
                Object.DestroyImmediate(go);
            }
        }
    }
}
