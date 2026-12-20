namespace Blackheads.Session
{
    public enum SessionEventKind { Started, Restarted, Detached, Completed, Collected }

    public readonly struct SessionEvent
    {
        public readonly SessionEventKind Kind;
        public readonly long ElapsedMilliseconds;
        public readonly int PoreId, InitialCount, Score, CollectedCount;
        public int RemainingCount => InitialCount - Score;
        public int LooseCount => Score - CollectedCount;

        internal SessionEvent(SessionEventKind kind, long elapsedMilliseconds, int poreId,
            int initialCount, int score, int collectedCount)
        {
            Kind = kind;
            ElapsedMilliseconds = elapsedMilliseconds;
            PoreId = poreId;
            InitialCount = initialCount;
            Score = score;
            CollectedCount = collectedCount;
        }
    }
}
