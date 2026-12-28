namespace Blackheads.Session
{
    public enum EventKind { PartReleased, Detached, Completed, Collected, FlightStarted, Landed, AccessConfirmed }

    public readonly struct Transition
    {
        public readonly long Sequence;
        public readonly double At;
        public readonly PartKey Key;
        public readonly EventKind Event;
        public readonly ToolCode? Tool;
        public readonly Owner Before, After;
        public readonly PartState Previous, State;
        public readonly int Score, CollectedCount, RemainingCount, LooseCount;

        internal Transition(long sequence, double at, EventKind kind, PartState before, PartState state,
            int score, int collected, int remaining, int loose, ToolCode? tool)
        {
            Sequence = sequence;
            At = at;
            Key = state.Key;
            Event = kind;
            Tool = tool;
            Previous = before;
            Before = before.Owner;
            After = state.Owner;
            State = state;
            Score = score;
            CollectedCount = collected;
            RemainingCount = remaining;
            LooseCount = loose;
        }
    }

    public enum SessionEventKind { Started, Restarted, Detached, Completed, Collected, PartReleased }

    // The diagnostic journal keeps its old event order and includes the exact per-event counts.
    public readonly struct SessionEvent
    {
        public readonly SessionEventKind Kind;
        public readonly long ElapsedMilliseconds;
        public readonly double At;
        public readonly long Sequence;
        public readonly PartKey Key;
        public readonly int InitialCount, Score, CollectedCount, LooseCount;
        public int PoreId => Key.Id;
        public int RemainingCount => InitialCount - Score;

        internal SessionEvent(SessionEventKind kind, long elapsedMilliseconds, int initialCount,
            Transition transition = default)
        {
            Kind = kind;
            ElapsedMilliseconds = elapsedMilliseconds;
            At = transition.At;
            Sequence = transition.Sequence;
            Key = transition.Key;
            InitialCount = initialCount;
            Score = transition.Score;
            CollectedCount = transition.CollectedCount;
            LooseCount = transition.LooseCount;
        }
    }
}
