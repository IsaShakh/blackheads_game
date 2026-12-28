using System;
using System.Collections.Generic;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Face
{
    // JsonUtility reads the metric export directly. Keep Blender's numeric precision for K4/K5.
#pragma warning disable CS0649
    [Serializable] internal sealed class Section
    {
        public double u, radiusM, heightM, clearanceM;
    }

    [Serializable] internal sealed class Grip
    {
        public int part;
        public double u, widthM;
        public Vector3 center, axis;
    }

    [Serializable] internal sealed class Group
    {
        public double share, depthM, threshold, seconds;
        public int[] indices;
    }

    [Serializable] internal sealed class ShapeData
    {
        public int kind;
        public double radiusM, heightM, wallDepthM, depthM, mouthDiameterM, volumeM3, exitM, landingRadiusM;
        public Vector3 axis;
        public Vector3[] landing;
        public Section[] sections;
        public Grip[] grips;
        public double hardness, travelSpeed, minDelay, maxDelay, shoulder, slowdown, minShoulderDelay, maxShoulderDelay;
        public bool canRelease;
        public Vector3 semiAxesM;
        public Vector2 apertureRadiiM;
        public double threshold, delay, travelSeconds, flowSeconds, neckSeconds, bridgeShare, bridgeLengthM;
        public double tailThreshold, bodySeconds, tailSeconds, tailStart, bodyWidthM;
        public double lengthM, hiddenAM, hiddenBM, thresholdA, thresholdB, strandRadiusM, spanM;
        public double[] lengthsM;
        public double visibleM, seamSlackM;
        public Group[] groups;
        public double portionRadiusM, baseRatio, initialFree, resistance, releaseSeconds, widthM, thicknessM;

        internal Shape Profile() => kind switch
        {
            1 => new Shape(depthM, hardness, false, mouthDiameterM),
            2 => Shape.Closed(depthM, hardness, travelSpeed, minDelay, maxDelay),
            3 => Shape.Macro(depthM, hardness, travelSpeed, minDelay, maxDelay, shoulder, slowdown,
                minShoulderDelay, maxShoulderDelay),
            4 => Shape.Grain(canRelease, new V3(semiAxesM.x,semiAxesM.y,semiAxesM.z),
                new System.Numerics.Vector2(apertureRadiiM.x,apertureRadiiM.y), threshold, delay, travelSeconds),
            5 => Shape.Drop(threshold, delay, flowSeconds, neckSeconds, bridgeShare),
            6 => Shape.Funnel(depthM, threshold, tailThreshold, delay, bodySeconds, tailSeconds, tailStart, bodyWidthM),
            7 => Shape.Hair(lengthM, hiddenAM, hiddenBM, thresholdA, thresholdB),
            8 => Shape.Bundle(lengthsM, visibleM, seamSlackM, Array.ConvertAll(groups,
                g => new StrandGroup(g.share, g.depthM, g.threshold, g.seconds, g.indices))),
            9 => Shape.Filament(lengthM, portionRadiusM, threshold, flowSeconds, neckSeconds, baseRatio),
            10 => Shape.Flake(initialFree, resistance, releaseSeconds),
            _ => default // 11 and 12 are properties of the surface.
        };
    }

    public sealed class SkinCatalog
    {
        [Serializable] sealed class Table
        {
            public int version;
            public string meshVersion, unityMeshSha256;
            public ShapeData[] shapes;
        }
#pragma warning restore CS0649

        readonly ShapeData[] data;
        readonly Shape[] profiles;
        internal ShapeData this[int kind] => data[kind-1];

        // Kind k is at k-1. Background entries have no SessionTarget or Shape.
        public Shape[] Shapes() => (Shape[])profiles.Clone();
        internal Shape Profile(int kind) => kind <= 10 ? profiles[kind-1] : default;

        public SkinCatalog(TextAsset source, string meshVersion, Mesh rest)
        {
            if (!source || !rest) throw new InvalidDataException("Missing skin export or rest mesh.");
            var file = JsonUtility.FromJson<Table>(source.text);
            if (file == null || file.version != 1 || string.IsNullOrEmpty(meshVersion) ||
                file.meshVersion != meshVersion || file.unityMeshSha256 != new NoseLayout.Surface(rest).Fingerprint() ||
                file.shapes?.Length != 12)
                throw new InvalidDataException("Incompatible SkinShapes.json or rest geometry.");
            data = file.shapes;
            profiles = new Shape[10];
            for (int k = 1; k <= 12; ++k)
            {
                var row = this[k];
                if (row == null || row.kind != k || !(row.radiusM > 0 && row.radiusM < .05) ||
                    !(Math.Abs(row.axis.sqrMagnitude-1) < .001f) || row.sections == null || row.grips == null ||
                    row.landing == null || (k <= 10 && (!(row.volumeM3 > 0 && row.volumeM3 < 1e-6) ||
                    row.landing.Length < 3 || !(row.landingRadiusM > 0 && row.landingRadiusM < .05))))
                    throw new InvalidDataException($"Invalid metric shape {k}.");
                if (k > 10) continue;
                profiles[k-1] = row.Profile();
                double previous = -1;
                foreach (var s in row.sections)
                {
                    if (!(s.u > previous && s.u >= 0 && s.u <= 1 && s.radiusM >= 0 &&
                        s.radiusM < .05 && Math.Abs(s.heightM) < .05 && Math.Abs(s.clearanceM) < .05))
                        throw new InvalidDataException($"Invalid section {k}.");
                    previous = s.u;
                }
                if (k is 1 or 9 or 10 && (row.sections.Length < 2 || row.sections[0].u != 0 || previous != 1))
                    throw new InvalidDataException($"Incomplete blade profile {k}.");
                foreach (var grip in row.grips)
                    if (grip.part < 0 || grip.part >= (profiles[k-1].Groups?.Count ?? 1) ||
                        !(grip.widthM > 0 && grip.widthM < .05 && grip.u >= 0 && grip.u <= 1 &&
                        grip.center.magnitude < .05f && Mathf.Abs(grip.axis.sqrMagnitude-1) < .001f))
                        throw new InvalidDataException($"Invalid grip {k}.");
            }
        }

        public IReadOnlyList<Vector3> Landing(int kind) => Array.AsReadOnly(this[kind].landing);
        public float LandingRadius(int kind) => (float)this[kind].landingRadiusM;

        // Opposed points, in the same tangent frame as the rendered body.
        public IEnumerable<(int Part,double Travel,Vector3 Left,Vector3 Right)> Grips(int kind)
        {
            foreach (var g in this[kind].grips)
            {
                var offset = g.axis * (float)(.5*g.widthM);
                yield return (g.part,g.u,g.center-offset,g.center+offset);
            }
        }

        internal BladeSection Sample(int kind, double travel, Quaternion orientation)
        {
            var row = this[kind];
            var samples = row.sections;
            if (samples.Length == 0) return default;
            var a = samples[0];
            foreach (var b in samples)
            {
                if (b.u < travel) { a = b; continue; }
                double t = a == b ? 0 : (travel-a.u)/(b.u-a.u);
                float Mix(double x, double y) => (float)(x + (y-x)*t);
                return new BladeSection(Mix(a.radiusM,b.radiusM), Mix(a.heightM,b.heightM),
                    Mix(a.clearanceM,b.clearanceM), orientation*row.axis);
            }
            return default;
        }
    }

    internal sealed class SkinSite
    {
        internal readonly int Id, Site;
        internal readonly byte Kind;
        internal readonly bool Active, Flat;
        internal readonly NoseLayout.Target Target;
        internal readonly Vector3 Position, Normal, Right, Down;
        internal readonly Quaternion Rotation;
        internal readonly Shape Shape;
        internal readonly ShapeData Data;
        internal bool LowDetail;
        internal SurfacePose Pose;

        internal SkinSite(SkinCatalog catalog, NoseLayout.Target target, int site, int kind, int id,
            bool flat = false, Shape approved = default)
        {
            Id = id;
            Site = site;
            Kind = (byte)kind;
            Active = id > 0;
            Flat = flat;
            Data = catalog[kind];
            Shape = approved.Kind == 0 ? catalog.Profile(kind) : approved;
            Target = target;
            Position = target.Position;
            Normal = target.Normal;
            Right = Vector3.Cross(Normal,Mathf.Abs(Normal.y) > .999f ? Vector3.forward : Vector3.up).normalized;
            Down = Vector3.Cross(Normal,Right);
            Rotation = Quaternion.LookRotation(Normal,Down);
        }
    }

    public sealed class SkinParts : IDisposable
    {
        internal (PartState State,MeshRenderer Renderer)[] Bodies => Array.Empty<(PartState,MeshRenderer)>();
        public CharacterSession Session => null;
        public static Validation TryCreate(LoopView loop,SkinCatalog catalog,CharacterProfile source,GestureRouter router,
            Placement[] sites,ScrapeLimits limits,float gap,IPathProbe probe,out SkinParts skin)
        {
            skin = null;
            return default;
        }
        internal Mesh Surface => null;
        internal Vector3[] RestPoints => null;
        public void SetSurface(int site,byte kind,SurfacePose pose) {}
        public void SetLowDetail(bool low) {}
        public BladeSection BladeProfile(PartState part, Shape shape, Vector3 direction) => default;
        internal SkinParts(LoopView loop, SkinCatalog catalog, params SkinSite[] sites) {}
        public void Restore(in Snapshot current) {}
        public void Dispose() {}
    }
}
