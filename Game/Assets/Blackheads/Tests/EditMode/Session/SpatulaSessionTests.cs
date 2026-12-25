using System.Linq;
using Blackheads.Session;
using NUnit.Framework;
using System.Numerics;

namespace Blackheads.Tests
{
    public sealed class SpatulaSessionTests
    {
        [Test]
        public void PartialPoreIsCollectedOnBladeOnceAndCompletionSeesFinalScore()
        {
            var session = new LoopSession(new LoopState(9));
            session.Step(9, 1, .35f, false);
            Assert.That(session.GetPlugState(9), Is.EqualTo(PlugState.PartiallyExtracted));
            int completed = 0;
            session.Completed += id =>
            {
                completed++;
                Assert.That(session.GetPlugState(id), Is.EqualTo(PlugState.OnSpatula));
                Assert.That(session.CollectedCount, Is.EqualTo(1));
            };
            Assert.That(session.TryScrape(9), Is.True);
            Assert.That(session.TryScrape(9), Is.False);
            Assert.That(session.Step(9, 1, 2, false).DetachedThisStep, Is.False);
            Assert.That(session.TryTrackPlug(9, Vector3.Zero), Is.False);
            Assert.That(session.CollectWithTissue(Vector3.Zero, Vector3.Zero, .1f), Is.Empty);
            Assert.That((session.Score, session.CollectedCount, completed), Is.EqualTo((1, 1, 1)));
            Assert.That(session.Journal.Select(e => e.Kind), Is.EqualTo(new[]
                { SessionEventKind.Started, SessionEventKind.Detached, SessionEventKind.Completed, SessionEventKind.Collected }));
            Assert.That(session.CreateRestarted().GetPlugState(9), Is.EqualTo(PlugState.InPore));
        }

        [Test]
        public void PreviouslyDetachedPlugRemainsAvailableForTissue()
        {
            var session = new LoopSession(new LoopState(1), new LoopState(2));
            session.Step(1, 1, 1, false);
            Assert.That(session.TryScrape(1), Is.False);
            Assert.That(session.TryScrape(0), Is.False);
            Assert.That(session.TryScrape(2), Is.True);
            Assert.That(session.TryTrackPlug(1, Vector3.Zero), Is.True);
            Assert.That(session.CollectWithTissue(Vector3.Zero, Vector3.Zero, .002f), Is.EqualTo(new[] { 1 }));
            Assert.That((session.Score, session.CollectedCount, session.LooseCount), Is.EqualTo((2, 2, 0)));
        }
    }
}
