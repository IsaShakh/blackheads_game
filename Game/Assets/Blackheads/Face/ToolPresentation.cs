using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.UI;

namespace Blackheads.Face
{
    public interface IToolView
    {
        void Apply(in ToolPose pose, in Snapshot current);
        void Clear(long run);
    }

    // Only the driver advances a ToolsV2 run. Rebinding reads state without replaying transitions.
    public sealed class ToolPresentation
    {
        readonly IToolView target;
        public Snapshot Current { get; private set; }
        public ToolPose? LastPose { get; private set; }
        public ViewSample View { get; internal set; }

        public ToolPresentation(IToolView target) => this.target = target;

        public void Restore(in Snapshot current)
        {
            if (Current != null && Current.Run != current.Run)
            {
                target.Clear(Current.Run);
                LastPose = null;
            }
            Current = current;
        }

        internal void Apply(in ToolPose pose, in Snapshot current)
        {
            if (pose.Run != current.Run) return;
            Restore(current);
            LastPose = pose;
            target.Apply(pose,current);
        }

        internal void Hide()
        {
            if (Current != null) target.Clear(Current.Run);
            LastPose = null;
        }
    }

    public sealed partial class LoopView : IToolView
    {
        ToolDriver driver;
        TissueView cloth;
        [SerializeField] Shader nozzleShader;
        internal VacuumView Nozzle { get; private set; }
        readonly SuctionField suction = new();
        CarrierSlots carriers;
        SkinCatalog shapeCatalog;
        TweezersView tweezers;
        ToolPose? jaws;
        System.Func<bool> reopen;
        ToolPose? loopContact;
        bool rimDirty;
        internal SkinParts Parts { get; private set; }
        internal SkinSite Site(int id) => carriers.Site(id);
        internal float PlacementRadius(int id) => carriers?.Radius(id) ?? 0;
        FaceOrbit orbit;
        public ToolPresentation Presentation { get; private set; }
        public SkinAppearance Appearance { get; private set; }

        void ApplySettings(SkinSettings settings)
        {
            // A restart can replace all scene bindings while the same driver
            // is dispatching. Only the bound character may update these copies.
            if (!connected || !driver || driver.Character != Character ||
                driver.Current?.Run != Session.Current.Run || !settings.Equals(driver.AppliedSettings)) return;
            Appearance.Apply(settings.Size, settings.Depth, settings.Hardness,
                settings.Elasticity, settings.Oil, settings.Tone);
        }

        public void SetLowDetail(bool low)
        {
            if (Appearance == null || Appearance.LowDetail == low) return;
            Appearance.LowDetail = low;
            if (Parts == null) return;
            Parts.SetLowDetail(low);
            // Reuse live receivers and their latest mounts, even before the next
            // LateUpdate. Never resend a pose or ask the driver to advance.
            var current = Session.Current;
            carriers.Render(current, Session.Timeline.ActiveSeconds, cloth, Blade);
            Presentation.Restore(current);
        }

        public string ProfileError { get; private set; }
        Vector2? correction;
        float gain = 1;

        public bool TryOpenTools(CharacterProfile source) =>
            TryOpenTools(source,null,System.Array.Empty<Placement>(),default,0,null);

        // Explicit K7 input for a reviewed layout. The launch profile still has no targets.
        internal bool TryOpenTools(CharacterProfile source,SkinCatalog catalog,Placement[] sites,
            ScrapeLimits limits,float gap,IPathProbe probe,SkinSettings? confirmed = null)
        {
            if (!tools) return false;
            if (!source || !input.TryGetComponent<ToolDriver>(out var nextDriver))
                return Refuse(0,"Нет ToolsProfile или ToolDriver");
            if (!surface.transform.localToWorldMatrix.Equals(transform.localToWorldMatrix))
                return Refuse(0,"Положение головы и коллайдера различается");

            if (sites == null || sites.Length != 0 && (catalog == null || rim == null))
                return Refuse(0,"Нет комплекта форм");
            CharacterSession next = null;
            SkinParts parts = null;
            FaceOrbit cameraPath;
            if (sites.Length == 0)
            {
                var result = source.TryStart(surface,input.Router,sites,limits,gap,probe,ref next);
                if (!result.Valid) return Refuse(result.Id,result.Reason);
                cameraPath = new FaceOrbit(this,next);
                if (cameraPath.Count == 0) return Refuse(0,"Нет видимых опор");
            }
            else
            {
                sites = (Placement[])sites.Clone();
                if (!PrepareSkin(source,catalog,sites,limits,gap,probe,confirmed,out parts,out cameraPath)) return false;
                next = parts.Session;
            }

            // Nothing in the active scene is replaced until both the profile and views are valid.
            var previous = orbit;
            bool resume = previous != null && next.Layout.Support.SupportHash == Layout.Support.SupportHash;
            Disconnect();
            ReleaseParts();
            Parts = parts;
            if (parts != null)
            {
                // Disposing the previous F3 field restores its material switches.
                skin.SetFloat("_Part",7);
                hair.SetFloat("_Part",7);
                shapeCatalog = parts.Catalog;
                carriers = new CarrierSlots(this,shapeCatalog,sites);
                parts.Receiver = Receive;
                if (Appearance.LowDetail) parts.SetLowDetail(true);
                reopen = () => TryOpenTools(source,catalog,sites,limits,gap,probe,confirmed);
            }
            driver = nextDriver;
            toolsProfile = source;
            Character = next;
            Session = next.Loop;
            Layout = next.Layout;
            orbit = cameraPath;
            if (resume) orbit.Resume(previous);
            else orbit.Select(orbit.First,true);
            Presentation ??= new ToolPresentation(this);
            ProfileError = null;
            if (errorLabel) errorLabel.transform.parent.gameObject.SetActive(false);
            if (rim != null)
            {
                BindSession();
                if (isActiveAndEnabled) Connect();
            }
            return true;
        }

