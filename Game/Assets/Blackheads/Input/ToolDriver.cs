using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Knot = Blackheads.Gestures.ToolPath.Knot;

namespace Blackheads.Gestures
{
    // Only the scene owner can rebuild all presentation objects holding the old Run.
    public interface ISessionScene
    {
        Action RestartFor(MeshCollider surface, CharacterSession current);
    }

    // One owner for all ToolsV2 contacts. The prefab stays dormant in DiagnosticV1.
    [DisallowMultipleComponent]
    public sealed class ToolDriver : MonoBehaviour
    {
        readonly Dictionary<ToolCode, IToolHandler> handlers = new();
        readonly HashSet<PartKey> loads = new();
        readonly List<ToolPose> poses = new();
        GestureInput input;
        CharacterSession character;
        MeshCollider restSurface;
        SessionSettingsView settingsView;
        bool starting;
        Camera cameraView;
        Transform head;
        SupportQuery support;
        ToolPath path;
        LoopSession loop;
        TissueStroke tissue;
        SpatulaStroke blade;
        public TweezersInput Tweezers { get; private set; }
        public StripInput Strip { get; private set; }
        public FingerPairInput Fingers { get; private set; }
        public VacuumInput Vacuum { get; private set; }
        AudioSource slide;
        float slideForce;
        public Func<PartState, Shape, Vector3, BladeSection> BladeProfile { get; set; }
        public Func<PartKey, Mount?> BladeCarrier { get; set; }
        // F9 can veto a candidate if a moving body, grip or the rendered tip hides the apex.
        Func<ToolPose, bool> needleClear;
        public Func<ToolPose, bool> NeedleClear
        {
            get => needleClear;
            set
            {
                needleClear = value;
                // ConnectTools installs the needle last, also on a same-frame
                // reconnect. Do not adopt a later override as part of the proof.
                if (value != null && boundScene == null && input && !input.ReplayOverlay &&
                    BladeCarrier != null && TissueCarrier != null && Vacuum?.Carrier != null && FaceScene != null)
                    boundScene = SceneHandlers();
            }
        }
        TissueRustle rustle;
        float tissueTravel, tissueSeconds;
        Vector2 offset;
        float gain = 1;
        double through, watermark;
        bool closed, advancing, unbindRequested, disconnecting;
        ViewSample? recorded;
        Knot? held, travelStart;
        bool probe, restoreMerging, fixedCorrection;
        ScreenOrientation orientation;

        public delegate bool BindCarrier(PartKey key, Vector2 sheetM, out Mount mount);
        public BindCarrier TissueCarrier { get; set; }
        public event Action<ToolPose> Posed;
        public event Action<SkinSettings> SettingsApplied;
        public CharacterSession Character => character;
        public SkinSettings AppliedSettings => character?.AppliedSettings ?? SkinSettings.Default;
        public ToolPose? LastPose { get; private set; }
        public Snapshot Current => loop?.Current;
        public ViewSample View => new(cameraView.worldToCameraMatrix, cameraView.projectionMatrix,
            head.localToWorldMatrix, cameraView.pixelRect, Screen.safeArea, Screen.dpi, offset, path?.PairGain ?? gain);

        public PreparedSession Prepared => character?.Prepared;
        internal IFaceSessionScene FaceScene =>
            input && restSurface && input.GetComponent<IFaceSessionScene>() is { } scene &&
            scene.Owns(restSurface,character,cameraView) ? scene : null;
        PreparedSession pending;
        CharacterSession replacing, deferredRestart;
        object boundScene;

        object SceneHandlers() => (BladeProfile,BladeCarrier,NeedleClear,Vacuum?.Carrier,
            Tweezers?.PadClear,Tweezers?.SeatClear,Tweezers?.Profile,TissueCarrier);

        internal bool SceneChanged => customHandlers || Strip?.Contact!=null || Strip?.Profile!=null ||
            !Equals(boundScene,SceneHandlers());

        internal (bool Fixed,Vector2 Offset,float Gain) Correction =>
            fixedCorrection ? (true,offset,gain) : (false,Vector2.zero,1f);
        internal bool HasSceneGeometry => Geometry!=null ? SceneChanged :
            customHandlers || Strip?.Contact!=null || Strip?.Profile!=null ||
            BladeProfile!=null || BladeCarrier!=null || NeedleClear!=null ||
            Vacuum?.Carrier!=null || Tweezers?.PadClear!=null || Tweezers?.SeatClear!=null ||
            TissueCarrier!=null || Tweezers?.Profile!=null;
        bool customHandlers;
        internal SupportQuery Support => support;
        internal FaceRouteProbe Geometry { get; private set; }

        internal void BindGeometry(FaceRouteProbe geometry)
        {
            Geometry = geometry;
            geometry.Bind(this);
            boundScene = SceneHandlers();
            loop.TransitionRecorded += LandReleased;
        }

        void LandReleased(Transition change,Snapshot snapshot,Feedback feedback) =>
            Geometry.LandReleased(this,change);
        internal GestureInput Input => input;
        public MeshCollider Rest => restSurface;
        internal Camera Camera => cameraView;
        internal string LastRejection { get; private set; }
        // A replay with a real palette still advances exclusively via AdvanceTo.
        // Capturing a normal session never changes its clock.
        internal bool UseReplayClock { get; set; }
        internal double Now => UseReplayClock || input.ReplayOverlay ? through : Math.Max(through, input.ActiveTime);
        internal bool InViewport(Vector2 px) => cameraView && cameraView.pixelRect.Contains(px) && Screen.safeArea.Contains(px);
        internal bool Routes(ToolKind kind) => !probe || kind is not (ToolKind.Loop or ToolKind.Tissue);

