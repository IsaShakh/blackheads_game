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
        // T9 approaches within 0.4 mm of the summit. Keep its calibrated
        // curvature there even when a wider mouth expands the outer flank.
        internal float crownRadius;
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

        // The F3 export is shared by every run. Only the metric tables for
        // a resized plug need copies. Sections stay at their original K4 travel.
        internal ShapeData ForPlug(double width,double depth)
        {
            var row = (ShapeData)MemberwiseClone();
            row.radiusM *= width;
            row.mouthDiameterM *= width;
            if (kind == 1)
            {
                row.heightM *= depth;
                row.wallDepthM *= depth;
            }
            else if (width > 1) row.crownRadius = (float)radiusM;
            row.depthM *= depth;
            row.exitM *= depth;
            row.volumeM3 *= width*width*depth;
            row.sections = Array.ConvertAll(sections,s => new Section {
                u = s.u, radiusM = s.radiusM*width, heightM = s.heightM*depth,
                clearanceM = s.clearanceM*depth
            });
            row.grips = Array.ConvertAll(grips,g =>
            {
                // In skin_shapes.py the grip centre is measured above a
                // collapsing dome. Only its exposed length scales with depth.
                double u = g.u;
                double lip = kind == 2 ? heightM*(1-u*u*(3-2*u)) :
                    kind == 3 ? heightM*Math.Pow(1-u,.65) : 0;
                var center = g.center*(float)width;
                center.z = (float)(lip+(g.center.z-lip)*depth);
                return new Grip { part = g.part, u = u, center = center,
                    widthM = g.widthM*width, axis = g.axis };
            });
            // The 01 footprint also covers its bent axis. For 02/03 the
            // exported long axis follows travel and the other follows radius.
            float across = (float)(kind == 1 ? Math.Max(depth,width) : width);
            row.landing = Array.ConvertAll(landing,p => new Vector3(p.x*(float)depth,p.y*across,p.z));
            row.landingRadiusM = 0;
            foreach (var p in row.landing) row.landingRadiusM = Math.Max(row.landingRadiusM,p.magnitude);
            return row;
        }

        bool ClosedFunnel()
        {
            // The broad root uses one pole. Every other exported sample
            // becomes a ring, with a final cap beyond the travel distance.
            if (sections == null || sections.Length < 3 || !(exitM > depthM)) return false;
            for (int i = 0; i < sections.Length; i++)
            {
                var s = sections[i];
                if (s == null || (i == sections.Length-1 ? s.radiusM != 0 : !(s.radiusM > 0))) return false;
            }
            return sections[0].u == 0 && sections[sections.Length-1].u == 1;
        }

        // SkinShapes v1 exports one five-shaft fan. Its two physical sectors
        // supply the reference grip geometry even for a single K5 owner.
        static readonly double[] BundleLengthsV1 = { .001, .0013, .0014, .0012, .0015 };

        Shape BundleProfile()
        {
            if (groups?.Length != 2 || grips?.Length != 2 || lengthsM?.Length != BundleLengthsV1.Length ||
                depthM != .001 || mouthDiameterM != .0004 || radiusM != .00034 ||
                strandRadiusM != .000014 || visibleM != .0001 || seamSlackM != .0002)
                throw new InvalidDataException("Incompatible bundle dimensions.");
            for (int i = 0; i < lengthsM.Length; ++i)
                if (lengthsM[i] != BundleLengthsV1[i])
                    throw new InvalidDataException($"Incompatible length of bundle shaft {i}.");
            for (int i = 0; i < groups.Length; ++i)
            {
                var group = groups[i];
                int first = i == 0 ? 0 : 2;
                int count = i == 0 ? 2 : 3;
                if (group?.indices?.Length != count || group.depthM != depthM ||
                    group.share != (double)count/lengthsM.Length)
                    throw new InvalidDataException($"Invalid bundle sector {i}.");
                for (int j = 0; j < count; ++j)
                    if (group.indices[j] != first+j)
                        throw new InvalidDataException($"Invalid bundle shaft in sector {i}.");
                var grip = grips[i];
                int shaft = group.indices[1];
                if (grip == null || grip.part != i || grip.u != 0 ||
                    !(lengthsM[shaft] >= depthM+visibleM) || !HairParts.MatchesGrip(this,shaft,grip))
                    throw new InvalidDataException($"Invalid bundle grip {i}.");
            }
            try
            {
                return Shape.Bundle(lengthsM, visibleM, seamSlackM, Array.ConvertAll(groups,
                    g => new StrandGroup(g.share, g.depthM, g.threshold, g.seconds, g.indices)));
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("Invalid bundle export.",error);
            }
        }

        internal Shape Profile() => kind switch
        {
            1 => new Shape(depthM, hardness, false, mouthDiameterM),
            2 => Shape.Closed(depthM, hardness, travelSpeed, minDelay, maxDelay),
            3 => Shape.Macro(depthM, hardness, travelSpeed, minDelay, maxDelay, shoulder, slowdown,
                minShoulderDelay, maxShoulderDelay),
            4 => Shape.Grain(canRelease, new V3(semiAxesM.x,semiAxesM.y,semiAxesM.z),
                new System.Numerics.Vector2(apertureRadiiM.x,apertureRadiiM.y), threshold, delay, travelSeconds),
            5 => Shape.Drop(threshold, delay, flowSeconds, neckSeconds, bridgeShare),
            6 when !ClosedFunnel() => throw new InvalidDataException("Incomplete funnel sections."),
            6 => Shape.Funnel(depthM, threshold, tailThreshold, delay, bodySeconds, tailSeconds, tailStart, bodyWidthM),
            7 => Shape.Hair(lengthM, hiddenAM, hiddenBM, thresholdA, thresholdB),
            8 => BundleProfile(),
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
            : this(rest ? new NoseLayout.Surface(rest) : null,source,meshVersion) { }

        // Hash and resolve the very same immutable vertex/index snapshot.
        internal SkinCatalog(NoseLayout.Surface rest,TextAsset source,string meshVersion)
        {
            if (!source || rest == null) throw new InvalidDataException("Missing skin export or rest mesh.");
            var file = JsonUtility.FromJson<Table>(source.text);
            if (file == null || file.version != 1 || string.IsNullOrEmpty(meshVersion) ||
                file.meshVersion != meshVersion || file.unityMeshSha256 != rest.Fingerprint() ||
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
                    if (s == null || !(s.u > previous && s.u >= 0 && s.u <= 1 && s.radiusM >= 0 &&
                        s.radiusM < .05 && Math.Abs(s.heightM) < .05 && Math.Abs(s.clearanceM) < .05))
                        throw new InvalidDataException($"Invalid section {k}.");
                    previous = s.u;
                }
                if (k is 1 or 9 or 10 && (row.sections.Length < 2 || row.sections[0].u != 0 || previous != 1))
                    throw new InvalidDataException($"Incomplete blade profile {k}.");
                // T6 builds a SortedList per group in UseGrips. Validate its keys
                // for the whole export before any run can replace the active driver.
                if (k is 1 or 2 or 3 or 6 or 7 or 8 or 10 && row.grips.Length == 0)
                    throw new InvalidDataException($"Missing grip {k}.");
                var samples = new HashSet<(int part,double travel)>();
                foreach (var grip in row.grips)
                    if (grip == null || !samples.Add((grip.part,grip.u)) || grip.part < 0 || grip.part >= (profiles[k-1].Groups?.Count ?? 1) ||
                        !(grip.widthM > 0 && grip.widthM < .05 && grip.u >= 0 && grip.u <= 1 &&
                        grip.center.magnitude < .05f && Mathf.Abs(grip.axis.sqrMagnitude-1) < .001f))
                        throw new InvalidDataException($"Invalid grip {k}.");
            }
        }

        internal Vector4 DomeScale { get; private set; } = new(1,1,0,0);

        SkinCatalog(SkinCatalog source)
        {
            data = (ShapeData[])source.data.Clone();
            profiles = (Shape[])source.profiles.Clone();
        }

        // Confirm that the accepted dimensions belong to this export and
        // this settings version. Never multiply an already scaled Placement.
        internal SkinCatalog ForRun(Placement[] sites,SkinSettings settings) =>
            ForRun(sites,settings,out _);

        internal SkinCatalog ForRun(Placement[] sites,SkinSettings settings,out int failedId)
        {
            if (!settings.Valid) throw new InvalidDataException("Invalid T10 settings.");
            SkinCatalog result = this;
            float size = .75f+.5f*settings.Size;
            foreach (var s in sites)
            {
                if (!s.Active || s.Kind is not (1 or 2 or 3)) continue;
                failedId = s.Id;
                var row = this[s.Kind];
                double hardness = settings.Hardness <= .5f ? row.hardness*(2*settings.Hardness) :
                    row.hardness+(1-row.hardness)*(2*settings.Hardness-1);
                var expected = Profile(s.Kind).WithPlugProperties(size,.5+settings.Depth,hardness);
                bool fits = s.Kind == 1 ? s.RadiusM+1e-9 >= .5*expected.MouthDiameterMeters :
                    Mathf.Abs(s.RadiusM-(float)row.radiusM*size) <= 1e-9f;
                if (!fits || s.Shape.DepthMeters != expected.DepthMeters ||
                    s.Shape.MouthDiameterMeters != expected.MouthDiameterMeters ||
                    s.Shape.Hardness != expected.Hardness)
                    throw new InvalidDataException($"Placement {s.Id} does not match the confirmed plug.");
                if ((size == 1 && settings.Depth == .5f) || result[s.Kind] != row) continue;
                if (result == this) result = new SkinCatalog(this);
                // Closed plugs have no Shape mouth. Their approved radius is
                // the K7 footprint. For 01 it can include a separate margin.
                double width = s.Kind == 1 ? s.Shape.MouthDiameterMeters/row.mouthDiameterM :
                    s.RadiusM/(float)row.radiusM;
                double depth = s.Shape.DepthMeters/row.depthM;
                result.data[s.Kind-1] = row.ForPlug(width,depth);
                result.profiles[s.Kind-1] = expected;
                if (s.Kind != 1) result.DomeScale = new Vector4((float)width,(float)depth,0,0);
            }
            failedId = 0;
            return result;
        }

        // K7 proves the submitted route. It cannot certify that this export describes
        // the submitted dimensions. Timing, thresholds and scrape permission belong to K7.
        internal bool Fits(in Shape shape)
        {
            var model = Profile(shape.Kind);
            if (shape.DepthMeters != model.DepthMeters || shape.MouthDiameterMeters != model.MouthDiameterMeters ||
                shape.GrainAxesM != model.GrainAxesM || shape.ApertureM != model.ApertureM ||
                shape.BridgeShare != model.BridgeShare || shape.BodyWidthM != model.BodyWidthM ||
                shape.LengthM != model.LengthM || shape.HiddenAM != model.HiddenAM || shape.HiddenBM != model.HiddenBM ||
                shape.PortionRadiusM != model.PortionRadiusM || shape.BaseRatio != model.BaseRatio ||
                shape.InitialFree != model.InitialFree) return false;
            if (shape.Kind != 8) return true;
            if (shape.SeamSlackM != model.SeamSlackM || shape.LengthsM.Count != model.LengthsM.Count) return false;
            for (int i = 0; i < shape.LengthsM.Count; i++)
                if (shape.LengthsM[i] != model.LengthsM[i]) return false;
            if (shape.Groups.Count == 1)
            {
                var whole = shape.Groups[0];
                if (whole.DepthM != this[8].depthM || whole.Share != 1 ||
                    whole.Indices.Count != model.LengthsM.Count) return false;
                for (int i = 0; i < whole.Indices.Count; ++i)
                    if (whole.Indices[i] != i) return false;
                return true;
            }
            if (shape.Groups.Count != model.Groups.Count) return false;
            for (int i = 0; i < shape.Groups.Count; i++)
            {
                var a = shape.Groups[i];
                var b = model.Groups[i];
                if (a.DepthM != b.DepthM || a.Share != b.Share || a.Indices.Count != b.Indices.Count) return false;
                for (int j = 0; j < a.Indices.Count; j++)
                    if (a.Indices[j] != b.Indices[j]) return false;
            }
            return true;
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

        // The free corner has its own travel samples, independent of the blade sections.
        internal static Vector3 FlakeCenter(Grip[] grips, double travel)
        {
            Grip before = null, after = null;
            foreach (var g in grips)
            {
                if (g.u <= travel && (before == null || g.u > before.u)) before = g;
                if (g.u >= travel && (after == null || g.u < after.u)) after = g;
            }
            if (before == null) return after.center;
            if (after == null || before.u == after.u) return before.center;
            double t = (travel-before.u)/(after.u-before.u);
            return Vector3.Lerp(before.center,after.center,(float)t);
        }

        internal BladeSection Sample(int kind, double travel, Quaternion orientation)
        {
            var row = this[kind];
            var samples = row.sections;
            // Kind 10 has only part 0. Without its grip there is no contact at the anchor.
            if (samples.Length == 0 || (kind == 10 && row.grips.Length == 0)) return default;
            var a = samples[0];
            foreach (var b in samples)
            {
                if (b.u < travel) { a = b; continue; }
                double t = a == b ? 0 : (travel-a.u)/(b.u-a.u);
                float Mix(double x, double y) => (float)(x + (y-x)*t);
                var offset = kind == 10 ? orientation*FlakeCenter(row.grips,travel) : default;
                return new BladeSection(Mix(a.radiusM,b.radiusM), Mix(a.heightM,b.heightM),
                    Mix(a.clearanceM,b.clearanceM), orientation*row.axis, offset);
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
        internal readonly float ReservedRadius;
        internal bool LowDetail;
        internal SurfacePose Pose;
        internal float GripLift;

        internal SkinSite(SkinCatalog catalog, NoseLayout.Target target, int site, int kind, int id,
            bool flat = false, Shape approved = default,float? reservedRadius = null)
        {
            Id = id;
            Site = site;
            Kind = (byte)kind;
            Active = id > 0;
            Flat = flat;
            Data = catalog[kind];
            ReservedRadius = reservedRadius ?? (flat ? 0 : (float)Data.radiusM);
            Shape = approved.Kind == 0 ? catalog.Profile(kind) : approved;
            Target = target;
            Position = target.Position;
            Normal = target.Normal;
            Right = Vector3.Cross(Normal,Mathf.Abs(Normal.y) > .999f ? Vector3.forward : Vector3.up).normalized;
            Down = Vector3.Cross(Normal,Right);
            Rotation = Quaternion.LookRotation(Normal,Down);
        }
    }

    public sealed partial class LoopView
    {
        internal MeshFilter SkinFilter()
        {
            foreach (var filter in GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh == display) return filter;
            throw new InvalidOperationException("The Face02 display is already bound.");
        }

        internal Mesh RefineSkin(SkinSite[] sites, out WaxTemplate template)
        {
            if (!tools || !face.TryGetTarget(2,out var tip))
                throw new InvalidOperationException("Skin parts require the ToolsV2 portrait.");
            template = new WaxTemplate(tip);
            var markers = new List<PoreMotion>();
            var seen = new HashSet<int>();
            foreach (var site in sites)
            {
                if (!seen.Add(site.Site)) continue;
                markers.Add(new PoreMotion(site.Target,template));
                // ContactSurface refines within half a millimetre. The wide lip needs
                // the same spacing all the way around, without adding gameplay anchors.
                if (site.Kind is not (2 or 3 or 5 or 6 or 7 or 10 or 12)) continue;
                for (int i = 0; i < 10; ++i)
                {
                    float angle = 2*Mathf.PI*i/10;
                    float radius = Mathf.Min(.0009f,(float)site.Data.radiusM*.73f);
                    var center = site.Position + radius*(site.Right*Mathf.Cos(angle)+site.Down*Mathf.Sin(angle));
                    markers.Add(new PoreMotion(site.Target,template,center));
                }
                if (site.Kind == 7)
                    markers.Add(new PoreMotion(site.Target,template,site.Position+site.Right*(float)site.Data.spanM));
            }
            return ContactSurface.Create(surface.sharedMesh,markers.ToArray(),studio.bytes,variantHash,true,true,true,true);
        }

        internal Material SkinAsset => variantSkin;

        internal SkinField BindField(Mesh copy,SkinSite[] sites,Mesh original)
        {
            var filter = fibres ? fibres.GetComponent<MeshFilter>() : null;
            if (!filter || !filter.sharedMesh || !skin || !hair)
                throw new InvalidDataException("Missing Face02 vellus mesh or materials.");
            return new SkinField(copy,filter,original ?? filter.sharedMesh,skin,hair,sites);
        }
    }

    // One instance per validated layout. The view owner supplies snapshots, never drives or deltas.
    public sealed partial class SkinParts : IDisposable
    {
        internal sealed class Body
        {
            internal readonly Mesh Mesh;
            internal readonly MeshRenderer Renderer;
            internal PartState State;
            internal Vector3[] WrappedGrid;
            internal SkinSite Site;
            internal float Fold;

            internal Body(SkinParts owner, Material material, string label)
            {
                GameObject obj = null;
                try
                {
                    Mesh = new Mesh();
                    Mesh.name = label;
                    Mesh.MarkDynamic();
                    // Do not register a renderer in the live hierarchy until activation.
                    obj = owner.loop.CreateStagedObject(label);
                    obj.AddComponent<MeshFilter>().sharedMesh = Mesh;
                    Renderer = obj.AddComponent<MeshRenderer>();
                    Renderer.enabled = false;
                    Renderer.sharedMaterial = material;
                    Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (owner.activated) Activate(owner.loop);
                }
                catch
                {
                    if (obj) LoopView.Free(obj);
                    if (Mesh) LoopView.Free(Mesh);
                    throw;
                }
            }

            internal bool Intact => Renderer && Renderer.sharedMaterial && Mesh &&
                Renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh == Mesh;

            internal void Activate(LoopView view)
            {
                Renderer.transform.SetParent(view.transform,false);
                Renderer.gameObject.SetActive(true);
            }

            internal void Release()
            {
                if (Renderer)
                {
                    Renderer.enabled = false;
                    LoopView.Free(Renderer.gameObject);
                }
                LoopView.Free(Mesh);
            }
        }

        readonly LoopView loop;
        readonly SkinCatalog catalog;
        readonly SkinSite[] sites;
        readonly Dictionary<int,SkinSite> active = new();
        readonly Dictionary<PartKey,Body> bodies = new();
        readonly Dictionary<SkinSite,Body> background = new();
        readonly MeshFilter filter;
        readonly DropAndFlake masses;
        readonly SkinField field;
        readonly List<Vector4> anchors = new(), axes = new();
        readonly List<Vector3> vertices = new();
        readonly HashSet<PartKey> splits = new();
        readonly Dictionary<int,float> seamTravel = new();
        readonly List<Vector4> surfaceCoordinates = new();
        readonly Material material, flake, wet;
        readonly int partCount;
        readonly Dictionary<int,int> domeSlots = new();
        readonly Color[] responses;
        readonly Texture2D response;
        readonly Vector3[] summits;
        PartKey? preview;
        float previewWeight;
        bool needleSelected;
        PartKey? struck;
        float age;
        readonly Spot[] spots;
        const string Response = "_VidalResponse";
        ReliefBlock[] relief;
        readonly List<Vector3> shell = new();
        readonly Dictionary<int,Bounds> seatedPlugs = new();
        Snapshot previous;
        bool dirty = true, disposed, activated;

        public CharacterSession Session { get; }
        internal SkinSite PreparedSite(int index) => sites[index];
        internal bool BackgroundOccupied(int origin,Vector3 position,float radius)
        {
            foreach (var other in sites)
                if (!other.Active && other.Site != origin && other.ReservedRadius > 0 &&
                    Vector3.Distance(position,other.Position) < radius+other.ReservedRadius) return true;
            return false;
        }

        internal SkinCatalog Catalog => catalog;
        internal IEnumerable<Body> Bodies => bodies.Values;
        internal Mesh Surface { get; }
        internal Vector3[] RestPoints => field.RestPoints;
        internal int PatchCount => field.PatchCount;
        internal Material Material => material;

        internal void SetDiagnostic(int light)
        {
            material.SetFloat("_Diagnostic",light);
            if (flake) flake.SetFloat("_Diagnostic",light);
            if (wet) wet.SetFloat("_Diagnostic",light);
        }

        // A missing receiver means the carrier is hidden. Its mount remains in the session.
        public Func<PartState,Snapshot,Pose?> Receiver { get; set; }

        public static Validation TryCreate(LoopView loop,SkinCatalog catalog,CharacterProfile source,GestureRouter router,
            Placement[] sites,ScrapeLimits limits,float gap,IPathProbe probe,out SkinParts skin,
            SkinSettings? confirmed = null)
        {
            skin = null;
            if (loop && loop.Parts != null)
                throw new InvalidOperationException("The live Face02 field already owns the display.");
            CharacterSession next = null;
            var result = source.TryStart(loop.Rest,router,sites,limits,gap,probe,ref next);
            if (!result.Valid) return result;
            if (confirmed is SkinSettings applied) catalog = catalog.ForRun(sites,applied);
            skin = Prepare(loop,catalog,next,sites);
            skin.Activate();
            return result;
        }

        // K7 already supplied the only run. Preserve its confirmed shapes, including
        // scrape eligibility, and keep every background placement in input order.
        internal static SkinParts Prepare(LoopView loop,SkinCatalog catalog,CharacterSession session,
            Placement[] sites,NoseLayout.Surface geometry = null)
        {
            if (!loop || catalog == null || session?.Loop == null || sites == null)
                throw new InvalidDataException("Missing Face02 view, catalogue, session or placements.");
            if (!loop.Rest || !loop.Rest.sharedMesh || !loop.Rest.sharedMesh.isReadable)
                throw new InvalidDataException("Missing readable Face02 rest geometry.");
            int activeIndex = 0;
            var layout = new SkinSite[sites.Length];
            for (int i = 0; i < sites.Length; ++i)
            {
                var s = sites[i] ?? throw new InvalidDataException($"Missing placement at index {i}.");
                try
                {
                    if (s.Active && !catalog.Fits(s.Shape))
                        throw new InvalidDataException($"Placement {s.Id} does not match the exported skin dimensions.");
                    var target = s.Active ? session.Layout[activeIndex++] :
                        (geometry ??= new NoseLayout.Surface(loop.Rest.sharedMesh)).Resolve(
                            new NoseLayout.Binding { id = s.Id, triangle = s.Anchor.Triangle, weights = s.Anchor.Weights });
                    if (target.Id != s.Id || target.Triangle != s.Anchor.Triangle || !target.Weights.Equals(s.Anchor.Weights))
                        throw new InvalidDataException($"Placement {s.Id} does not match the confirmed anchor.");
                    layout[i] = new SkinSite(catalog,target,s.Site,s.Kind,s.Id,s.Kind == 12 && s.RadiusM == 0,
                        s.Active ? session.Loop.ShapeFor(s.Id) : default,s.RadiusM);
                }
                catch (Exception error) when (error is not InvalidDataException)
                {
                    throw new InvalidDataException($"Cannot prepare placement {s.Id} at site {s.Site}.",error);
                }
            }
            return new SkinParts(loop,catalog,layout,session,session.Loop.Current);
        }

        // Geometry probes supply a snapshot directly. Never construct a second session.
        internal static SkinParts PrepareGeometry(LoopView loop,SkinCatalog catalog,SkinSite[] sites,Snapshot current)
        {
            if (current == null) throw new InvalidDataException("Missing geometry snapshot.");
            return new SkinParts(loop,catalog,sites,null,current);
        }

        // Direct diagnostics still own the display immediately.
        internal SkinParts(LoopView loop, SkinCatalog catalog, params SkinSite[] sites)
            : this(loop,catalog,sites,null,null) => Activate();

        SkinParts(LoopView loop,SkinCatalog catalog,SkinSite[] sites,CharacterSession session,Snapshot current)
        {
            this.loop = loop;
            this.catalog = catalog;
            this.sites = sites;
            Session = session;
            try
            {
                foreach (var site in sites)
                {
                    if (!site.Active) continue;
                    active.Add(site.Id,site);
                    partCount += site.Shape.Groups?.Count ?? 1;
                    if (site.Kind is 2 or 3) domeSlots.Add(site.Id,domeSlots.Count);
                }

                // A live F3 field already occupies both filters. Only borrow its
                // original references. RefineSkin reads the immutable collider.
                filter = loop.Parts?.filter ?? loop.SkinFilter();
                if (!filter || !loop.SkinAsset || !loop.Skin)
                    throw new InvalidDataException("Missing Face02 display or portrait material.");
                Surface = loop.RefineSkin(sites,out var template);
                masses = new DropAndFlake(template);
                material = new Material(loop.SkinAsset);
                material.SetFloat("_Part",6);
                material.SetFloat("_Reference",loop.Skin.GetFloat("_Reference"));
                material.SetFloat("_Diagnostic",loop.Skin.GetFloat("_Diagnostic"));
                if (Array.Exists(sites,s => s.Kind == 10))
                {
                    // Only the thin translucent sheet needs the underlying skin already drawn.
                    flake = new Material(material);
                    flake.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 1;
                    flake.SetInt("_PartSrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    flake.SetInt("_PartDstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    flake.SetInt("_PartZWrite",0);
                }
                field = loop.BindField(Surface,sites,loop.Parts?.field.SourceFibres);
                if (domeSlots.Count > 0)
                {
                    wet = new Material(material);
                    wet.EnableKeyword("_VIDAL_LIGHT");
                    summits = new Vector3[domeSlots.Count];
                    spots = new Spot[domeSlots.Count];
                    responses = new Color[2*domeSlots.Count];
                    response = new Texture2D(domeSlots.Count,2,TextureFormat.RGBAFloat,false,true);
                    response.name = "Vidal response";
                    response.filterMode = FilterMode.Point;
                    response.wrapMode = TextureWrapMode.Clamp;
                    PrepareDomes();
                }
                foreach (var site in sites)
                    if (!site.Active && site.Kind == 10 && !background.ContainsKey(site))
                        background.Add(site,new Body(this,flake,$"Skin background {site.Site}"));
                if (current != null)
                {
                    Restore(current);
                    PrepareRelief();
                }
            }
            catch (Exception error)
            {
                Dispose();
                if (error is InvalidDataException) throw;
                throw new InvalidDataException($"Cannot prepare Face02 skin. {error.Message}",error);
            }
        }

        internal bool CanActivate()
        {
            if (disposed || activated || !filter || !material || !Surface || !field.CanActivate ||
                domeSlots.Count > 0 && (!wet || !response)) return false;
            foreach (var body in bodies.Values) if (!body.Intact) return false;
            foreach (var body in background.Values) if (!body.Intact) return false;
            return true;
        }

        internal void Activate()
        {
            if (disposed) throw new ObjectDisposedException(nameof(SkinParts));
            if (activated) return;
            activated = true;
            field.Activate();
            filter.sharedMesh = Surface;
            BindResponse();
            foreach (var body in background.Values) body.Activate(loop);
            foreach (var body in bodies.Values) body.Activate(loop);
        }

        public BladeSection BladeProfile(PartState part, Shape shape, Vector3 direction)
        {
            if (!active.TryGetValue(part.Key.Id,out var site) || part.Kind != site.Kind ||
                shape.Kind != part.Kind || !part.Linked || part.Kind is not (1 or 9 or 10)) return default;
            double u = part.Kind == 10 ? (part.Path-shape.InitialFree)/(1-shape.InitialFree) : part.Path;
            return catalog.Sample(part.Kind,Math.Clamp(u,0,1),site.Rotation);
        }

        internal bool LowDetail { get; private set; }

        public void SetLowDetail(bool low)
        {
            LowDetail = low;
            foreach (var s in sites)
            {
                dirty |= s.LowDetail != low;
                s.LowDetail = low;
            }
        }

        public void SetSurface(int site, byte kind, SurfacePose pose)
        {
            foreach (var s in sites)
            {
                if (s.Site != site || s.Kind != kind) continue;
                dirty |= s.Pose.Pressure != pose.Pressure || s.Pose.Relief != pose.Relief;
                s.Pose = pose;
                return;
            }
            throw new ArgumentException("Unknown skin site.",nameof(site));
        }

        static readonly string[] Contact = { "_Contact","_Axis","_Blade","_Across","_Travel",
            "_StripCenter","_StripAxis","_StripNormal","_StripRows",
            "_PadA","_PadB","_PadMid","_PadAxis","_PadNormal","_PadLight" };

        // K7 starts in the untouched pose. Capture the raised F3 triangles once, before
        // exposing this layout to T9. Access changes only light. A shrinking cover stays
        // inside this envelope, and every emerging body has a separate bound below.
        readonly struct ReliefBlock
        {
            internal readonly int First, End;
            internal readonly Vector3 Center;
            internal readonly float Radius;

            internal ReliefBlock(List<Vector3> points,int first,int end)
            {
                First = first;
                End = end;
                var box = new Bounds(points[first],Vector3.zero);
                for (int i = first+1; i < end; i++) box.Encapsulate(points[i]);
                Center = box.center;
                Radius = box.extents.magnitude;
            }
        }

        void PrepareRelief()
        {
            // A seated 01 is mostly below the skin. Use its actual F3 cap and
            // taper, not the space needed by the extracted body after landing.
            foreach (var b in bodies.Values)
                if (b.State.Kind == 1 && b.Mesh.vertexCount > 0)
                    seatedPlugs.Add(b.State.Key.Id,b.Mesh.bounds);
            var points = Surface.vertices;
            var indices = Surface.triangles;
            var rest = RestPoints;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i+1], c = indices[i+2];
                if (field.Affected(a) || field.Affected(b) || field.Affected(c))
                {
                    contactFaces.Add(a);
                    contactFaces.Add(b);
                    contactFaces.Add(c);
                }
                if (points[a].Equals(rest[a]) && points[b].Equals(rest[b]) && points[c].Equals(rest[c])) continue;
                shell.Add(points[a]);
                shell.Add(points[b]);
                shell.Add(points[c]);
            }
            // ContactSurface recursively emits neighbouring sub-triangles together.
            const int block = 24*3;
            relief = new ReliefBlock[(shell.Count+block-1)/block];
            for (int i = 0; i < relief.Length; i++)
                relief[i] = new ReliefBlock(shell,i*block,Math.Min(shell.Count,(i+1)*block));

            foreach (var pair in domeSlots)
            {
                var s = active[pair.Key];
                float height = 0;
                for (int i = 0; i < shell.Count; ++i)
                {
                    var d = shell[i]-s.Position;
                    if (d.sqrMagnitude > s.Data.radiusM*s.Data.radiusM) continue;
                    float z = Vector3.Dot(d,s.Normal);
                    if (z <= height) continue;
                    height = z;
                    summits[pair.Value] = shell[i];
                }
            }
        }

        // All distances below are in head-local metres. A sight line starts at the
        // visible point, so neither the far side of the head nor its own triangle
        // can occlude it. Use the actual camera ray for perspective as well as ortho.
        readonly struct Sight
        {
            internal readonly Vector3 Point, Direction;

            internal Sight(LoopView view,Camera camera,Vector3 point)
            {
                Point = point;
                var pixel = camera.WorldToScreenPoint(view.transform.TransformPoint(point));
                var ray = camera.ScreenPointToRay(pixel);
                Direction = -view.transform.InverseTransformVector(ray.direction).normalized;
                if (pixel.z <= camera.nearClipPlane || pixel.z >= camera.farClipPlane ||
                    !camera.pixelRect.Contains(pixel) ||
                    view.Rest.Raycast(ray,out var hit,camera.farClipPlane) &&
                    Vector3.Dot(view.transform.InverseTransformPoint(hit.point)-point,Direction) > Error)
                    Direction = default;
            }

            internal bool Blocked(Vector3 center,float radius)
            {
                var d = center-Point;
                return (d-Mathf.Max(0,Vector3.Dot(d,Direction))*Direction).sqrMagnitude <= radius*radius;
            }

            internal bool Blocked(Vector3 a,Vector3 b,Vector3 c)
            {
                var ab = b-a;
                var ac = c-a;
                var p = Vector3.Cross(Direction,ac);
                float det = Vector3.Dot(ab,p);
                if (Mathf.Abs(det) < 1e-16f) return false;
                var delta = Point-a;
                float u = Vector3.Dot(delta,p)/det;
                if (u < -1e-5f || u > 1.00001f) return false;
                var q = Vector3.Cross(delta,ab);
                float v = Vector3.Dot(Direction,q)/det;
                return v >= -1e-5f && u+v <= 1.00001f && Vector3.Dot(ac,q)/det > Error;
            }

            internal bool Covered(Vector3 start,Vector3 end,float radius)
            {
                var offset = Vector3.ProjectOnPlane(start-Point,Direction);
                var edge = Vector3.ProjectOnPlane(end-start,Direction);
                float t = Mathf.Clamp01(-Vector3.Dot(offset,edge)/Mathf.Max(edge.sqrMagnitude,1e-20f));
                return (offset+t*edge).sqrMagnitude <= radius*radius;
            }
        }

        const float Error = .000001f;

        // Profile segments sweep solid frusta. Rotation reduces exact distance
        // to the nearest point of a polyline in (axial distance, radial distance).
        readonly struct Needle
        {
            readonly Vector3 tip,axis,halfTravel;
            readonly float halfLength;
            internal Needle(Vector3 tip,Quaternion frame,Vector3 travel)
            {
                this.tip = tip;
                axis = frame*Vector3.forward;
                halfTravel = travel*.5f;
                halfLength = halfTravel.magnitude;
            }

            // T9 may deliver the full retreat in one Ended knot. Every point
            // of a translated profile moves by at most half the interval from
            // its midpoint. Only refine time where that bound is inconclusive.
            internal float BlockDistance(Vector3 p) => Distance(p+halfTravel)-halfLength;

            internal float Clearance(Vector3 p,float limit)
            {
                if (halfLength == 0) return Distance(p);
                return Interval(p+halfTravel,halfTravel,halfLength,limit);
            }

            float Interval(Vector3 mid,Vector3 step,float radius,float limit)
            {
                float d = Distance(mid);
                if (d-radius >= limit || d <= 2*Error || radius <= Error ||
                    d <= limit && d-radius > 2*Error) return d-radius;
                step *= .5f;
                radius *= .5f;
                float start = Interval(mid+step,step,radius,limit);
                if (start <= 2*Error) return start;
                return Mathf.Min(start,Interval(mid-step,step,radius,Mathf.Min(start,limit)));
            }

            internal float Distance(Vector3 p)
            {
                var d = p-tip;
                float z = Vector3.Dot(d,axis);
                float r = (d-z*axis).magnitude;
                var profile = VidalNeedleView.Profile;
                float best = d.sqrMagnitude;
                for (int i = 1; i < profile.Length; i++)
                {
                    var a = profile[i-1];
                    float x = z-a.x;
                    if (x < 0 && x*x >= best) break;
                    var edge = profile[i]-a;
                    float y = r-a.y;
                    if (x >= 0 && x <= edge.x && y*edge.x <= x*edge.y) return 0;
                    float t = Mathf.Clamp01((x*edge.x+y*edge.y)/edge.sqrMagnitude);
                    x -= t*edge.x;
                    y -= t*edge.y;
                    best = Mathf.Min(best,x*x+y*y);
                }
                return Mathf.Sqrt(best);
            }

            // Distance is 1-Lipschitz. A centroid sample bounds every point of
            // the triangle to within its enclosing radius. Refine only ambiguous
            // triangles, then subtract the remaining 1 µm from the reported gap.
            internal bool Clear(Vector3 a,Vector3 b,Vector3 c,ref float gap,ref int tests)
            {
                tests++;
                var mid = (a+b+c)*(1f/3);
                float size = Mathf.Sqrt(Mathf.Max((a-mid).sqrMagnitude,
                    Mathf.Max((b-mid).sqrMagnitude,(c-mid).sqrMagnitude)));
                float d = Clearance(mid,size+gap);
                if (d-size >= gap-Error) return true;
                gap = Mathf.Min(gap,d);
                if (gap <= 2*Error) return false;
                if (size <= Error) return true;
                var ab = .5f*(a+b);
                var ac = .5f*(a+c);
                var bc = .5f*(b+c);
                return Clear(a,ab,ac,ref gap,ref tests) && Clear(ab,b,bc,ref gap,ref tests) &&
                    Clear(ac,bc,c,ref gap,ref tests) && Clear(ab,bc,ac,ref gap,ref tests);
            }

            // Rest is the immutable non-convex K6 collider. Use the larger radius
            // of each pair of rings and include the entire grip in the last capsule.
            internal bool AboveRest(LoopView loop,in Sight apex,bool selected,ref float gap,ref int tests)
            {
                var tr = loop.transform;
                var factors = tr.lossyScale;
                float scale = Mathf.Max(Mathf.Abs(factors.x),Mathf.Max(Mathf.Abs(factors.y),Mathf.Abs(factors.z)));
                int layer = 1 << loop.Rest.gameObject.layer;
                var profile = VidalNeedleView.Profile;
                var start = tip-halfTravel;
                for (int i = 1; i < profile.Length; i++)
                {
                    float radius = Mathf.Max(profile[i-1].y,profile[i].y);
                    while (profile[i].x < .0001f && i+1 < profile.Length)
                        radius = Mathf.Max(radius,profile[++i].y);
                    if (profile[i-1].x >= .011f)
                    {
                        for (; i+1 < profile.Length; ++i) radius = Mathf.Max(radius,profile[i+1].y);
                    }
                    // Enclose every intermediate capsule in the one at half travel.
                    radius += halfLength;
                    var end = tip-halfTravel+axis*profile[i].x;
                    if (selected && apex.Covered(start,end,radius+.00002f)) return false;
                    var a = tr.TransformPoint(start);
                    var b = tr.TransformPoint(end);
                    tests++;
                    if (Physics.CheckCapsule(a,b,(radius+gap)*scale,layer,QueryTriggerInteraction.Ignore))
                    {
                        gap = Mathf.Min(gap,.00001f);
                        tests++;
                        if (Physics.CheckCapsule(a,b,(radius+gap)*scale,layer,QueryTriggerInteraction.Ignore))
                            return false;
                    }
                    start = end;
                }
                return true;
            }
        }

        internal static bool NeedleClear(LoopView loop,in ToolPose pose,in Snapshot current,out float gapM) =>
            NeedleProbe(loop,pose,current,out gapM,out _);

        internal static bool NeedleProbe(LoopView loop,in ToolPose pose,in Snapshot current,
            out float gapM,out int tests,bool measure = false)
        {
            gapM = 0;
            tests = 0;
            if (!loop || current == null || current.Run != loop.Session?.Current.Run) return false;
            return ProbeNeedle(loop,loop.Camera,loop.Parts,pose,current,out gapM,out tests,measure);
        }

        internal static bool ProbeNeedle(LoopView loop,Camera camera,SkinParts skin,
            in ToolPose pose,in Snapshot current,out float gapM,out int tests,bool measure = false)
        {
            gapM = 0;
            tests = 0;
            if (!loop || !camera || !loop.Rest || !loop.Rest.enabled || current == null ||
                pose.Run != current.Run || !VidalNeedleView.TryFrame(pose,out var tip,out var frame)) return false;
            if (skin == null ? current.Parts.Count != 0 :
                skin.disposed || skin.relief == null || skin.partCount != current.Parts.Count)
                return false;
            bool selected = pose.Key.HasValue;
            var key = pose.Key.GetValueOrDefault();
            var apex = default(Sight);
            if (selected)
            {
                if (skin == null || key.Part != 0 || !skin.domeSlots.TryGetValue(key.Id,out int slot)) return false;
                var s = skin.active[key.Id];
                if ((s.Position-pose.Points[1]).sqrMagnitude > Error*Error ||
                    Vector3.Dot(s.Normal,pose.Normal) < .999f) return false;
                apex = new Sight(loop,camera,skin.summits[slot]);
                if (Vector3.Dot(s.Normal,apex.Direction) < .7f) return false;
            }
            var end = new Sight(loop,camera,tip);
            if (Vector3.Dot(pose.Normal,end.Direction) < .7f) return false;
            // Full distance reports refer to the displayed instant. For the
            // gameplay predicate include all of the supplied lateral travel.
            var travel = selected && !measure ? pose.Points[2]-pose.Center : Vector3.zero;
            var needle = new Needle(tip,frame,travel);
            // The input needs a proof of separation, not the closest witness.
            // Stop refining a triangle once its entire surface clears the safety
            // margin. For inspection keep shrinking the distance bound instead.
            float gap = measure ? .00018f : .00001f;
            if (!needle.AboveRest(loop,apex,selected,ref gap,ref tests)) return false;
            if (skin != null)
            {
                bool found = false;
                for (int i = 0; i < current.Parts.Count; ++i)
                {
                    var p = current.Parts[i];
                    if (p.Key.Run != current.Run || !skin.active.TryGetValue(p.Key.Id,out var s) ||
                        p.Kind != s.Kind) return false;
                    if (selected && p.Key.Equals(key))
                    {
                        if (!p.Linked || p.AccessB || p.Preload != 0 || p.Path != 0 ||
                            p.ShoulderPassed || p.Phase != PhaseKind.Rest) return false;
                        found = true;
                    }
                    if (!skin.BodyBound(s,p,current,out var center,out float radius)) continue;
                    tests++;
                    gap = Mathf.Min(gap,needle.Clearance(center,gap+radius)-radius);
                    if (gap <= 2*Error || end.Blocked(center,radius) ||
                        selected && apex.Blocked(center,radius)) return false;
                }
                if (selected && !found) return false;
                foreach (var block in skin.relief)
                {
                    tests++;
                    bool near = needle.BlockDistance(block.Center)-block.Radius < gap;
                    bool atTip = end.Blocked(block.Center,block.Radius);
                    bool atApex = selected && apex.Blocked(block.Center,block.Radius);
                    if (!near && !atTip && !atApex) continue;
                    for (int i = block.First; i < block.End; i += 3)
                    {
                        var a = skin.shell[i];
                        var b = skin.shell[i+1];
                        var c = skin.shell[i+2];
                        if (atTip && end.Blocked(a,b,c) || atApex && apex.Blocked(a,b,c) ||
                            near && !needle.Clear(a,b,c,ref gap,ref tests)) return false;
                    }
                }
            }
            gapM = gap-Error;
            return gapM > Error;
        }

        // No renderer or seat cached by the last frame is authoritative here.
        // A pending flight can span an entire batch, so enclose even the arc
        // before any landing has been published. Collected loads stay offstage.
        bool BodyBound(SkinSite site,in PartState p,in Snapshot current,out Vector3 center,out float radius)
        {
            center = site.Position;
            radius = (float)site.Data.landingRadiusM;
            if (p.Owner == Owner.Landed)
            {
                for (int i = 0; i < current.Landings.Count; ++i)
                {
                    var seat = current.Landings[i];
                    if (!seat.Key.Equals(p.Key) || seat.FootprintM == null || seat.FootprintM.Count == 0) continue;
                    var n = new Vector3(seat.Normal.X,seat.Normal.Y,seat.Normal.Z);
                    var point = new Vector3(seat.PointM.X,seat.PointM.Y,seat.PointM.Z);
                    var edge = seat.FootprintM[0];
                    float rise = Mathf.Max(0,Vector3.Dot(new Vector3(edge.X,edge.Y,edge.Z)-point,n));
                    center = point+n*(rise+.000004f+radius);
                    radius *= 1.42f;
                    return true;
                }
                radius = float.PositiveInfinity;
                return true;
            }
            if (p.Owner == Owner.InFlight)
            {
                radius = .0025f + 5*radius;
                return true;
            }
            if (p.Owner == Owner.Jaws)
            {
                radius = float.PositiveInfinity;
                return true;
            }
            if (!p.Linked || p.Path <= 0 && p.Kind is 2 or 3 or 4 or 5 or 9) return false;
            if (p.Kind == 1 && p.Path == 0 && seatedPlugs.TryGetValue(p.Key.Id,out var plug))
            {
                center += site.Rotation*plug.center;
                radius = plug.extents.magnitude;
                return true;
            }
            radius = Mathf.Max(2*radius,(float)site.Data.exitM)+(float)site.Data.heightM;
            return true;
        }

        // The signed slot identifies a single texture sample, independent of ID and Run.
        // Store the exact F3 split separately from the contact and mouth shadows in UV3.
        void PrepareDomes()
        {
            var uv = new Vector4[RestPoints.Length];
            var normals = Surface.normals;
            foreach (var pair in domeSlots)
            {
                var s = active[pair.Key];
                float r = (float)s.Data.radiusM;
                float range = Mathf.Max(1.4f*r,.0014f+(float)s.Data.exitM);
                float slot = (pair.Value+1)*(s.Kind == 2 ? 1 : -1);
                for (int i = 0; i < uv.Length; ++i)
                {
                    var d = RestPoints[i]-s.Position;
                    if (d.sqrMagnitude > r*r || Vector3.Dot(normals[i],s.Normal) < .7f ||
                        Mathf.Abs(Vector3.Dot(d,s.Normal)) > .00018f+.22f*range) continue;
                    float x = Vector3.Dot(d,s.Right), y = Vector3.Dot(d,s.Down);
                    float width = .46f*r;
                    float v = y/.11f;
                    float h = Mathf.Max(0,1-(x*x+v*v)/(width*width));
                    float split = h*h*PoreMotion.Ease(.01f,.12f,Mathf.Abs(x)/r);
                    uv[i] = new Vector4(x/r,y/r,slot,.57f*split);
                }
            }
            Surface.SetUVs(5,uv);
        }

        // A bead is a surface effect, never a PartState or an extra pickup.
        struct Spot
        {
            internal Body Bead;
            internal bool Found, Wiped;
            internal double Detached;
        }

        void ClearSpots()
        {
            if (spots == null) return;
            foreach (var spot in spots) spot.Bead?.Release();
            Array.Clear(spots,0,spots.Length);
        }

        internal void Wipe(TissueView cloth,Func<Vector3,bool> trialCovers = null)
        {
            if (spots == null) return;
            foreach (var pair in domeSlots)
            {
                ref var spot = ref spots[pair.Value];
                if (spot.Bead == null || !spot.Bead.Renderer.enabled) continue;
                var point = active[pair.Key].Position;
                if (trialCovers != null ? trialCovers(point) : cloth.Covers(point)) spot.Wiped = true;
            }
        }

        float Blood(int index,SkinSite site,PartKey key)
        {
            if (probe == null && (Session == null || loop.Parts != this)) return 0;
            ref var spot = ref spots[index];
            if (!spot.Found)
            {
                if (probe != null)
                {
                    if (!probe.TryDetached(key,out spot.Detached)) return 0;
                    spot.Found = true;
                }
                else
                {
                    var history = Session.Loop.Transitions;
                    for (int j=history.Count-1;j>=0;j--)
                    {
                        var e = history[j];
                        if (e.Event != EventKind.Detached || !key.Equals(e.Key)) continue;
                        spot.Found = true;
                        spot.Detached = e.At;
                        break;
                    }
                }
                if (!spot.Found) return 0;
            }
            float elapsed = (float)((probe?.ActiveSeconds ?? Session.Loop.Timeline.ActiveSeconds)-spot.Detached);
            bool large = site.Kind == 3;
            float growth = VidalNeedleView.Ease(.08f,large ? .42f : .31f,elapsed);
            if (spot.Wiped || growth <= 0 || !large && (site.Id & 3)==0)
            {
                if (spot.Bead != null) spot.Bead.Renderer.enabled = false;
                return 0;
            }
            if (spot.Bead == null)
            {
                spot.Bead = new Body(this,wet,$"Blood {site.Id}");
                masses.Blood(spot.Bead.Mesh);
                surfaceCoordinates.Clear();
                for (int v=0;v<spot.Bead.Mesh.vertexCount;v++) surfaceCoordinates.Add(new Vector4(0,0,0,-1));
                spot.Bead.Mesh.SetUVs(2,surfaceCoordinates);
                // No pressure displacement on this local mesh. Tissue contact
                // removes it through Wipe, independently of any loose body.
                anchors.Clear();
                for (int v=0;v<spot.Bead.Mesh.vertexCount;v++) anchors.Add(Vector4.zero);
                spot.Bead.Mesh.SetUVs(1,anchors);
            }
            var bead = spot.Bead.Renderer;
            float size = large ? .000225f : (site.Id & 1)==0 ? .000078f : .000119f;
            float radius = size*Mathf.Sqrt(growth);
            float settle = VidalNeedleView.Ease(.35f,.59f,elapsed);
            bead.transform.SetLocalPositionAndRotation(site.Position+site.Down*(.1f*radius*settle)
                -site.Normal*(.000048f*(1-growth)),site.Rotation);
            bead.transform.localScale = new Vector3(radius,radius*(1+.07f*settle),size*growth*(.94f-.23f*settle));
            bead.enabled = true;
            return radius*1000;
        }

        internal void NeedleLight(PartKey? preview,float weight,PartKey? struck,
            bool selected = false,float age = 0)
        {
            this.preview = preview;
            previewWeight = Mathf.Clamp01(weight);
            this.struck = struck;
            this.age = age;
            needleSelected = selected;
        }

        // A hold advances without a ledger change. Conversely, B survives the end
        // of a gesture, a lost pose, LOD changes and hiding the tool altogether.
        void UpdateDomes(in Snapshot current)
        {
            if (!response) return;
            bool upload = previous == null;
            bool showClosed = needleSelected || preview.HasValue;
            // Keep the neutral reflection on closed neighbours while displaying
            // any confirmed pair, including after a tool or zone change.
            for (int i=0; !showClosed && i<current.Parts.Count; i++)
            {
                var other = current.Parts[i];
                showClosed = other.Linked && other.AccessB && other.Kind is 2 or 3;
            }
            for (int i = 0; i < current.Parts.Count; ++i)
            {
                var p = current.Parts[i];
                if (!domeSlots.TryGetValue(p.Key.Id,out int index)) continue;
                var site = active[p.Key.Id];
                var value = default(Color);
                var wound = default(Color);
                if (p.AccessB)
                {
                    float t = struck.HasValue && struck.Value.Equals(p.Key) ? age : 1;
                    float open = VidalNeedleView.Breach(t);
                    float pair = VidalNeedleView.Ease(.17f,.29f,t);
                    float height = p.Linked ? SkinRelief.ExitM(site,p)/(float)site.Data.heightM : 0;
                    if (p.Linked) value = new Color(1-pair,pair,1+(float)p.Path,height);
                    // Broaden the compression at the shoulder before the second
                    // release. Zero at rest and once all material has emerged.
                    float squeeze = p.Path > 0 ? 1-PoreMotion.Ease(.58f,1,(float)p.Volume) :
                        Mathf.Clamp01((float)(p.Preload/site.Shape.Delay));
                    wound = new Color(VidalNeedleView.Indent(t),open,
                        p.Linked ? squeeze : 0,p.Linked ? 0 : Blood(index,site,p.Key));
                }
                else if (p.Linked && showClosed)
                    value = new Color(preview.HasValue && preview.Value.Equals(p.Key) ? previewWeight : 0,0,0,1);
                int row = index+domeSlots.Count;
                if (previous != null && responses[index].Equals(value) && responses[row].Equals(wound)) continue;
                response.SetPixel(index,0,responses[index] = value);
                response.SetPixel(index,1,responses[row] = wound);
                upload = true;
            }
            if (upload) response.Apply(false,false);
            BindResponse();
        }

        void BindResponse()
        {
            if (activated && response && (loop.Parts == null || loop.Parts == this) &&
                loop.Skin.GetTexture(Response) != response)
            {
                loop.Skin.SetTexture(Response,response);
                loop.Skin.SetVector("_DomeScale",catalog.DomeScale);
            }
        }

        // Access alone changes the local shader response. Rebuilding F3 here would
        // upload the whole head just to paint the obsolete split into UV3.
        // A later pressure, travel or detail change still goes through F3.
        bool OnlyAccess(Snapshot current)
        {
            if (!response || previous == null || current.Sequence <= previous.Sequence ||
                current.Parts.Count != previous.Parts.Count ||
                current.SplitAfter.Count != previous.SplitAfter.Count) return false;
            bool opened = false;
            for (int i=0; i<current.Parts.Count; i++)
            {
                var a = previous.Parts[i];
                var b = current.Parts[i];
                if (!a.Key.Equals(b.Key) || a.Kind != b.Kind || a.Owner != b.Owner ||
                    a.CarrierId != b.CarrierId || a.Path != b.Path || a.Volume != b.Volume ||
                    a.Preload != b.Preload || a.Neck != b.Neck || a.Phase != b.Phase ||
                    a.EndAM != b.EndAM || a.EndBM != b.EndBM || a.RadiusM != b.RadiusM ||
                    !a.Bend.Equals(b.Bend) || a.ShoulderPassed != b.ShoulderPassed ||
                    a.LimitPending != b.LimitPending) return false;
                if (a.AccessB == b.AccessB) continue;
                if (!b.AccessB || !b.Linked || b.Kind is not (2 or 3)) return false;
                opened = true;
            }
            return opened;
        }

        public void Restore(in Snapshot current)
        {
            if (disposed) throw new ObjectDisposedException(nameof(SkinParts));
            if (current == null) throw new ArgumentNullException(nameof(current));
            // A run has a fixed roster. Reject another layout before touching either
            // the display surface or the last valid set of renderers.
            if (previous == null || previous.Run != current.Run)
            {
                if (current.Parts.Count != partCount)
                    throw new InvalidDataException("Part count does not match this layout.");
                foreach (var p in current.Parts)
                    if (p.Key.Run != current.Run || !active.TryGetValue(p.Key.Id,out var s) || s.Kind != p.Kind ||
                        (uint)p.Key.Part >= (s.Shape.Groups?.Count ?? 1))
                        throw new InvalidDataException("Part does not belong to this layout.");
            }
            if (previous != null && previous.Run != current.Run)
            {
                Grip(null);
                foreach (var b in bodies.Values) b.Release();
                bodies.Clear();
                ClearSpots();
                NeedleLight(null,0,null);
                dirty = true;
            }

            RestoreGrip(current);
            UpdateDomes(current);
            if (activated)
            {
                foreach (var channel in Contact)
                {
                    var value = loop.Skin.GetVector(channel);
                    material.SetVector(channel,value);
                    if (flake) flake.SetVector(channel,value);
                    if (wet) wet.SetVector(channel,value);
                }
            }
            bool rebuild = dirty || !ReferenceEquals(current,previous) && !OnlyAccess(current);
            if (rebuild)
            {
                splits.Clear();
                foreach (var seam in current.SplitAfter) splits.Add(seam);
                // Until K5 splits the two sectors, the interface is a single curve
                // even if the strands on the two sides travel different distances.
                seamTravel.Clear();
                foreach (var p in current.Parts)
                {
                    if (p.Kind != 8 || splits.Contains(new PartKey(p.Key.Run,p.Key.Id,0))) continue;
                    if (active[p.Key.Id].Shape.Groups.Count != 2) continue;
                    var group = active[p.Key.Id].Shape.Groups[p.Key.Part];
                    seamTravel.TryGetValue(p.Key.Id,out float other);
                    seamTravel[p.Key.Id] = other + (float)(.5 * group.DepthM * p.Path);
                }
                field.Restore(current,null);
                foreach (var pair in background)
                {
                    Build(pair.Value,pair.Key,default);
                    Place(pair.Value,pair.Key,current);
                }
            }

            foreach (var part in current.Parts)
            {
                var key = part.Key;
                var site = active[key.Id];
                if (!bodies.TryGetValue(key,out var body))
                {
                    body = new Body(this,site.Kind == 10 ? flake : site.Kind is 2 or 3 && wet ? wet : material,$"Skin {key.Run}/{key.Id}/{key.Part}");
                    bodies.Add(key,body);
                }
                // Start a linked bend from the original form on every pose, including tool changes.
                if (rebuild || part.Linked && body.WrappedGrid != null ||
                    part.Kind == 10 && part.Owner == Owner.InFlight) Build(body,site,part);
                else body.State = part;
                Place(body,site,current);
            }
            previous = current;
            dirty = false;
        }

        void Build(Body body, SkinSite site, PartState part)
        {
            body.State = part;
            body.WrappedGrid = null;
            body.Site = site;
            body.Fold = 1;
            var mesh = body.Mesh;
            mesh.Clear();
            if (site.Kind is 7 or 8)
            {
                var k = part.Key;
                HairParts.Build(mesh,site,part,splits.Contains(new PartKey(k.Run,k.Id,k.Part-1)),splits.Contains(k),
                    seamTravel.TryGetValue(k.Id,out float common) ? common : -1f);
            }
            else if (part.Kind == 10 && part.Owner == Owner.InFlight && (Session != null || probe != null))
            {
                float fold = 1;
                foreach (var seat in probe == null ? Session.Loop.ScheduledLandings : probe.Scheduled)
                    if (seat.Key.Equals(part.Key))
                        fold = PartFlight.RemainingFold(seat,probe?.ActiveSeconds ?? Session.Loop.Timeline.ActiveSeconds);
                body.Fold = fold;
                masses.Build(mesh,site,part,fold);
            }
            else masses.Build(mesh,site,part);
            if (mesh.vertexCount == 0) return;

            // The common shader samples the pressure field on the undeformed receiving plane.
            mesh.GetVertices(vertices);
            Stretch(body,site);
            anchors.Clear();
            axes.Clear();
            surfaceCoordinates.Clear();
            // The grain belongs to the extracted material, not to the lighting or
            // the face. Express it in millimetres measured from the moving root.
            float root = site.Kind switch
            {
                6 => -(float)MassMotion.FunnelRemainingM(part,site.Shape),
                8 => seamTravel.TryGetValue(site.Id,out float seam) ? seam :
                    (float)(site.Shape.Groups[part.Key.Part].DepthM*part.Path),
                _ => 0
            };
            var n = site.Normal;
            float weight = !site.Active || part.Linked ? 1 : 0;
            foreach (var vertex in vertices)
            {
                var p = site.Position + site.Right*vertex.x + site.Down*vertex.y;
                if (site.Kind is 2 or 3 or 6 or 8 or 10)
                    surfaceCoordinates.Add(new Vector4(vertex.x*1000,vertex.y*1000,(vertex.z-root)*1000,site.Kind));
                anchors.Add(new Vector4(p.x,p.y,p.z,weight));
                axes.Add(new Vector4(n.x,n.y,n.z,1));
            }
            mesh.SetUVs(1,anchors);
            mesh.SetTangents(axes);
            if (surfaceCoordinates.Count > 0) mesh.SetUVs(2,surfaceCoordinates);
        }

        void Place(Body body,SkinSite site,Snapshot current)
        {
            var part = body.State;
            var renderer = body.Renderer;
            renderer.enabled = body.Mesh.vertexCount > 0;
            if (!renderer.enabled) return;
            var transform = renderer.transform;
            transform.localPosition = site.Position;
            transform.localRotation = site.Rotation;
            if (!site.Active) return;
            if (part.Linked)
            {
                if (site.Kind is 1 or 8 or 10) FitUnderStrip(transform,site,part);
                return;
            }

            // InFlight and Jaws initially use the first free pose. A bound receiver can
            // replace this with its instantaneous head-local pose without spawning a copy.
            if (Receiver != null)
            {
                var pose = Receiver(part,current);
                renderer.enabled = pose.HasValue;
                if (pose.HasValue)
                {
                    transform.SetLocalPositionAndRotation(pose.Value.position,pose.Value.rotation);
                    if (site.Kind is 1 or 8 or 10)
                        transform.localScale = part.Owner == Owner.Strip && site.Kind != 10
                            ? StripScale(site,pose.Value.rotation) : Vector3.one;
                }
                return;
            }
            // Once the bridge is gone, the free mesh starts at the lower pole.
            // Keep that pole at the last bridge tip until a receiver takes over.
            if (site.Kind == 5 && part.Owner == Owner.InFlight)
                transform.localPosition += site.Normal * (SkinRelief.ExitM(site,part) + (float)site.Data.bridgeLengthM);
            if (part.Owner == Owner.Landed)
            {
                foreach (var landing in current.Landings)
                {
                    if (!part.Key.Equals(landing.Key)) continue;
                    static Vector3 Point(V3 v) => new(v.X,v.Y,v.Z);
                    transform.SetLocalPositionAndRotation(Point(landing.PointM),
                        Quaternion.LookRotation(Point(landing.Normal),Vector3.Cross(Point(landing.Normal),Point(landing.Tangent))));
                    return;
                }
            }
            renderer.enabled = part.Owner is Owner.InFlight or Owner.Jaws;
        }

        public void Dispose()
        {
            if (disposed) return;
            BindTweezers(null);
            disposed = true;
            foreach (var b in bodies.Values) b.Release();
            foreach (var b in background.Values) b.Release();
            bodies.Clear();
            background.Clear();
            ClearSpots();
            if (response)
            {
                if (activated && loop && loop.Skin && loop.Skin.GetTexture(Response) == response)
                {
                    loop.Skin.SetTexture(Response,null);
                    loop.Skin.SetVector("_DomeScale",new Vector4(1,1,0,0));
                }
                LoopView.Free(response);
            }
            masses?.Dispose();
            field?.Dispose();
            if (activated && filter && filter.sharedMesh == Surface) filter.sharedMesh = loop ? loop.Display : null;
            if (Surface) LoopView.Free(Surface);
            if (flake) LoopView.Free(flake);
            if (wet) LoopView.Free(wet);
            if (material) LoopView.Free(material);
        }
    }
}