        MeshFilter skinFilter, fuzzFilter;
        Mesh originalFuzz;
        float skinMode, fuzzMode;

        // SkinParts binds the display and vellus copies as a pair. Always build from the
        // originals, including on restart. A failed validation leaves the live pair in place.
        bool PrepareSkin(CharacterProfile source,SkinCatalog catalog,Placement[] sites,ScrapeLimits limits,
            float gap,IPathProbe probe,SkinSettings? confirmed,out SkinParts next,out FaceOrbit cameraPath)
        {
            next = null;
            cameraPath = null;
            if (Parts == null)
            {
                skinFilter = SkinFilter();
                fuzzFilter = fibres.GetComponent<MeshFilter>();
                originalFuzz = fuzzFilter.sharedMesh;
                skinMode = skin.GetFloat("_Part");
                fuzzMode = hair.GetFloat("_Part");
            }
            var oldSkin = skinFilter.sharedMesh;
            var oldFuzz = fuzzFilter.sharedMesh;
            float oldSkinMode = skin.GetFloat("_Part"), oldFuzzMode = hair.GetFloat("_Part");
            bool accepted = false;
            try
            {
                skinFilter.sharedMesh = display;
                fuzzFilter.sharedMesh = originalFuzz;
                skin.SetFloat("_Part",skinMode);
                hair.SetFloat("_Part",fuzzMode);
                var result = SkinParts.TryCreate(this,catalog,source,input.Router,sites,limits,gap,probe,out next,confirmed);
                if (!result.Valid) return Refuse(result.Id,result.Reason);
                cameraPath = new FaceOrbit(this,next.Session);
                if (cameraPath.Count == 0) return Refuse(0,"Нет видимых опор");
                accepted = true;
                return true;
            }
            catch (System.IO.InvalidDataException e) { return Refuse(0,e.Message); }
            finally
            {
                if (!accepted)
                {
                    next?.Dispose();
                    skinFilter.sharedMesh = oldSkin;
                    fuzzFilter.sharedMesh = oldFuzz;
                    skin.SetFloat("_Part",oldSkinMode);
                    hair.SetFloat("_Part",oldFuzzMode);
                }
            }
        }

        void ReleaseParts()
        {
            reopen = null;
            carriers = null;
            shapeCatalog = null;
            if (Parts == null) return;
            Parts.Receiver = null;
            Parts.Dispose();
            Parts = null;
        }

        // T9 may flush several groups before it publishes the last (invalid) pose.
        // The ledger owns access. Only the last confirmed site can own the moving steel.
        VidalNeedleView needle;
        ToolPose? hovering;
        LoopSession needleSession;
        long lastAccess;
        Transition? stroke;
        ToolPose? approach;

        void BindNeedle()
        {
            ReleaseNeedle();
            needleSession = Session;
            lastAccess = Session.Current.Sequence;
            needleSession.TransitionRecorded += ObserveAccess;
            driver.NeedleClear = ClearOfSkin;
        }

        bool ClearOfSkin(ToolPose pose) =>
            connected && needleSession == Session && view && surface && driver && driver.isActiveAndEnabled &&
            driver.Current is Snapshot state && pose.Run == state.Run &&
            SkinParts.NeedleClear(this,pose,state,out _);

