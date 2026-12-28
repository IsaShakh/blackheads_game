using System;
using System.Collections.Generic;

namespace Blackheads.Session
{
    public enum CueKind { Silence, Detachment, Access, Friction, Motor }

    public readonly struct Feedback
    {
        public readonly double At;
        public readonly PartKey Key;
        public readonly CueKind Cue;
        public readonly bool Sound, Haptic, SoundEnabled, HapticsEnabled;

        internal Feedback(double at, PartKey key, CueKind cue, bool sound, bool haptics)
        {
            At = at;
            Key = key;
            Cue = cue;
            SoundEnabled = sound;
            HapticsEnabled = haptics;
            Sound = sound && cue != CueKind.Silence;
            // Keep the needle audio-only until a weaker pulse is distinguishable on devices.
            Haptic = haptics && cue == CueKind.Detachment;
        }
    }

    // One instance per run. Use the same integer boundaries as ContactTimeline, including
    // when the next contact arrives in another Flush or after a presentation rebind.
    public sealed class FeedbackWindow
    {
        long width = 50_000_000; // provisional 50 ms, calibrated separately from game time
        long next;

        public double Seconds
        {
            get => width / ContactTimeline.Hz;
            set
            {
                long ticks = ContactTimeline.Stamp(value);
                if (ticks == 0) throw new ArgumentOutOfRangeException(nameof(value));
                width = ticks;
            }
        }

        // Input is the ordered transition stream of one run, not the display frame.
        public static Feedback[] Select(Transition[] group, double windowSeconds)
        {
            if (group == null) throw new ArgumentNullException(nameof(group));
            var window = new FeedbackWindow { Seconds = windowSeconds };
            var result = new List<Feedback>();
            for (int first = 0, end; first < group.Length; first = end)
            {
                end = first + 1;
                while (end < group.Length && group[end].At == group[first].At) end++;
                int winner = window.Choose(group, first, end, true, true);
                for (int i = first; i < end; i++)
                {
                    var item = Request(group[i], i == winner, true, true);
                    if (item.Sound || item.Haptic) result.Add(item);
                }
            }
            return result.ToArray();
        }

        static CueKind Cue(in Transition t) => t.Event switch
        {
            EventKind.Detached => CueKind.Detachment,
            EventKind.PartReleased when t.After == Owner.Strip => CueKind.Detachment,
            EventKind.PartReleased when t.After == Owner.Jaws => CueKind.Friction,
            EventKind.AccessConfirmed => CueKind.Access,
            _ => CueKind.Silence
        };

        // Resolve a whole stamp before opening the window. Friction isn't an accent.
        internal int Choose(IReadOnlyList<Transition> events, int first, int end, bool sound, bool haptics)
        {
            if (first == end || !(sound || haptics)) return -1;
            long at = ContactTimeline.Stamp(events[first].At);
            if (at < next) return -1;
            int winner = -1;
            for (int i = first; i < end; i++)
            {
                var t = events[i];
                var cue = Cue(t);
                if (cue == CueKind.Detachment)
                {
                    if (winner == -1 || t.Event == EventKind.Detached ||
                        events[winner].Event == EventKind.AccessConfirmed) winner = i;
                    if (t.Event == EventKind.Detached) break;
                }
                else if (sound && cue == CueKind.Access && winner == -1) winner = i;
            }
            if (winner >= 0) next = Math.Min(long.MaxValue - at, width) + at;
            return winner;
        }

        internal static Feedback Request(in Transition item, bool selected, bool sound, bool haptics)
        {
            var cue = Cue(item);
            if (!selected && cue != CueKind.Friction) cue = CueKind.Silence;
            return new Feedback(item.At, item.Key, cue, sound, haptics);
        }
    }
}
