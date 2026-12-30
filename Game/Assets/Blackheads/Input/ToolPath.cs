using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // Keep ownership and the frozen projection at input time, even across a skipped display frame.
    internal sealed class ToolPath
    {
        internal readonly struct Knot
        {
            internal readonly ToolCode Tool;
            internal readonly ViewSample View;
            internal readonly TouchSample[] Contacts;
            internal readonly Vector2[] Points;
            internal readonly double At;
            internal readonly double MeasuredAt;
            internal readonly Phase Phase;
            internal readonly bool Clipped;
            internal bool HasTravel => Phase == Phase.Moved || Clipped;

            internal Knot(ToolCode tool, ViewSample view, TouchSample[] contacts, Vector2[] points,
                double at, Phase phase, bool clipped = false, double? measuredAt = null) =>
                (Tool, View, Contacts, Points, At, Phase, Clipped, MeasuredAt) =
                (tool, view, contacts, points, at, phase, clipped, measuredAt ?? at);

            internal Knot Cancelled(double? through = null, bool measured = false)
            {
                double at = through ?? At;
                var contacts = (TouchSample[])Contacts.Clone();
                for (int i = 0; i < contacts.Length; i++)
                    contacts[i] = new TouchSample(contacts[i].Id, Phase.Canceled, contacts[i].Px, at);
                return new Knot(Tool,View,contacts,Points,at,Phase.Canceled,measured,measured ? MeasuredAt : at);
            }
        }

        readonly GestureInput input;
        readonly List<TouchSample> touches = new(2);
        readonly Vector2[] starts = new Vector2[2];
        internal readonly List<Knot> Pending = new();
        internal ViewSample Frozen { get; private set; }
        internal bool Active => touches.Count != 0;
        internal bool HoldsFingers => fingers && Active &&
            !Pending.Exists(k=>k.Phase is Phase.Ended or Phase.Canceled);
        internal float? PairGain => fingers && touches.Count==2 ? pairGain : null;
        ToolCode tool;
        bool fingers;
        float pairGain;
        FingerPairInput autoSpan;
        // Interpolate from physical samples only. A display hold merely closes K3 time.
        double confirmed, closed;

        internal ToolPath(GestureInput input) => this.input = input;

        internal bool Begin(ToolCode code, int id, Vector2 px, double at, ViewSample view,
            FingerPairInput pair = null, bool calibrated = false)
        {
            if (!Active)
            {
                Frozen = view;
                tool = code;
                fingers = pair!=null;
                autoSpan = calibrated ? null : pair;
            }
            if (!Frozen.Equals(view) || !Inside(px) || !Inside(px + Frozen.OffsetPx) ||
                input.BlockingUi(px) || input.BlockingUi(px + Frozen.OffsetPx)) return false;
            starts[touches.Count] = px;
            touches.Add(new TouchSample(id, Phase.Began, px, at));
            confirmed = at;
            if (fingers || tool != ToolCode.Fingers || touches.Count == 2) Save(at, Phase.Began);
            return true;
        }

        bool Inside(Vector2 p) => Frozen.Rect.Contains(p) && Frozen.SafeArea.Contains(p);

        internal bool Continue(int id, Phase phase, Vector2 px, double at, bool ui)
        {
            if (!Active) return false;
            int index = touches[0].Id == id ? 0 : 1;
            var old = touches[index];
            var start = starts[index];
            var a = fingers ? old.Px : Frozen.WorkingPoint(start, old.Px);
            var b = fingers ? px : Frozen.WorkingPoint(start, px);
            float visible = 1;
            bool lost = !Inside(px) || !Inside(b) || ui;
            if (lost)
            {
                visible = Mathf.Min(Exit(Frozen.Rect, old.Px, px), Exit(Frozen.SafeArea, old.Px, px),
                    Exit(Frozen.Rect, a, b), Exit(Frozen.SafeArea, a, b));
            }
            float button = input.FirstButton(a, b);
            if (a != old.Px || b != px) button = Mathf.Min(button, input.FirstButton(old.Px, px));
            if (button <= 1)
            {
                visible = Mathf.Min(visible, button);
                lost = true;
            }
            double? measured = null;
            if (lost)
            {
                // Preserve both clocks. Geometry sees the measured crossing, while a
                // late stroke can commit only in the open interval after the last hold.
                px = Vector2.Lerp(old.Px, px, visible);
                measured = confirmed + (at - confirmed) * visible;
                double from = fingers || tool is ToolCode.Tissue or ToolCode.Spatula or ToolCode.Vacuum or ToolCode.Tweezers or ToolCode.Strip
                    ? Math.Max(confirmed, closed) : confirmed;
                at = Math.Max(closed, from + (at - from) * visible);
                phase = Phase.Canceled;
            }
            if (fingers && touches.Count==2 && !lost && px!=old.Px) Synchronize(index,old,px,at);
            touches[index] = new TouchSample(id, phase, px, at);
            confirmed = at;
            if (fingers || tool != ToolCode.Fingers || touches.Count == 2) Save(at, phase, lost, measured);
            if (phase is Phase.Ended or Phase.Canceled) touches.Clear();
            return !lost;
        }

        static float Exit(Rect rect, Vector2 a, Vector2 b)
        {
            float t = 1;
            if (b.x != a.x) t = Mathf.Min(t, ((b.x > a.x ? rect.xMax : rect.xMin) - a.x) / (b.x - a.x));
            if (b.y != a.y) t = Mathf.Min(t, ((b.y > a.y ? rect.yMax : rect.yMin) - a.y) / (b.y - a.y));
            return Mathf.Clamp01(t);
        }

        // A sample of one ID is not a measurement of its partner. Complete
        // only the open knots bracketed by this ID's own measured positions.
        void Synchronize(int index,TouchSample old,Vector2 px,double at)
        {
            double from = Math.Max(old.At,closed);
            for (int i=Pending.Count-1;i>=0;i--)
            {
                var knot = Pending[i];
                if (knot.Tool!=tool || knot.Phase!=Phase.Moved || knot.Contacts.Length!=2 ||
                    knot.At<=from || ToolDriver.SameStamp(knot.At,from)) break;
                if (ToolDriver.SameStamp(knot.At,at)) continue;
                float t = (float)((knot.At-from)/(at-from));
                var pos = Vector2.Lerp(old.Px,px,t);
                knot.Contacts[index] = new TouchSample(old.Id,Phase.Moved,pos,knot.At);
                PairPoints(knot.Contacts,knot.Points);
            }
        }

        void PairPoints(IList<TouchSample> samples,Vector2[] points)
        {
            var center = (samples[0].Px+samples[1].Px)*.5f;
            for (int i=0;i<2;i++)
                points[i] = center+Frozen.OffsetPx+pairGain*(samples[i].Px-center);
        }

        void Save(double at, Phase phase, bool clipped = false, double? measured = null)
        {
            if (fingers && phase==Phase.Moved && Pending.Count>0 && Pending[^1].Tool==tool &&
                Pending[^1].Phase==Phase.Began && Pending[^1].Contacts.Length==touches.Count &&
                ToolDriver.SameStamp(Pending[^1].At,at))
            {
                phase = Phase.Began;
                Pending.RemoveAt(Pending.Count-1);
            }
            if (fingers && phase==Phase.Began && touches.Count==2)
            {
                for (int i=0;i<2;i++)
                    touches[i] = new TouchSample(touches[i].Id,Phase.Began,touches[i].Px,at);
                pairGain = autoSpan?.Gain(touches[0].Px,touches[1].Px) ?? Mathf.Min(1,Frozen.Gain);
                Frozen = new ViewSample(Frozen.View,Frozen.Projection,Frozen.HeadToWorld,Frozen.Rect,
                    Frozen.SafeArea,Frozen.Dpi,Frozen.OffsetPx,pairGain);
                input.Router.Driver.Record("correction",at);
            }
            var points = new Vector2[touches.Count];
            if (fingers && points.Length==2) PairPoints(touches,points);
            else for (int i=0;i<points.Length;i++)
                points[i] = fingers ? touches[i].Px+Frozen.OffsetPx : Frozen.WorkingPoint(starts[i],touches[i].Px);
            // Both contacts describe one physical sample. Keep the final coordinates
            // before integration, irrespective of the order in the input batch.
            if (fingers && Pending.Count>0 && Pending[^1].Tool==tool && Pending[^1].Phase==Phase.Moved &&
                Pending[^1].Contacts.Length==points.Length && ToolDriver.SameStamp(Pending[^1].At,at))
                Pending.RemoveAt(Pending.Count-1);
            Pending.Add(new Knot(tool, Frozen, touches.ToArray(), points, at, phase, clipped, measured));
        }

        internal void HoldThrough(double at) => closed = at;

        // A button can arrive before the last Moved in one input batch. Only a
        // measured movement on that very boundary may complete its visible prefix.
        internal void CompletePrefix(int id, Vector2 px, double at, bool ui, Phase phase)
        {
            if (fingers && !Active && Pending.Count>0)
            {
                var pair = Pending[^1];
                if (pair.Tool!=ToolCode.Fingers || pair.Contacts.Length!=2 || pair.Clipped ||
                    pair.Phase is not (Phase.Ended or Phase.Canceled) || !ToolDriver.SameStamp(at,pair.At) ||
                    (pair.Contacts[0].Id!=id && pair.Contacts[1].Id!=id)) return;
                // A release or the mode button can arrive before the partner's
                // final measurement. Rebuild only this still-open timestamp.
                Pending.RemoveAt(Pending.Count-1);
                touches.AddRange(pair.Contacts);
                Continue(id,pair.Phase,px,at,ui);
                return;
            }
            if (phase == Phase.Ended && tool is not (ToolCode.Vacuum or ToolCode.Tweezers or ToolCode.Strip)) return;
            if (Active || tool is not (ToolCode.Tissue or ToolCode.Spatula or ToolCode.Vacuum or ToolCode.Tweezers or ToolCode.Strip) || Pending.Count == 0) return;
            var stop = Pending[^1];
            if (stop.Phase != Phase.Canceled || stop.Clipped || stop.Contacts[0].Id != id ||
                !ToolDriver.SameStamp(at, stop.At)) return;
            Pending.RemoveAt(Pending.Count - 1);
            touches.Add(stop.Contacts[0]);
            if (Continue(id, Phase.Moved, px, at, ui)) Cancel(at);
        }

        internal void BreakHistory(Knot? last, double at)
        {
            // Ended may already be queued, leaving touches empty at the gap.
            int next = Pending.FindIndex(k => k.Phase == Phase.Began && k.At > at);
            Pending.RemoveRange(0, next < 0 ? Pending.Count : next);
            if (last.HasValue) Pending.Insert(0, last.Value.Cancelled(Math.Max(last.Value.At,closed)));
        }

        internal void Cancel(double at)
        {
            if (Active && (fingers || tool != ToolCode.Fingers || touches.Count == 2))
            {
                Save(Math.Max(closed, Math.Max(confirmed, at)), Phase.Canceled);
                Pending[^1] = Pending[^1].Cancelled();
            }
            touches.Clear();
            Revoke(null, at);
        }

        internal void Revoke(int? id, double at)
        {
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                var knot = Pending[i];
                if (!ToolDriver.SameStamp(knot.At, at)) break;
                if (knot.Phase != Phase.Ended) continue;
                foreach (var touch in knot.Contacts)
                    if (!id.HasValue || touch.Id == id)
                    {
                        // Ended can be the only measured movement. Cancelling its
                        // endpoint must not turn the preceding interval into a hold.
                        Pending[i] = knot.Cancelled(measured:knot.Tool is ToolCode.Vacuum or ToolCode.Tweezers or ToolCode.Strip);
                        break;
                    }
            }
        }
    }
}
