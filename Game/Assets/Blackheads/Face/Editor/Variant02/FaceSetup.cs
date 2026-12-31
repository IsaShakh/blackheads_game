using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    public static class FaceSetup
    {
        const string Root = Variant02Importer.Root;
        const string Output = "../experiments/nose/face/unity/reports/";
        const string Lights = "Variant02/Visibility.bytes";
        internal static T Load<T>(string file) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(Root + file) ?? throw new FileNotFoundException(file);

        public static void Light()
        {
            Variant02Check.Recheck();
            var head = Object.Instantiate(Load<GameObject>("Face02.fbx"));
            try
            {
                var node = head.transform.Find("Face02");
                var collider = node.gameObject.AddComponent<MeshCollider>();
                var mesh = collider.sharedMesh = node.GetComponent<MeshFilter>().sharedMesh;
                string hash = new NoseLayout.Surface(mesh).Fingerprint();
                var asset = NoseSceneBuilder.BakeVisibility(head.transform, collider, hash, Lights);
                var bytes = asset.bytes;
                var sums = new long[4];
                var vertices = mesh.vertices;
                var seen = new Dictionary<Vector3,int>();
                int seams = 0;
                for (int i = 0; i < vertices.Length; i++)
                {
                    int start = hash.Length + 4*i;
                    for (int k = 0; k < 4; k++) sums[k] += bytes[start+k];
                    if (!seen.TryGetValue(vertices[i],out int other)) seen.Add(vertices[i],start);
                    else
                    {
                        seams++;
                        for (int k = 0; k < 4; k++)
                            Require(bytes[start+k] == bytes[other+k], "Split vertex light");
                    }
                }
                Require(bytes.Length == 424612 && seams == 1809, "Visibility length");
                Debug.Log($"A416 Light {bytes.Length} bytes, {seams} pairs, sums {string.Join(",",sums)}");
                File.WriteAllText(Output+"visibility.txt", $"{hash}\n{mesh.vertexCount} vertices, 4 x 48 rays, {seams} split pairs\nRGBA sums {string.Join(",",sums)}\n");
            }
            finally { Object.DestroyImmediate(head); }
        }

        static void Require(bool ok, string error)
        {
            if (!ok) throw new InvalidDataException(error);
        }

        [Serializable] internal class Zone
        {
            public string id;
            public int maskIndex;
            public NoseLayout.Binding[] controlPoints, targets;
        }

        [Serializable] internal class Table
        {
            public int schemaVersion;
            public string meshVersion, unityMeshSha256, masksVersion, controlPointsVersion, generatorSeed;
            public Zone[] zones;
        }

        static CharacterProfile MakeProfile(MeshCollider collider)
        {
            var mesh = collider.sharedMesh;
            var surface = new NoseLayout.Surface(mesh);
            var table = JsonUtility.FromJson<Table>(Load<TextAsset>("Bindings.json").text);
            Require(table.unityMeshSha256 == surface.Fingerprint(), "Stale profile");
            var gates = Load<TextAsset>("Eligibility.bytes").bytes;
            var targets = table.zones.Select(z => new List<NoseLayout.Binding>()).ToArray();
            var poses = new List<Vector3>();
            var masks = new List<Texture2D>();
            var rim = new LoopRim(collider);
            using var log = File.CreateText(Output+"targets.csv");
            log.WriteLine("id,owner,triangle,xMm,yMm,zMm,nx,ny,nz,u,v");
            try
            {
                foreach (string key in table.zones.Select(z => z.id).Concat(new[] {"Exclude","Zones"}))
                {
                    var copy = new Texture2D(2,2,TextureFormat.RGBA32,false,true);
                    masks.Add(copy);
                    Require(copy.LoadImage(File.ReadAllBytes(Root + key + ".png")),key);
                }
                Physics.SyncTransforms();
                // Fixed diagnostic samples, separate from control point IDs and A2.3.
                Add(0,1);
                Add(0,17);
                foreach (int side in new[] {1,-1})
                foreach (var (x,y) in new[] {(12f,3f),(14.7f,2.2f),(19.7f,5f),(14f,8f),(22f,8f),
                             (27f,5f),(34f,6f),(43f,11f),(54f,6f),(59f,6f)})
                    Add(x*side,y);

                void Add(float x,float y)
                {
                    Require(collider.Raycast(new Ray(new Vector3(x,y,-65)*.001f,Vector3.forward),out var hit,.2f),"Miss");
                    int face = hit.triangleIndex;
                    int owner = gates[face]-1;
                    Require(owner >= 0 && owner < 3 && gates[gates.Length/2+face] == 0,$"Forbidden {x},{y}");
                    var binding = new NoseLayout.Binding { id = poses.Count+4, triangle = face, weights = hit.barycentricCoordinate };
                    var t = surface.Resolve(binding);
                    bool In(int i) => masks[i].GetPixel(Mathf.FloorToInt(t.UV.x*masks[i].width),
                        Mathf.FloorToInt(t.UV.y*masks[i].height),0).r >= .5f;
                    Require(In(owner) && !In(3) && In(4) && !In((owner+1)%3) && !In((owner+2)%3),$"Mask {x},{y}");
                    Require(Vector3.Distance(t.Position,hit.point)<.000001f && t.Normal.z < 0 &&
                        rim.Fit(t.Position,t.Normal) && poses.All(p => Vector3.Distance(p,t.Position)>.0025f),$"Fit {x},{y}");
                    targets[owner].Add(binding);
                    poses.Add(t.Position);
                    var p = t.Position*1000;
                    var n = t.Normal;
                    log.WriteLine(FormattableString.Invariant($"{binding.id},{table.zones[owner].id},{face},{p.x:R},{p.y:R},{p.z:R},{n.x:R},{n.y:R},{n.z:R},{t.UV.x:R},{t.UV.y:R}"));
                }
            }
            finally
            {
                foreach (var mask in masks) Object.DestroyImmediate(mask);
                Object.DestroyImmediate(rim.Mesh);
            }
            for (int i = 0; i < table.zones.Length; i++) table.zones[i].targets = targets[i].ToArray();
            File.WriteAllText(Root+"Diagnostic.json",JsonUtility.ToJson(table,true)+"\n");
            AssetDatabase.ImportAsset(Root+"Diagnostic.json",ImportAssetOptions.ForceSynchronousImport);
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"Character.asset");
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<CharacterProfile>();
                AssetDatabase.CreateAsset(profile,Root+"Character.asset");
            }
            var data = new SerializedObject(profile);
            data.FindProperty("mesh").objectReferenceValue = mesh;
            data.FindProperty("bindings").objectReferenceValue = Load<TextAsset>("Diagnostic.json");
            data.FindProperty("masksVersion").stringValue = table.masksVersion;
            var slots = data.FindProperty("masks");
            slots.arraySize = table.zones.Length;
            foreach (var zone in table.zones)
                slots.GetArrayElementAtIndex(zone.maskIndex).objectReferenceValue = Load<Texture2D>(zone.id+".png");
            data.ApplyModifiedPropertiesWithoutUndo();
            var session = profile.CreateSession(collider,new GestureRouter());
            Require(session.Layout.Count == poses.Count && session.Zones.All(z => session.GetZoneProgress(z.Id).InitialCount > 0),"Layout");
            Debug.Log($"A416 {poses.Count} targets, {session.Zones.Count} zones");
            return profile;
        }

        public static void BuildProbe()
        {
            Require(Application.isBatchMode && EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64,
                "Use Windows editor target");
            var report = BuildPipeline.BuildPlayer(new[] { NoseSceneBuilder.ScenePath },
                "Builds/A416/Face.exe",BuildTarget.StandaloneWindows64,BuildOptions.Development);
            Require(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded,"Player build");
            Debug.Log("A416 probe bytes "+report.summary.totalSize);
        }

        public static void Install()
        {
            Require(Application.isBatchMode, "Use a clean batch session");
            var shader = Load<Shader>("Portrait.shader");
            Require(!ShaderUtil.ShaderHasError(shader),"Portrait shader error");
            var skin = AssetDatabase.LoadAssetAtPath<Material>(Root+"Portrait.mat");
            if (!skin)
            {
                skin = new Material(shader);
                AssetDatabase.CreateAsset(skin,Root+"Portrait.mat");
            }
            foreach (var key in new[] {"Albedo","Normal","Surface","Film","Zones","MicroHeight","Edges","Macro","Central"})
                skin.SetTexture("_"+key,Load<Texture2D>(key+".png"));
            skin.SetTexture("_Micro",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Blackheads/Face/Maps/MicroHeight.png"));
            skin.SetFloat("_Feather",1);
            EditorUtility.SetDirty(skin);
            AssetDatabase.SaveAssetIfDirty(skin);

            var scene = EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            var view = Object.FindFirstObjectByType<LoopView>();
            var data = new SerializedObject(view);
            var col = data.FindProperty("variantSurface").objectReferenceValue as MeshCollider;
            if (!col)
            {
                foreach (var r in view.GetComponentsInChildren<MeshRenderer>())
                {
                    r.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
                var head = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>("Face02.fbx"),scene);
                head.transform.SetParent(view.transform,false);
                var node = head.transform.Find("Face02");
                col = node.gameObject.AddComponent<MeshCollider>();
                col.sharedMesh = node.GetComponent<MeshFilter>().sharedMesh;
            }
            var renderer = col.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = skin;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            var table = JsonUtility.FromJson<Table>(Load<TextAsset>("Diagnostic.json").text);
            Assign("fibres",FacialHair.Install(col.transform.parent));
            Assign("variantSurface",col);
            Assign("profile",Load<CharacterProfile>("Character.asset"));
            AssignTools(data,col);
            Assign("variantLight",Load<TextAsset>("Visibility.bytes"));
            Assign("variantSkin",skin);
            Assign("eligibility",Load<TextAsset>("Eligibility.bytes"));
            data.FindProperty("variantHash").stringValue = table.unityMeshSha256;
            data.FindProperty("variantMesh").stringValue = table.meshVersion;
            data.FindProperty("variantMasks").stringValue = table.masksVersion;
            data.FindProperty("variantControls").stringValue = table.controlPointsVersion;
            data.ApplyModifiedPropertiesWithoutUndo();
            var camera = view.Camera;
            camera.transform.SetPositionAndRotation(new Vector3(0,-.00507f,-.13868f),Quaternion.Euler(-3,0,0));
            camera.fieldOfView = Camera.FocalLengthToFieldOfView(116,37);
            Require(EditorSceneManager.SaveScene(scene),"Save");
            Debug.Log("A416 Saved "+scene.path);
            void Assign(string name,Object value) => data.FindProperty(name).objectReferenceValue = value;
        }

        // Update just the ToolsV2 entry point without rebaking any of the approved art.
        public static void InstallTools()
        {
            Require(Application.isBatchMode, "Use a clean batch session");
            var scene = EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            var data = new SerializedObject(Object.FindFirstObjectByType<LoopView>());
            var rest = (MeshCollider)data.FindProperty("variantSurface").objectReferenceValue;
            AssignTools(data,rest);
            if (data.ApplyModifiedPropertiesWithoutUndo()) Require(EditorSceneManager.SaveScene(scene),"Save");
        }

        static void AssignTools(SerializedObject data,MeshCollider rest)
        {
            var profile = Load<CharacterProfile>("ToolsProfile.asset");
            var current = profile.CreateSession(rest,new GestureRouter());
            Require(current.Layout.Support?.SupportHash == ToolZoneBake.SupportHash && current.Loop.InitialCount == 0 &&
                current.Zones.Select(z => z.Id).SequenceEqual(new[] { "nose", "left-cheek", "right-cheek",
                    "forehead", "glabella", "chin", "jaw" }) && current.Zones.Sum(z => z.ControlPoints.Count) == 61,
                "Run ToolZoneBake.Stage7 before installing the tools");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Blackheads/Face/Nozzle.shader");
            Require(shader && !ShaderUtil.ShaderHasError(shader),"Nozzle shader missing or invalid");
            data.FindProperty("shapesExport").objectReferenceValue = Load<TextAsset>("SkinShapes.json");
            data.FindProperty("toolsProfile").objectReferenceValue = profile;
            var gates = new SerializedObject(profile).FindProperty("eligibility").objectReferenceValue;
            Require(gates == Load<TextAsset>("Tools/Eligibility.bytes"),"ToolsV2 triangle gates differ");
            data.FindProperty("toolsEligibility").objectReferenceValue = gates;
            data.FindProperty("nozzleShader").objectReferenceValue = shader;
            var strip = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Blackheads/Face/Strip.shader");
            Require(strip && !ShaderUtil.ShaderHasError(strip),"Strip shader missing or invalid");
            data.FindProperty("stripShader").objectReferenceValue = strip;
            var pads = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Blackheads/Face/FingerPads.shader");
            Require(pads && !ShaderUtil.ShaderHasError(pads),"Finger shader missing or invalid");
            data.FindProperty("fingerShader").objectReferenceValue = pads;
            data.FindProperty("fingerRings").objectReferenceValue = Load<TextAsset>("FingerPads.json");
        }

        internal static void MakeToolsProfile(MeshCollider rest)
        {
            const string path = Root+"ToolsProfile.asset";
            var bindings = Load<TextAsset>("Tools/Bindings.json");
            var table = JsonUtility.FromJson<Table>(bindings.text);
            Require(table.zones.All(z => z.targets.Length == 0),"Expected controls only");
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(path);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<CharacterProfile>();
                AssetDatabase.CreateAsset(profile,path);
            }
            var data = new SerializedObject(profile);
            data.FindProperty("mesh").objectReferenceValue = rest.sharedMesh;
            data.FindProperty("mode").intValue = (int)CharacterProfile.ProfileMode.ToolsV2;
            data.FindProperty("bindings").objectReferenceValue = bindings;
            data.FindProperty("support").objectReferenceValue = Load<TextAsset>("Tools/Support.bytes");
            data.FindProperty("eligibility").objectReferenceValue = Load<TextAsset>("Tools/Eligibility.bytes");
            data.FindProperty("masksVersion").stringValue = table.masksVersion;
            var masks = data.FindProperty("masks");
            masks.arraySize = table.zones.Length;
            foreach (var zone in table.zones)
                masks.GetArrayElementAtIndex(zone.maskIndex).objectReferenceValue = Load<Texture2D>("Tools/"+zone.id+".png");
            data.ApplyModifiedPropertiesWithoutUndo();
            CharacterSession session = null;
            var result = profile.TryStart(rest,new GestureRouter(),Array.Empty<Placement>(),default,0,null,ref session);
            Require(result.Valid, $"ID {result.Id} {result.Reason}");
            AssetDatabase.SaveAssetIfDirty(profile);
            Debug.Log($"ToolsV2 {session.Layout.Support.SupportHash}, {session.Loop.InitialCount} targets");
        }

        public static void Profile()
        {
            var head = Object.Instantiate(Load<GameObject>("Face02.fbx"));
            try
            {
                var node = head.transform.Find("Face02");
                var collider = node.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = node.GetComponent<MeshFilter>().sharedMesh;
                AssetDatabase.SaveAssetIfDirty(MakeProfile(collider));
            }
            finally { Object.DestroyImmediate(head); }
        }
    }
}
