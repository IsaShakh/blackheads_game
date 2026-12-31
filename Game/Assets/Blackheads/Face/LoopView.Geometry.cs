using System;
using System.Collections.Generic;
using System.IO;
using Blackheads.Gestures;
using UnityEngine;

namespace Blackheads.Face
{
    public sealed partial class LoopView
    {
        readonly HashSet<FaceGeometry> probes = new();
        internal void Forget(FaceGeometry probe) => probes.Remove(probe);

        bool Independent(Camera trial,FaceGeometry caller)
        {
            foreach (var other in probes)
                if (other != caller && other.Camera &&
                    (other.Camera.transform.IsChildOf(trial.transform) ||
                     trial.transform.IsChildOf(other.Camera.transform))) return false;
            return true;
        }

        internal bool CanProbe(Camera trial,FaceGeometry caller = null) =>
            tools && orbit != null && Character != null && Layout?.Support != null &&
            surface && surface.enabled && surface.gameObject.activeInHierarchy && surface.sharedMesh &&
            surface.transform.localToWorldMatrix.Equals(transform.localToWorldMatrix) &&
            trial && !trial.enabled && !trial.orthographic && !trial.usePhysicalProperties &&
            trial.nearClipPlane is >0 and <.116f && trial.farClipPlane > .116f && trial.aspect > 0 &&
            trial.pixelWidth > 0 && trial.pixelHeight > 0 && view && trial != view &&
            !view.transform.IsChildOf(trial.transform) && !transform.IsChildOf(trial.transform) &&
            !surface.transform.IsChildOf(trial.transform) && !trial.transform.IsChildOf(transform) &&
            !trial.transform.IsChildOf(view.transform) && !trial.transform.IsChildOf(surface.transform) &&
            CenteredPerspective(trial.projectionMatrix) && Independent(trial,caller);

        // A stored asymmetric projection cannot be driven by the live orbit's FOV.
        static bool CenteredPerspective(Matrix4x4 p) => p.m33 == 0 && p.m32 == -1 &&
            p.m02 == 0 && p.m12 == 0 && p.m20 == 0 && p.m21 == 0 && p.m00 > 0 && p.m11 > 0;

        internal string ProbeZone(int triangle)
        {
            if (gates == null || !Allowed(triangle)) return null;
            int index = gates[triangle]-1;
            return index < Character.Zones.Count ? Character.Zones[index].Id : null;
        }

        internal bool AimProbe(Camera trial,SupportQuery support,NoseLayout.Target target,float width,Vector2 delta) =>
            orbit.TryAim(trial,support,ProbeZone(target.Triangle),target,width,delta);

        // Only the static Face02 resources and orbit limits are borrowed. A route may be
        // evaluated before it owns any CharacterSession or even an initial Snapshot.
        public bool TryCreateGeometry(TextAsset shapesExport,Placement[] placements,SkinSettings confirmed,
            Camera trialCamera,out FaceGeometry geometry,out int failedId,out string reason)
        {
            geometry = null;
            failedId = 0;
            reason = null;
            try
            {
                if (!CanProbe(trialCamera))
                    throw new InvalidDataException("Expected a ToolsV2 portrait and an independent disabled perspective camera.");
                if (placements == null || !confirmed.Valid)
                    throw new InvalidDataException("Missing layout or invalid settings.");
                if (!shapesExport) throw new InvalidDataException("Missing Face02 SkinShapes catalog.");
                var mesh = new NoseLayout.Surface(surface.sharedMesh);
                var catalog = ValidateSites(shapesExport,placements,confirmed,mesh,out var targets,out failedId);
                var sites = new SkinSite[placements.Length];
                for (int i=0;i<sites.Length;i++)
                {
                    var p = placements[i];
                    failedId = p.Id;
                    sites[i] = new SkinSite(catalog,targets[i],p.Site,p.Kind,p.Id,p.Kind == 12 && p.RadiusM == 0,p.Shape,p.RadiusM);
                }
                failedId = 0;
                geometry = new FaceGeometry(this,trialCamera,catalog,mesh,sites,placements);
                probes.Add(geometry);
                return true;
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException or UnityException or OverflowException)
            {
                reason = e.Message;
                return false;
            }
        }
    }
}
