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
        readonly Dictionary<int,Route> accepted = new();
        public Snapshot Forward { get; private set; }
        public Snapshot Reverse { get; private set; }

        internal FaceRouteProbe(ToolDriver live, CharacterSession source, RouteValidator validator,
            FaceExamples face, SkinSettings settings, Placement[] sites)
        {
            this.live = live;
            rest = live.Rest;
            this.source = source;
            this.face = face;
            this.sites = sites;
            this.settings = settings;
            active = validator.Active;
            definitions = validator.Targets;
        }

        public bool Replay(Route route, out Snapshot result)
        {
            result = null;
            if (route==null || !live || live.Prepared?.Probe!=this || !live.Camera || !live.Input ||
                !rest || !rest.enabled || live.Rest!=rest || rest.sharedMesh!=source.Layout.RestMesh ||
                !accepted.TryGetValue(route.Id,out var original) || original!=route) return false;
            using var trial = new Trial(this);
            trial.Reset();
            if (trial.Play(Array.Find(active,s=>s.Id==route.Id),route)!=null) return false;
            result = trial.Driver.Current;
            return true;
        }

        internal void Bind(ToolDriver driver)
        {
            if (Array.Exists(active,p=>p.Kind is 7 or 8 or 10))
                driver.Tweezers.UseGrips(face.Grips,k=>face.Data(k).landingRadiusM);
            if (face.Cloth!=null) driver.TissueCarrier = BindCloth;

            bool BindCloth(PartKey key,Vector2 point,out Mount mount)
            {
                mount = default;
                if (!driver.Current.Landings.Any(l=>l.Key.Equals(key))) return false;
                var part = driver.Current.Parts.First(p=>p.Key.Equals(key));
                return face.Cloth.TryBind(key,point,face.Data(part.Kind).landingRadiusM,out mount);
            }
        }

        // Tweezers already own and register their reserved seat. Free flights
        // from the loop or the finger pair use the same path on both drivers.
        internal void LandReleased(ToolDriver driver,Snapshot current)
        {
            if (driver.Input.Router.SelectedTool is not (ToolKind.Loop or ToolKind.Fingers)) return;
            foreach (var part in current.Parts)
            {
                if (part.Owner!=Owner.InFlight ||
                    driver.Character.Loop.ScheduledLandings.Any(l=>l.Key.Equals(part.Key))) continue;
                var site = Array.Find(active,s=>s.Id==part.Key.Id);
                var target = source.Layout.Support.Geometry.Resolve(site.Binding);
                FaceLanding.TryLand(rest,driver,driver.Support,face,sites,site,target,part.Key,current.At+14d/60);
            }
        }

        internal Validation Validate()
        {
            using var trial = new Trial(this);
            var proofs = new Route[active.Length];
            int i = 0;
            for (int j=0;j<sites.Length;++j)
            {
                var site = sites[j];
                if (!site.Active) continue;
                var target = source.Layout.Support.Geometry.Resolve(site.Binding);
                var routes = FaceGestures.Build(trial.Camera,rest,site,target,face);
                sites[j] = new Placement(site.Id,site.Zone,site.Anchor,site.Site,site.RadiusM,
                    site.SupportHash,site.Shape,routes);
                string failure = "no route";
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
                    proofs[i++] = proof;
                    accepted.Add(site.Id,proof);
                    break;
                }
                if (failure!=null) return new Validation(site.Id,failure);
            }
            foreach (bool reverse in new[]{false,true})
            {
                trial.Reset();
                for (int k=0;k<active.Length;k++)
                {
                    int n = reverse ? active.Length-1-k : k;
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
            internal ToolPose? LastValid { get; private set; }

            internal Trial(FaceRouteProbe probe)
            {
                this.probe = probe;
                support = new SupportQuery(probe.rest,probe.source.Layout.Support);
                root = new GameObject("Face02 route") { hideFlags = HideFlags.HideAndDontSave };
                root.SetActive(false);
                Camera = root.AddComponent<Camera>();
                Camera.enabled = false;
                Camera.nearClipPlane = .001f;
                Camera.farClipPlane = .4f;
                Camera.pixelRect = probe.live.Camera.pixelRect;
                Camera.aspect = probe.live.Camera.aspect;
                input = root.AddComponent<GestureInput>();
                input.ReplayOverlay = probe.live.Input;
                Driver = root.AddComponent<ToolDriver>();
                root.SetActive(true);
            }

            internal void Reset()
            {
                Driver.Unbind();
                input.Router.Reset();
                var session = probe.source.WithPlacements(probe.active,probe.definitions,
                    isolated:input.Router,seed:probe.face.Seed);
                session.AppliedSettings = probe.settings;
                session.Loop.SoundEnabled = session.Loop.HapticsEnabled = false;
                Driver.Bind(input,session,probe.rest,Camera,session.Layout.Support,support);
                Driver.SetCorrection(Vector2.zero,1);
                input.Router.SetMode(GestureMode.Tool);
                Driver.Posed += Record;
                Driver.BindGeometry(probe);
            }

            void Record(ToolPose pose)
            {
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
                    FaceGestures.Aim(Camera,probe.rest,target,step.Tool);
                    if (!Driver.View.Equals(step.Frame)) return "changed view";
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
                        Driver.AdvanceTo(start+at);
                    }
                    Driver.AdvanceTo(start+step.Seconds+.35);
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
                Driver.Unbind();
                root.SetActive(false);
                Object.Destroy(root);
            }
        }
    }
}
