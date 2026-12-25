using System;
using System.Collections.Generic;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    public enum GestureMode { Camera, Tool }
    public enum ToolKind { Loop, Tissue, Spatula, Vacuum }

    /// <summary>Routes screen-space input. Time is monotonic, in seconds.</summary>
    public sealed class GestureRouter
    {
        private enum State { Idle, Drag, Pinch, Contact, WaitForRelease }

        private const double MaxTapTime = 0.3;
        private readonly HashSet<int> held = new();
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
        private Action<int, Phase, Vector2> Contact => SelectedTool switch
        {
            ToolKind.Vacuum => VacuumContact,
            ToolKind.Spatula => SpatulaContact,
            ToolKind.Tissue when TissueContact != null => TissueContact,
            _ => ToolContact
        };

        public GestureRouter(float tapRadiusPixels = 16f) => tapRadius = tapRadiusPixels;

        public void SetMode(GestureMode mode)
        {
            if (mode == Mode) return;
            Cancel();
            Mode = mode;
            SelectionChanged?.Invoke();
        }

        public void SelectTool(ToolKind tool)
        {
            if (tool == SelectedTool) return;
            // Deliver Canceled while the subscriber still sees the old tool.
            if (Mode == GestureMode.Tool) Cancel();
            SelectedTool = tool;
            SelectionChanged?.Invoke();
        }

        // Focus loss or device reset can discard the matching finger-up events.
        public void Reset()
        {
            held.Clear();
            passiveUi.Clear();
            Cancel();
        }

        // Diagnostics do not interrupt a gesture, but cannot bypass a pending release.
        internal void BeginPassiveTouch(int id)
        {
            if (state == State.WaitForRelease) held.Add(id);
            else passiveUi.Add(id);
        }

        public void Handle(int id, Phase phase, Vector2 position, double time, bool overUi = false)
        {
            ContactTime = time;
            switch (phase)
            {
                case Phase.Began:
                    if (held.Add(id)) Begin(id, position, time, overUi);
                    break;
                case Phase.Moved:
                    if (held.Contains(id)) Move(id, position);
                    break;
                case Phase.Ended:
                case Phase.Canceled:
                    if (passiveUi.Remove(id)) return;
                    if (!held.Remove(id)) return;
                    if (phase == Phase.Canceled) Cancel();
                    else End(id, position, time);
                    break;
            }
        }

        private void Begin(int id, Vector2 point, double time, bool overUi)
        {
            // UI fingers still count towards the all-fingers-released barrier.
            if (state == State.WaitForRelease) return;
            if (overUi || state == State.Contact || state == State.Pinch)
            {
                Cancel();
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
            if (state == State.Contact) Contact?.Invoke(id, Phase.Began, point);
        }

        private void Move(int id, Vector2 point)
        {
            var previous = primary;
            switch (state)
            {
                case State.Contact:
                    primary = point;
                    Contact?.Invoke(id, Phase.Moved, point);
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
            state = held.Count == 0 ? State.Idle : State.WaitForRelease;
            if (ended == State.Contact)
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

        internal void Cancel()
        {
            if (passiveUi.Count > 0)
            {
                held.UnionWith(passiveUi);
                passiveUi.Clear();
            }
            bool active = state == State.Contact;
            state = held.Count == 0 ? State.Idle : State.WaitForRelease;
            lastTapTime = double.NegativeInfinity;
            if (active) Contact?.Invoke(primaryId, Phase.Canceled, primary);
        }
    }
}