        void ObserveAccess(Transition change,Snapshot state,Feedback feedback)
        {
            if (change.Event != EventKind.AccessConfirmed || change.Tool != ToolCode.VidalNeedle ||
                needleSession != Session || state.Run != Session.Current.Run || change.Key.Run != state.Run ||
                change.Sequence <= lastAccess || change.Sequence > state.Sequence ||
                change.Previous.AccessB || !change.State.AccessB ||
                !Session.TryRead(change.Key,out var part) || !part.AccessB) return;
            lastAccess = change.Sequence;
            stroke = change;
            approach = hovering is ToolPose p && p.Key is PartKey k && k.Equals(change.Key) ? p : null;
            hovering = null;
            needle?.Clear(state.Run);
        }

        void PresentNeedle(in ToolPose pose,in Snapshot current)
        {
            if (needleSession == null || pose.Tool != ToolCode.VidalNeedle && !hovering.HasValue) return;
            needle ??= new VidalNeedleView(this,metal);
            if (pose.Tool == ToolCode.VidalNeedle && pose.Valid && pose.Points is { Length: >= 3 } &&
                pose.Factors is { Length: >= 3 } && ClearOfSkin(pose))
            {
                stroke = null;
                hovering = pose;
                needle.Apply(pose,current);
            }
            else
            {
                if (pose.Tool == ToolCode.VidalNeedle) needle.Apply(pose,current);
                hovering = null;
                needle.Clear(current.Run);
            }
        }

        void RenderNeedle(Snapshot current,double active,bool selected)
        {
            if (needleSession == null) return;
            // Allocate once on first use. Unrelated layouts keep their original
            // renderer set and do not build a hidden steel mesh and grip.
            if (selected) needle ??= new VidalNeedleView(this,metal);
            if (hovering is ToolPose p && (!selected || p.Run != current.Run ||
                p.Key is PartKey k && (!Session.TryRead(k,out var state) || state.AccessB)))
            {
                hovering = null;
                needle.Clear(current.Run);
            }
            needle?.Render();
            float age = 0;
            if (stroke is Transition hit)
            {
                age = (float)(active-hit.At);
                if (selected && hit.Key.Run == current.Run && age >= 0 && age < VidalNeedleView.Duration &&
                    Session.TryRead(hit.Key,out var part) && part.Linked && part.Path == 0 && part.Preload == 0)
                    needle.Strike(Site(hit.Key.Id),current.Run,age,approach);
                else
                {
                    needle?.Clear(hit.Key.Run);
                    stroke = null;
                    approach = null;
                }
            }
            Parts?.NeedleLight(hovering?.Key,hovering?.Factors[1] ?? 0,stroke?.Key,selected,age);
            NeedleLighting(current,selected || hovering.HasValue);
        }

        // Keep the original Forward program for other tools. Even a disabled
        // dynamic branch can change interpolation and depth ties on fine edges.
        void NeedleLighting(Snapshot current,bool showing)
        {
            if (!Skin) return;
            for (int i=0; !showing && i<current.Parts.Count; i++)
            {
                var part = current.Parts[i];
                showing = part.AccessB && part.Kind is 2 or 3;
            }
            const string keyword = "_VIDAL_LIGHT";
            if (Skin.IsKeywordEnabled(keyword) == showing) return;
            if (showing) Skin.EnableKeyword(keyword);
            else Skin.DisableKeyword(keyword);
        }

        void HideNeedle(long run)
        {
            if (needleSession?.Current.Run != run) return;
            hovering = null;
            stroke = null;
            approach = null;
            needle?.Clear(run);
            Parts?.NeedleLight(null,0,null);
            Parts?.Restore(needleSession.Current);
            NeedleLighting(needleSession.Current,false);
        }

        void ReleaseNeedle()
        {
            if (needleSession == null) return;
            needleSession.TransitionRecorded -= ObserveAccess;
            // Unbind drains pending Ended knots and may itself be deferred from Posed.
            // Keep the rejecting guard installed until ToolDriver clears it after Drain.
            HideNeedle(needleSession.Current.Run);
            needle?.Dispose();
            needle = null;
            needleSession = null;
        }

        [SerializeField] Shader fingerShader;
        [SerializeField] TextAsset fingerRings;
        internal FingerPairView Fingers { get; private set; }

        void ReleaseFingers()
        {
            Fingers?.Dispose();
            Fingers = null;
        }

        // T7 can publish several poses in one input batch. Keep only the last
        // accepted sheet. The mesh and its passengers are resolved together.
        [SerializeField] Shader stripShader;
        internal StripView Strip { get; private set; }
        ToolPose? stripPose;
        StripSheet placed;
        bool stripDirty;

        void PresentStrip(in ToolPose pose,in Snapshot current)
        {
            if (pose.Tool != ToolCode.Strip) return;
            var sheet = driver.Strip?.Sheet;
            if (!pose.Valid || pose.Run != current.Run || pose.Key.HasValue ||
                pose.Points.Length != 40 || pose.Factors.Length != 9 ||
                sheet != null && (sheet.Id != pose.CarrierId || sheet.Zone != Character.ActiveZoneId))
            {
                HideStrip();
                return;
            }
            Parts?.CaptureCorners(sheet,current);
            stripPose = pose;
            placed = sheet;
            stripDirty = true;
        }

