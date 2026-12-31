using System;
using System.Collections.Generic;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One-use ownership token. A retired token must not retain the scene through a closure.
    public sealed class PreparedFacePresentation : IDisposable
    {
        Action apply;
        Action release;

        internal PreparedFacePresentation(Action apply,Action release)
        {
            this.apply = apply;
            this.release = release;
        }

        public void Commit()
        {
            var install = apply ?? throw new InvalidOperationException("The prepared face has already been retired.");
            var retire = release;
            apply = release = null;
            try { install(); }
            finally { retire(); }
        }

        public void Dispose()
        {
            var discard = release;
            apply = release = null;
            discard?.Invoke();
        }
    }

    public sealed partial class LoopView
    {
        [SerializeField] TextAsset shapesExport;
        public TextAsset ShapesExport => shapesExport;

        readonly HashSet<PreparedFacePresentation> pendingFaces = new();
        bool changingFace;

        void DiscardCandidates()
        {
            // Each release unregisters itself.
            foreach (var geometry in new List<FaceGeometry>(probes)) geometry.Dispose();
            foreach (var candidate in new List<PreparedFacePresentation>(pendingFaces)) candidate.Dispose();
        }

        bool ReadyForReplacement() =>
            tools && !changingFace && isActiveAndEnabled && connected && input && input.isActiveAndEnabled &&
            driver && driver.isActiveAndEnabled && Character != null && driver.Character == Character &&
            driver.Current == Session.Current && rim != null && feedback && nozzleShader &&
            surface && surface.enabled && surface.gameObject.activeInHierarchy && surface.sharedMesh &&
            surface.transform.localToWorldMatrix.Equals(transform.localToWorldMatrix) &&
            view && !view.orthographic && !view.usePhysicalProperties && view.aspect > 0 &&
            CenteredPerspective(view.projectionMatrix) &&
            view.nearClipPlane is >0 and <.116f && view.farClipPlane > .116f &&
            fibres && skin && hair && display && shapesExport && toolsProfile;

        // Only Input can attest its private router, pool, seed, reservations and idle transaction.
        // Never start K7 here. A prepared candidate already owns its loop and applied settings.
        public bool TryPrepareSession(CharacterSession session,long run,CharacterProfile profile,
            IReadOnlyList<Placement> sites,ScrapeLimits limits,float gapM,
            Func<CharacterSession,GestureRouter,MeshCollider,bool> canBind,Func<bool> restart,
            out PreparedFacePresentation presentation,out int failedId,out string reason)
        {
            presentation = null;
            failedId = 0;
            reason = null;
            SkinParts staged = null;
            VacuumView nozzle = null;
            try
            {
                if (!shapesExport) throw new InvalidDataException("Missing Face02 SkinShapes catalog.");
                if (!surface || !surface.sharedMesh || !surface.enabled)
                    throw new InvalidDataException("Missing Face02 rest surface.");
                if (!view || view.orthographic || view.usePhysicalProperties || !CenteredPerspective(view.projectionMatrix))
                    throw new InvalidDataException("Expected a centered Face02 perspective camera.");
                if (!ReadyForReplacement() || profile != toolsProfile || sites == null || restart == null ||
                    session?.Loop == null || session.Layout?.Support == null || session == Character ||
                    session.Loop.Current.Run != run || run <= Session.Current.Run ||
                    canBind == null || !canBind(session,input.Router,surface))
                    throw new InvalidDataException("Face02 requires a current, bindable ToolsV2 candidate.");

                var previous = Character;
                var initial = session.Loop.Current;
                var settings = session.AppliedSettings;
                var export = shapesExport;
                var rest = surface.sharedMesh;
                var placements = new Placement[sites.Count];
                for (int i=0; i<placements.Length; i++) placements[i] = sites[i];
                var geometry = new NoseLayout.Surface(rest);
                var catalog = ValidateLayout(session,placements,limits,gapM,geometry,out failedId);
                var cameraPath = new FaceOrbit(this,session);
                if (cameraPath.Count != orbit.Count || cameraPath.Count == 0)
                    throw new InvalidDataException("Face02 camera stops have no matching visible support.");

                CarrierSlots slots = null;
                if (placements.Length != 0)
                {
                    staged = SkinParts.Prepare(this,catalog,session,placements,geometry);
                    if (Appearance.LowDetail)
                    {
                        staged.SetLowDetail(true);
                        staged.Restore(initial);
                    }
                    slots = new CarrierSlots(this,staged,placements);
                }
                nozzle = new VacuumView(this,nozzleShader,session.Loop);
                PreparedFacePresentation candidate = null;
                candidate = new PreparedFacePresentation(Apply,Release);
                pendingFaces.Add(candidate);
                presentation = candidate;
                return true;

                void Apply()
                {
                    if (!this || !ReadyForReplacement() || previous != Character ||
                        !export || shapesExport != export || toolsProfile != profile || surface.sharedMesh != rest ||
                        !nozzle.CanActivate || staged != null && !staged.CanActivate() ||
                        initial != session.Loop.Current || !settings.Equals(session.AppliedSettings) ||
                        !canBind(session,input.Router,surface))
                        throw new InvalidOperationException("The prepared face is stale or no longer bindable.");

                    // A quality change between preparation and installation only affects the private copies.
                    if (staged != null && staged.LowDetail != Appearance.LowDetail)
                    {
                        staged.SetLowDetail(Appearance.LowDetail);
                        staged.Restore(initial);
                    }

                    changingFace = true;
                    try
                    {
                        InstallFace(profile,driver,session,cameraPath,staged,slots,restart,nozzle);
                    }
                    finally
                    {
                        if (Parts == staged) staged = null;
                        if (Nozzle == nozzle) nozzle = null;
                        changingFace = false;
                    }
                }

                void Release()
                {
                    pendingFaces.Remove(candidate);
                    nozzle?.Dispose();
                    staged?.Dispose();
                }
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or
                InvalidOperationException or UnityException or OverflowException)
            {
                reason = error.Message;
                return false;
            }
            finally
            {
                if (presentation == null)
                {
                    nozzle?.Dispose();
                    staged?.Dispose();
                }
            }
        }

        SkinCatalog ValidateLayout(CharacterSession session,Placement[] sites,ScrapeLimits limits,float gapM,
            NoseLayout.Surface geometry,out int failedId)
        {
            failedId = 0;
            var layout = session.Layout;
            var hash = Layout.Support.SupportHash;
            if (session.MeshVersion != Character.MeshVersion || session.MasksVersion != Character.MasksVersion ||
                session.ControlPointsVersion != Character.ControlPointsVersion || layout.Support.SupportHash != hash ||
                limits.SupportHash != hash || !session.AppliedSettings.Valid ||
                !(gapM >= 0 && float.IsFinite(gapM)) || !(limits.MaxHardness is >=0 and <=1) ||
                !(limits.MaxDiameterM >= 0 && double.IsFinite(limits.MaxDiameterM)) ||
                !(limits.MaxDepthM >= 0 && double.IsFinite(limits.MaxDepthM)))
                throw new InvalidDataException("Face02 version, support, limits or settings mismatch.");

            if (session.Zones.Count != Character.Zones.Count)
                throw new InvalidDataException("Mismatched Face02 zones.");
            for (int i=0; i<session.Zones.Count; ++i)
            {
                var zone = session.Zones[i];
                var old = Character.Zones[i];
                if (old.Id != zone.Id || !zone.Mask || old.Mask != zone.Mask ||
                    old.ControlPoints.Count != zone.ControlPoints.Count)
                    throw new InvalidDataException("Mismatched zone or mask.");
                for (int k=0; k<old.ControlPoints.Count; ++k)
                    if (!SameTarget(old.ControlPoints[k],zone.ControlPoints[k]))
                        throw new InvalidDataException("Mismatched camera landmark.");
            }

            var snapshot = session.Loop.Current;
            var parts = new Dictionary<PartKey,PartState>();
            foreach (var part in snapshot.Parts) parts.Add(part.Key,part);
            var catalog = ValidateSites(shapesExport,sites,session.AppliedSettings,
                geometry,out var targets,out failedId);
            int index = 0;
            for (int i=0; i<sites.Length; ++i)
            {
                var p = sites[i];
                var target = targets[i];
                failedId = p.Id;
                if (!p.Active) continue;
                if (index >= layout.Count || !SameTarget(target,layout[index++]) ||
                    !session.TryGetPoreZone(p.Id,out var zone) || zone != p.Zone)
                    throw new InvalidDataException("Active placement differs from the accepted layout.");

                var shape = session.Loop.ShapeFor(p.Id);
                // Only 01 gains a derived scrape flag between Placement and the accepted ledger.
                bool matches = p.Kind == 1
                    ? shape.DepthMeters == p.Shape.DepthMeters && shape.Hardness == p.Shape.Hardness &&
                      shape.MouthDiameterMeters == p.Shape.MouthDiameterMeters &&
                      shape.CanScrapeFromRest == Placement.CanScrapeFromRest(p.Shape,limits)
                    : shape.Equals(p.Shape);
                if (!matches || shape.Kind != p.Kind)
                    throw new InvalidDataException("Shape differs from the session or the export.");
                for (int part=0; part<(shape.Groups?.Count ?? 1); ++part)
                {
                    var key = new PartKey(snapshot.Run,p.Id,part);
                    if (!parts.Remove(key,out var state) || state.Kind != p.Kind || state.Origin != p.Zone)
                        throw new InvalidDataException("Part does not match the candidate snapshot.");
                }
            }
            if (index != layout.Count || parts.Count != 0)
            {
                failedId = index < layout.Count ? layout[index].Id : 0;
                throw new InvalidDataException("Incomplete placement list.");
            }
            failedId = 0;
            return catalog;
        }

        SkinCatalog ValidateSites(TextAsset export,Placement[] sites,SkinSettings settings,NoseLayout.Surface geometry,
            out NoseLayout.Target[] targets,out int failedId)
        {
            failedId = 0;
            var hash = Layout.Support.SupportHash;
            var catalog = new SkinCatalog(geometry,export,Character.MeshVersion);
            var active = new HashSet<int>();
            var seen = new Dictionary<int,Placement>();
            foreach (var p in sites)
                if (p == null) throw new InvalidDataException("Missing placement.");
            catalog = catalog.ForRun(sites,settings,out failedId);

            targets = new NoseLayout.Target[sites.Length];
            int index = 0;
            foreach (var p in sites)
            {
                failedId = p.Id;
                if (p.SupportHash != hash || p.Site < 0 ||
                    (p.Active ? p.Id <= 0 || p.Kind is <1 or >10 || p.Shape.Kind != p.Kind :
                        p.Id != 0 || p.Kind is not (4 or 9 or 10 or 11 or 12)))
                    throw new InvalidDataException("Invalid placement identity or support.");
                var target = geometry.Resolve(new NoseLayout.Binding { id=p.Id, triangle=p.Anchor.Triangle,
                    weights=p.Anchor.Weights });
                if (string.IsNullOrEmpty(p.Zone) || ProbeZone(target.Triangle) != p.Zone || target.Normal.sqrMagnitude < .99f)
                    throw new InvalidDataException("Invalid zone or rest anchor.");
                if (!float.IsFinite(p.RadiusM) || p.RadiusM < 0 ||
                    !(p.Kind == 12 && p.RadiusM == 0) && p.RadiusM+1e-9 < catalog[p.Kind].radiusM)
                    throw new InvalidDataException("Placement is smaller than the exported shape.");
                if (seen.TryGetValue(p.Site,out var other))
                {
                    if (other == null || (other.Kind != 11 && p.Kind != 11) ||
                        (other.Kind == 11 ? p.Kind : other.Kind) is not (1 or 8 or 9) ||
                        !p.Anchor.Equals(other.Anchor))
                        throw new InvalidDataException("Only a matching 11 wall can share a site.");
                    seen[p.Site] = null; // No third placement may reuse this pair.
                }
                else seen.Add(p.Site,p);
                if (p.Active && (!active.Add(p.Id) || !catalog.Fits(p.Shape)))
                    throw new InvalidDataException("Duplicate active ID or shape incompatible with the Face02 export.");
                targets[index++] = target;
            }
            failedId = 0;
            return catalog;
        }

        static bool SameTarget(NoseLayout.Target a,NoseLayout.Target b) =>
            a.Id == b.Id && a.Triangle == b.Triangle && a.Weights.Equals(b.Weights) &&
            a.Position.Equals(b.Position) && a.Normal.Equals(b.Normal) && a.UV.Equals(b.UV);
    }
}
