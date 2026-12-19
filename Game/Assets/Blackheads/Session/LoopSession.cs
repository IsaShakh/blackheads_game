using System;
using System.Collections.Generic;

namespace Blackheads.Session
{
    // Only the selected pore advances. All contacts share one score and feedback path.
    public sealed class LoopSession
    {
        private readonly Dictionary<int, LoopState> pores = new();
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
        public bool SoundEnabled { get; set; } = true;
        public bool HapticsEnabled { get; set; } = true;
        public event Action SoundRequested;
        public event Action HapticRequested;
        public event Action<LoopResult> Stepped;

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
            if (result.DetachedThisStep)
            {
                Score++;
                if (SoundEnabled) SoundRequested?.Invoke();
                if (HapticsEnabled) HapticRequested?.Invoke();
            }
            Stepped?.Invoke(result);
            return result;
        }
    }
}
