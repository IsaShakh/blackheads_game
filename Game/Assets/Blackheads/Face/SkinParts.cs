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
            if (shape.Groups.Count != model.Groups.Count || shape.LengthsM.Count != model.LengthsM.Count) return false;
            for (int i = 0; i < shape.LengthsM.Count; i++)
                if (shape.LengthsM[i] != model.LengthsM[i]) return false;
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
        static Vector3 FlakeCenter(Grip[] grips, double travel)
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
            return ContactSurface.Create(surface.sharedMesh,markers.ToArray(),studio.bytes,variantHash,true,true,true);
        }

        internal SkinField BindField(Mesh copy, SkinSite[] sites) =>
            new(copy,fibres.GetComponent<MeshFilter>(),skin,hair,sites);
    }

    // One instance per validated layout. The view owner supplies snapshots, never drives or deltas.
    public sealed class SkinParts : IDisposable
    {
        internal sealed class Body
        {
            internal readonly Mesh Mesh;
            internal readonly MeshRenderer Renderer;
            internal PartState State;

            internal Body(LoopView view, Material material, string label)
            {
                Mesh = new Mesh { name = label };
                Mesh.MarkDynamic();
                Renderer = view.AddMesh(Mesh,material);
                Renderer.enabled = false;
                Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
        readonly Material material, flake;
        readonly int partCount;
        Snapshot previous;
        bool dirty = true, disposed;

        public CharacterSession Session { get; private set; }
        internal IEnumerable<Body> Bodies => bodies.Values;
        internal Mesh Surface { get; }
        internal Vector3[] RestPoints => field.RestPoints;
        internal int PatchCount => field.PatchCount;
        internal Material Material => material;

        internal void SetDiagnostic(int light)
        {
            material.SetFloat("_Diagnostic",light);
            if (flake) flake.SetFloat("_Diagnostic",light);
        }

        // A missing receiver means the carrier is hidden. Its mount remains in the session.
        public Func<PartState,Snapshot,Pose?> Receiver { get; set; }

        public static Validation TryCreate(LoopView loop,SkinCatalog catalog,CharacterProfile source,GestureRouter router,
            Placement[] sites,ScrapeLimits limits,float gap,IPathProbe probe,out SkinParts skin)
        {
            skin = null;
            CharacterSession next = null;
            var result = source.TryStart(loop.Rest,router,sites,limits,gap,probe,ref next);
            if (!result.Valid) return result;
            var geometry = new NoseLayout.Surface(loop.Rest.sharedMesh);
            var layout = new SkinSite[sites.Length];
            for (int i = 0; i < sites.Length; ++i)
            {
                var s = sites[i];
                if (s.Active && !catalog.Fits(s.Shape))
                    throw new InvalidDataException($"Placement {s.Id} does not match the exported skin dimensions.");
                var target = geometry.Resolve(new NoseLayout.Binding { id = s.Id, triangle = s.Anchor.Triangle,
                    weights = s.Anchor.Weights });
                layout[i] = new SkinSite(catalog,target,s.Site,s.Kind,s.Id,s.Kind == 12 && s.RadiusM == 0,
                    s.Active ? next.Loop.ShapeFor(s.Id) : default);
            }
            skin = new SkinParts(loop,catalog,layout) { Session = next };
            skin.Restore(next.Loop.Current);
            return result;
        }

        internal SkinParts(LoopView loop, SkinCatalog catalog, params SkinSite[] sites)
        {
            this.loop = loop;
            this.catalog = catalog;
            this.sites = sites;
            foreach (var site in sites)
            {
                if (!site.Active) continue;
                active.Add(site.Id,site);
                partCount += site.Shape.Groups?.Count ?? 1;
            }

            filter = loop.SkinFilter();
            Surface = loop.RefineSkin(sites,out var template);
            masses = new DropAndFlake(template);
            material = new Material(loop.Skin);
            material.SetFloat("_Part",6);
            if (Array.Exists(sites,s => s.Kind == 10))
            {
                // Only the thin translucent sheet needs the underlying skin already drawn.
                flake = new Material(material) { renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 1 };
                flake.SetInt("_PartSrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                flake.SetInt("_PartDstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                flake.SetInt("_PartZWrite",0);
            }
            field = loop.BindField(Surface,sites);
            filter.sharedMesh = Surface;
            foreach (var site in sites)
                if (!site.Active && site.Kind == 10)
                    background.Add(site,new Body(loop,flake,$"Skin background {site.Site}"));
        }

        public BladeSection BladeProfile(PartState part, Shape shape, Vector3 direction)
        {
            if (!active.TryGetValue(part.Key.Id,out var site) || part.Kind != site.Kind ||
                shape.Kind != part.Kind || !part.Linked || part.Kind is not (1 or 9 or 10)) return default;
            double u = part.Kind == 10 ? (part.Path-shape.InitialFree)/(1-shape.InitialFree) : part.Path;
            return catalog.Sample(part.Kind,Math.Clamp(u,0,1),site.Rotation);
        }

        public void SetLowDetail(bool low)
        {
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

        static readonly string[] Contact = { "_Contact","_Axis","_Blade","_Across","_Travel" };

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
                foreach (var b in bodies.Values) b.Release();
                bodies.Clear();
                dirty = true;
            }

            foreach (var channel in Contact)
            {
                var value = loop.Skin.GetVector(channel);
                material.SetVector(channel,value);
                if (flake) flake.SetVector(channel,value);
            }
            bool rebuild = dirty || !ReferenceEquals(current,previous);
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
                    body = new Body(loop,site.Kind == 10 ? flake : material,$"Skin {key.Run}/{key.Id}/{key.Part}");
                    bodies.Add(key,body);
                }
                if (rebuild) Build(body,site,part);
                Place(body,site,current);
            }
            previous = current;
            dirty = false;
        }

        void Build(Body body, SkinSite site, PartState part)
        {
            body.State = part;
            var mesh = body.Mesh;
            mesh.Clear();
            if (site.Kind is 7 or 8)
            {
                var k = part.Key;
                HairParts.Build(mesh,site,part,splits.Contains(new PartKey(k.Run,k.Id,k.Part-1)),splits.Contains(k),
                    seamTravel.TryGetValue(k.Id,out float common) ? common : -1f);
            }
            else masses.Build(mesh,site,part);
            if (mesh.vertexCount == 0) return;

            // The common shader samples the pressure field on the undeformed receiving plane.
            mesh.GetVertices(vertices);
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
                if (site.Kind is 6 or 8 or 10)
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
            if (!site.Active || part.Linked) return;

            // InFlight and Jaws initially use the first free pose. A bound receiver can
            // replace this with its instantaneous head-local pose without spawning a copy.
            if (Receiver != null)
            {
                var pose = Receiver(part,current);
                renderer.enabled = pose.HasValue;
                if (pose.HasValue) transform.SetLocalPositionAndRotation(pose.Value.position,pose.Value.rotation);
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
            disposed = true;
            foreach (var b in bodies.Values) b.Release();
            foreach (var b in background.Values) b.Release();
            bodies.Clear();
            background.Clear();
            masses.Dispose();
            field.Dispose();
            if (filter && filter.sharedMesh == Surface) filter.sharedMesh = loop.Display;
            LoopView.Free(Surface);
            if (flake) LoopView.Free(flake);
            LoopView.Free(material);
        }
    }
}