        void RenderStrip(Snapshot current)
        {
            if (stripPose is not ToolPose pose) return;
            if (pose.Run != current.Run || input.Router.SelectedTool != ToolKind.Strip ||
                placed != driver.Strip?.Sheet || (placed == null ? input.Router.Mode != GestureMode.Tool :
                placed.Zone != Character.ActiveZoneId || placed.Id != pose.CarrierId))
            {
                HideStrip();
                return;
            }
            if (!stripDirty) return;
            stripDirty = false;
            Strip ??= new StripView(this,stripShader);
            Strip.Apply(pose,placed);
            var f = pose.Factors;
            bool seated = Strip.Visible && placed != null && !placed.Back;
            Vector4 point = pose.Center;
            point.w = seated ? 1 : 0;
            SetStripField(point,pose.Tangent,pose.Normal,new Vector4(f[1],f[5],f[3],f[7]));
        }

        void SetStripField(Vector4 center,Vector4 tangent,Vector4 normal,Vector4 rows)
        {
            void Write(Material receiver)
            {
                if (!receiver) return;
                receiver.SetVector("_StripCenter",center);
                receiver.SetVector("_StripAxis",tangent);
                receiver.SetVector("_StripNormal",normal);
                receiver.SetVector("_StripRows",rows);
            }
            Write(skin);
            Write(hair);
        }

        void HideStrip()
        {
            if (!stripPose.HasValue) return;
            stripPose = null;
            placed = null;
            stripDirty = false;
            Strip?.Clear();
            SetStripField(default,default,default,default);
        }

        void ReleaseStrip()
        {
            HideStrip();
            Strip?.Dispose();
            Strip = null;
        }

        void ConnectTools()
        {
            // Unbind inside Posed completes after the entire batch. TickTools retries
            // with the latest session when the old driver has released the router.
            if (driver.Current != null || !driver.isActiveAndEnabled) return;
            // Finger timestamps from the previous clock could otherwise suppress a release.
            input.Router.Reset();
            driver.Bind(input,Character,surface,view,Layout.Support);
            driver.SettingsApplied -= ApplySettings;
            ApplySettings(driver.AppliedSettings);
            driver.SettingsApplied += ApplySettings;
            if (correction.HasValue) driver.SetCorrection(correction.Value,gain);
            if (cloth) cloth.InitializeCarrier();
            driver.TissueCarrier = BindCloth;
            driver.BladeCarrier = BindTray;
            ReleaseTweezers();
            if (Parts != null)
            {
                driver.BladeProfile = Parts.BladeProfile;
                driver.Tweezers.UseGrips(shapeCatalog.Grips,shapeCatalog.LandingRadius);
                Parts.BindTweezers(driver.Tweezers);
            }
            // The input owns T5. A driver-only interruption also ends the old attachment.
            ReleaseNozzle();
            Nozzle = new VacuumView(this,nozzleShader);
            var activeNozzle = Nozzle;
            driver.Vacuum.Carrier = key => connected && Nozzle == activeNozzle &&
                Session.Current.Run == key.Run ? activeNozzle.Carrier(key) : null;
            suction.Bind(this);
            BindNeedle();
            ReleaseStrip();
            ReleaseFingers();
            driver.Posed -= Present;
            driver.Posed += Present;
            Session.GroupCommitted -= Committed;
            Session.GroupCommitted += Committed;
            carriers?.Observe(driver.Current,driver,Session.Timeline.ActiveSeconds);
            if (Appearance.LowDetail) carriers?.Render(driver.Current,Session.Timeline.ActiveSeconds,cloth,Blade);
            Presentation.Restore(driver.Current);
            Presentation.View = driver.View;
            if (driver.LastPose is ToolPose pose) Present(pose);
            ShowZones();
        }

        public void SetCorrection(Vector2 offsetPx, float scale)
        {
            if (!tools || !connected) return;
            driver.SetCorrection(offsetPx,scale);
            correction = offsetPx;
            gain = scale;
            Presentation.View = driver.View;
        }

        void Committed(Snapshot current)
        {
            if (current.Run != Session.Current.Run || driver.Current?.Run != current.Run) return;
            carriers?.Observe(current,driver);
        }

        TissueView Cloth
        {
            get
            {
                if (!cloth)
                {
                    cloth = GetComponent<TissueView>();
                    cloth.InitializeCarrier();
                }
                return cloth;
            }
        }

