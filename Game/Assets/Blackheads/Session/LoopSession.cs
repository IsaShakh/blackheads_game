using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace Blackheads.Session
{
    public enum PlugState { InPore, PartiallyExtracted, Loose, OnTissue, OnSpatula, InReservoir }

    // Only the selected pore advances. All contacts share one score and feedback path.
    public sealed class LoopSession
    {
        private readonly Dictionary<int, LoopState> pores = new();
        private readonly TissueSweep tissue = new();
        private readonly Dictionary<int, PlugState> retained = new();
        private readonly List<SessionEvent> journal = new();
        private readonly Stopwatch clock = new();
        private LoopState active;

        public LoopSession(LoopState pore, params LoopState[] additionalPores)
            : this(pore, additionalPores, null) { }

        public LoopSession(LoopState pore, LoopState[] additionalPores, int? layoutSeed)
            : this(pore, additionalPores, layoutSeed, SessionEventKind.Started) { }

        private LoopSession(LoopState pore, LoopState[] additionalPores, int? layoutSeed, SessionEventKind start)
        {
            LayoutSeed = layoutSeed;
            active = pore ?? throw new ArgumentNullException(nameof(pore));
            pores.Add(pore.PoreId, pore);
            if (additionalPores == null) throw new ArgumentNullException(nameof(additionalPores));
            foreach (var other in additionalPores)
            {
                if (other == null) throw new ArgumentNullException(nameof(additionalPores));
                pores.Add(other.PoreId, other);
            }
            Journal = journal.AsReadOnly();
            Record(start, 0);
            clock.Start();
        }

        public LoopResult LastStep { get; private set; }
        public int Score { get; private set; }
        public int InitialCount => pores.Count;
        public int? LayoutSeed { get; }
        public int RemainingCount => InitialCount - Score;
        public int LooseCount => Score - CollectedCount;
        public int CollectedCount => tissue.CollectedCount + retained.Count;
        public int LastDetachedId { get; private set; }
        public int LastCollectedId { get; private set; }
        public long ElapsedMilliseconds => clock.ElapsedMilliseconds;
        public IReadOnlyList<SessionEvent> Journal { get; }
        public bool IsComplete => RemainingCount == 0;
        public bool SoundEnabled { get; set; } = true;
        public bool HapticsEnabled { get; set; } = true;
        public event Action SoundRequested;
        public event Action HapticRequested;
        public event Action<LoopResult> Stepped;
        public event Action<int> Completed;

        // One start, at most one detachment and pickup per pore, and one completion.
        private void Record(SessionEventKind kind, int id, int pendingPickups = 0)
        {
            journal.Add(new SessionEvent(kind, ElapsedMilliseconds, id,
                InitialCount, Score, CollectedCount - pendingPickups));
        }

        // Keep the same layout and preferences. Views bind to the new run explicitly.
        public LoopSession CreateRestarted()
        {
            var others = new LoopState[pores.Count - 1];
            int i = 0;
            foreach (var pore in pores.Values)
                if (pore != active) others[i++] = new LoopState(pore);
            return new LoopSession(new LoopState(active), others, LayoutSeed, SessionEventKind.Restarted)
            {
                SoundEnabled = SoundEnabled,
                HapticsEnabled = HapticsEnabled
            };
        }

        // A miss has no plug. Releasing pressure does not reset partial extraction.
        public PlugState? GetPlugState(int poreId)
        {
            if (!pores.TryGetValue(poreId, out var pore)) return null;
            if (pore.Detached == null)
                return pore.Progress > 0 ? PlugState.PartiallyExtracted : PlugState.InPore;
            if (retained.TryGetValue(poreId, out var container)) return container;
            return tissue.IsCollected(poreId) ? PlugState.OnTissue : PlugState.Loose;
        }

        // A detached plug becomes a pickup candidate once its head-local position is known.
        public bool TryTrackPlug(int poreId, Vector3 position)
        {
            if (!pores.TryGetValue(poreId, out var pore) || pore.Detached == null) return false;
            return !retained.ContainsKey(poreId) && tissue.TryTrack(pore.Detached, position);
        }

        // Visibility must use the latest landing point, not the original pore anchor.
        public bool TryGetLoosePosition(int poreId, out Vector3 position) =>
            tissue.TryGetLoosePosition(poreId, out position);

        public IReadOnlyList<int> CollectWithTissue(Vector3 from, Vector3 to, float radius,
            Predicate<int> isVisible = null)
        {
            var hits = tissue.Collect(from, to, radius, isVisible);
            // Collect commits the whole batch. Show the intermediate counts in returned order.
            for (int i = 0; i < hits.Count; i++)
            {
                LastCollectedId = hits[i];
                Record(SessionEventKind.Collected, hits[i], hits.Count - i - 1);
            }
            return hits;
        }

        // The blade extracts and holds the plug in the same contact. No flight or loose pickup.
        public bool TryScrape(int poreId)
        {
            if (!pores.TryGetValue(poreId, out var pore) || pore.IsCleared) return false;
            pore.Detach();
            Store(poreId, PlugState.OnSpatula);
            return true;
        }

        // Use the same pore resistance as the loop, without emitting a loop flight.
        public LoopResult StepVacuum(int poreId, float suction, float seconds)
        {
            var result = Advance(poreId, suction, seconds, false);
            if (result.DetachedThisStep) Store(poreId, PlugState.InReservoir);
            return result;
        }

        private void Store(int poreId, PlugState container)
        {
            CreditDetachment(poreId);
            retained.Add(poreId, container);
            LastCollectedId = poreId;
            Record(SessionEventKind.Collected, poreId);
            RequestFeedback();
            if (IsComplete) Completed?.Invoke(poreId);
        }

        private void CreditDetachment(int poreId)
        {
            Score++;
            LastDetachedId = poreId;
            Record(SessionEventKind.Detached, poreId);
            if (IsComplete) Record(SessionEventKind.Completed, poreId);
        }

        private void RequestFeedback()
        {
            if (SoundEnabled) SoundRequested?.Invoke();
            if (HapticsEnabled) HapticRequested?.Invoke();
        }

        private LoopResult Advance(int poreId, float pressure, float seconds, bool cancelled)
        {
            if (pores.TryGetValue(poreId, out var target) && target != active)
            {
                active.ResetResistance();
                active = target;
            }
            return active.Step(poreId, pressure, seconds, cancelled);
        }

        public LoopResult Step(int poreId, float pressure, float seconds, bool cancelled, float alignment = 1)
        {
            var result = Advance(poreId, pressure, seconds * Math.Clamp(alignment, 0, 1), cancelled);
            LastStep = result;
            bool completedThisStep = false;
            if (result.DetachedThisStep)
            {
                CreditDetachment(result.PoreId);
                completedThisStep = IsComplete;
                RequestFeedback();
            }
            Stepped?.Invoke(result);
            // Completion is a notification. The last loose plug can still land and be collected.
            if (completedThisStep) Completed?.Invoke(result.PoreId);
            return result;
        }
    }
}
