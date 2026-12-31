using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    public readonly struct Validation
    {
        public readonly bool Valid;
        public readonly string Reason;
        public readonly int Id;
        public readonly Route[] Proofs;

        internal Validation(int id, string reason) =>
            (Valid, Id, Reason, Proofs) = (false, id, reason, Array.Empty<Route>());

        internal Validation(Route[] proofs) =>
            (Valid, Id, Reason, Proofs) = (true, 0, null, proofs);
    }

    // Replay one grip against the supplied snapshot. The probe checks clearance, visibility of the
    // working edge/side and carrier capacity. Only the isolated timeline can prove a transition.
    public interface IPathProbe
    {
        bool Replay(in RouteStep step, in PartState part, Snapshot state, out Drive drive, out Mount? mount);
    }

    public sealed class RouteValidator
    {
        readonly CharacterSession source;
        readonly SurfacePackage package;
        readonly SupportQuery query;
        readonly ScrapeLimits limits;
        readonly float gapM;
        internal Placement[] Active { get; private set; }
        internal SessionTarget[] Targets { get; private set; }

        public RouteValidator(MeshCollider rest, CharacterSession source, ScrapeLimits limits, float gapM)
        {
            this.source = source;
            package = source.Layout.Support;
            query = new SupportQuery(rest, package);
            this.limits = limits;
            this.gapM = gapM;
        }

        internal Validation CheckSites(Placement[] candidates)
        {
            if (candidates == null || !float.IsFinite(gapM) || gapM < 0)
                return new Validation(0, "layout");

            var active = new List<Placement>();
            var ids = new HashSet<int>();
            var sites = new List<(Placement Site, Vector3 Position)>();
            foreach (var site in candidates)
            {
                if (site == null) return new Validation(0, "missing placement");
                string error = CheckSite(site, sites);
                if (error != null) return new Validation(site.Id, error);
                if (!site.Active) continue;
                if (!ids.Add(site.Id)) return new Validation(site.Id, "duplicate ID");
                active.Add(site);
            }
            // An authored target list is a contract. A controls-only profile permits generated layouts.
            for (int i = 0; i < source.Layout.Count; i++)
            {
                var bound = source.Layout[i];
                var match = active.Find(p => p.Id == bound.Id);
                if (match == null || match.Anchor.Triangle != bound.Triangle ||
                    !match.Anchor.Weights.Equals(bound.Weights))
                    return new Validation(bound.Id, "missing or changed binding");
            }
            if (source.Layout.Count != 0 && source.Layout.Count != active.Count)
                return new Validation(active.Find(p => !source.TryGetPoreZone(p.Id, out _)).Id, "extra ID");

            Active = active.ToArray();
            Targets = Array.ConvertAll(Active, site => site.Definition(limits));
            return new Validation(Array.Empty<Route>());
        }

        public Validation Validate(Placement[] candidates, IPathProbe probe)
        {
            var sites = CheckSites(candidates);
            if (!sites.Valid) return sites;
            var proofs = new Route[Active.Length];
            if (Active.Length == 0) return new Validation(proofs);
            if (probe == null) return new Validation(Active[0].Id, "missing probe");

            // Try alternatives in declared order. Only replay a successful prefix again on
            // backtracking, so an ordinary layout needs just one shared pass.
            var next = new int[Active.Length];
            var pass = NewPass(probe);
            int iSite = 0, failed = -1;
            string reason = "no route";
            int retries = 0;
            while (iSite < Active.Length)
            {
                var site = Active[iSite];
                if (next[iSite] >= site.Routes.Count)
                {
                    if (failed < iSite) { failed = iSite; reason = "no route"; }
                    next[iSite] = 0;
                    if (--iSite < 0) return new Validation(Active[failed].Id, reason);
                    pass = null;
                    continue;
                }

                var route = site.Routes[next[iSite]++];
                if (route == null || route.Id != site.Id || route.Steps.Count == 0) continue;
                string error = NewPass(probe).Play(site, route);
                if (error == null && Targets[iSite].PartCount > 1)
                    error = CheckRemainders(site, route, probe, proofs, iSite);
                if (error == null)
                {
                    if (pass == null)
                    {
                        if (++retries > 4096) return new Validation(site.Id, "unproved layout alternatives");
                        pass = ReplayPrefix(probe, proofs, iSite);
                        if (pass == null) return new Validation(site.Id, "inconsistent replay");
                    }
                    error = pass.Play(site, route);
                    if (error == null)
                    {
                        proofs[iSite++] = route;
                        continue;
                    }
                    pass = null;
                    error = "shared: " + error;
                }
                if (iSite >= failed) { failed = iSite; reason = error; }
            }
            return pass.Snapshot.RemainingCount == 0 && pass.Snapshot.Score == Active.Length
                ? new Validation(proofs) : new Validation(0, "incomplete layout");
        }

        Pass NewPass(IPathProbe probe) => new Pass(Targets, query, package, probe, Active);

        Pass ReplayPrefix(IPathProbe probe, Route[] proofs, int count)
        {
            var pass = NewPass(probe);
            for (int i = 0; i < count; i++)
                if (pass.Play(Active[i], proofs[i]) != null) return null;
            return pass;
        }

        string CheckSite(Placement site, List<(Placement Site, Vector3 Position)> sites)
        {
            if (site.SupportHash != package.SupportHash) return "stale support";
            if (site.Site < 0 || !float.IsFinite(site.RadiusM) || site.RadiusM < 0 ||
                (site.RadiusM == 0 && site.Kind != 12)) return "site radius";
            if (site.Active)
            {
                if (site.Id <= 0 || site.Kind is < 1 or > 10) return "active ID or kind";
                if (site.Kind == 4 && !site.Shape.CanRelease) return "canRelease";
            }
            else if (site.Kind is not (4 or 9 or 10 or 11 or 12)) return "background kind";

            int face = site.Anchor.Triangle;
            if (face < 0 || face >= package.Geometry.FaceCount ||
                !NoseLayout.Surface.ValidWeights(site.Anchor.Weights)) return "anchor";
            int owner = package.Owner(face);
            if (owner == 0 || source.Zones[owner-1].Id != site.Zone) return "zone owner";
            var target = package.Geometry.Resolve(site.Binding);
            string error = package.CoverageError(face, new List<Vector2> { target.UV });
            if (error != null) return error;
            foreach (var other in sites)
            {
                if (other.Site.Site == site.Site)
                {
                    byte content = other.Site.Kind == 11 ? site.Kind : other.Site.Kind;
                    if ((other.Site.Kind != 11 && site.Kind != 11) || content is not (1 or 8 or 9) ||
                        !site.Anchor.Equals(other.Site.Anchor)) return "duplicate site or wall";
                    continue;
                }
                if (!Fits(target.Position, site.RadiusM, other.Position, other.Site.RadiusM, gapM)) return "clearance";
            }
            sites.Add((site, target.Position));
            return null;
        }

        // Same conservative rest-surface bound for the pre-start forecast and the proof.
        internal static bool Fits(Vector3 a, float radiusA, Vector3 b, float radiusB, float gapM)
        {
            if (radiusA == 0 || radiusB == 0) return true;
            float min = radiusA + radiusB + gapM;
            return (a - b).sqrMagnitude >= min * min;
        }

        // Try removing each still-linked group first. A successful prefix must have a way out
        // even when the owner's next tool, the occupied seats and the surviving tips change.
        string CheckRemainders(Placement site, Route route, IPathProbe probe, Route[] proofs, int index)
        {
            int count = site.Shape.Groups.Count;
            var moves = new List<RouteStep>[count];
            var pickups = new RouteStep?[count];
            for (int i = 0; i < count; i++) moves[i] = new List<RouteStep>();
            foreach (var step in route.Steps)
            {
                if (step.Tool == ToolCode.Tissue) pickups[step.Part] = step;
                else moves[step.Part].Add(step);
            }

            var prefix = new List<RouteStep>();
            // A detached group may still be on the skin. That remainder must be solvable even
            // if the proposed pickup fails. A successful pickup can itself unlock the next grip.
            var released = new bool[count];
            var collected = new bool[count];
            for (int prior = 0; prior <= index; prior++)
            {
                int budget = 4096;
                string failure = Visit(count, prior, ref budget);
                if (failure != null) return failure;
            }
            return null;

            string Visit(int remaining, int prior, ref int budget)
            {
                if (remaining == 0) return null;
                bool progressed = false;
                for (int i = 0; i < count; i++)
                {
                    bool pickup = released[i];
                    if (pickup && (collected[i] || !pickups[i].HasValue)) continue;
                    if (--budget < 0) return "unproved group orders";
                    int offset = prefix.Count;
                    if (pickup) prefix.Add(pickups[i].Value);
                    else prefix.AddRange(moves[i]);
                    var trial = ReplayPrefix(probe, proofs, prior);
                    if (trial == null) return "inconsistent replay";
                    if (trial.PlaySteps(site, prefix) == null && !trial.Part(site.Id, i).Linked)
                    {
                        progressed = true;
                        var visited = pickup ? collected : released;
                        visited[i] = true;
                        string reason = Visit(pickup ? remaining : remaining - 1, prior, ref budget);
                        if (reason != null) return reason;
                        visited[i] = false;
                    }
                    prefix.RemoveRange(offset, prefix.Count - offset);
                }
                return progressed ? null : "unreachable group remainder";
            }
        }

        sealed class Pass
        {
            readonly LoopSession loop;
            readonly Placement[] sites;
            readonly SurfacePackage package;
            readonly SupportQuery query;
            readonly IPathProbe probe;
            double time;
            public Snapshot Snapshot => loop.Current;

            public Pass(SessionTarget[] targets, SupportQuery query, SurfacePackage package, IPathProbe probe, Placement[] sites)
            {
                this.sites = sites;
                loop = LoopSession.CreateTools(targets, null);
                loop.SoundEnabled = loop.HapticsEnabled = false;
                this.query = query;
                this.package = package;
                this.probe = probe;
            }

            public PartState Part(int id, int part)
            {
                foreach (var body in Snapshot.Parts)
                    if (body.Key.Id == id && body.Key.Part == part) return body;
                return default;
            }

            public string Play(Placement site, Route route)
            {
                int score = loop.Score;
                string error = PlaySteps(site, route.Steps);
                if (error != null) return error;
                foreach (var part in Snapshot.Parts)
                    if (part.Key.Id == site.Id && part.Linked) return "remaining link";
                return loop.Score == score + 1 ? null : "score";
            }

            public string PlaySteps(Placement site, IReadOnlyList<RouteStep> steps)
            {
                foreach (var step in steps)
                {
                    var before = Part(site.Id, step.Part);
                    if (before.Key.Id == 0) return "unknown part";
                    string error = Apply(site, step, before);
                    if (error != null) return error;
                }
                return null;
            }

            string Apply(Placement site, in RouteStep step, in PartState before)
            {
                if (!(step.Seconds >= 1e-9 && time + step.Seconds < 9e9)) return "duration";
                if (!step.View || step.View.worldToCameraMatrix != step.ViewMatrix ||
                    step.View.projectionMatrix != step.Projection) return "view";
                var tool = step.Tool;
                var role = SkinRules.Get(tool, site.Kind);
                if (role is Role.None or Role.Surface) return "incompatible tool";
                var origin = site.Anchor;
                if (role == Role.Collect)
                {
                    if (before.Owner != Owner.Landed) return "not landed";
                    foreach (var seat in Snapshot.Landings)
                        if (seat.Key.Equals(before.Key)) origin = new Anchor(seat.Triangle, Unity(seat.Weights));
                }
                else if (!before.Linked) return "already released";
                if (!step.Contact.Origin.Equals(origin)) return "wrong anchor";
                var support = query.Check(step.Contact, step.View);
                if (!support.Valid) return $"{support.Reason} at triangle {support.Triangle}";
                if (tool is ToolCode.Fingers or ToolCode.Tweezers && !Opposed(step.Contact)) return "two supports";

                if (!Covers(step.Contact, Resolve(origin))) return "contact misses anchor";

                if (!probe.Replay(step, before, Snapshot, out var drive, out var mount) ||
                    !drive.Valid || !drive.Key.Equals(before.Key) || drive.Tool != tool) return "contact";
                var action = role == Role.Access ? ActionKind.Confirm :
                    role == Role.Collect ? ActionKind.Pickup :
                    tool == ToolCode.Spatula && site.Kind == 1 ? ActionKind.Cross : ActionKind.Load;
                if (drive.Action != action) return "wrong action";

                // Each step is a whole grip, followed by an ordinary release. Leave a fresh timestamp
                // for the next gesture instead of carrying pressure across tools.
                double end = time + step.Seconds;
                loop.Timeline.Push(action == ActionKind.Load ? time : end, drive, mount);
                if (action == ActionKind.Load)
                    loop.Timeline.Push(end, new Drive(before.Key, tool, action:ActionKind.Release));
                loop.Timeline.Flush(end);
                time = end + .000001;
                var after = Part(site.Id, step.Part);
                if (after.Owner == Owner.InFlight) return Land(step, after);
                if (after.Owner != before.Owner || after.AccessB != before.AccessB ||
                    after.Path > before.Path || after.Neck > before.Neck ||
                    after.ShoulderPassed && !before.ShoulderPassed) return null;
                return "no progress";
            }

            // The projected swept contact must bracket the anchor on the local tangent plane.
            // A separating line through the anchor, if present, can be rotated to a hull vertex.
            static bool Covers(in Footprint area, in NoseLayout.Target target, bool swept = true)
            {
                var offsets = new List<Vector3>();
                foreach (var contour in area.ContoursM)
                    foreach (var p in contour) offsets.Add(p - target.Position);
                if (swept && area.PreviousM != null)
                    foreach (var contour in area.PreviousM)
                        foreach (var p in contour) offsets.Add(p - target.Position);
                foreach (var offset in offsets)
                {
                    var axis = Vector3.Cross(target.Normal, offset);
                    if (axis.sqrMagnitude < 1e-16f) return true;
                    bool opposite = false;
                    foreach (var p in offsets)
                        if (Vector3.Dot(axis, p) < 0 ||
                            Vector3.Dot(axis, p) == 0 && Vector3.Dot(offset, p) <= 0)
                        {
                            opposite = true;
                            break;
                        }
                    if (!opposite) return false;
                }
                return true;
            }

            bool Opposed(Footprint area)
            {
                if (area.ContoursM.Length != 2) return false;
                var center = Resolve(area.Origin).Position;
                Vector3 Offset(Vector3[] points)
                {
                    var sum = Vector3.zero;
                    foreach (var p in points) sum += p - center;
                    return sum / points.Length;
                }
                return Vector3.Dot(Offset(area.ContoursM[0]), Offset(area.ContoursM[1])) < 0;
            }

            NoseLayout.Target Resolve(Anchor a) => package.Geometry.Resolve(
                new NoseLayout.Binding { triangle = a.Triangle, weights = a.Weights });
            static V3 Numeric(Vector3 v) => new(v.x, v.y, v.z);
            static Vector3 Unity(V3 v) => new(v.X, v.Y, v.Z);

            string Land(in RouteStep step, in PartState body)
            {
                if (!(step.Landing is Footprint seat)) return "missing seat";
                var support = query.Check(seat, step.View);
                if (!support.Valid) return "landing: " + support.Reason;
                var target = Resolve(seat.Origin);
                if (!Covers(seat, target, swept: false)) return "seat misses anchor";
                float radius = 0;
                foreach (var contour in seat.ContoursM)
                    foreach (var p in contour) radius = Mathf.Max(radius, Vector3.Distance(p, target.Position));
                foreach (var occupied in Snapshot.Landings)
                {
                    float r = 0;
                    foreach (var p in occupied.FootprintM)
                        r = Mathf.Max(r, V3.Distance(p, occupied.PointM));
                    if (Vector3.Distance(Unity(occupied.PointM), target.Position) <= r + radius)
                        return "occupied seat";
                }
                foreach (var neighbor in sites)
                {
                    if (neighbor.Id == body.Key.Id ||
                        Vector3.Distance(Resolve(neighbor.Anchor).Position, target.Position) >=
                        neighbor.RadiusM + radius) continue;
                    foreach (var part in Snapshot.Parts)
                        if (part.Key.Id == neighbor.Id && part.Linked) return "seat overlaps target";
                }
                var axis = Mathf.Abs(target.Normal.x) > .9f ? Vector3.up : Vector3.right;
                var tangent = Vector3.Cross(target.Normal, axis).normalized;
                var points = new List<V3>();
                foreach (var contour in seat.ContoursM)
                    foreach (var p in contour) points.Add(Numeric(p));
                var data = new LandingData(body.Key, time, target.Triangle, Numeric(target.Weights),
                    Numeric(target.Position), Numeric(target.Normal), Numeric(tangent), points.ToArray());
                if (!loop.TryLand(data)) return "landing";
                loop.Timeline.Flush(time);
                time += .000001;
                return Part(body.Key.Id, body.Key.Part).Owner == Owner.Landed ? null : "landing";
            }
        }
    }
}