        SpatulaView Tray => Blade ??= new SpatulaView(this,input.Router,rim,metal,hair);

        bool BindCloth(PartKey key,Vector2 point,out Mount mount)
        {
            mount = default;
            return connected && key.Run == Session.Current.Run && Cloth.BindCarrier(key,point,out mount);
        }

        Mount? BindTray(PartKey key) =>
            connected && key.Run == Session.Current.Run ? Tray.BladeCarrier(key) : null;

        Pose? Receive(PartState part,Snapshot current) =>
            part.Owner == Owner.Reservoir ? Nozzle?.Receive(part,current) : carriers.Receive(part,current);

        void ReleaseNozzle()
        {
            if (Nozzle == null) return;
            suction.Unbind();
            Nozzle.Dispose();
            Nozzle = null;
        }

        void Present(ToolPose pose)
        {
            // GestureInput may drain the last cancellation after the scene camera is gone.
            if (!view || !surface || !connected || pose.Run != Session.Current.Run) return;
            Presentation.View = driver.View;
            Presentation.Apply(pose,driver.Current);
        }

        void DisconnectTools()
        {
            ReleaseNeedle();
            if (zoneLabel) zoneLabel.transform.parent.gameObject.SetActive(false);
            if (driver)
            {
                if (driver.Vacuum) driver.Vacuum.Carrier = null;
                driver.SettingsApplied -= ApplySettings;
                driver.Posed -= Present;
                driver.Unbind();
            }
            Session.GroupCommitted -= Committed;
            Presentation.Hide();
            ReleaseFingers();
            ReleaseStrip();
            ReleaseTweezers();
            ReleaseNozzle();
        }

        void PresentTweezers(in ToolPose pose,in Snapshot current)
        {
            if (Parts == null) return;
            if (pose.Tool != ToolCode.Tweezers)
            {
                if (jaws.HasValue || tweezers?.Visible == true) HideTweezers(current.Run);
                return;
            }
            if (pose.Valid)
            {
                if (pose.Key is not PartKey key || key.Run != current.Run ||
                    !Session.TryRead(key,out var part) || !part.Linked && part.Owner != Owner.Jaws ||
                    pose.Points.Length < 4 || pose.Factors.Length < 4) return;
                jaws = pose;
                Parts.Grip(pose);
                return;
            }

            // Ended emits an invalid sample even when the last carry movement
            // and release occurred within one input batch.
            if (jaws is ToolPose last && driver.Tweezers.ReleasePose is ToolPose released &&
                released.Key is PartKey k && last.Key is PartKey previous && previous.Equals(k) &&
                released.At >= last.At && released.Run == current.Run)
            {
                tweezers ??= new TweezersView(this,metal);
                tweezers.Apply(carriers.Transfer(released,released.At),current);
            }
            else if (jaws is ToolPose linked && linked.Key is PartKey keyBeforeLoss &&
                Session.TryRead(keyBeforeLoss,out var remaining) && remaining.Linked)
            {
                // All samples of a slip can arrive before the first render tick.
                // Open from the last accepted section even if it was never drawn.
                tweezers ??= new TweezersView(this,metal);
                tweezers.Apply(linked,current);
            }
            jaws = null;
            carriers.Hold(null);
            Parts.Grip(pose);
            tweezers?.Apply(pose,current);
        }

        void RenderTweezers(Snapshot snapshot,double active,bool selected)
        {
            if (!selected)
            {
                if (jaws.HasValue || tweezers?.Visible == true) HideTweezers(snapshot.Run);
                return;
            }
            if (jaws is ToolPose grip)
            {
                if (grip.Key is not PartKey key || key.Run != snapshot.Run ||
                    !Session.TryRead(key,out var state) || !state.Linked && state.Owner != Owner.Jaws)
                {
                    HideTweezers(snapshot.Run);
                    return;
                }
                var pose = state.Linked ? grip : carriers.Transfer(grip,active);
                carriers.Hold(pose);
                tweezers ??= new TweezersView(this,metal);
                tweezers.Apply(pose,snapshot);
            }
            if (tweezers == null) return;
            tweezers.Render();
            TipShadows(tweezers.Visible);
        }

        void TipShadows(bool visible)
        {
            if (!skin) return;
            static Vector4 Pad(Vector3 p) => new(p.x,p.y,p.z,1);
            skin.SetVector("_JawLeft",visible ? Pad(tweezers.Left) : Vector4.zero);
            skin.SetVector("_JawRight",visible ? Pad(tweezers.Right) : Vector4.zero);
        }

        void HideTweezers(long run)
        {
            jaws = null;
            carriers?.Hold(null);
            Parts?.Grip(null);
            tweezers?.Clear(run);
            TipShadows(false);
        }

