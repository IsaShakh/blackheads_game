using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Knot = Blackheads.Gestures.ToolPath.Knot;

namespace Blackheads.Gestures
{
    // One owner for all ToolsV2 contacts. The prefab stays dormant in DiagnosticV1.
    [DisallowMultipleComponent]
    public sealed class ToolDriver : MonoBehaviour
    {
        readonly Dictionary<ToolCode, IToolHandler> handlers = new();
        readonly HashSet<PartKey> loads = new();
        readonly List<ToolPose> poses = new();
        GestureInput input;
        CharacterSession character;
        Camera cameraView;
        Transform head;
        SupportQuery support;
        ToolPath path;
        LoopSession loop;
        Vector2 offset;
        float gain = 1;
        double through, watermark;
        bool closed, advancing, unbindRequested, disconnecting;
        ViewSample? recorded;
        Knot? held;
        bool probe, restoreMerging;
        ScreenOrientation orientation;

        public event Action<ToolPose> Posed;
        public ToolPose? LastPose { get; private set; }
        public Snapshot Current => loop?.Current;
        public ViewSample View => new(cameraView.worldToCameraMatrix, cameraView.projectionMatrix,
            head.localToWorldMatrix, cameraView.pixelRect, Screen.safeArea, Screen.dpi, offset, gain);

        internal double Now => Math.Max(through, input.ActiveTime);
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
            Camera camera, SurfacePackage package)
        {
            if (!input || !camera || !rest || character?.Loop == null || character.Router != input.Router ||
                package == null || character.Layout.Support?.SupportHash != package.SupportHash ||
                rest.sharedMesh != package.Rest) throw new ArgumentException("Expected one matching ToolsV2 run.");
            Connect(input, character.Loop, rest.transform, camera);
            this.character = character;
            support = new SupportQuery(rest, package);
            RecordZone(character.ActiveZoneId);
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
            InputSystem.onBeforeUpdate += BeforeInput;
            path = new ToolPath(input);
            input.Router.Driver = this;
            input.AddPalette();
            restoreMerging = !InputSystem.settings.disableRedundantEventsMerging;
            InputSystem.settings.disableRedundantEventsMerging = true;
        }

        public void SetHandler(ToolCode tool, IToolHandler handler)
        {
            if (path.Active || path.Pending.Count != 0) throw new InvalidOperationException("Active capture.");
            handlers[tool] = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public void SetCorrection(Vector2 offsetPx, float gain)
        {
            if (!(gain > 0) || !float.IsFinite(gain) || !float.IsFinite(offsetPx.sqrMagnitude))
                throw new ArgumentOutOfRangeException();
            if (offset.Equals(offsetPx) && this.gain == gain) return;
            if (path?.Active == true) input.Router.Cancel(Now);
            offset = offsetPx;
            this.gain = gain;
            Record("correction", Now);
        }

        internal void RecordZone(string zone) => Record("zone", Now, zone: zone);

        internal void Record(string kind, double at, TouchSample touch = default, string zone = null)
        {
            if (input && cameraView && head)
                input.Capture?.WriteInput(kind, at, input.Router, View, touch, zone);
        }

        internal bool Begin(ToolKind kind, int id, Vector2 px, double at)
        {
            if (!path.Active) orientation = Screen.orientation;
            return !Stale(at) && handlers.ContainsKey(Code(kind)) && path.Begin(Code(kind), id, px, at, View);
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
        internal void Cancel(double at) => path.Cancel(at);
        internal void Drain() => AdvanceTo(Math.Max(Now, input.Router.ContactTime));

        // End at the last confirmed sample, not the arrival time of a broken recording.
        public void HistoryLost(double at)
        {
            Record("gap", at);
            input.ClearPresses();
            input.Router.Reset(through);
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
            try { Advance(activeSeconds); }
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
            if (!double.IsFinite(activeSeconds) || activeSeconds < through) throw new ArgumentOutOfRangeException();
            if (path.Active && Changed) input.Router.Cancel(activeSeconds);

            // Never flush between two inputs on one K3 boundary.
            var queue = path.Pending;
            int index = 0;
            while (index < queue.Count && queue[index].At <= activeSeconds)
            {
                double at = queue[index].At;
                bool cancel = false;
                do
                {
                    var knot = queue[index++];
                    cancel |= knot.Phase == Phase.Canceled;
                    Process(knot);
                } while (index < queue.Count && SameStamp(queue[index].At, at));
                Commit(at, cancel);
            }
            queue.RemoveRange(0, index);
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
                    Process(new Knot(last.Tool, last.View, stationary, last.Points, activeSeconds, Phase.Stationary));
                }
                Commit(activeSeconds, false);
            }
            path.HoldThrough(activeSeconds);
        }

        void Process(in Knot knot)
        {
            bool cancel = knot.Phase == Phase.Canceled;
            bool ending = cancel || knot.Phase == Phase.Ended;
            var span = new ToolSpan(held?.At ?? knot.At, knot.At, held?.Contacts ?? Array.Empty<TouchSample>(),
                knot.Contacts, knot.View, knot.Tool, cancel, knot.Points, character, support);
            var output = new ToolFrame();
            handlers[knot.Tool].Process(span, output);
            if (output.Reason != null) Record("miss", knot.At, zone: output.Reason);
            if (!probe && !cancel)
            {
                foreach (var drive in output.Drives)
                {
                    if (drive.Tool != knot.Tool || drive.Key.Run != Current.Run) continue;
                    Mount? mount = null;
                    foreach (var seat in output.Mounts)
                        if (seat.Key.Equals(drive.Key)) { mount = seat; break; }
                    loop.Timeline.Push(knot.At, drive, mount);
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
            if (!probe) loop.Timeline.Flush(at, cancel ? at : null);
            through = at;
            closed = true;
            foreach (var pose in poses)
            {
                LastPose = pose;
                Posed?.Invoke(pose);
            }
            poses.Clear();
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
            input.ClearPresses();
            if (Routes(input.Router.SelectedTool)) input.Router.Cancel(Now);
            bool stopping = path.Pending.Exists(k => k.Phase == Phase.Canceled);
            Drain();
            if (!probe && !stopping) loop.Timeline.Flush(through, through);
            InputSystem.onBeforeUpdate -= BeforeInput;
            input.Router.Driver = null;
            recorded = null;
            input.RemoveToolChoices();
            if (restoreMerging) InputSystem.settings.disableRedundantEventsMerging = false;
            handlers.Clear();
            Posed = null;
            LastPose = null;
            path = null;
            input = null;
            character = null;
            support = null;
            head = null;
            cameraView = null;
            loop = null;
            probe = false;
            offset = default;
            gain = 1;
        }
    }
}
