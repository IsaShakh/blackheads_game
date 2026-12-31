using System;
using System.Collections.Generic;
using System.Linq;
using Blackheads.Session;
using UnityEngine;
using Object = UnityEngine.Object;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // One instance per prepared roster. No cache across settings, versions, neighbours
    // or runs. A proof is usable only with the immutable route objects that earned it.
    public sealed class FaceRouteProbe
    {
        readonly ToolDriver live;
        readonly CharacterSession source;
        readonly MeshCollider rest;
        readonly FaceExamples face;
        readonly Placement[] active, sites;
        readonly SessionTarget[] definitions;
        readonly SkinSettings settings;
        internal readonly (bool Fixed,Vector2 Offset,float Gain) Correction;
        readonly Dictionary<int,Route> accepted = new();
        internal readonly IFaceSessionScene Scene;
        public Snapshot Forward { get; private set; }
        public Snapshot Reverse { get; private set; }

        internal FaceRouteProbe(ToolDriver live, CharacterSession source, RouteValidator validator,
            FaceExamples face, SkinSettings settings, Placement[] sites)
        {
            this.live = live;
            Scene = live.FaceScene;
            Correction = live.Correction;
            rest = live.Rest;
            this.source = source;
            this.face = face;
            this.sites = sites;
            this.settings = settings;
            active = validator.Active;
            definitions = validator.Targets;
        }

        // FaceOrbit changes the pose and FOV of a centred perspective camera.
        // It cannot turn a different projection into the view used below.
        internal static bool SupportsView(Camera camera)
        {
            if (!camera || camera.orthographic || camera.usePhysicalProperties) return false;
            var p = camera.projectionMatrix;
            var expected = Matrix4x4.Perspective(camera.fieldOfView,camera.aspect,camera.nearClipPlane,camera.farClipPlane);
            for (int i=0;i<16;++i)
                if (!Mathf.Approximately(p[i],expected[i])) return false;
            return true;
        }

        public bool Replay(Route route, out Snapshot result)
        {
            result = null;
            if (route==null || !live || live.Prepared?.Probe!=this || !SupportsView(live.Camera) || !live.Input ||
                !rest || !rest.enabled || live.Rest!=rest || rest.sharedMesh!=source.Layout.RestMesh ||
                Scene != live.FaceScene || (Scene == null ? live.HasSceneGeometry : live.SceneChanged) ||
                !live.Correction.Equals(Correction) || !face.AssetsMatch() ||
                !accepted.TryGetValue(route.Id,out var original) || original!=route) return false;
            try
            {
                // Unity can reimport UVs or vertices in place. Recheck the
                // package and mesh fingerprint before using stored anchors.
                var profile = live.Prepared.Profile;
                if (!profile || !face.MatchesSource(profile.OpenSupported(rest,new GestureRouter()))) return false;
                using var trial = new Trial(this);
                if (!trial.CreateGeometry().Valid) return false;
                trial.Reset();
                if (trial.Play(Array.Find(active,s=>s.Id==route.Id),route)!=null) return false;
                result = trial.Driver.Current;
                return true;
            }
            catch (System.IO.InvalidDataException) { return false; }
        }

        internal void Bind(ToolDriver driver)
        {
            if (Array.Exists(active,p=>p.Kind is 7 or 8 or 10))
                driver.Tweezers.UseGrips(face.Grips,k=>face.Data(k).landingRadiusM);
            if (face.Cloth!=null) driver.TissueCarrier = BindCloth;
            // Both the trial and the standalone driver need the same proposals.
            // LoopView supplies the scene's carriers itself.
            driver.BladeCarrier = key=>FaceLanding.Tray(driver.Character.Loop,face,key);
            driver.Vacuum.Carrier = key=>FaceLanding.Tank(driver.Character.Loop,face,active,key);

            bool BindCloth(PartKey key,Vector2 point,out Mount mount)
            {
                mount = default;
                if (!driver.Character.Loop.TryRead(key,out var part) || part.Owner!=Owner.Landed || part.Kind!=1)
                    return false;
                foreach (var landing in driver.Current.Landings)
                {
                    if (!landing.Key.Equals(key)) continue;
                    var site = Array.Find(active,s=>s.Id==key.Id);
                    return face.Cloth.TryBind(landing,point,FaceLanding.Radius(face,site),
                        driver.Rest.transform,driver.Camera,out mount);
                }
                return false;
            }
        }

        // Tweezers already own and register their reserved seat. Free flights
        // from the loop or the finger pair use the same path on both drivers.
        internal void LandReleased(ToolDriver driver,Transition change)
        {
            if (change.After!=Owner.InFlight || change.Before!=Owner.Target ||
                change.Event is not (EventKind.Detached or EventKind.PartReleased)) return;
            var site = Array.Find(active,s=>s.Id==change.Key.Id);
            var target = source.Layout.Support.Geometry.Resolve(site.Binding);
            FaceLanding.TryLand(driver.Rest,driver,driver.Support,face,sites,site,target,change.Key,change.At+14d/60);
        }

        internal Validation Validate()
        {
            using var trial = new Trial(this);
            var geometry = trial.CreateGeometry();
            if (!geometry.Valid) return geometry;
            var proofs = new Route[active.Length];
            var alternatives = new List<Route>[active.Length];
            int i = 0;
            for (int j=0;j<sites.Length;++j)
            {
                var site = sites[j];
                if (!site.Active) continue;
                var target = source.Layout.Support.Geometry.Resolve(site.Binding);
                Route[] routes;
                try { routes = FaceGestures.Build(trial.Camera,live,site,target,face,trial.Geometry); }
                catch (System.IO.InvalidDataException e) { return new Validation(site.Id,e.Message); }
                sites[j] = new Placement(site.Id,site.Zone,site.Anchor,site.Site,site.RadiusM,
                    site.SupportHash,site.Shape,routes);
                string failure = "no route";
                var choices = new List<Route>();
                foreach (var route in routes)
                {
                    trial.Reset();
                    failure = trial.Play(site,route);
                    if (failure!=null) continue;
                    var proof = new Route(site.Id,route.Side,trial.LastValid,route.Steps.ToArray());
                    // Both groups must be removable first. A successful alpha exit alone
                    // does not prove that the remaining tip still has a grip and a seat.
                    if (site.Shape.Groups?.Count==2)
                    {
                        trial.Reset();
                        var reversed = new Route(site.Id,route.Steps.Reverse().ToArray());
                        failure = trial.Play(site,reversed);
                        if (failure!=null) continue;
                    }
                    choices.Add(proof);
                }
                if (choices.Count==0) return new Validation(site.Id,failure);
                alternatives[i++] = choices;
            }

            // A legal isolated alternative may leave the next ID without a seat.
            // Try complete combinations in generator order, bounded as in K7.
            var indices = new int[active.Length];
            for (int attempt=0;attempt<4096;attempt++)
            {
                for (int n=0;n<active.Length;n++) proofs[n] = alternatives[n][indices[n]];
                var check = Shared(trial,proofs);
                if (check.Valid)
                {
                    foreach (var route in proofs) accepted.Add(route.Id,route);
                    return check;
                }
                int change = indices.Length-1;
                while (change>=0 && ++indices[change]==alternatives[change].Count)
                    indices[change--] = 0;
                if (change<0) return check;
            }
            return new Validation(0,"unproved layout alternatives");
        }

        Validation Shared(Trial trial,Route[] proofs)
        {
            foreach (bool reverse in new[]{false,true})
            {
                int Index(int k) => reverse ? active.Length-1-k : k;
                // Repeat both possible remainders after each prefix, including
                // occupied seats. The empty prefix was verified in isolation.
                for (int k=1;k<active.Length;k++)
                {
                    int n = Index(k);
                    if (active[n].Shape.Groups?.Count!=2) continue;
                    var backwards = new Route(active[n].Id,proofs[n].Steps.Reverse().ToArray());
                    for (int prefix=1;prefix<=k;prefix++)
                    foreach (var order in new[]{backwards,proofs[n]})
                    {
                        if (prefix==k && order==proofs[n]) continue; // Covered by the shared pass.
                        trial.Reset();
                        for (int j=0;j<prefix;j++)
                        {
                            int m = Index(j);
                            var error = trial.Play(active[m],proofs[m]);
                            if (error!=null) return new Validation(active[m].Id,error);
                        }
                        var failure = trial.Play(active[n],order);
                        if (failure!=null) return new Validation(active[n].Id,"group order: "+failure);
                    }
                }
                trial.Reset();
                for (int k=0;k<active.Length;k++)
                {
                    int n = Index(k);
                    var error = trial.Play(active[n],proofs[n]);
                    if (error!=null) return new Validation(active[n].Id,(reverse ? "reverse: " : "shared: ")+error);
                }
                var end = trial.Driver.Current;
                if (end.RemainingCount!=0 || end.Score!=active.Length) return new Validation(0,"incomplete layout");
                if (reverse) Reverse = end;
                else Forward = end;
            }
            return new Validation(proofs);
        }

        sealed class Trial : IDisposable
        {
            readonly FaceRouteProbe probe;
            readonly GameObject root;
            readonly GestureInput input;
            readonly SupportQuery support;
            internal readonly ToolDriver Driver;
            internal readonly Camera Camera;
            internal IFaceTrial Geometry { get; private set; }
            bool restored;
            internal ToolPose? LastValid { get; private set; }

            internal Trial(FaceRouteProbe probe)
            {
                this.probe = probe;
                support = new SupportQuery(probe.rest,probe.source.Layout.Support);
                root = new GameObject("Face02 route") { hideFlags = HideFlags.HideAndDontSave };
                root.SetActive(false);
                Camera = root.AddComponent<Camera>();
                Camera.enabled = false;
                Camera.nearClipPlane = probe.live.Camera.nearClipPlane;
                Camera.farClipPlane = probe.live.Camera.farClipPlane;
                Camera.pixelRect = probe.live.Camera.pixelRect;
                Camera.aspect = probe.live.Camera.aspect;
                input = root.AddComponent<GestureInput>();
                input.ReplayOverlay = probe.live.Input;
                Driver = root.AddComponent<ToolDriver>();
                root.SetActive(true);
            }

            internal Validation CreateGeometry()
            {
                if (probe.Scene != null)
                {
                    if (!probe.Scene.TryCreateGeometry(probe.rest,probe.face.Export,probe.sites,probe.settings,
                        Camera,out var trial,out int id,out string reason)) return new Validation(id,reason);
                    Geometry = trial;
                }
                return new Validation(Array.Empty<Route>());
            }

            void Disconnect()
            {
                if (Driver.Character != null)
                {
                    Driver.Posed -= Record;
                    Driver.Character.Loop.GroupCommitted -= Committed;
                    Driver.BeforeQuery = null;
                }
                Driver.Unbind();
            }

            internal void Reset()
            {
                Disconnect();
                input.Router.Reset();
                var session = probe.source.WithPlacements(probe.active,probe.definitions,
                    isolated:input.Router,seed:probe.face.Seed);
                session.AppliedSettings = probe.settings;
                session.Loop.SoundEnabled = session.Loop.HapticsEnabled = false;
                Driver.Bind(input,session,probe.rest,Camera,session.Layout.Support,support);
                if (probe.Correction.Fixed) Driver.SetCorrection(probe.Correction.Offset,probe.Correction.Gain);
                input.Router.SetMode(GestureMode.Tool);
                Driver.Posed += Record;
                if (Geometry == null) Driver.BindGeometry(probe);
                else
                {
                    probe.Bind(Driver);
                    restored = Geometry.Reset(Driver);
                    Driver.BeforeQuery = Restore;
                    session.Loop.GroupCommitted += Committed;
                }
            }

            void Restore(double at)
            {
                if (restored) restored = Geometry.Restore(at);
            }

            void Committed(Snapshot snapshot)
            {
                Restore(snapshot.At);
                if (!restored) return;
                // T6 already reserved its own seat in its earlier GroupCommitted
                // callback. Ordinary flights use the same search as CarrierSlots.
                var loop = Driver.Character.Loop;
                foreach (var part in snapshot.Parts)
                {
                    if (part.Owner != Owner.InFlight || loop.ScheduledLandings.Any(s=>s.Key.Equals(part.Key))) continue;
                    if (!Geometry.TryFindLanding(part.Key,snapshot.At+14d/60,out var seat) ||
                        !Driver.Register(seat)) continue;
                    Restore(snapshot.At);
                }
            }

            void Record(ToolPose pose)
            {
                Geometry?.Observe(pose);
                if (pose.Valid) LastValid = pose;
            }

            internal string Play(Placement site, Route route)
            {
                var before = Driver.Current;
                var target = probe.source.Layout.Support.Geometry.Resolve(site.Binding);
                if (!Driver.Character.SelectZone(site.Zone)) return "zone";
                LastValid = null;
                foreach (var step in route.Steps)
                {
                    if (Geometry == null) FaceGestures.Aim(Camera,probe.rest,target,step.Tool);
                    else if (!restored || !FaceGestures.AimScene(Geometry,probe.live,site,target,step.Tool))
                        return restored ? "camera occlusion" : "F3 restore";
                    input.Router.SelectTool((ToolKind)((int)step.Tool-1));
                    double start = Driver.Now;
                    for (int i=0;i<step.Samples.Count;)
                    {
                        var at = step.Samples[i].At;
                        do
                        {
                            var s = step.Samples[i++];
                            if (!Driver.InViewport(s.Px) || input.BlockingUi(s.Px)) return "input outside view";
                            input.Router.Handle(s.Id,s.Phase,s.Px,start+s.At,s.Ui);
                        } while (i<step.Samples.Count && step.Samples[i].At==at);
                        if (at==step.Samples[0].At && !Driver.View.Equals(step.Frame)) return "changed view";
                        Driver.AdvanceTo(start+at);
                        if (Geometry != null && !restored) return "F3 restore";
                    }
                    Driver.AdvanceTo(start+step.Seconds+.35);
                    Restore(start+step.Seconds+.35);
                    if (Geometry != null && !restored) return "F3 restore";
                    var current = Driver.Current;
                    var part = current.Parts.First(p=>p.Key.Id==site.Id && p.Key.Part==step.Part);
                    if (step.Tool==ToolCode.VidalNeedle)
                    {
                        if (!part.AccessB || !part.Linked) return "needle: "+(Driver.LastRejection ?? "no B");
                        continue;
                    }
                    if (part.Linked || part.Owner==Owner.Jaws)
                        return $"{step.Tool}/{step.Part}: {Driver.LastRejection ?? "linked"} path={part.Path:F3}";
                    if (step.Tool==ToolCode.Tissue && part.Owner!=Owner.Tissue) return "no tissue mount";
                    if (part.Owner==Owner.InFlight) return "no landing";
                }
                var after = Driver.Current;
                if (LastValid==null || after.Score!=before.Score+1 || after.RemainingCount!=before.RemainingCount-1)
                    return "last link";
                for (int i=0;i<after.Parts.Count;i++)
                {
                    var p = after.Parts[i];
                    if (p.Key.Id!=site.Id)
                    {
                        if (!p.Equals(before.Parts[i])) return "changed neighbour "+p.Key.Id;
                    }
                    else if (p.Linked || p.Owner is Owner.Jaws or Owner.InFlight or Owner.Target ||
                        p.Owner==Owner.Landed && !after.Landings.Any(l=>l.Key.Equals(p.Key)) ||
                        p.Owner!=Owner.Landed && !after.Mounts.Any(m=>m.Key.Equals(p.Key))) return "unsettled";
                }
                return null;
            }

            public void Dispose()
            {
                try { Disconnect(); }
                finally
                {
                    Geometry?.Dispose();
                    root.SetActive(false);
                    Object.Destroy(root);
                }
            }
        }
    }
}
