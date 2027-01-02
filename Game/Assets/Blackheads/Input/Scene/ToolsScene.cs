using System;
using Blackheads.Face;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Keep the Input assembly independent of Face. The same prefab also runs on
    // standalone K7 surfaces without a LoopView.
    [DisallowMultipleComponent]
    public sealed class ToolsScene : MonoBehaviour, ISessionScene, IFaceShapeSource, IFaceSessionScene
    {
        public Shape[] ReadShapes(TextAsset export, string meshVersion, Mesh mesh) =>
            new SkinCatalog(export,meshVersion,mesh).Shapes();

        public ExampleLayouts Examples(ToolDriver driver, CharacterProfile profile) =>
            new ExampleLayouts(driver,profile,driver.Rest.GetComponentInParent<LoopView>().ShapesExport);

        public Action RestartFor(MeshCollider surface, CharacterSession current)
        {
            var view = surface.GetComponentInParent<LoopView>();
            if (!view || view.Character != current) return null;
            return view.RestartSession;
        }

        public bool Owns(MeshCollider surface, CharacterSession current, Camera view)
        {
            var loop = surface.GetComponentInParent<LoopView>();
            return loop && current != null && loop.Character == current &&
                loop.Session == current.Loop && loop.Camera == view;
        }

        public bool TryCreateGeometry(MeshCollider surface, TextAsset export, Placement[] sites, SkinSettings settings,
            Camera camera, out IFaceTrial trial, out int failedId, out string reason)
        {
            trial = null;
            failedId = 0;
            reason = "missing or stale Face02 export";
            var loop = surface.GetComponentInParent<LoopView>();
            if (!loop || !export || export != loop.ShapesExport ||
                !loop.TryCreateGeometry(export,sites,settings,camera,out var geometry,out failedId,out reason))
                return false;
            trial = new SceneTrial(geometry);
            return true;
        }

        public bool TryPrepareSession(PreparedSession candidate, out IPreparedPresentation presentation,
            out int failedId, out string reason)
        {
            presentation = null;
            failedId = 0;
            reason = "missing or stale Face02 candidate";
            var driver = GetComponent<ToolDriver>();
            if (!driver || !driver.Rest || candidate == null) return false;
            var loop = driver.Rest.GetComponentInParent<LoopView>();
            if (!loop || !candidate.Export || candidate.Export != loop.ShapesExport) return false;
            bool CanBind(CharacterSession session, GestureRouter router, MeshCollider rest) =>
                session == candidate.Session && driver.CanBindCandidate(candidate,router,rest);
            if (!loop.TryPrepareSession(candidate.Session,candidate.Run,candidate.Profile,candidate.Sites,
                candidate.Limits,candidate.GapM,CanBind,driver.RestartFromOriginalPool,
                out var face,out failedId,out reason)) return false;
            presentation = new Ready(face,loop,candidate);
            return true;
        }

        sealed class Ready : IPreparedPresentation
        {
            readonly PreparedFacePresentation face;
            readonly LoopView loop;
            readonly (bool Fixed,Vector2 Offset,float Gain) correction;
            public Ready(PreparedFacePresentation face,LoopView loop,PreparedSession candidate) =>
                (this.face,this.loop,correction) = (face,loop,candidate.Correction);
            public void Commit()
            {
                face.Commit();
                // A direct ToolDriver calibration may be newer than the one
                // remembered by LoopView. Keep the accepted input transform.
                if (correction.Fixed) loop.SetCorrection(correction.Offset,correction.Gain);
            }
            public void Dispose() => face.Dispose();
        }

        sealed class SceneTrial : IFaceTrial
        {
            readonly FaceGeometry geometry;
            Func<PartState,Shape,JawSection> sampler;
            ToolDriver driver;
            ToolPose? contact;
            public SceneTrial(FaceGeometry geometry) => this.geometry = geometry;
            public bool TryAim(Anchor anchor,float widthM) => geometry.TryAim(anchor,widthM,Vector2.zero);

            public bool Reset(ToolDriver trial)
            {
                driver = trial;
                contact = null;
                var grip = trial.Tweezers;
                if (sampler == null)
                {
                    grip.UseGrips(geometry.Catalog.Grips,geometry.Catalog.LandingRadius);
                    sampler = grip.Profile;
                }
                geometry.TissueCovers = TissueCovers;
                geometry.MountedPose = MountedPose;
                if (!geometry.Reset(trial.Current,sampler)) return false;
                grip.Profile = geometry.Profile;
                grip.PadClear = geometry.PadClear;
                grip.SeatClear = geometry.SeatClear;
                trial.BladeProfile = geometry.BladeProfile;
                trial.NeedleClear = geometry.NeedleClear;
                return true;
            }

            bool TissueCovers(Vector3 point)
            {
                const float radius = .0035f;
                if (contact is not ToolPose p || p.Tool!=ToolCode.Tissue || p.Factors.Length!=4 ||
                    p.Factors[0]<=.05f || p.Factors[3]!=0 || (point-p.Center).sqrMagnitude>radius*radius ||
                    geometry.Current is not Snapshot state) return false;
                // TissueTransfer raises the pad over flights and landed bodies.
                // No rendered bounds in a trial, so require a clear contact patch.
                foreach (var seat in state.Landings)
                {
                    var q = seat.PointM;
                    if ((new Vector3(q.X,q.Y,q.Z)-p.Center).sqrMagnitude<=radius*radius) return false;
                }
                foreach (var part in state.Parts)
                {
                    if (part.Owner!=Owner.InFlight) continue;
                    var layout = driver.Character.Layout;
                    for (int i=0;i<layout.Count;i++)
                        if (layout[i].Id==part.Key.Id && (layout[i].Position-p.Center).sqrMagnitude<.015f*.015f)
                            return false;
                }
                return true;
            }

            Pose? MountedPose(PartState part,Mount mount)
            {
                if (contact is not ToolPose p || part.CarrierId != mount.CarrierId ||
                    !part.Key.Equals(mount.Key)) return null;
                if (part.Owner == Owner.Tissue && p.Tool == ToolCode.Tissue)
                {
                    var q = Quaternion.LookRotation(p.Normal,Vector3.Cross(p.Normal,p.Tangent));
                    var r = mount.Rotation;
                    // Sheet +Y is Cross(tangent,normal), opposite the rotation frame's up.
                    return new Pose(p.Center+q*new Vector3(mount.LocalM.X,-mount.LocalM.Y,mount.LocalM.Z),
                        q*new Quaternion(r.X,r.Y,r.Z,r.W));
                }
                return null;
            }

            public void Observe(ToolPose pose)
            {
                contact = pose.Valid ? pose : null;
                geometry.Observe(pose);
            }

            public bool Restore(double at)
            {
                var loop = driver.Character.Loop;
                return geometry.Restore(driver.Current,Math.Max(at,driver.Current.At),
                    loop.ScheduledLandings,driver.Tweezers.ReleasePose);
            }

            public bool TryFindLanding(PartKey key,double at,out LandingData seat) =>
                geometry.TryFindLanding(key,at,out seat);

            public void Dispose() => geometry.Dispose();
        }
    }
}