        void ReleaseTweezers()
        {
            Parts?.BindTweezers(null);
            HideTweezers(Session.Current.Run);
            tweezers?.Dispose();
            tweezers = null;
        }

        public bool SelectZone(string zone)
        {
            if (!tools || orbit == null || !orbit.Select(zone)) return false;
            input.Router.SetMode(GestureMode.Camera);
            ShowZones();
            return true;
        }

        void IToolView.Apply(in ToolPose pose, in Snapshot current)
        {
            // Consume each section synchronously, including breaks and the last section
            // of a released stroke. Only tessellation waits for the render tick.
            if (pose.Tool == ToolCode.Loop || loopContact.HasValue)
            {
                loopContact = pose.Valid && pose.Tool == ToolCode.Loop ? pose : null;
                rimDirty = true;
            }
            if (pose.Tool == ToolCode.Tissue) Cloth.Apply(pose,current);
            if (pose.Tool == ToolCode.Spatula) Tray.Apply(pose,current);
            if (pose.Tool == ToolCode.Vacuum)
            {
                suction.Apply(pose);
                Nozzle?.Apply(pose,current);
            }
            else suction.Reset();
            PresentNeedle(pose,current);
            PresentTweezers(pose,current);
            PresentStrip(pose,current);
            if (pose.Tool == ToolCode.Fingers && pose.Valid)
                Fingers ??= new FingerPairView(this,hair,fingerShader,fingerRings);
            Fingers?.Apply(pose,current);
            carriers?.Apply(pose);
        }

        void IToolView.Clear(long run)
        {
            if (Presentation.Current?.Run != run) return;
            loopContact = null;
            rimDirty = false;
            if (cloth) cloth.Clear(run);
            Blade?.Clear(run);
            suction.Reset();
            Nozzle?.Clear(run);
            HideStrip();
            HideTweezers(run);
            Fingers?.Clear(run);
            HideNeedle(run);
            carriers?.Hide(run);
            touching = wire.enabled = false;
            Pressure = 0;
            point = axis = default;
            Draw();
        }

        void TickTools(float seconds)
        {
            UpdateProfileControls();
            if (!driver || !driver.isActiveAndEnabled || !view || !surface)
            {
                if (driver) driver.SettingsApplied -= ApplySettings;
                if (Presentation.LastPose.HasValue) Presentation.Hide();
                ReleaseNeedle();
                ReleaseFingers();
                ReleaseStrip();
                ReleaseTweezers();
                ReleaseNozzle();
                return;
            }
            if (driver.Current == null)
            {
                Presentation.Hide();
                ConnectTools();
            }
            if (driver.Current?.Run != Session.Current.Run) return;
            if (orbit.Zone != Character.ActiveZoneId) SelectZone(Character.ActiveZoneId);
            if (input.Router.Mode == GestureMode.Camera) orbit.Move(seconds);
            else orbit.Stop();
            Presentation.View = driver.View;
            Presentation.Restore(driver.Current);
            bool selected = input.Router.Mode == GestureMode.Tool;
            var tool = input.Router.SelectedTool;
            if (!selected || tool != ToolKind.Loop) loopContact = null;
            if (rimDirty || touching && !loopContact.HasValue)
            {
                touching = loopContact is ToolPose pose && rim.Fit(pose);
                wire.enabled = touching;
                if (touching)
                {
                    point = loopContact.Value.Center;
                    axis = loopContact.Value.Normal;
                    Pressure = loopContact.Value.Factors[2] * Appearance.Compliance;
                }
                else if (tool != ToolKind.Loop || !selected || Appearance.Elasticity >= .5f)
                    Pressure = 0;
                rimDirty = false;
                Draw();
            }
            if (!touching && Pressure > 0)
            {
                float tau = .08f * (.5f - Appearance.Elasticity);
                Pressure = selected && tool == ToolKind.Loop && tau > 0 ? Pressure * Mathf.Exp(-seconds/tau) : 0;
                if (Pressure < .0005f) Pressure = 0;
                Draw();
            }

            carriers?.Retry(driver);
            var snapshot = driver.Current;
            double active = Session.Timeline.ActiveSeconds;
            if (cloth) cloth.Advance(seconds,active,selected && tool == ToolKind.Tissue,snapshot);
            Blade?.Advance(seconds,active,selected && tool == ToolKind.Spatula,snapshot);
            bool pumping = selected && tool == ToolKind.Vacuum;
            suction.Render(active,pumping);
            Nozzle?.Advance(active,pumping,snapshot);
            RenderNeedle(snapshot,active,selected && tool == ToolKind.VidalNeedle);
            RenderTweezers(snapshot,active,selected && tool == ToolKind.Tweezers);
            if (cloth && selected && tool == ToolKind.Tissue) Parts?.Wipe(cloth);
            RenderStrip(snapshot);
            Fingers?.Render(seconds,snapshot,selected && tool == ToolKind.Fingers);
            carriers?.Render(snapshot,active,cloth,Blade);
        }

