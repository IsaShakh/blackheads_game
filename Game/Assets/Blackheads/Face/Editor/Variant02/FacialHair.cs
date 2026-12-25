using System.IO;
using System.Linq;
using Blackheads.Gestures;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face.Editor
{
    internal static class FacialHair
    {
        const string Root = Variant02Importer.Root;
        internal static MeshRenderer Install(Transform parent)
        {
            // Extract the actual roots, midpoints, tips and radii. One tapered
            // strip per guide, with subpixel coverage in the fragment shader.
            const int samples = 3;
            using var stream = File.OpenRead("Logs/A416/vellus.bin");
            using var reader = new BinaryReader(stream);
            int count = (int)stream.Length/80;
            if (count != 9117 || stream.Length != count*80) throw new InvalidDataException("Vellus");
            var surface = new NoseLayout.Surface(parent.Find("Face02").GetComponent<MeshFilter>().sharedMesh);
            var layout = JsonUtility.FromJson<FaceSetup.Table>(FaceSetup.Load<TextAsset>("Diagnostic.json").text);
            var holes = layout.zones.SelectMany(z => z.targets).Select(b => surface.Resolve(b).Position).ToArray();
            int hidden = 0;
            var points = new Vector3[5];
            var radii = new float[5];
            var v = new Vector3[count*samples*2];
            var n = new Vector3[v.Length];
            var axes = new Vector3[v.Length];
            var uv = new Vector2[v.Length];
            var t = new int[(samples-1)*count*6];
            int i = 0, j = 0;
            for (int k = 0; k < count; k++)
            {
                for (int s = 0; s < 5; s++)
                {
                    points[s] = new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    radii[s] = reader.ReadSingle();
                }
                // Fade the complete strand if it would bridge an opening. The
                // original curves and guides remain intact for other layouts.
                float clearance = .001f;
                foreach (var hole in holes)
                for (int s=0; s<4; s+=2)
                {
                    var d = points[s+2]-points[s];
                    float f = Mathf.Clamp01(Vector3.Dot(hole-points[s],d)/Mathf.Max(1e-14f,d.sqrMagnitude));
                    clearance = Mathf.Min(clearance,(points[s]+f*d-hole).magnitude);
                }
                float weight = Mathf.SmoothStep(0,1,(clearance-.00062f)/.00025f);
                if (weight==0) hidden++;
                var axis = (2*points[2]-points[0]-points[4]).normalized;
                for (int s = 0; s < 5; s+=2)
                {
                    var tangent = (points[Mathf.Min(4,s+1)]-points[Mathf.Max(0,s-1)]).normalized;
                    v[i] = v[i+1] = points[s];
                    n[i] = n[i+1] = tangent;
                    axes[i] = axes[i+1] = axis;
                    uv[i] = new Vector2(-radii[s],weight);
                    uv[i+1] = new Vector2(radii[s],weight);
                    if (s != 4)
                    {
                        t[j++] = i; t[j++] = i+1; t[j++] = i+2;
                        t[j++] = i+1; t[j++] = i+3; t[j++] = i+2;
                    }
                    i+=2;
                }
            }
            Debug.Log($"A416 {hidden} strands crossing the pore margins");
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(Root+"Vellus.asset");
            if (!mesh)
            {
                mesh = new Mesh { name = "Cheek fibres" };
                AssetDatabase.CreateAsset(mesh,Root+"Vellus.asset");
            }
            mesh.Clear();
            mesh.vertices = v;
            mesh.normals = n;
            mesh.uv = uv;
            mesh.SetUVs(1,axes);
            mesh.triangles = t;
            var bounds = mesh.bounds;
            bounds.Expand(.004f);
            mesh.bounds = bounds;
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            var shader = FaceSetup.Load<Shader>("Vellus.shader");
            if (ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException("Fibre shader");
            var material = AssetDatabase.LoadAssetAtPath<Material>(Root+"Vellus.mat");
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material,Root+"Vellus.mat");
            }
            var node = parent.Find("Cheek fibres");
            if (!node)
            {
                node = new GameObject("Cheek fibres",typeof(MeshFilter),typeof(MeshRenderer)).transform;
                node.SetParent(parent,false);
            }
            node.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = node.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return r;
        }
    }
}
