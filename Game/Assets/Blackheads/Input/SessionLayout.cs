using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // One immutable starting pool, in generator order. Never use the previous
    // run's filtered subset or multiply its already scaled dimensions again.
    internal sealed class SessionLayout
    {
        readonly CharacterProfile profile;
        internal CharacterProfile Profile => profile;
        readonly Placement[] sites;
        readonly Vector3[] positions;
        readonly ScrapeLimits limits;
        readonly float gap;
        readonly IPathProbe probe;
        readonly bool authored;
        readonly int blackheads;
        internal FaceExamples Face { get; }
        internal IReadOnlyList<Placement> Pool => Array.AsReadOnly(sites);
        internal bool Empty => sites.Length == 0;
        internal SkinSettings InitialSettings
        {
            get
            {
                var settings = SkinSettings.Default;
                // A pool supplied directly to K7 already has every optional 01 in play.
                if (!authored && blackheads > 0) settings.Density = 1;
                if (Face!=null) Face.Configure(ref settings);
                return settings;
            }
        }

        internal SessionLayout(CharacterProfile profile, NoseLayout source, Placement[] accepted,
            ScrapeLimits limits, float gap, IPathProbe probe, FaceExamples face = null)
        {
            Face = face;
            this.profile = profile;
            this.limits = limits;
            this.gap = gap;
            this.probe = probe;
            authored = source.Count != 0 || face?.CaseId=="diagnostic";
            sites = (Placement[])accepted.Clone();
            positions = new Vector3[sites.Length];
            for (int i = 0; i < sites.Length; ++i)
            {
                positions[i] = source.Support.Geometry.Resolve(sites[i].Binding).Position;
                if (sites[i].Kind == 1) ++blackheads;
            }
        }

        static float Radius(Placement site, float scale) =>
            site.Kind is 1 or 2 or 3 ? site.RadiusM * scale : site.RadiusM;

        bool Fits(int i, List<int> selected, float scale)
        {
            foreach (int j in selected)
            {
                if (sites[i].Site == sites[j].Site) continue; // K7 already checked the shared wall.
                if (!RouteValidator.Fits(positions[i], Radius(sites[i],scale),
                    positions[j], Radius(sites[j],scale), gap)) return false;
            }
            return true;
        }

        // Reserve background and required non-01 geometry first. Only the optional
        // blackhead samples can lose a seat before the list of required IDs is frozen.
        List<int> Select(SkinSettings s, out int count, List<(int Id,string Reason)> excluded = null)
        {
            float scale = .75f + .5f * s.Size;
            var selected = new List<int>(sites.Length);
            count = 0;
            for (int i = 0; i < sites.Length; ++i)
            {
                if (sites[i].Kind == 1 && !authored) continue;
                if (!Fits(i, selected, scale))
                {
                    // Report the first conflicting mandatory site, never drop it.
                    selected.Add(i);
                    count = -1;
                    return selected;
                }
                selected.Add(i);
                if (sites[i].Active) ++count;
            }
            if (authored) return selected;
            int wanted = Mathf.FloorToInt(s.Density * blackheads + .5f);
            for (int i = 0; i < sites.Length; ++i)
            {
                if (sites[i].Kind != 1) continue;
                if (wanted == 0 || !Fits(i, selected, scale))
                {
                    excluded?.Add((sites[i].Id,wanted == 0 ? "density" : "clearance"));
                    continue;
                }
                selected.Add(i);
                ++count;
                --wanted;
            }
            selected.Sort(); // Preserve the shared K7 replay order across kinds.
            return selected;
        }

        internal int Forecast(SkinSettings s)
        {
            Select(s, out int count);
            return count;
        }

        static Placement Apply(Placement site, SkinSettings s)
        {
            if (site.Kind is not (1 or 2 or 3)) return site;
            double initial = site.Shape.Hardness;
            double hardness = s.Hardness <= .5f ? initial * (2 * s.Hardness)
                : initial + (1 - initial) * (2 * s.Hardness - 1);
            float scale = .75f + .5f * s.Size;
            var shape = site.Shape.WithPlugProperties(scale, .5 + s.Depth, hardness);
            var routes = new Route[site.Routes.Count];
            for (int i = 0; i < routes.Length; ++i) routes[i] = site.Routes[i];
            return new Placement(site.Id, site.Zone, site.Anchor, site.Site, Radius(site,scale),
                site.SupportHash, shape, routes);
        }

        // Check the exact references and reservations frozen before replay. Do
        // not run selection or apply size a second time during the hand-off.
        internal bool Owns(PreparedSession candidate)
        {
            if (Face == null || candidate.Session.Template != this || candidate.Profile != profile ||
                candidate.Export != Face.Export || candidate.Seed != Face.Seed ||
                candidate.ShapesHash != Face.ShapesHash || !Face.AssetsMatch() ||
                !limits.Equals(candidate.Limits) || candidate.GapM != gap ||
                candidate.Pool.Count != sites.Length) return false;
            var radii = candidate.Session.Layout.SiteRadiiM;
            if (radii == null || radii.Length != candidate.Proofs.Count) return false;
            int chosen = 0, active = 0;
            for (int i=0;i<sites.Length;i++)
            {
                var original = sites[i];
                if (candidate.Pool[i] != original) return false;
                var p = chosen < candidate.Sites.Count ? candidate.Sites[chosen] : null;
                if (!original.Active)
                {
                    if (p != original) return false;
                }
                else if (p == null || !p.Active || p.Id != original.Id)
                {
                    if (original.Kind != 1 || authored) return false;
                    continue;
                }
                else
                {
                    if (active >= radii.Length || candidate.Proofs[active].Id != p.Id ||
                        p.Site != original.Site || p.Kind != original.Kind || p.Zone != original.Zone ||
                        !p.Anchor.Equals(original.Anchor) || p.SupportHash != original.SupportHash ||
                        p.RadiusM != radii[active]) return false;
                    active++;
                }
                chosen++;
            }
            return chosen == candidate.Sites.Count && active == radii.Length;
        }

        internal Validation Prepare(SkinSettings s, ToolDriver driver, out CharacterSession next,
            out PreparedSession prepared)
        {
            prepared = null;
            next = null;
            if (!profile) return new Validation(0,"missing profile");
            if (Face!=null && !FaceRouteProbe.SupportsView(driver.Camera)) return new Validation(0,"camera projection");
            if (Face!=null && !Face.AssetsMatch()) return new Validation(0,"missing or stale export");
            var excluded = new List<(int Id,string Reason)>();
            if (Face != null) excluded.AddRange(Face.Rejected);
            var indices = Select(s, out int count, excluded);
            if (count < 0) return new Validation(sites[indices[^1]].Id, "clearance");
            var candidates = new Placement[indices.Count];
            for (int i = 0; i < indices.Count; ++i) candidates[i] = Apply(sites[indices[i]], s);
            if (Face != null)
            {
                try
                {
                    var source = profile.OpenSupported(driver.Rest, driver.Input.Router);
                    if (!Face.MatchesSource(source)) return new Validation(0,"stale Face02 source");
                    var validator = new RouteValidator(driver.Rest,source,limits,gap);
                    var check = validator.CheckSites(candidates);
                    if (!check.Valid) return check;
                    var replay = new FaceRouteProbe(driver,source,validator,Face,s,candidates);
                    var verified = replay.Validate();
                    if (!verified.Valid) return verified;
                    next = source.WithPlacements(validator.Active,validator.Targets,verified.Proofs,seed:Face.Seed);
                    next.Template = this;
                    next.AppliedSettings = s;
                    prepared = new PreparedSession(next,profile,candidates,limits,gap,
                        excluded.AsReadOnly(),verified.Proofs,replay);
                    next.Prepared = prepared;
                    return verified;
                }
                catch (System.IO.InvalidDataException e) { return new Validation(0,e.Message); }
            }
            var result = profile.TryStart(driver.Rest, driver.Input.Router, candidates, limits, gap, probe, ref next);
            if (result.Valid) next.Template = this;
            return result;
        }
    }
}
