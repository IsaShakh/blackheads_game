using System;

namespace Blackheads.Session
{
    // One active pore. Live input and the replay use the same time and feedback path.
    public sealed class LoopSession
    {
        private readonly LoopState pore;

        public LoopSession(LoopState pore) => this.pore = pore ?? throw new ArgumentNullException(nameof(pore));

        public LoopResult LastStep { get; private set; }
        public int Score { get; private set; }
        public bool SoundEnabled { get; set; } = true;
        public bool HapticsEnabled { get; set; } = true;
        public event Action SoundRequested;
        public event Action HapticRequested;
        public event Action<LoopResult> Stepped;

        public LoopResult Step(int poreId, float pressure, float seconds, bool cancelled, float alignment = 1)
        {
            var result = pore.Step(poreId, pressure, seconds * Math.Clamp(alignment, 0, 1), cancelled);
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
