using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // One K7 result for the driver and the scene owner. Sites includes background
    // and the applied dimensions. Only Pool may be used for another T10 selection.
    public sealed class PreparedSession
    {
        public readonly CharacterSession Session;
        public readonly CharacterProfile Profile;
        public readonly IReadOnlyList<Placement> Pool, Sites;
        public readonly IReadOnlyList<Route> Proofs;
        public readonly IReadOnlyList<(int Id,string Reason)> Excluded;
        public readonly SkinSettings Settings;
        public readonly ScrapeLimits Limits;
        public readonly float GapM;
        public readonly FaceRouteProbe Probe;
        public (bool Fixed,Vector2 Offset,float Gain) Correction => Probe.Correction;
        public readonly string CaseId, ShapesHash;
        public readonly int Seed;
        public readonly long Run;
        public readonly TextAsset Export;

        internal PreparedSession(CharacterSession session, CharacterProfile profile, Placement[] sites,
            ScrapeLimits limits, float gap, IReadOnlyList<(int Id,string Reason)> excluded,
            Route[] proofs, FaceRouteProbe probe)
        {
            Session = session;
            Run = session.Loop.Current.Run;
            Settings = session.AppliedSettings;
            Profile = profile;
            Pool = session.Template.Pool;
            Sites = Array.AsReadOnly(sites);
            Limits = limits;
            GapM = gap;
            Excluded = excluded;
            Proofs = Array.AsReadOnly((Route[])proofs.Clone());
            Probe = probe;
            var input = session.Template.Face;
            CaseId = input.CaseId;
            Seed = input.Seed;
            ShapesHash = input.ShapesHash;
            Export = input.Export;
        }
    }

    // F3 contract. Preparation must not touch the live Run. Dispose releases
    // uncommitted copies. Commit binds views, driver and diagnostics together.
    public interface IPreparedSessionScene
    {
        bool TryPrepareSession(PreparedSession candidate, out IPreparedPresentation presentation,
            out int failedId, out string reason);
    }

    public interface IPreparedPresentation : IDisposable
    {
        void Commit();
    }

    // SceneInput owns the Face dependency. A trial never borrows the live camera,
    // driver callbacks, carriers or contact history.
    public interface IFaceSessionScene : IPreparedSessionScene
    {
        bool Owns(MeshCollider surface, CharacterSession current, Camera view);
        ExampleLayouts Examples(ToolDriver driver, CharacterProfile profile);
        bool TryCreateGeometry(MeshCollider surface, TextAsset export, Placement[] sites, SkinSettings settings,
            Camera camera, out IFaceTrial trial, out int failedId, out string reason);
    }

    public interface IFaceTrial : IDisposable
    {
        bool TryAim(Anchor anchor, float widthM);
        bool Reset(ToolDriver trial);
        void Observe(ToolPose pose);
        bool Restore(double at);
        bool TryFindLanding(PartKey key, double at, out LandingData seat);
    }
}
