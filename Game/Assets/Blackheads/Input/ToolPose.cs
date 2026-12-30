using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // At is active time, Arrival is realtime since startup. Store raw screen pixels.
    public readonly struct TouchSample
    {
        public readonly int Id;
        public readonly Phase Phase;
        public readonly Vector2 Px;
        public readonly double At, Arrival;
        public readonly bool Ui, Passive;

        public TouchSample(int id, Phase phase, Vector2 px, double at, bool ui = false,
            bool passive = false, double arrival = 0) =>
            (Id, Phase, Px, At, Ui, Passive, Arrival) = (id, phase, px, at, ui, passive, arrival);
    }

    public readonly struct ViewSample
    {
        public readonly Matrix4x4 View, Projection, HeadToWorld;
        public readonly Rect Rect, SafeArea;
        public readonly float Dpi, Gain;
        public readonly Vector2 OffsetPx;
        public ViewSample(Matrix4x4 view, Matrix4x4 projection, Matrix4x4 headToWorld,
            Rect rect, Rect safeArea, float dpi, Vector2 offsetPx, float gain)
        {
            View = view;
            Projection = projection;
            HeadToWorld = headToWorld;
            Rect = rect;
            SafeArea = safeArea;
            Dpi = dpi;
            OffsetPx = offsetPx;
            Gain = gain;
        }

        public Vector2 WorkingPoint(Vector2 start, Vector2 px) => start + OffsetPx + (px - start) * Gain;
    }

    // Previous and Current contain one contact or the ordered A,B pair. Began has no Previous.
    public readonly struct ToolSpan
    {
        public readonly double From, To;
        public readonly TouchSample[] Previous, Current;
        public readonly ViewSample View;
        public readonly ToolCode Tool;
        public readonly bool Cancel;
        internal readonly bool VisiblePrefix, Preview;
        internal readonly double MeasuredTo;
        public readonly Vector2[] WorkingPx;
        public readonly CharacterSession Character;
        public readonly SupportQuery Support;

        internal ToolSpan(double from, double to, TouchSample[] previous, TouchSample[] current,
            ViewSample view, ToolCode tool, bool cancel, Vector2[] workingPx,
            CharacterSession character, SupportQuery support, bool visiblePrefix = false,
            bool preview = false, double? measuredTo = null)
        {
            From = from;
            To = to;
            Previous = previous;
            Current = current;
            View = view;
            Tool = tool;
            Cancel = cancel;
            VisiblePrefix = visiblePrefix;
            Preview = preview;
            MeasuredTo = measuredTo ?? to;
            WorkingPx = workingPx;
            Character = character;
            Support = support;
        }
    }

    // Head-local metres, unit axes, speed in m/s. T2–T9 define the per-tool contour and factors.
    public readonly struct ToolPose
    {
        public readonly long Run;
        public readonly double At;
        public readonly ToolCode Tool;
        public readonly PartKey? Key;
        public readonly Vector3 Center, Normal, Tangent;
        // VidalNeedle: tip, apex, projected pointer after the lateral retreat (3 points).
        // Factors: tip gap above the rest plane in metres, preview weight, dwell fraction.
        // Tweezers: left and right inner pad, material section, reserved landing centre.
        // Factors: closure, tension, effective grip, jaw clearance in metres.
        // Strip: 39 nodes (3 rows of 13) then one tab. 9 factors: readiness,
        // then front (m), slack (m), tension and adhesion for each of the two rows.
        // Fingers: one hover point without factors, or A, B, window centre,
        // 24 vertices around A and 24 around B. Factors: pA, pB, bias, alignment with grip.
        public readonly Vector3[] Points;
        // Tissue uses one outline (16 points starting on Right) per stamp. The remaining
        // points correspond to these keys in K3 order. Factors: pressure, dx M, dy M, flip.
        public readonly PartKey[] PickupKeys;
        // Blade: left and right tips, then contacts. Factors are force and covered fraction.
        // Only confirmed 01 transfers appear in Blade.Ids. Read all cargo from Snapshot.Mounts.
        public readonly SpatulaSample? Blade;
        public readonly float[] Factors;
        public readonly float Speed;
        public readonly int CarrierId;
        public readonly bool Valid;

        public ToolPose(long run, double at, ToolCode tool, PartKey? key, Vector3 center, Vector3 normal,
            Vector3 tangent, Vector3[] points, float[] factors, float speed, int carrierId, bool valid,
            PartKey[] pickupKeys = null, SpatulaSample? blade = null)
        {
            Run = run;
            At = at;
            Tool = tool;
            Key = key;
            Center = center;
            Normal = normal;
            Tangent = tangent;
            Points = points ?? Array.Empty<Vector3>();
            Blade = blade;
            PickupKeys = pickupKeys ?? Array.Empty<PartKey>();
            Factors = factors ?? Array.Empty<float>();
            Speed = speed;
            CarrierId = carrierId;
            Valid = valid;
        }
    }

    public sealed class ToolFrame
    {
        // Load over the measured movement preceding To, for a grip already active at From.
        public Drive? Travel;
        internal List<(double At, Drive Load, Mount Seat)> StripLoads;
        // A newly seated nozzle may enter the aperture between two samples.
        internal (double At, Drive Load, Mount Seat)? Entry;
        // First loss of the previous support on a measured movement, in active seconds.
        public double? LostAt;
        public Drive[] Drives = Array.Empty<Drive>();
        public ToolPose[] Poses = Array.Empty<ToolPose>();
        public Mount[] Mounts = Array.Empty<Mount>();
        public string Reason;
    }

    public interface IToolHandler
    {
        void Process(in ToolSpan span, ToolFrame output);
    }
}