        public static ToolCode Code(ToolKind kind) => kind switch
        {
            ToolKind.Loop => ToolCode.Loop,
            ToolKind.Tissue => ToolCode.Tissue,
            ToolKind.Spatula => ToolCode.Spatula,
            ToolKind.Vacuum => ToolCode.Vacuum,
            ToolKind.Tweezers => ToolCode.Tweezers,
            ToolKind.Strip => ToolCode.Strip,
            ToolKind.Fingers => ToolCode.Fingers,
            ToolKind.VidalNeedle => ToolCode.VidalNeedle,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        public void Bind(GestureInput input, CharacterSession character, MeshCollider rest,
            Camera camera, SurfacePackage package) => Bind(input,character,rest,camera,package,null);

        internal void Bind(GestureInput input, CharacterSession character, MeshCollider rest,
            Camera camera, SurfacePackage package, SupportQuery replaySurface)
        {
            if (!input || !camera || !rest || character?.Loop == null || character.Router != input.Router ||
                package == null || character.Layout.Support?.SupportHash != package.SupportHash ||
                rest.sharedMesh != package.Rest) throw new ArgumentException("Expected one matching ToolsV2 run.");
            Connect(input, character.Loop, rest.transform, camera);
            this.character = character;
            restSurface = rest;
            support = replaySurface ?? new SupportQuery(rest, package);
            SetHandler(ToolCode.Loop, new LoopContact(input, rest, camera));
            tissue = new TissueStroke(loop, rest, camera, input, support, package.Geometry);
            SetHandler(ToolCode.Tissue, tissue);
            blade = new SpatulaStroke(character, rest, camera, input, this, support);
            SetHandler(ToolCode.Spatula, blade);
            Vacuum = VacuumInput.Bind(input,character,rest,camera);
            SetHandler(ToolCode.Vacuum,Vacuum);
            Tweezers = new TweezersInput(input, character, rest, camera, support);
            SetHandler(ToolCode.Tweezers, Tweezers);
            Strip = new StripInput(input,character,rest,camera,support,this);
            SetHandler(ToolCode.Strip,Strip);
            Fingers = new FingerPairInput(input,rest,camera);
            SetHandler(ToolCode.Fingers,Fingers);
            SetHandler(ToolCode.VidalNeedle,new VidalNeedleInput(input,rest,camera,this));
            loop.AudioStopped += SilenceBlade;
            loop.AudioStopped += SilenceTissue;
            settingsView = input.GetComponent<SessionSettingsView>();
            if (settingsView) settingsView.Bind(this, input, character.Loop);
            // LoopView installs F3 handlers and CarrierSlots after Bind. It is
            // the sole owner of ordinary landings in the live Face02 scene.
            if (Prepared!=null && Prepared.Probe.Scene==null) BindGeometry(Prepared.Probe);
            RecordZone(character.ActiveZoneId);
        }

        public int Forecast(in SkinSettings settings) =>
            settings.Valid ? character?.Template?.Forecast(settings) ?? 0 : 0;

        public bool TryStart(in SkinSettings settings, out Validation result) =>
            TryStart(settings,character?.Template,out result);

        internal bool TryStart(in SkinSettings settings, SessionLayout layout, out Validation result)
        {
            result = new Validation(0, "settings");
            if (!settings.Valid) return false;
            if (starting || advancing || disconnecting || unbindRequested || loop?.IsPublishing==true ||
                character?.Template == null || layout == null ||
                !input || !restSurface || !restSurface.enabled || !cameraView ||
                !restSurface.sharedMesh || restSurface.sharedMesh != character.Layout.RestMesh)
            {
                result = new Validation(0, "profile unavailable");
                return false;
            }
            starting = true;
            try
            {
                var previous = character;
                // Bind may reload the menu that owns the input struct.
                var requested = settings;
                var restart = input.GetComponent<ISessionScene>()?.RestartFor(restSurface, previous);
                if (layout.Face!=null && restart!=null && FaceScene is { } scene &&
                    (previous.Template.Empty || Prepared?.Probe.Scene==scene) && !SceneChanged)
                {
                    result = layout.Prepare(requested,this,out _,out var candidate);
                    if (!result.Valid) return false;
                    if (!ApplyScene(previous,scene,candidate,out var refusal))
                    {
                        result = refusal;
                        return false;
                    }
                }
                else if (BladeProfile != null || restart != null && (!previous.Template.Empty || layout.Face != null) ||
                    layout.Face!=null && HasSceneGeometry)
                {
                    result = new Validation(0, "presentation owns layout");
                    return false;
                }
                else if (restart != null)
                {
                    // LoopView.TryOpenTools runs K7 for the empty stage 7 profile and
                    // verifies the camera before disconnecting any of the current views.
                    restart();
                    if (character == null || character == previous)
                    {
                        result = new Validation(0, "scene restart refused");
                        return false;
                    }
                    result = new Validation(Array.Empty<Route>());
                }
                else
                {
                    result = layout.Prepare(requested, this, out var next, out _);
                    if (!result.Valid) return false;
                    if (previous != character || next.Layout.Support.SupportHash != previous.Layout.Support.SupportHash)
                    {
                        result = new Validation(0, "profile changed");
                        return false;
                    }
                    next.AppliedSettings = requested;
                    Install(next);
                }
                character.AppliedSettings = requested;
                if (settingsView) settingsView.Applied(requested);
                SettingsApplied?.Invoke(requested);
                return true;
            }
            finally { starting = false; }
        }

        // Only the synchronous transaction which just completed K7 can grant
        // this permission, both before staging and immediately before commit.
        public bool CanBindCandidate(PreparedSession candidate, GestureRouter router, MeshCollider rest)
        {
            if (candidate == null || pending != candidate || !starting || replacing != character ||
                !isActiveAndEnabled || !input || !input.isActiveAndEnabled || input.Router != router ||
                router.Driver != this || !rest || rest != restSurface || !rest.enabled || !rest.sharedMesh ||
                advancing || disconnecting || unbindRequested || loop.IsPublishing || SceneChanged ||
                !Correction.Equals(candidate.Correction) || candidate.Probe.Scene == null ||
                candidate.Probe.Scene != FaceScene) return false;
            var next = candidate.Session;
            return next != character && next.Prepared == candidate && next.Router == router &&
                next.Loop.Current.Run == candidate.Run && next.Loop.LayoutSeed == candidate.Seed &&
                next.AppliedSettings.Equals(candidate.Settings) && next.Layout.RestMesh == rest.sharedMesh &&
                next.Layout.Support.Rest == rest.sharedMesh && character.Layout.RestMesh == rest.sharedMesh &&
                next.Layout.Support.SupportHash == character.Layout.Support.SupportHash &&
                next.Template.Owns(candidate);
        }

        bool ApplyScene(CharacterSession previous, IFaceSessionScene scene, PreparedSession candidate,
            out Validation refusal)
        {
            refusal = new Validation(0,"scene changed");
            if (previous != character || candidate?.Probe.Scene != scene) return false;
            replacing = previous;
            pending = candidate;
            IPreparedPresentation presentation = null;
            try
            {
                if (!scene.TryPrepareSession(candidate,out presentation,out int id,out string reason))
                {
                    refusal = new Validation(id,reason);
                    return false;
                }
                if (presentation == null || !CanBindCandidate(candidate,input.Router,restSurface)) return false;
                presentation.Commit();
                if (character != candidate.Session || loop != candidate.Session.Loop ||
                    Current.Run != candidate.Run || FaceScene != scene ||
                    input.GetComponentInChildren<LoopDiagnostics>(true)?.Session != loop)
                    throw new InvalidOperationException("Face02 did not bind the prepared session.");
                return true;
            }
            catch (InvalidOperationException e) when (character == previous && input && input.Router.Driver == this)
            {
                refusal = new Validation(0,e.Message);
                return false;
            }
            finally
            {
                pending = null;
                replacing = null;
                presentation?.Dispose();
            }
        }

        public bool RestartFromOriginalPool()
        {
            if (Prepared == null || !input || !isActiveAndEnabled) return false;
            if (advancing || starting || disconnecting || unbindRequested || loop.IsPublishing)
            {
                // A restart from Posed or GroupCommitted must wait until the
                // entire batch has drained. Coalesce only for this same run.
                deferredRestart = character;
                return true;
            }
            return TryStart(AppliedSettings,character.Template,out _);
        }

        void Install(CharacterSession next)
        {
            var source = input;
            var rest = restSurface;
            var camera = cameraView;
            var pose = Posed;
            var tissueMount = Geometry==null ? TissueCarrier : null;
            var tray = Geometry==null ? BladeCarrier : null;
            var reservoir = Geometry==null ? Vacuum.Carrier : null;
            var clear = NeedleClear;
            var correction = (fixedCorrection, offset, gain);
            var sound = loop.SoundEnabled;
            var haptics = loop.HapticsEnabled;
            var diagnostics = source.GetComponentInChildren<LoopDiagnostics>(true);
            source.Router.Reset();
            Unbind();
            if (diagnostics) diagnostics.EndEpisode();
            Bind(source, next, rest, camera, next.Layout.Support);
            if (correction.fixedCorrection) SetCorrection(correction.offset, correction.gain);
            Posed = pose;
            if (Prepared==null)
            {
                TissueCarrier = tissueMount;
                BladeCarrier = tray;
                Vacuum.Carrier = reservoir;
            }
            NeedleClear = clear;
            loop.SoundEnabled = sound;
            loop.HapticsEnabled = haptics;
            if (diagnostics) diagnostics.Bind(loop);
            if (source.TryGetComponent<LoopFeedback>(out var feedback)) feedback.Bind(loop);
        }

        internal void BindProbe(GestureInput source, LoopSession session, Transform surface,
            Camera camera, IToolHandler handler)
        {
            Connect(source, session, surface, camera, calibration: true);
            foreach (ToolKind kind in Enum.GetValues(typeof(ToolKind)))
                if (Routes(kind)) SetHandler(Code(kind), handler);
        }

        void Connect(GestureInput source, LoopSession session, Transform surface, Camera camera, bool calibration = false)
        {
            if (input || source.Router.Driver) throw new InvalidOperationException("Unbind the previous run first.");
            // The calibration view can be hidden mid-stroke. Its legacy loop and tissue
            // keep ownership until release, while their hit history is reset by the view.
            probe = calibration;
            if (Routes(source.Router.SelectedTool)) source.Router.Cancel();
            input = source;
            head = surface;
            cameraView = camera;
            loop = session;
            through = Math.Max(loop.Timeline.ActiveSeconds, loop.Current.At);
            input.ClearPresses();
            input.StartClock(through);
            closed = through > 0;
            watermark = through;
            path = new ToolPath(input);
            input.Router.Driver = this;
            LastRejection = null;
            if (input.ReplayOverlay) return;
            InputSystem.onBeforeUpdate += BeforeInput;
            input.AddPalette();
            restoreMerging = !InputSystem.settings.disableRedundantEventsMerging;
            InputSystem.settings.disableRedundantEventsMerging = true;
        }

        public void SetHandler(ToolCode tool, IToolHandler handler)
        {
            if (path.Active || path.Pending.Count != 0) throw new InvalidOperationException("Active capture.");
            if (handler==null) throw new ArgumentNullException(nameof(handler));
            if (handlers.TryGetValue(tool,out var original) && !ReferenceEquals(handler,original))
                customHandlers = true;
            handlers[tool] = handler;
        }

        public void SetCorrection(Vector2 offsetPx, float gain)
        {
            if (!(gain > 0) || !float.IsFinite(gain) || !float.IsFinite(offsetPx.sqrMagnitude))
                throw new ArgumentOutOfRangeException();
            fixedCorrection = true;
            if (offset.Equals(offsetPx) && this.gain == gain) return;
            if (path?.Active == true) input.Router.Cancel(Now);
            offset = offsetPx;
            this.gain = gain;
            Record("correction", Now);
        }

        internal void RecordZone(string zone) => Record("zone", Now, zone: zone);

        internal void Record(string kind, double at, TouchSample touch = default, string zone = null)
        {
            if (kind == "miss") LastRejection = zone;
            if (kind=="tool" && input.Router.SelectedTool!=ToolKind.Strip)
                Strip?.Dismiss(at,!advancing && path.Pending.Count==0);
            if (kind=="zone") Strip?.ZoneChanged();
            if (kind == "touch" && touch.Phase == Phase.Began && !touch.Ui)
                PreparePointer(input.Router.SelectedTool, touch.Id);
            if (input && cameraView && head)
                input.Capture?.WriteInput(kind, at, input.Router, View, touch, zone);
        }

        void PreparePointer(ToolKind kind, int id)
        {
            if (fixedCorrection || path.Active || probe) return;
            bool raised = kind == ToolKind.Loop && handlers[ToolCode.Loop] is LoopContact ||
                kind == ToolKind.Fingers && handlers[ToolCode.Fingers] is FingerPairInput ||
                kind == ToolKind.Strip && handlers[ToolCode.Strip] is StripInput ||
                kind == ToolKind.Tweezers && handlers[ToolCode.Tweezers] is TweezersInput ||
                kind == ToolKind.VidalNeedle && handlers[ToolCode.VidalNeedle] is VidalNeedleInput;
            offset = id >= 0 && raised && input.Router.Mode == GestureMode.Tool
                ? LoopContact.Offset(cameraView.pixelRect, Screen.dpi) : Vector2.zero;
        }

        internal bool Begin(ToolKind kind, int id, Vector2 px, double at)
        {
            PreparePointer(kind, id);
            if (!path.Active) orientation = Screen.orientation;
            return !Stale(at) && handlers.TryGetValue(Code(kind),out var handler) &&
                path.Begin(Code(kind),id,px,at,View,handler as FingerPairInput,fixedCorrection);
        }

        bool Stale(double at) => !probe && (closed && (at < through || SameStamp(at, through)) ||
            path.Pending.Count > 0 && at < path.Pending[^1].At);

        bool Changed => !cameraView || !head || orientation != Screen.orientation || !View.Equals(path.Frozen);

        internal bool Continue(int id, Phase phase, Vector2 px, double at, bool ui)
        {
            if (Changed || Stale(at))
            {
                Cancel(at);
                return false;
            }
            return path.Continue(id, phase, px, at, ui);
        }

        internal void Revoke(int id, double at) => path.Revoke(id, at);
        internal void CompletePrefix(int id, Vector2 px, double at, bool ui, Phase phase)
        {
            // Ended drops the active gain. A late partner on the very same
            // boundary still belongs to the captured view and its pair gain.
            if (Stale(at)) return;
            if (Changed && !(path.Pending.Count>0 && path.Pending[^1].Tool==ToolCode.Fingers &&
                Fingers!=null && orientation==Screen.orientation && offset.Equals(path.Frozen.OffsetPx) &&
                Fingers.Matches(path.Frozen,character.Layout))) return;
            path.CompletePrefix(id,px,at,ui,phase);
        }
        internal void Cancel(double at) => path.Cancel(at);
        internal void Drain() => AdvanceTo(Math.Max(Now, input.Router.ContactTime));

        internal void DrainStrip()
        {
            if (Strip!=null && (Strip.Sheet!=null || path.Pending.Exists(k=>k.Tool==ToolCode.Strip)))
                Drain();
        }

        // End at the last confirmed sample, not the arrival time of a broken recording.
        public void HistoryLost(double at)
        {
            Record("gap", at);
            input.ClearPresses();
            input.Router.Reset(through);
            path.BreakHistory(held, at);
            travelStart = null;
            tissue?.StopFlip();
            AdvanceTo(at);
        }

        internal static bool SameStamp(double a, double b) =>
            Math.Round(a * 1e9, MidpointRounding.AwayFromZero) == Math.Round(b * 1e9, MidpointRounding.AwayFromZero);

        // Events sampled during rendering can arrive at the next input update. Never close
        // through LateUpdate's wall time before that batch has reached EnhancedTouch.
        void BeforeInput()
        {
            if (UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType ==
                UnityEngine.InputSystem.LowLevel.InputUpdateType.Dynamic) watermark = input.ActiveTime;
        }

        void LateUpdate()
        {
            if (!input) return;
            if (deferredRestart != null)
            {
                var previous = deferredRestart;
                deferredRestart = null;
                if (previous == character && RestartFromOriginalPool()) return;
            }
            if (input.Capture != null && head && cameraView && !View.Equals(recorded))
            {
                recorded = View;
                Record("view", Now);
            }
            if (!probe) AdvanceTo(Math.Max(through, watermark));
        }

        public void AdvanceTo(double activeSeconds)
        {
            if (!input || advancing) return;
            advancing = true;
            slideForce = 0;
            tissueTravel = tissueSeconds = 0;
            try
            {
                Advance(activeSeconds);
                if (!input.ReplayOverlay)
                {
                    if (tissue != null) Friction();
                    if (blade != null) Slide();
                }
            }
            finally
            {
                advancing = false;
                if (unbindRequested)
                {
                    unbindRequested = false;
                    Unbind();
                }
            }
        }

        void Advance(double activeSeconds)
        {
            if (!double.IsFinite(activeSeconds) || activeSeconds < through && !SameStamp(activeSeconds, through))
                throw new ArgumentOutOfRangeException();
            activeSeconds = Math.Max(activeSeconds,through);
            // A missing collider or a different projection cannot justify a
            // stationary hold after the last confirmed sample.
            if (held is Knot lastPair && handlers[lastPair.Tool] is FingerPairInput fingersInput &&
                !fingersInput.Matches(lastPair.View,character.Layout))
            {
                loop.Timeline.BreakFingers();
                if (path.HoldsFingers) input.Router.Cancel(through);
            }
            if (path.Active && Changed) input.Router.Cancel(activeSeconds);

            // Never flush between two inputs on one K3 boundary.
            var queue = path.Pending;
            int index = 0;
            // The input boundary must include a same-stamp cancellation before
            // Submit can release a precomputed section into K3 (e.g. .1+.2 vs .3).
            while (index < queue.Count && (queue[index].At <= activeSeconds ||
                SameStamp(queue[index].At,activeSeconds)))
            {
                double at = Math.Min(queue[index].At,activeSeconds);
                bool cancel = false;
                do
                {
                    var knot = queue[index++];
                    var handler = handlers[knot.Tool];
                    if (handler is FingerPairInput && held is Knot pair && pair.Points.Length==2)
                    {
                        FingerSteps(travelStart ?? pair,knot,at);
                        travelStart = null;
                    }
                    if (handler is TweezersInput && held is Knot grip)
                    {
                        GripSteps(travelStart ?? grip, knot, at);
                        travelStart = null;
                    }
                    if (handler is LoopContact or VacuumInput)
                    {
                        // Only the last position on a zero-duration interval can start a load.
                        // Leave releases, cancellations and other contacts in their original order.
                        if (knot.Phase is Phase.Began or Phase.Moved)
                            while (index < queue.Count && SameStamp(queue[index].At, at) &&
                                queue[index].Tool == knot.Tool && queue[index].Phase == Phase.Moved &&
                                queue[index].Contacts[0].Id == knot.Contacts[0].Id) knot = queue[index++];
                        if (held is Knot start && (knot.HasTravel || handler is VacuumInput && knot.Phase == Phase.Ended))
                            Travel(travelStart ?? start, knot, handler, at);
                        travelStart = null;
                    }
                    cancel |= knot.Phase == Phase.Canceled;
                    Process(knot);
                } while (index < queue.Count && SameStamp(queue[index].At, at));
                Commit(at, cancel);
            }
            queue.RemoveRange(0, index);
            if (queue.Count>0 && held is Knot fingers && handlers[fingers.Tool] is FingerPairInput &&
                fingers.Points.Length==2 && FingerTravel(fingers,queue[0]))
            {
                travelStart ??= fingers;
                FingerSteps(travelStart.Value,queue[0],activeSeconds);
                path.HoldThrough(through);
                return;
            }
            // Grip and movement often precede this update's watermark by a few ms.
            // Allow one 30 Hz sample plus jitter on a faster display. No motion
            // or extra force is integrated during this short lookahead.
            if (queue.Count==0 && held is Knot tail && tail.Phase is Phase.Began or Phase.Moved &&
                activeSeconds-through<.05 && (handlers[tail.Tool] is StripInput && Strip.Sheet?.Held==true ||
                handlers[tail.Tool] is FingerPairInput && tail.Points.Length==2))
            {
                path.HoldThrough(through);
                return;
            }
            if (queue.Count > 0 && held is Knot pinch && handlers[pinch.Tool] is TweezersInput)
            {
                travelStart ??= pinch;
                GripSteps(travelStart.Value, queue[0], activeSeconds);
                // There is no longer any movement to interpolate after slip. A
                // landing can still be due before the next recorded touch.
                if (!Tweezers.Active && activeSeconds > through) Commit(activeSeconds,false);
                path.HoldThrough(through);
                return;
            }
            if (queue.Count > 0 && held is Knot stroke &&
                (handlers[stroke.Tool] is StripInput || stroke.Tool == ToolCode.Tissue && handlers[stroke.Tool] == tissue) &&
                (queue[0].HasTravel || queue[0].Phase == Phase.Ended) &&
                stroke.Points[0] != queue[0].Points[0] && activeSeconds > through &&
                !SameStamp(activeSeconds, through) && !SameStamp(activeSeconds, queue[0].At))
            {
                var end = queue[0];
                float t = (float)((activeSeconds - stroke.At) / (end.At - stroke.At));
                var point = Vector2.Lerp(stroke.Points[0], end.Points[0], t);
                var pixel = Vector2.Lerp(stroke.Contacts[0].Px, end.Contacts[0].Px, t);
                var touch = new TouchSample(stroke.Contacts[0].Id, Phase.Moved, pixel, activeSeconds);
                double measured = stroke.Tool==ToolCode.Strip ? activeSeconds :
                    tissue.LastSample + (end.MeasuredAt - tissue.LastSample) * t;
                Process(new Knot(stroke.Tool, stroke.View, new[] { touch }, new[] { point }, activeSeconds,
                    Phase.Moved, measuredAt:measured), preview:true);
                Commit(activeSeconds, false);
            }
            // Measure the full physical stroke once. Only publish the prefix up to this frame.
            if (queue.Count > 0 && held is Knot edge && edge.Tool == ToolCode.Spatula &&
                handlers[edge.Tool] == blade && (queue[0].HasTravel || queue[0].Phase == Phase.Ended) &&
                activeSeconds > through && !SameStamp(activeSeconds, through) && !SameStamp(activeSeconds, queue[0].At))
            {
                blade.Preview(edge, queue[0], through);
                Commit(activeSeconds, false);
                path.HoldThrough(activeSeconds);
                return;
            }
            // During replay, motion already recorded beyond this presentation frame is
            // not a hold. Keep the physical endpoints and visit each subdivision just once.
            if (queue.Count > 0 && held is Knot prior && prior.Points[0] != queue[0].Points[0] &&
                ((handlers[prior.Tool] is LoopContact && queue[0].HasTravel) ||
                 (handlers[prior.Tool] is VacuumInput && (queue[0].HasTravel || queue[0].Phase == Phase.Ended))))
            {
                travelStart ??= prior;
                Travel(travelStart.Value, queue[0], handlers[prior.Tool], activeSeconds);
                path.HoldThrough(through);
                return;
            }
            if (activeSeconds > through && !SameStamp(activeSeconds, through))
            {
                if (held is Knot last)
                {
                    var stationary = new TouchSample[last.Contacts.Length];
                    for (int i = 0; i < stationary.Length; i++)
                    {
                        var old = last.Contacts[i];
                        stationary[i] = new TouchSample(old.Id, Phase.Stationary, old.Px, activeSeconds);
                    }
                    var points = last.Points;
                    if (handlers[last.Tool] is VidalNeedleInput needle && queue.Count > 0 &&
                        queue[0].Phase is Phase.Moved or Phase.Ended)
                        points = new[] { needle.Interpolate(queue[0],activeSeconds) };
                    var hold = new Knot(last.Tool, last.View, stationary, points, activeSeconds, Phase.Stationary);
                    if (handlers[last.Tool] is TweezersInput)
                    {
                        GripSteps(last, hold, activeSeconds);
                        // A Completed listener can release at an intermediate grip step.
                        // Drain that newly queued cancellation before closing the rest of the hold.
                        if (queue.Count > 0) { Advance(activeSeconds); return; }
                    }
                    Process(hold);
                }
                Commit(activeSeconds, false);
            }
            path.HoldThrough(activeSeconds);
        }

        static bool FingerTravel(in Knot a,in Knot b) =>
            b.Tool==ToolCode.Fingers && b.Points.Length==2 &&
            (a.Points[0]!=b.Points[0] || a.Points[1]!=b.Points[1]);

        void FingerSteps(Knot start,Knot end,double until)
        {
            if (!FingerTravel(start,end) || end.At<=start.At || until<=through || SameStamp(until,through)) return;
            int count = Fingers.Steps(start.Points,end.Points);
            bool rotate = Fingers.Turn(start.Points,end.Points,out var ends);

            Knot Sample(double at)
            {
                float t = (float)((at-start.At)/(end.At-start.At));
                var contacts = new TouchSample[2];
                var points = new Vector2[2];
                for (int j=0;j<2;j++)
                {
                    contacts[j] = new TouchSample(start.Contacts[j].Id,Phase.Moved,
                        Vector2.Lerp(start.Contacts[j].Px,end.Contacts[j].Px,t),at);
                    points[j] = Vector2.Lerp(start.Points[j],end.Points[j],t);
                }
                if (rotate) Fingers.Rotate(ends,t,points);
                return new Knot(start.Tool,start.View,contacts,points,at,Phase.Moved);
            }

            for (int i=1;i<=count;i++)
            {
                double at = start.At+(end.At-start.At)*i/count;
                if (at<=through || SameStamp(at,through)) continue;
                bool last = SameStamp(at,end.At);
                if (at>until && !SameStamp(at,until))
                {
                    // Integrate on the fixed physical grid, including a loss
                    // inside the cell. Only the displayed pose uses frame time.
                    var future = last ? end : Sample(at);
                    var cell = Span(future,true);
                    MeasurePair(Fingers.Preview(cell),cell.From,until);
                    var frame = Fingers.Preview(Span(Sample(until),true));
                    poses.AddRange(frame.Poses);
                    Commit(until,false);
                    break;
                }
                if (last) break;
                Process(Sample(at));
                Commit(at,false);
                if (at>=until || SameStamp(at,until)) break;
            }
        }

        // A grip feeds extension back into tension, even on a stationary hold.
        // Keep physical endpoints across presentation frames, including a clipped Ended.
        void GripSteps(in Knot start, in Knot end, double until)
        {
            double duration = end.At - start.At;
            if (duration <= 0 || !Tweezers.Active) return;
            int steps = Tweezers.Steps(start.Points[0],end.Points[0],duration);
            int queued = path.Pending.Count;
            for (int i = 1; i <= steps && Tweezers.Active; i++)
            {
                double at = start.At + duration * i / steps;
                double deadline = Tweezers.Deadline;
                if (deadline > through && !SameStamp(through,deadline) && deadline < at && !SameStamp(at,deadline))
                {
                    at = deadline;
                    i--;
                }
                if (at > until && !SameStamp(at,until)) break;
                if (at <= through || SameStamp(through,at) || SameStamp(end.At,at)) continue;
                float t = (float)((at-start.At)/duration);
                var point = Vector2.Lerp(start.Points[0],end.Points[0],t);
                var pixel = Vector2.Lerp(start.Contacts[0].Px,end.Contacts[0].Px,t);
                var touch = new TouchSample(start.Contacts[0].Id,Phase.Moved,pixel,at);
                Process(new Knot(start.Tool,start.View,new[]{touch},new[]{point},at,Phase.Moved));
                Commit(at,false);
                if (path.Pending.Count > queued) break;
            }
        }

        void Travel(in Knot start, in Knot end, IToolHandler contact, double until)
        {
            if (start.Points[0] == end.Points[0]) return;
            int spatial = contact is VacuumInput nozzle ? nozzle.Steps(start.Points[0],end.Points[0]) :
                ((LoopContact)contact).Steps(start.Points[0],end.Points[0]);
            int steps = Math.Max(spatial,(int)Math.Min(128, Math.Ceiling((end.At - start.At) * 60)));
            for (int i = 1; i < steps; i++)
            {
                double at = start.At + (end.At - start.At) * i / steps;
                if (at > until) break;
                if (at <= through || SameStamp(through, at) || SameStamp(at, end.At)) continue;
                float t = (float)i / steps;
                Vector2 pixel = Vector2.Lerp(start.Contacts[0].Px, end.Contacts[0].Px, t);
                Vector2 point = Vector2.Lerp(start.Points[0], end.Points[0], t);
                var touch = new TouchSample(start.Contacts[0].Id, Phase.Moved, pixel, at);
                Process(new Knot(start.Tool, start.View, new[] { touch }, new[] { point }, at, Phase.Moved));
                Commit(at, false);
            }
        }

        ToolSpan Span(in Knot knot,bool preview) =>
            new(held?.At ?? knot.At,knot.At,held?.Contacts ?? Array.Empty<TouchSample>(),
                knot.Contacts,knot.View,knot.Tool,knot.Phase==Phase.Canceled,knot.Points,character,support,
                knot.Clipped,preview,knot.MeasuredAt);

        void MeasurePair(ToolFrame output,double from,double until)
        {
            // A previous presentation frame may have started this same ramp.
            if (SameStamp(from,through) && output.Travel is Drive squeeze)
            {
                loop.Timeline.MeasureFingers(from,squeeze);
                loads.Add(squeeze.Key);
            }
            if (output.LostAt is not double loss || loss>until && !SameStamp(loss,until)) return;
            if (SameStamp(loss,through)) loop.Timeline.BreakFingers();
            foreach (var drive in output.Drives)
            {
                if (loss>through && !SameStamp(loss,through)) loop.Timeline.Push(loss,drive);
                loads.Remove(drive.Key);
            }
            output.Drives = Array.Empty<Drive>();
        }

        internal Action<double> BeforeQuery;

        void Process(in Knot knot, bool preview = false)
        {
            BeforeQuery?.Invoke(through);
            bool cancel = knot.Phase == Phase.Canceled;
            bool ending = cancel || knot.Phase == Phase.Ended;
            var span = Span(knot,preview);
            var output = new ToolFrame();
            handlers[knot.Tool].Process(span, output);
            bool cloth = tissue != null && handlers[knot.Tool] == tissue;
            if (!cloth) tissue?.StopFlip();
            if (cloth)
            {
                if (ending || output.Poses.Length == 0) SilenceTissue();
                else if (output.Poses[0].Speed > 0)
                {
                    float elapsed = (float)(span.To - span.From);
                    tissueTravel += output.Poses[0].Speed * elapsed;
                    tissueSeconds += elapsed;
                }
                if (ending) poses.AddRange(output.Poses);
                else if (output.Poses.Length == 0)
                    poses.Add(new ToolPose(Current.Run, knot.At, knot.Tool, null, default, default, default,
                        null, null, 0, 0, false));
            }
            if (output.Reason != null) Record("miss", knot.At, zone: output.Reason);
            if (!probe && handlers[knot.Tool] is FingerPairInput) MeasurePair(output,span.From,knot.At);
            if (!probe && knot.Tool == ToolCode.Tweezers && output.Travel is Drive pull)
                loop.Timeline.ContinueTweezers(span.From,pull);
            if (!probe && cancel && knot.Tool==ToolCode.Tweezers && output.LostAt is double lostAt)
                foreach (var drive in output.Drives)
                    if (!drive.Valid) loop.Timeline.Push(lostAt,drive);
            if (!probe && !cancel)
            {
                if (output.Travel is Drive travel)
                {
                    if (knot.Tool == ToolCode.Loop) loop.Timeline.ContinueLoop(span.From,travel);
                    if (knot.Tool == ToolCode.Vacuum) loop.Timeline.ContinueVacuum(span.From,travel);
                }
                if (knot.Tool == ToolCode.Vacuum && output.Entry is { } entry)
                {
                    loop.Timeline.Push(entry.At,entry.Load,entry.Seat);
                    loads.Add(entry.Load.Key);
                }
                foreach (var drive in output.Drives)
                {
                    if (drive.Tool != knot.Tool || drive.Key.Run != Current.Run) continue;
                    Mount? mount = null;
                    foreach (var seat in output.Mounts)
                        if (seat.Key.Equals(drive.Key)) { mount = seat; break; }
                    double at = !drive.Valid && output.LostAt.HasValue ? output.LostAt.Value : knot.At;
                    loop.Timeline.Push(at, drive, mount);
                    if (drive.Action == ActionKind.Release || !drive.Valid) loads.Remove(drive.Key);
                    else if (drive.Action == ActionKind.Load) loads.Add(drive.Key);
                }
                if (ending)
                    foreach (var key in loads)
                        loop.Timeline.Push(knot.At, new Drive(key, knot.Tool, action: ActionKind.Release));
            }
            if (ending)
            {
                held = null;
                loads.Clear();
                if (handlers[knot.Tool] is not StripInput)
                    poses.Add(new ToolPose(Current.Run, knot.At, knot.Tool, null, default, default, default,
                        null, null, 0, 0, false));
            }
            else
            {
                held = knot;
                foreach (var pose in output.Poses)
                    if (pose.Run == Current.Run && pose.Tool == knot.Tool) poses.Add(pose);
            }
        }

        // K3 integrates each hold from its original knot and splits at every calculated deadline.
        void Commit(double at, bool cancel)
        {
            // A completion listener can switch tools inside Flush. Its cancellation
            // must not be queued at the preceding frame's already closed time.
            path.HoldThrough(at);
            int mounted = Current.Mounts.Count;
            int transitions = loop.Transitions.Count;
            tissue?.Submit(TissueCarrier, closed ? through : -1);
            blade?.Submit(at, closed ? through : -1);
            Strip?.Submit(through,at);
            if (!probe) loop.Timeline.Flush(at, cancel ? at : null);
            Strip?.Committed(at,cancel,poses);
            Tweezers?.Committed(poses);
            tissue?.Publish(poses, mounted);
            blade?.Publish(poses, transitions);
            if (Vacuum && handlers[ToolCode.Vacuum] == Vacuum)
                Vacuum.Committed(poses,transitions,cancel || unbindRequested);
            if (cancel || input.Router.SelectedTool != ToolKind.Tissue || input.Router.Mode != GestureMode.Tool)
                tissue?.StopFlip();
            else if (poses.Count == 0 && tissue?.Flip(at) is ToolPose flip) poses.Add(flip);
            through = at;
            closed = true;
            foreach (var pose in poses)
            {
                if (cancel && pose.Tool == ToolCode.VidalNeedle && pose.Valid) continue;
                var published = pose.Tool == ToolCode.Loop && !probe && handlers[pose.Tool] is LoopContact contact
                    ? contact.Committed(pose, Current) : pose;
                if (pose.Tool==ToolCode.Fingers && handlers[pose.Tool] is FingerPairInput pair)
                    published = pair.Committed(pose,loop);
                if (published.Tool == ToolCode.Spatula && blade != null)
                {
                    if (!published.Valid) slideForce = 0;
                    else if (published.Blade is SpatulaSample sample && sample.Speed > 0)
                        slideForce = sample.Force;
                }
                LastPose = published;
                input.Capture?.WritePose(published);
                Posed?.Invoke(published);
            }
            poses.Clear();
        }

        // A trailing display hold in the same frame must not silence its measured motion.
        void Friction()
        {
            if (tissueTravel <= 0 || !loop.SoundEnabled) { SilenceTissue(); return; }
            if (!rustle)
            {
                var voice = new GameObject("Tissue Rustle");
                voice.transform.SetParent(transform, false);
                rustle = voice.AddComponent<TissueRustle>();
            }
            rustle.Tick(tissueTravel, tissueSeconds, loop.SoundEnabled);
        }

        void Slide()
        {
            if (slideForce <= 0 || !loop.SoundEnabled || input.Router.SelectedTool != ToolKind.Spatula ||
                input.Router.Mode != GestureMode.Tool || unbindRequested) { SilenceBlade(); return; }
            if (!slide)
            {
                var voice = new GameObject("Blade slide");
                voice.transform.SetParent(transform, false);
                slide = voice.AddComponent<AudioSource>();
                SpatulaInput.PrepareSlide(slide);
            }
            SpatulaInput.PlaySlide(slide, slideForce);
        }

        void SilenceBlade()
        {
            slideForce = 0;
            if (!slide || slide.volume == 0) return;
            slide.volume = 0;
            slide.Stop();
        }

        void SilenceTissue()
        {
            tissueTravel = tissueSeconds = 0;
            if (rustle) rustle.Stop();
        }

        public bool Register(in LandingData landing)
        {
            if (character == null || landing.Key.Run != Current.Run || landing.FootprintM == null) return false;
            static Vector3 Local(System.Numerics.Vector3 p) => new(p.X, p.Y, p.Z);
            var contour = new Vector3[landing.FootprintM.Count];
            for (int i = 0; i < contour.Length; i++) contour[i] = Local(landing.FootprintM[i]);
            var anchor = new Anchor(landing.Triangle, Local(landing.Weights));
            var area = new Footprint(anchor, new[] { contour }, .0002f);
            if (!support.Check(area, cameraView).Valid) return false;
            var mesh = character.Layout.Support.Geometry;
            int k = anchor.Triangle * 3;
            var w = anchor.Weights;
            var p = mesh.Vertex(k) * w.x + mesh.Vertex(k + 1) * w.y + mesh.Vertex(k + 2) * w.z;
            return (p - Local(landing.PointM)).sqrMagnitude <= 1e-12f && loop.TryLand(landing);
        }

        void OnDisable() => Unbind();

        public void Unbind()
        {
            if (!input || disconnecting) return;
            // GroupCommitted and Posed may retire the view while this very batch is being published.
            if (advancing)
            {
                unbindRequested = true;
                return;
            }
            disconnecting = true;
            try { Disconnect(); }
            finally { disconnecting = false; }
        }

        void Disconnect()
        {
            if (settingsView) settingsView.Unbind(starting);
            settingsView = null;
            input.ClearPresses();
            if (Routes(input.Router.SelectedTool)) input.Router.Cancel(Now);
            bool stopping = path.Pending.Exists(k => k.Phase == Phase.Canceled);
            Drain();
            if (!probe && !stopping) loop.Timeline.Flush(through, through);
            loop.TransitionRecorded -= LandReleased;
            restSurface = null;
            Geometry = null;
            boundScene = null;
            deferredRestart = null;
            if (!input.ReplayOverlay) InputSystem.onBeforeUpdate -= BeforeInput;
            input.Router.Driver = null;
            recorded = null;
            input.RemoveToolChoices();
            if (restoreMerging) InputSystem.settings.disableRedundantEventsMerging = false;
            handlers.Clear();
            customHandlers = false;
            if (Vacuum)
            {
                Vacuum.gameObject.SetActive(false);
                Destroy(Vacuum.gameObject);
                Vacuum = null;
            }
            loop.AudioStopped -= SilenceBlade;
            SilenceBlade();
            if (slide)
            {
                Destroy(slide.clip);
                Destroy(slide.gameObject);
                slide = null;
            }
            blade = null;
            Tweezers?.Disconnect();
            Tweezers = null;
            Strip = null;
            Fingers = null;
            BladeProfile = null;
            BladeCarrier = null;
            NeedleClear = null;
            loop.AudioStopped -= SilenceTissue;
            SilenceTissue();
            tissue = null;
            TissueCarrier = null;
            Posed = null;
            LastPose = null;
            held = null;
            loads.Clear();
            travelStart = null;
            path = null;
            input = null;
            character = null;
            support = null;
            head = null;
            cameraView = null;
            loop = null;
            probe = false;
            fixedCorrection = false;
            offset = default;
            gain = 1;
        }
    }
}
