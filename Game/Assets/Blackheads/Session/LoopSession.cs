using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    public enum PlugState { InPore, PartiallyExtracted, Loose, OnTissue }

    // Only the selected pore advances. All contacts share one score and feedback path.
    public sealed class LoopSession
    {
        private readonly Dictionary<int, LoopState> pores = new();
        private readonly TissueSweep tissue = new();
        private LoopState active;

        public LoopSession(LoopState pore, params LoopState[] additionalPores)
        {
            active = pore ?? throw new ArgumentNullException(nameof(pore));
            pores.Add(pore.PoreId, pore);
            if (additionalPores == null) throw new ArgumentNullException(nameof(additionalPores));
            foreach (var other in additionalPores)
            {
                if (other == null) throw new ArgumentNullException(nameof(additionalPores));
                pores.Add(other.PoreId, other);
            }
        }

        public LoopResult LastStep { get; private set; }
        public int Score { get; private set; }
        public int RemainingCount => pores.Count - Score;
        public bool IsComplete => RemainingCount == 0;
        public bool SoundEnabled { get; set; } = true;
        public bool HapticsEnabled { get; set; } = true;
        public event Action SoundRequested;
        public event Action HapticRequested;
        public event Action<LoopResult> Stepped;
        public event Action<int> Completed;

        // Keep the same layout and preferences. Views bind to the new run explicitly.
        public LoopSession CreateRestarted()
        {
            var others = new LoopState[pores.Count - 1];
            int i = 0;
            foreach (var pore in pores.Values)
                if (pore != active) others[i++] = new LoopState(pore);
            return new LoopSession(new LoopState(active), others)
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
            return tissue.IsCollected(poreId) ? PlugState.OnTissue : PlugState.Loose;
        }

        // A detached plug becomes a pickup candidate once its head-local position is known.
        public bool TryTrackPlug(int poreId, Vector3 position)
        {
            if (!pores.TryGetValue(poreId, out var pore) || pore.Detached == null) return false;
            return tissue.TryTrack(pore.Detached, position);
        }

        // Visibility must use the latest landing point, not the original pore anchor.
        public bool TryGetLoosePosition(int poreId, out Vector3 position) =>
            tissue.TryGetLoosePosition(poreId, out position);

        public IReadOnlyList<int> CollectWithTissue(Vector3 from, Vector3 to, float radius,
            Predicate<int> isVisible = null) => tissue.Collect(from, to, radius, isVisible);

        public LoopResult Step(int poreId, float pressure, float seconds, bool cancelled, float alignment = 1)
        {
            // A miss goes through LoopState's normal miss path, including skin pressure.
            if (pores.TryGetValue(poreId, out var target) && target != active)
            {
                active.ResetResistance();
                active = target;
            }
            var result = active.Step(poreId, pressure, seconds * Math.Clamp(alignment, 0, 1), cancelled);
            LastStep = result;
            bool completedThisStep = false;
            if (result.DetachedThisStep)
            {
                Score++;
                completedThisStep = IsComplete;
                if (SoundEnabled) SoundRequested?.Invoke();
                if (HapticsEnabled) HapticRequested?.Invoke();
            }
            Stepped?.Invoke(result);
            // Completion is a notification. The last loose plug can still land and be collected.
            if (completedThisStep) Completed?.Invoke(result.PoreId);
            return result;
        }
    }
}