        internal float VacuumLift(Vector3 point,Vector3 normal) => suction.Lift(point,normal);

        // Only the visible field relaxes. The driver has already applied the target's
        // radial weight and K3 is authoritative for both its path and its owner.
        sealed class SuctionField
        {
            static readonly int Dome = Shader.PropertyToID("_Vacuum");
            static readonly int Axis = Shader.PropertyToID("_VacuumAxis");
            static readonly int Tangent = Shader.PropertyToID("_VacuumTangent");
            readonly System.Collections.Generic.List<Material> receivers = new();
            static readonly int Root = Shader.PropertyToID("_VacuumRoot");
            readonly System.Collections.Generic.List<Renderer> anchored = new();
            Material face;
            SkinAppearance appearance;
            Vector3 center, normal, tangent;
            double stamp;
            float height, desired, mask;
            bool seated;

            public void Bind(LoopView loop)
            {
                stamp = loop.Session.Timeline.ActiveSeconds;
                face = loop.skin;
                appearance = loop.Appearance;
                Texture2D forehead = null;
                foreach (var zone in loop.Character.Zones)
                    if (zone.Id == "forehead") forehead = zone.Mask;
                face.SetTexture("_ForeheadMask",forehead);
                face.SetFloat("_ForeheadEnabled",forehead ? 1 : 0);
                receivers.Add(face);
                receivers.Add(loop.hair);
                // SkinParts uses one material for attached bodies and a separate one
                // for translucent flakes, including background-only sites.
                if (loop.Parts != null)
                {
                    receivers.Add(loop.Parts.Material);
                    // SitePose otherwise samples pressure under each tip vertex.
                    // Give each rigid extractable body the same rest anchor used
                    // by VacuumView.Start at the ownership boundary.
                    var block = new MaterialPropertyBlock();
                    foreach (var body in loop.Parts.Bodies)
                    {
                        if (body.State.Kind is not (1 or 9)) continue;
                        var p = loop.Site(body.State.Key.Id).Position;
                        block.SetVector(Root,new Vector4(p.x,p.y,p.z,1));
                        body.Renderer.SetPropertyBlock(block);
                        anchored.Add(body.Renderer);
                    }
                    foreach (var r in loop.GetComponentsInChildren<MeshRenderer>())
                    {
                        var m = r.sharedMaterial;
                        if (m && m.shader == face.shader && m.GetFloat("_Part") == 6 && !receivers.Contains(m))
                            receivers.Add(m);
                    }
                }
                Write();
            }

            public void Unbind()
            {
                Reset();
                if (face)
                {
                    face.SetFloat("_ForeheadEnabled",0);
                    face.SetTexture("_ForeheadMask",null);
                }
                face = null;
                receivers.Clear();
                foreach (var body in anchored)
                    if (body) body.SetPropertyBlock(null);
                anchored.Clear();
            }

            void Integrate(double at)
            {
                if (at <= stamp) return;
                double tau = desired > height ? .045 * appearance.Compliance : .075 * appearance.RecoveryTime;
                height = desired + (height-desired)*(float)System.Math.Exp((stamp-at)/tau);
                stamp = at;
            }

            public void Apply(in ToolPose pose)
            {
                Integrate(pose.At);
                seated = pose.Valid && pose.Points.Length >= 24 && pose.Factors.Length >= 6;
                if (!seated)
                {
                    desired = 0;
                    return;
                }
                if ((center-pose.Center).sqrMagnitude > .003f*.003f) height = 0;
                center = pose.Center;
                normal = pose.Normal;
                tangent = pose.Tangent;
                mask = pose.Factors[5];
                desired = .00048f * pose.Factors[1] * appearance.Compliance;
            }

            public void Render(double active,bool selected)
            {
                if (!selected) { Reset(); return; }
                Integrate(active);
                if (!seated && height < 1e-7f) { Reset(); return; }
                Write();
            }

            public void Reset()
            {
                if (normal == Vector3.zero) return;
                center = normal = tangent = default;
                desired = height = mask = 0;
                seated = false;
                Write();
            }

            void Write()
            {
                foreach (var m in receivers)
                {
                    if (!m) continue;
                    m.SetVector(Dome,new Vector4(center.x,center.y,center.z,height));
                    m.SetVector(Axis,new Vector4(normal.x,normal.y,normal.z,seated ? 1 : 0));
                    m.SetVector(Tangent,new Vector4(tangent.x,tangent.y,tangent.z,mask));
                }
            }

