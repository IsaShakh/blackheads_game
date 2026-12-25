using System;
using System.IO;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    // One-time authoring job. Never overwrite an edited scene or unpack Tools.
    public static class NoseSceneBuilder
    {
        public const string ScenePath = "Assets/Blackheads/Scenes/Nose.unity";
        const string Folder = "Assets/Blackheads/Face/";

        public static void Create()
        {
            if (!Application.isBatchMode || File.Exists(ScenePath))
                throw new InvalidOperationException("Run in batch mode only for a missing Nose scene.");
            var shader = Load<Shader>("Skin.shader");
            if (ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException("Skin shader failed");
            var skin = Part("Skin", 0);
            foreach (var map in new[] { "Albedo", "Normal", "Surface", "Zones", "MicroHeight" })
                skin.SetTexture(map == "MicroHeight" ? "_Micro" : "_" + map, Load<Texture2D>("Maps/" + map + ".png"));
            var wax = Part("Plug", 1);
            var metal = Part("Steel", 2);
            EditorUtility.SetDirty(skin);
            AssetDatabase.SaveAssets();
            if (!AssetDatabase.IsValidFolder("Assets/Blackheads/Scenes"))
                AssetDatabase.CreateFolder("Assets/Blackheads", "Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camera = new GameObject("Nose Camera", typeof(AudioListener)).AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.nearClipPlane = .001f;
            camera.farClipPlane = .32f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.22f, .22f, .22f);
            camera.fieldOfView = Camera.FocalLengthToFieldOfView(146, 52 / camera.aspect);
            camera.transform.position = new Vector3(0, -.00896371f, -.15612465f);
            camera.transform.LookAt(new Vector3(0, .007f, -.011f));
            var tools = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab"), scene);
            var feedback = new GameObject("Loop Feedback").AddComponent<LoopFeedback>();
            feedback.GetComponent<AudioSource>().playOnAwake = false;
            var nose = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>("Nose.fbx"), scene);
            foreach (var renderer in nose.GetComponentsInChildren<MeshRenderer>())
            {
                renderer.sharedMaterial = renderer.name == "Nose_Game" ? skin : wax;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            var node = nose.transform.Find("Nose_Game");
            var collider = node.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = node.GetComponent<MeshFilter>().sharedMesh;
            var component = new SerializedObject(nose.AddComponent<LoopView>());
            Set("surface", collider);
            Set("input", tools.GetComponent<GestureInput>());
            Set("view", camera);
            Set("feedback", feedback);
            Set("skin", skin);
            Set("wax", wax);
            Set("metal", metal);
            Set("anchors", Load<TextAsset>("Anchors.json"));
            Set("bindings", Load<TextAsset>("Bindings.json"));
            Set("studio", Bake(nose, collider));
            component.ApplyModifiedPropertiesWithoutUndo();
            if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new IOException(ScenePath);
            Debug.Log("A1.2 saved " + ScenePath);

            void Set(string key, Object value)
            {
                if (!value) throw new InvalidDataException(key);
                component.FindProperty(key).objectReferenceValue = value;
            }

            Material Part(string name, float kind)
            {
                string path = Folder + name + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material) return material;
                material = new Material(shader);
                material.SetFloat("_Part", kind);
                AssetDatabase.CreateAsset(material, path);
                return material;
            }
        }

        public static void RefreshShadows()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run in batch mode.");
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var loop = Object.FindFirstObjectByType<LoopView>();
            var data = new SerializedObject(loop);
            var entry = data.FindProperty("studio");
            entry.objectReferenceValue = Bake(loop.gameObject, loop.GetComponentInChildren<MeshCollider>());
            if (data.ApplyModifiedPropertiesWithoutUndo() && !EditorSceneManager.SaveScene(scene))
                throw new IOException(ScenePath);
        }

        // Visibility of build.py's four light disks on the undeformed face.
        // Do the ray casts offline, independent of the phone's shadow budget.
        static TextAsset Bake(GameObject nose, MeshCollider collider)
        {
            const string file = "Studio.bytes";
            var head = nose.transform;
            var binding = FaceBinding.Load(head, Load<TextAsset>("Anchors.json").text, Load<TextAsset>("Bindings.json").text);
            return BakeVisibility(head, collider, binding.MeshHash, file);
        }

        internal static TextAsset BakeVisibility(Transform head, MeshCollider collider, string hash, string file)
        {
            var v = collider.sharedMesh.vertices;
            var bytes = new byte[hash.Length + v.Length * 4];
            System.Text.Encoding.ASCII.GetBytes(hash).CopyTo(bytes, 0);
            Physics.SyncTransforms();
            Disk(0, new Vector3(-82,105,-70), 42);
            Disk(1, new Vector3(102,50,-70), 44);
            Disk(2, new Vector3(70,80,32), 35);
            Disk(3, new Vector3(0,-65,-66), 57.5f);
            File.WriteAllBytes(Folder + file, bytes);
            AssetDatabase.ImportAsset(Folder + file, ImportAssetOptions.ForceSynchronousImport);
            return Load<TextAsset>(file);

            void Disk(int channel, Vector3 center, float radius)
            {
                const int samples = 48;
                var axis = Quaternion.LookRotation(new Vector3(0,7,-11) - center);
                var rays = new Vector3[samples];
                for (int s = 0; s < samples; s++)
                {
                    float a = s * 2.39996323f;
                    var offset = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (radius * Mathf.Sqrt((s+.5f)/samples));
                    rays[s] = head.TransformPoint((center + axis * offset) * .001f);
                }
                for (int i = 0; i < v.Length; i++)
                {
                    var p = head.TransformPoint(v[i]);
                    int visible = 0;
                    foreach (var from in rays)
                    {
                        var d = p - from;
                        if (!collider.Raycast(new Ray(from,d), out _, d.magnitude - .00005f)) visible++;
                    }
                    bytes[hash.Length + i * 4 + channel] = (byte)(255 * visible / samples);
                }
            }
        }

        static T Load<T>(string file) where T : Object =>
            AssetDatabase.LoadAssetAtPath<T>(Folder + file) ?? throw new FileNotFoundException(file);
    }
}
