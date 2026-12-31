using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // The prefab's scene adapter can construct SkinCatalog without a circular
    // dependency. Never trust a second, caller-supplied array of shapes.
    public interface IFaceShapeSource
    {
        Shape[] ReadShapes(TextAsset export, string meshVersion, Mesh mesh);
    }

    // Explicit control inputs. Loading the normal scene never opts into a case.
    public sealed class ExampleLayouts
    {
        readonly ToolDriver driver;
        readonly CharacterProfile profile, diagnostic;
        readonly TextAsset export, sheet;
        public PreparedSession Prepared => driver.Prepared;

        public ExampleLayouts(ToolDriver driver, CharacterProfile profile, TextAsset export,
            CharacterProfile diagnostic = null, TextAsset sheet = null)
        {
            this.driver = driver;
            this.profile = profile;
            this.export = export;
            this.sheet = sheet;
            this.diagnostic = diagnostic;
        }

        public Validation Open(string caseId) => Resolve(caseId,true,out _);

        // The F3 owner can inspect a fully validated candidate without replacing
        // any live resource or publishing SettingsApplied.
        public Validation Prepare(string caseId,out PreparedSession candidate) =>
            Resolve(caseId,false,out candidate);

        Validation Resolve(string caseId,bool install,out PreparedSession candidate)
        {
            candidate = null;
            if (!driver || !profile || !driver.Rest || !driver.Input || !driver.Camera || !export)
                return new Validation(0,"missing input");
            try
            {
                var source = profile.OpenSupported(driver.Rest,driver.Input.Router);
                var catalog = driver.Input.GetComponent<IFaceShapeSource>();
                if (catalog==null) return new Validation(0,"missing catalog");
                var face = new FaceExamples(caseId,source,export,catalog,sheet);
                var sites = face.Generate(source,driver,diagnostic);
                var layout = new SessionLayout(profile,source.Layout,sites,face.Limits,face.Gap,null,face);
                if (!install) return layout.Prepare(layout.InitialSettings,driver,out _,out candidate);
                driver.TryStart(layout.InitialSettings,layout,out var result);
                return result;
            }
            catch (InvalidDataException e) { return new Validation(0,e.Message); }
        }
    }

    internal sealed class FaceExamples
    {
#pragma warning disable CS0649
        [Serializable] sealed class Table
        {
            public int version, seed;
            public string meshVersion, masksVersion, controlPointsVersion, shapesHash, supportHash, sheetHash;
            public float gapM;
            public double maxDiameterM, maxDepthM, maxHardness;
            public Example[] cases;
        }
        [Serializable] sealed class Example
        {
            public string name, gesture;
            public int count;
            public int[] controls;
            public Site[] sites;
        }
        [Serializable] sealed class Site
        {
            public int id, control;
            public byte kind;
            public float x, y, reserve, offset, across;
            public bool flat, deep, hard, single;
            public string gesture;
        }
        // Only the surface data needed by Input. Shape values come from the
        // validated SkinCatalog, whose assembly depends on this one.
        [Serializable] sealed class Catalog { public Row[] shapes; }
        [Serializable] internal sealed class Row
        {
            public float radiusM, landingRadiusM;
            public double visibleM, heightM, exitM;
            public Vector3[] landing;
            public Grip[] grips;
        }
        [Serializable] internal sealed class Grip
        {
            public int part;
            public double u, widthM;
            public Vector3 center, axis;
        }
#pragma warning restore CS0649
        readonly Example example;
        readonly Shape[] shapes;
        readonly Row[] rows;
        readonly Dictionary<int,string> gestures = new();
        internal readonly List<(int Id,string Reason)> Rejected = new();
        internal readonly TextAsset Export;
        internal readonly FaceCloth Cloth;
        readonly TextAsset clothAsset;
        readonly string clothHash;
        readonly TextAsset casesAsset;
        readonly string casesHash;
        readonly (CharacterSession.Zone Zone,uint Update)[] zones;
        internal readonly string ShapesHash, CaseId;
        internal readonly int Seed;
        internal readonly ScrapeLimits Limits;
        internal readonly float Gap;
        internal string Gesture(int id) => gestures[id];
        internal Row Data(int kind) => rows[kind-1];
        internal Shape Original(int kind) => shapes[kind-1];

        static string Hash(TextAsset asset)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(asset.bytes)).Replace("-","").ToLowerInvariant();
        }

        internal bool AssetsMatch() => Export && Hash(Export)==ShapesHash && casesAsset && Hash(casesAsset)==casesHash &&
            (Cloth==null || clothAsset && Hash(clothAsset)==clothHash);

        // The support header cannot detect a changed binding under the same
        // version, or a texture reassigned in the profile after selection.
        internal bool MatchesSource(CharacterSession source)
        {
            if (source.Layout.Support.SupportHash!=Limits.SupportHash || source.Zones.Count!=zones.Length)
                return false;
            for (int i=0;i<zones.Length;i++)
            {
                var (original,update) = zones[i];
                var current = source.Zones[i];
                if (current.Id!=original.Id || current.Mask!=original.Mask || current.Mask.updateCount!=update ||
                    !current.ControlPoints.SequenceEqual(original.ControlPoints) ||
                    !current.PoreIds.SequenceEqual(original.PoreIds)) return false;
            }
            return true;
        }

        internal void Configure(ref SkinSettings settings)
        {
            if (example.sites==null) return;
            if (example.sites.Any(s=>s.deep)) settings.Depth = 1;
            if (example.sites.Any(s=>s.hard)) settings.Hardness = 1;
        }

        internal FaceExamples(string id, CharacterSession source, TextAsset export, IFaceShapeSource catalog, TextAsset sheet)
        {
            var asset = Resources.Load<TextAsset>("SkinCases");
            if (!asset) throw new InvalidDataException("missing SkinCases");
            casesAsset = asset;
            casesHash = Hash(asset);
            zones = source.Zones.Select(z=>(z,z.Mask.updateCount)).ToArray();
            var table = JsonUtility.FromJson<Table>(asset.text);
            example = Array.Find(table.cases,c=>c.name==id);
            if (example == null) throw new InvalidDataException("unknown case");
            ShapesHash = Hash(export);
            if (table.version != 1 || table.meshVersion != source.MeshVersion ||
                table.masksVersion != source.MasksVersion || table.controlPointsVersion != source.ControlPointsVersion ||
                table.supportHash != source.Layout.Support.SupportHash || table.shapesHash != ShapesHash)
                throw new InvalidDataException("stale SkinCases");
            shapes = catalog.ReadShapes(export,source.MeshVersion,source.Layout.RestMesh);
            if (shapes.Length!=10 || shapes.Where((shape,i)=>shape.Kind!=i+1).Any())
                throw new InvalidDataException("invalid skin catalog");
            if (example.sites?.Any(s=>s.gesture=="collect")==true)
            {
                clothAsset = sheet;
                clothHash = table.sheetHash;
                if (!sheet || Hash(sheet)!=clothHash)
                    throw new InvalidDataException("missing or stale sheet");
                Cloth = new FaceCloth(sheet);
            }
            Seed = table.seed;
            CaseId = id;
            Export = export;
            rows = JsonUtility.FromJson<Catalog>(export.text).shapes;
            Limits = new ScrapeLimits(table.supportHash,table.maxDiameterM,table.maxDepthM,table.maxHardness);
            Gap = table.gapM;
        }

        internal IEnumerable<(int Part,double Travel,Vector3 Left,Vector3 Right)> Grips(int kind)
        {
            foreach (var g in Data(kind).grips)
            {
                var offset = g.axis*(float)(.5*g.widthM);
                yield return (g.part,g.u,g.center-offset,g.center+offset);
            }
        }

        static Target Control(Dictionary<int,Target> controls,int id) =>
            controls.TryGetValue(id,out var target) ? target :
                throw new InvalidDataException($"missing Face02 control {id}");

        void Stress(ToolDriver driver, SurfacePackage support, Dictionary<int,Target> controls,
            Action<Target,int> add)
        {
            var rest = driver.Rest;
            // Expand around the controls in rings. Resolve all samples on the
            // real rest surface and freeze the roster BEFORE testing a route.
            var accepted = new List<Vector3>();
            var landings = new List<Vector3>();
            float radius = Data(1).landingRadiusM;
            float reach = radius+Data(1).radiusM+.00008f;
            var random = new System.Random(Seed);
            var query = new SupportQuery(rest,support);
            var camera = new GameObject("V1 sample").AddComponent<Camera>();
            camera.enabled = false;
            camera.nearClipPlane = driver.Camera.nearClipPlane;
            camera.farClipPlane = driver.Camera.farClipPlane;
            camera.pixelRect = driver.Camera.pixelRect;
            camera.aspect = driver.Camera.aspect;
            int attempt = 0;
            try
            {
                foreach (var (x,y) in Grid())
                {
                    if (accepted.Count == example.count) break;
                    foreach (int control in example.controls)
                    {
                        if (accepted.Count == example.count) break;
                        var center = Control(controls,control);
                        var axis = center.Normal;
                        var right = Vector3.Cross(axis,Vector3.up).normalized;
                        var pos = center.Position + (.00245f/Mathf.Sqrt(2))*
                            (right*(x-y)+Vector3.Cross(axis,right)*(x+y));
                        ++attempt;
                        string reason = null;
                        if (!LoopSupport.Project(rest,support.Geometry,pos,axis,out var hit)) reason = "projection";
                        else if (accepted.Exists(p=>Vector3.Distance(p,hit.Position)<.0021f)) reason = "spacing";
                        else reason = support.GateError(hit.Triangle) ??
                            support.CoverageError(hit.Triangle,new List<Vector2>{hit.UV});
                        var landing = hit.Position + Vector3.Cross(hit.Normal,Vector3.up).normalized*reach;
                        if (reason==null && (landings.Exists(p=>Vector3.Distance(p,hit.Position)<reach ||
                            Vector3.Distance(p,landing)<2*radius+.00008f) ||
                            accepted.Exists(p=>Vector3.Distance(p,landing)<reach))) reason = "landing reserve";
                        if (reason==null)
                        {
                            FaceGestures.Aim(camera,rest,hit,ToolCode.Loop);
                            var rim = new LoopSupport(rest,camera,driver.Input,support.Geometry,hit);
                            if (!rim.Seat(query,null,out reason)) reason ??= "rim";
                        }
                        if (reason != null) { Rejected.Add((-attempt,reason)); continue; }
                        accepted.Add(hit.Position);
                        landings.Add(landing);
                        add(hit,1000+accepted.Count);
                    }
                }
            }
            finally { UnityEngine.Object.Destroy(camera.gameObject); }
            if (accepted.Count!=example.count) throw new InvalidDataException("stress capacity "+accepted.Count);
            IEnumerable<(int,int)> Grid()
            {
                yield return (0,0);
                for (int i=1;i<=22;++i)
                {
                    var ring = new List<(int,int)>();
                    for (int j=-i;j<i;++j)
                    {
                        ring.Add((i,j)); ring.Add((-i,-j)); ring.Add((-j,i)); ring.Add((j,-i));
                    }
                    foreach (var point in ring.OrderBy(_=>random.Next())) yield return point;
                }
            }
        }

        internal Placement[] Generate(CharacterSession source, ToolDriver driver, CharacterProfile diagnostic)
        {
            var support = source.Layout.Support;
            var rest = driver.Rest;
            var controls = source.Zones.SelectMany(z=>z.ControlPoints).ToDictionary(p=>p.Id);
            var sites = new List<Placement>();
            string Zone(Target p)
            {
                int zone = support.Owner(p.Triangle);
                if (zone==0) throw new InvalidDataException(support.GateError(p.Triangle));
                return source.Zones[zone-1].Id;
            }
            void Plug(Target p, int id)
            {
                gestures.Add(id,example.gesture);
                sites.Add(new Placement(id,Zone(p),new Anchor(p.Triangle,p.Weights),id,
                    Data(1).radiusM,support.SupportHash,Original(1)));
            }

            if (example.name=="diagnostic")
            {
                if (!diagnostic) throw new InvalidDataException("missing diagnostic");
                var original = diagnostic.CreateSession(rest,new GestureRouter());
                if (original.MeshVersion!=source.MeshVersion || original.Layout.Count!=example.count)
                    throw new InvalidDataException("diagnostic bindings");
                for (int i=0;i<original.Layout.Count;i++) Plug(original.Layout[i],original.Layout[i].Id);
            }
            else if (example.name=="stress")
            {
                Stress(driver,support,controls,Plug);
            }
            else foreach (var spec in example.sites)
            {
                Target p;
                if (spec.control!=0)
                {
                    p = Control(controls,spec.control);
                    var right = Vector3.Cross(p.Normal,Vector3.up).normalized;
                    var shift = spec.offset*right+spec.across*Vector3.Cross(p.Normal,right);
                    if (shift!=Vector3.zero && !LoopSupport.Project(rest,support.Geometry,
                        p.Position+shift*.001f,p.Normal,out p)) throw new InvalidDataException("offset");
                }
                else
                {
                    var origin = new Vector3(spec.x,spec.y,-116)*.001f;
                    var ray = new Ray(rest.transform.TransformPoint(origin),rest.transform.forward);
                    if (!rest.Raycast(ray,out var hit,.3f)) throw new InvalidDataException("missing ray");
                    p = LoopSupport.Resolve(support.Geometry,hit);
                }
                var anchor = new Anchor(p.Triangle,p.Weights);
                float radius = spec.flat ? 0 : Mathf.Max(spec.reserve,Data(spec.kind).radiusM);
                int site = sites.Find(s=>s.Anchor.Equals(anchor))?.Site ?? sites.Count+1;
                if (spec.id==0)
                {
                    sites.Add(new Placement(spec.kind,Zone(p),anchor,site,radius,support.SupportHash));
                    continue;
                }
                var shape = Original(spec.kind);
                if (spec.single)
                    shape = Shape.Bundle(shape.LengthsM.ToArray(),Data(8).visibleM,shape.SeamSlackM,
                        new StrandGroup(1,.001,.25,.4,Enumerable.Range(0,shape.LengthsM.Count).ToArray()));
                gestures.Add(spec.id,spec.gesture);
                sites.Add(new Placement(spec.id,Zone(p),anchor,site,radius,support.SupportHash,shape));
            }
            return sites.ToArray();
        }
    }
}