            public float Lift(Vector3 p,Vector3 n)
            {
                if (normal == Vector3.zero) return 0;
                static float K(float x) { float k = Mathf.Max(0,1-x*x); return k*k; }
                static float Ease(float a,float b,float x) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
                var d = (p-center)*1000;
                float z = Vector3.Dot(d,normal);
                d -= z*normal;
                float radius = d.magnitude;
                if (radius >= 3.36f) return 0;
                float phase = Mathf.Atan2(Vector3.Dot(d,Vector3.Cross(normal,tangent)),
                    Vector3.Dot(d,tangent))*12/Mathf.PI;
                if (phase < 0) phase += 24;
                int first = Mathf.FloorToInt(phase);
                int Bit(int i) => ((int)mask >> (i%24)) & 1;
                float seal = Mathf.SmoothStep(Bit(first),Bit(first+1),phase-first);
                float fade = Ease(.45f,.7f,Vector3.Dot(n,normal))*(1-Ease(.65f,1.15f,Mathf.Abs(z)));
                float lift = height*K(radius/3)*(1-(1-seal)*Ease(.85f,2.7f,radius));
                return fade*(lift-(seated ? .000045f*seal*K((radius-3)/.36f) : 0));
            }
        }

        Text errorLabel, zoneLabel;
        Transform diagnosticPanel;

        void UpdateProfileControls()
        {
            bool expanded = diagnosticPanel && diagnosticPanel.gameObject.activeInHierarchy;
            if (zoneLabel)
            {
                var panel = zoneLabel.transform.parent.gameObject;
                bool visible = connected && !expanded;
                if (panel.activeSelf != visible) panel.SetActive(visible);
            }
            if (errorLabel && ProfileError != null)
            {
                var rect = (RectTransform)errorLabel.transform.parent;
                rect.anchoredPosition = new Vector2(0,expanded ? -242 : -64);
            }
        }

        bool Refuse(int id,string reason)
        {
            ProfileError = $"ID {id} · {reason}";
            if (!errorLabel) errorLabel = Panel("Profile Error",0,-64,358,68);
            errorLabel.transform.parent.gameObject.SetActive(true);
            errorLabel.text = "Профиль не загружен\n"+ProfileError;
            UpdateProfileControls();
            return false;
        }

        void ShowZones()
        {
            if (!zoneLabel)
            {
                zoneLabel = Panel("Face Zones",-58,-10,242,44);
                var diagnostics = input.GetComponentInChildren<LoopDiagnostics>();
                if (diagnostics) diagnosticPanel = diagnostics.transform.Find("Diagnostics Panel");
                Arrow(-1,"<");
                Arrow(1,">");
            }
            UpdateProfileControls();
            zoneLabel.text = orbit.Zone switch
            {
                "nose" => "Нос", "left-cheek" => "Левая щека", "right-cheek" => "Правая щека",
                "forehead" => "Лоб", "glabella" => "Межбровье",
                "chin" => "Подбородок", "jaw" => orbit.RightJaw ? "Челюсть справа" : "Челюсть слева", _ => orbit.Zone
            };

            void Arrow(int step,string glyph)
            {
                var arrow = Instantiate(zoneLabel,zoneLabel.transform.parent);
                arrow.name = step < 0 ? "Previous Zone" : "Next Zone";
                arrow.rectTransform.sizeDelta = new Vector2(48,44);
                arrow.rectTransform.anchoredPosition = new Vector2(97*step,0);
                arrow.text = glyph;
                arrow.fontSize = 23;
                arrow.raycastTarget = true;
                var button = arrow.gameObject.AddComponent<Button>();
                button.targetGraphic = arrow;
                button.onClick.AddListener(() =>
                {
                    if (!tools || orbit == null || !orbit.Step(step)) return;
                    input.Router.SetMode(GestureMode.Camera);
                    ShowZones();
                });
            }
        }

        Text Panel(string title,float x,float y,float w,float h)
        {
            var root = input.GetComponentInChildren<Canvas>().transform.Find("Safe Area");
            var panel = new GameObject(title,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
            panel.transform.SetParent(root,false);
            var rect = panel.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f,1);
            rect.sizeDelta = new Vector2(w,h);
            rect.anchoredPosition = new Vector2(x,y);
            panel.color = new Color32(27,44,61,237);
            panel.raycastTarget = false;
            var label = new GameObject("Label",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect,false);
            label.rectTransform.sizeDelta = new Vector2(w-(h==44 ? 96 : 12),h);
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = 16;
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = 16;
            label.raycastTarget = false;
            return label;
        }

        void RemoveProfileControls()
        {
            if (zoneLabel) Free(zoneLabel.transform.parent.gameObject);
            if (errorLabel) Free(errorLabel.transform.parent.gameObject);
        }
    }
}
