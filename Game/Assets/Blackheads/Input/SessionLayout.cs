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
        readonly Placement[] sites;
        readonly Vector3[] positions;
        readonly ScrapeLimits limits;
        readonly float gap;
        readonly IPathProbe probe;
        readonly bool authored;
        readonly int blackheads;
        internal bool Empty => sites.Length == 0;
        internal SkinSettings InitialSettings
        {
            get
            {
                var settings = SkinSettings.Default;
                // A pool supplied directly to K7 already has every optional 01 in play.
                if (!authored && blackheads > 0) settings.Density = 1;
                return settings;
            }
        }

        internal SessionLayout(CharacterProfile profile, NoseLayout source, Placement[] accepted,
            ScrapeLimits limits, float gap, IPathProbe probe)
        {
            this.profile = profile;
            this.limits = limits;
            this.gap = gap;
            this.probe = probe;
            authored = source.Count != 0;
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
        List<int> Select(SkinSettings s, out int count)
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
            for (int i = 0; i < sites.Length && wanted > 0; ++i)
            {
                if (sites[i].Kind != 1 || !Fits(i, selected, scale)) continue;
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

        internal Validation Prepare(SkinSettings s, MeshCollider rest, GestureRouter router, out CharacterSession next)
        {
            next = null;
            if (!profile) return new Validation(0,"missing profile");
            var indices = Select(s, out int count);
            if (count < 0) return new Validation(sites[indices[^1]].Id, "clearance");
            var candidates = new Placement[indices.Count];
            for (int i = 0; i < indices.Count; ++i) candidates[i] = Apply(sites[indices[i]], s);
            var result = profile.TryStart(rest, router, candidates, limits, gap, probe, ref next);
            if (result.Valid) next.Template = this;
            return result;
        }
    }
}
