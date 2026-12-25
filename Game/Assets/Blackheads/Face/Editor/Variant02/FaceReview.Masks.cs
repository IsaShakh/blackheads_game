using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Blackheads.Gestures;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    public sealed partial class FaceReview
    {
        public static void Masks()
        {
            using var r = new FaceReview(1800,900);
            var cam = r.cam;
            cam.orthographic = true;
            cam.orthographicSize = .036f;
            var loop = r.loop;
            foreach (var renderer in loop.GetComponentsInChildren<MeshRenderer>()) renderer.enabled = false;
            var node = loop.Rest.gameObject;
            var draw = node.GetComponent<MeshRenderer>();
            var filter = node.GetComponent<MeshFilter>();
            var rest = loop.Rest.sharedMesh;
            var release = new List<Object>();
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            Material Flat(Color color)
            {
                var m = new Material(shader);
                m.SetColor("_BaseColor",color);
                release.Add(m);
                return m;
            }
            void Shot(string name,int side = 0)
            {
                var angle = Quaternion.Euler(0,-side*52,0);
                cam.transform.SetPositionAndRotation(new Vector3(side*.04f,0,0)-angle*Vector3.forward*.18f,angle);
                r.Save("debug/"+name,false);
            }
            try
            {
                draw.enabled = true;
                var binary = Flat(Color.white);
                draw.sharedMaterial = binary;
                foreach (string key in new[] {"nose","left-cheek","right-cheek","Exclude"})
                {
                    binary.SetTexture("_BaseMap",FaceSetup.Load<Texture2D>(key+".png"));
                    Shot(key);
                }
                var palette = new[] { Flat(new Color(.15f,.14f,.15f)), Flat(new Color(.86f,.51f,.27f)),
                    Flat(new Color(.15f,.58f,.52f)), Flat(new Color(.31f,.45f,.79f)),Flat(new Color(.78f,.15f,.20f)) };
                var gates = FaceSetup.Load<TextAsset>("Eligibility.bytes").bytes;
                var tri = rest.triangles;
                var groups = palette.Select(_ => new List<int>()).ToArray();
                for (int i=0; i<tri.Length/3; i++)
                {
                    int slot = gates[i+tri.Length/3]!=0 ? 4 : gates[i];
                    for (int k=0; k<3; k++) groups[slot].Add(tri[3*i+k]);
                }
                var copy = Object.Instantiate(rest);
                release.Add(copy);
                copy.subMeshCount = groups.Length;
                for (int i=0; i<groups.Length; i++) copy.SetTriangles(groups[i],i);
                filter.sharedMesh = copy;
                draw.sharedMaterials = palette;
                Shot("eligibility");
                void Pin(NoseLayout.Target target,Material material)
                {
                    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    release.Add(sphere);
                    sphere.GetComponent<Collider>().enabled = false;
                    sphere.GetComponent<Renderer>().sharedMaterial = material;
                    sphere.transform.position = target.Position+.00045f*target.Normal;
                    sphere.transform.localScale = Vector3.one*.0015f;
                }
                var yellow = Flat(Color.yellow);
                for (int i=0; i<loop.Count; i++) Pin(loop.Layout[i],yellow);
                Shot("targets");
                Shot("targetsL",1);
                Shot("targetsR",-1);
                foreach (var obj in release) if (obj is GameObject go) go.SetActive(false);
                var white = Flat(Color.white);
                for (int i=1; i<=24; i++) Pin(loop.Control(i),i>=21 ? yellow : white);
                Shot("controls");
            }
            finally
            {
                filter.sharedMesh = rest;
                foreach (var obj in release) Object.DestroyImmediate(obj);
            }
        }
    }
}
