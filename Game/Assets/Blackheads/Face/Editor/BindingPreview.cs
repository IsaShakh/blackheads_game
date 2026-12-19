using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Blackheads.Face.Editor.BindingGenerator;

namespace Blackheads.Face.Editor
{
    // All coordinates, including the overlay, are projected by the actual capture camera.
    public sealed class BindingPreview
    {
        readonly FaceBinding before, after;
        readonly int[] indices;
        readonly Vector3[] vertices;
        readonly List<string> report = new() { "detail,angle,id,triangle,xBefore,yBefore,xAfter,yAfter" };
        static readonly Color32 Ink = new(18, 30, 40, 255);
        static readonly Color32 Cyan = new(53, 246, 232, 255);
        static readonly Color32 Gold = new(255, 202, 64, 255);
        static readonly Color32 White = new(255, 255, 255, 255);

        [MenuItem("Blackheads/Render nose bindings")]
        public static void Render()
        {
            var output = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/A11"));
            var preview = new BindingPreview();
            NosePreview.RenderViews(output, preview);
            File.WriteAllLines(Path.Combine(output, "projection.csv"), preview.report);
            Debug.Log("A1.1 verified unchanged projections before and after FBX reimport");
        }

        BindingPreview()
        {
            string table = File.ReadAllText(Data);
            Transform Head() => AssetDatabase.LoadAssetAtPath<GameObject>(Model).transform;
            before = FaceBinding.Load(Head(), Anchors, table);
            AssetDatabase.ImportAsset(Model, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var head = Head();
            after = FaceBinding.Load(head, Anchors, table);
            var mesh = head.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh;
            indices = mesh.triangles;
            vertices = mesh.vertices;
        }

        internal int Count => after.Count;
        internal int DetailAngle(int id) => id == 3 ? 0 : 45;
        internal Vector3 Position(int id) => after.TryGetTarget(id, out var p)
            ? p.Position : throw new InvalidDataException("Missing target");

        internal void Mark(Camera camera, Color32[] pixels, int detail, int angle)
        {
            Vector2 Project(Vector3 point) => camera.WorldToScreenPoint(point);
            for (int id = 1; id <= Count; id++)
            {
                if (detail != 0 && id != detail) continue;
                if (!before.TryGetTarget(id, out var old) || !after.TryGetTarget(id, out var p))
                    throw new InvalidDataException("Missing control target");
                var a = Project(old.Position);
                var b = Project(p.Position);
                if (!old.Position.Equals(p.Position) || !a.Equals(b) || old.Triangle != p.Triangle ||
                    !old.Weights.Equals(p.Weights) || !old.Normal.Equals(p.Normal) || !old.UV.Equals(p.UV))
                    throw new InvalidDataException("Reimport moved " + p.Plug.name);
                report.Add(FormattableString.Invariant(
                    $"{detail},{angle},{id},{p.Triangle},{a.x:R},{a.y:R},{b.x:R},{b.y:R}"));

                if (detail == 0)
                {
                    Ring(b, 23, 8, Ink);
                    Ring(b, 23, 4, Cyan);
                    continue;
                }

                Vector2 Corner(int i) => Project(vertices[indices[p.Triangle * 3 + i]]);
                for (int i = 0; i < 3; i++)
                    Line(Corner(i), Corner((i + 1) % 3), Cyan);
                for (int i = 0; i < 3; i++)
                    Dot(Corner(i), 9, Cyan);

                var end = Project(p.Position + p.Normal * .00165f);
                var direction = (end - b).normalized;
                var side = Vector2.Perpendicular(direction);
                Line(b, end, Gold);
                Line(end, end - direction * 38 + side * 22, Gold);
                Line(end, end - direction * 38 - side * 22, Gold);
                Dot(b, 11, White);
                Ring(b, 26, 8, Ink);
                Ring(b, 26, 4, White);
            }

            // Opaque, anti-aliased marks in display space, after accumulating light.
            void Dot(Vector2 point, float radius, Color32 color)
            {
                Ring(point, 0, 2 * radius + 8, Ink);
                Ring(point, 0, 2 * radius, color);
            }

            void Line(Vector2 start, Vector2 end, Color32 color)
            {
                int count = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end)));
                for (int i = 0; i <= count; i++)
                    Ring(Vector2.Lerp(start, end, (float)i / count), 0, 10, Ink);
                for (int i = 0; i <= count; i++)
                    Ring(Vector2.Lerp(start, end, (float)i / count), 0, 5, color);
            }

            void Ring(Vector2 centre, float radius, float width, Color32 color)
            {
                const int size = NosePreview.Size;
                int extent = Mathf.CeilToInt(radius + width / 2 + 1);
                int cx = (int)centre.x, cy = (int)centre.y;
                for (int y = cy - extent; y <= cy + extent; y++)
                for (int x = cx - extent; x <= cx + extent; x++)
                {
                    if (x < 0 || y < 0 || x >= size || y >= size) continue;
                    float distance = Vector2.Distance(new Vector2(x + .5f, y + .5f), centre);
                    float alpha = width * .5f + .5f - Mathf.Abs(distance - radius);
                    int i = y * size + x;
                    if (alpha > 0) pixels[i] = Color32.Lerp(pixels[i], color, alpha);
                }
            }
        }
    }
}
