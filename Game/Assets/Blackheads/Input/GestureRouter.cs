using System;
using System.Collections.Generic;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    public enum GestureMode { Camera, Tool }
    public enum ToolKind { Loop = 0, Tissue = 1, Spatula = 2, Vacuum = 3, Tweezers, Strip, Fingers, VidalNeedle }

    /// <summary>Routes screen-space input. Time is monotonic, in seconds.</summary>
    public sealed class GestureRouter
    {
        private enum State { Idle, Drag, Pinch, Contact, Pair, WaitForRelease }

        private const double MaxTapTime = 0.3;
        private readonly HashSet<int> held = new();
        private readonly Dictionary<int, double> began = new();
        private readonly HashSet<int> passiveUi = new();
        private readonly float tapRadius;
        private State state;
        private int primaryId;
        private Vector2 primary, secondary, start, lastTap;
        private double startTime;
        private double lastTapTime = double.NegativeInfinity;
        private bool dragging;

        public GestureMode Mode { get; private set; }
        public ToolKind SelectedTool { get; private set; } = ToolKind.Loop;
        internal event Action SelectionChanged;
        internal ToolDriver Driver { get; set; }
        private bool Routed => Driver && Driver.Routes(SelectedTool);
        private bool Working => state == State.Contact || state == State.Pair;
        private double Now => Math.Max(ContactTime, Driver ? Driver.Now : 0);
        public event Action<Vector2> Rotate;
        public event Action<float> Zoom;
        public event Action<Vector2> Focus;
        public event Action<int, Phase, Vector2> ToolContact;

        // A scene with a separate tissue handler must not also press the loop.
        // InputTest uses the common ToolContact handler for both tools.
        internal Action<int, Phase, Vector2> TissueContact { get; set; }
        internal Action<int, Phase, Vector2> SpatulaContact { get; set; }
        internal Action<int, Phase, Vector2> VacuumContact { get; set; }
        internal double ContactTime { get; private set; }
        internal void StartClock(double at) => ContactTime = at;
        private Action<int, Phase, Vector2> Contact => SelectedTool switch
        {
            ToolKind.Vacuum => VacuumContact,
            ToolKind.Spatula => SpatulaContact,
            ToolKind.Tissue when TissueContact != null => TissueContact,
            ToolKind.Loop or ToolKind.Tissue => ToolContact,
            _ => null
        };

        public GestureRouter(float tapRadiusPixels = 16f) => tapRadius = tapRadiusPixels;

        public void SetMode(GestureMode mode) => SetMode(mode, Now);

        internal void SetMode(GestureMode mode, double at)
        {
            if (mode == Mode) return;
            Cancel(at);
            Mode = mode;
            Driver?.Record("mode", at);
            SelectionChanged?.Invoke();
        }

        public void SelectTool(ToolKind tool) => SelectTool(tool, Now);

        internal void SelectTool(ToolKind tool, double at)
        {
            if (tool < ToolKind.Loop || tool > ToolKind.VidalNeedle) throw new ArgumentOutOfRangeException(nameof(tool));
            if (tool == SelectedTool) return;
            // Deliver Canceled while the subscriber still sees the old tool.
            if (Mode == GestureMode.Tool) Cancel(at);
            SelectedTool = tool;
            Driver?.Record("tool", at);
            SelectionChanged?.Invoke();
        }

        // Focus loss or device reset can discard the matching finger-up events.
        public void Reset() => Reset(Now);

        internal void Reset(double at)
        {
            held.Clear();
            began.Clear();
            passiveUi.Clear();
            Cancel(at);
        }

        // Diagnostics do not interrupt a gesture, but cannot bypass a pending release.
        internal bool PredatesCapture(int id, double at) => began.TryGetValue(id, out double startAt) && at < startAt;

        internal void BeginPassiveTouch(int id, double time)
        {
            began[id] = time;
            if (state == State.WaitForRelease) held.Add(id);
            else passiveUi.Add(id);
        }

        public void Handle(int id, Phase phase, Vector2 position, double time, bool overUi = false)
        {
            if (PredatesCapture(id, time)) return;
            if (phase is Phase.Ended or Phase.Canceled) began.Remove(id);
            if (Driver && !Routed && Mode == GestureMode.Tool && !Driver.InViewport(position)) overUi = true;
            ContactTime = time;
            if (phase == Phase.Canceled) Driver?.Revoke(id, time);
            if (held.Contains(id) && phase is Phase.Moved or Phase.Ended)
            {
                if (state == State.WaitForRelease)
                    Driver?.CompletePrefix(id,position,time,overUi,phase);
                if (Working && Routed)
                {
                    if (!Driver.Continue(id, phase, position, time, overUi))
                    {
                        if (phase == Phase.Ended) held.Remove(id);
                        Wait();
                        return;
                    }
                }
                else if (overUi && Working) Cancel(time);
            }
            switch (phase)
            {
                case Phase.Began:
                    if (held.Add(id))
                    {
                        began[id] = time;
                        Begin(id, position, time, overUi);
                    }
                    break;
                case Phase.Moved:
                    if (held.Contains(id)) Move(id, position);
                    break;
                case Phase.Ended:
                case Phase.Canceled:
                    if (passiveUi.Remove(id)) return;
                    if (!held.Remove(id)) return;
                    if (phase == Phase.Canceled) Cancel(time);
                    else End(id, position, time);
                    break;
            }
        }

        private void Begin(int id, Vector2 point, double time, bool overUi)
        {
            // UI fingers still count towards the all-fingers-released barrier.
            if (state == State.WaitForRelease)
            {
                // A just-ended pair may still have one finger down on this exact boundary.
                if (overUi || SelectedTool==ToolKind.Fingers && Mode==GestureMode.Tool) Driver?.Cancel(time);
                return;
            }
            if (overUi || state == State.Pair || state == State.Pinch ||
                state == State.Contact && (SelectedTool != ToolKind.Fingers || !Routed))
            {
                Cancel(time);
                return;
            }

            if (state == State.Contact)
            {
                if (Driver.Begin(SelectedTool, id, point, time)) state = State.Pair;
                else Cancel(time);
                return;
            }

            if (state == State.Drag)
            {
                lastTapTime = double.NegativeInfinity;
                secondary = point;
                state = State.Pinch;
                return;
            }

            primaryId = id;
            start = primary = point;
            startTime = time;
            dragging = false;
            state = Mode == GestureMode.Camera ? State.Drag : State.Contact;
            if (state != State.Contact) return;
            if (!Routed) Contact?.Invoke(id, Phase.Began, point);
            else if (!Driver.Begin(SelectedTool, id, point, time)) Cancel(time);
        }

        private void Move(int id, Vector2 point)
        {
            var previous = primary;
            switch (state)
            {
                case State.Contact:
                    primary = point;
                    if (!Routed) Contact?.Invoke(id, Phase.Moved, point);
                    break;
                case State.Drag:
                    primary = point;
                    if (!dragging && Vector2.Distance(start, point) <= tapRadius) return;
                    lastTapTime = double.NegativeInfinity;
                    Rotate?.Invoke(point - (dragging ? previous : start));
                    dragging = true;
                    break;
                case State.Pinch:
                    float before = Vector2.Distance(primary, secondary);
                    if (id == primaryId) primary = point;
                    else secondary = point;
                    float after = Vector2.Distance(primary, secondary);
                    if (before >= 1 && after >= 1) Zoom?.Invoke(after / before);
                    break;
            }
        }

        private void End(int id, Vector2 point, double time)
        {
            var ended = state;
            if (ended==State.Pair) Wait();
            else state = held.Count == 0 ? State.Idle : State.WaitForRelease;
            if (ended == State.Contact && !Routed)
                Contact?.Invoke(id, Phase.Ended, point);

            if (ended != State.Drag) return;
            if (dragging || time - startTime > MaxTapTime || Vector2.Distance(start, point) > tapRadius)
            {
                lastTapTime = double.NegativeInfinity;
                return;
            }

            if (time - lastTapTime <= MaxTapTime && Vector2.Distance(lastTap, point) <= tapRadius * 2)
            {
                lastTapTime = double.NegativeInfinity;
                Focus?.Invoke(point);
            }
            else
            {
                lastTapTime = time;
                lastTap = point;
            }
        }

        internal void Cancel() => Cancel(Now);

        internal void Cancel(double at)
        {
            bool legacy = Working && !Routed;
            Driver?.Cancel(at);
            Wait();
            if (legacy)
            {
                ContactTime = at;
                Contact?.Invoke(primaryId, Phase.Canceled, primary);
            }
        }

        private void Wait()
        {
            if (passiveUi.Count > 0)
            {
                held.UnionWith(passiveUi);
                passiveUi.Clear();
            }
            state = held.Count == 0 ? State.Idle : State.WaitForRelease;
            lastTapTime = double.NegativeInfinity;
        }
    }
}
