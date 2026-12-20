using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class SessionJournalTests
    {
        [Test]
        public void EventsPreserveOrderAndCountsThroughLastDetachmentAndGroupPickup()
        {
            var session = new LoopSession(new LoopState(4), new LoopState(433));
            var events = session.Journal;
            Assert.That(session.InitialCount, Is.EqualTo(2));
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Kind, Is.EqualTo(SessionEventKind.Started));
            Assert.That(events[0].ElapsedMilliseconds, Is.Zero);

            session.Step(0, 1, 1, false);
            session.Step(433, 1, .4f, false);
            session.Step(433, 1, 1, true);
            Assert.That(events.Count, Is.EqualTo(1));
            session.Step(433, 1, 1, false);
            Assert.That(session.LooseCount, Is.EqualTo(1), "Already loose before landing");
            Assert.That(session.LastDetachedId, Is.EqualTo(433));
            session.TryTrackPlug(433, Vector3.Zero);
            session.TryTrackPlug(433, Vector3.One);
            session.Step(4, 1, 1, false);
            session.TryTrackPlug(4, Vector3.Zero);
            session.Step(4, 0, 0, true);
            Assert.That(session.LastDetachedId, Is.EqualTo(4));
            Assert.That(session.LastCollectedId, Is.Zero);
            Assert.That(session.LooseCount, Is.EqualTo(2));
            Assert.That(events.Count, Is.EqualTo(4));
            Assert.That((events[1].Kind, events[1].PoreId, events[1].RemainingCount),
                Is.EqualTo((SessionEventKind.Detached, 433, 1)));
            Assert.That((events[2].Kind, events[2].PoreId), Is.EqualTo((SessionEventKind.Detached, 4)));
            Assert.That((events[3].Kind, events[3].PoreId), Is.EqualTo((SessionEventKind.Completed, 4)));

            var hits = session.CollectWithTissue(Vector3.Zero, Vector3.One, .001f);
            Assert.That(hits.Count, Is.EqualTo(2));
            Assert.That(session.CollectWithTissue(Vector3.One, Vector3.Zero, .001f), Is.Empty);
            Assert.That(events.Count, Is.EqualTo(6));
            for (int i = 0; i < hits.Count; i++)
            {
                var item = events[4 + i];
                Assert.That((item.Kind, item.PoreId), Is.EqualTo((SessionEventKind.Collected, hits[i])));
                Assert.That((item.Score, item.LooseCount, item.CollectedCount), Is.EqualTo((2, 1 - i, 1 + i)));
            }
            Assert.That(session.LastCollectedId, Is.EqualTo(hits[1]));
            Assert.That((session.Score, session.LooseCount, session.CollectedCount), Is.EqualTo((2, 0, 2)));
            long previous = 0;
            foreach (var item in events)
            {
                Assert.That(item.ElapsedMilliseconds, Is.InRange(previous, session.ElapsedMilliseconds));
                previous = item.ElapsedMilliseconds;
                Assert.That(item.Score + item.RemainingCount, Is.EqualTo(session.InitialCount));
                Assert.That(item.LooseCount + item.CollectedCount, Is.EqualTo(item.Score));
            }
        }

        [Test]
        public void RestartKeepsOnlyActualTargetCountAndStartsItsOwnTimeline()
        {
            var old = new LoopSession(new LoopState(1), new LoopState(5), new LoopState(42));
            old.Step(42, 1, 1, false);
            old.TryTrackPlug(42, Vector3.Zero);
            old.CollectWithTissue(Vector3.Zero, Vector3.Zero, .001f);
            var next = old.CreateRestarted();
            old.Step(5, 1, 1, false);
            Assert.That(old.Journal.Count, Is.EqualTo(4));
            Assert.That(next.Journal.Count, Is.EqualTo(1));
            var start = next.Journal[0];
            Assert.That(start.Kind, Is.EqualTo(SessionEventKind.Restarted));
            Assert.That(start.ElapsedMilliseconds, Is.Zero);
            Assert.That((start.InitialCount, start.RemainingCount, start.Score), Is.EqualTo((3, 3, 0)));
            Assert.That((next.LastDetachedId, next.LastCollectedId), Is.EqualTo((0, 0)));
            Assert.That((next.LooseCount, next.CollectedCount), Is.EqualTo((0, 0)));
        }
    }
}
