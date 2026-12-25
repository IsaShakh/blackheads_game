using Blackheads.Session;
using NUnit.Framework;
using System.Numerics;

namespace Blackheads.Tests
{
    public sealed class VacuumSessionTests
    {
        [Test]
        public void BreakInSealResetsPreloadAndPreservesPartialTravel()
        {
            var session = new LoopSession(new LoopState(4));
            session.StepVacuum(4, 1, .2f);
            session.StepVacuum(0, 0, 5);
            Assert.That(session.StepVacuum(4, 1, .2f).Progress, Is.Zero);
            var partial = session.StepVacuum(4, 1, .2f);
            Assert.That(partial.Progress, Is.Positive);
            Assert.That(session.StepVacuum(4, 0, 2).Progress, Is.EqualTo(partial.Progress));
            Assert.That(session.Score, Is.Zero);
        }

        [Test]
        public void ReservoirOwnsTheLastPlugBeforeCompletionAndCannotCollectTwice()
        {
            var loop = new LoopSession(new LoopState(9));
            int complete = 0, feedback = 0;
            loop.SoundRequested += () => feedback++;
            loop.Completed += id =>
            {
                complete++;
                Assert.That(loop.GetPlugState(id), Is.EqualTo(PlugState.InReservoir));
                Assert.That(loop.CollectedCount, Is.EqualTo(1));
            };
            Assert.That(loop.StepVacuum(9, 1, 1).DetachedThisStep, Is.True);
            Assert.That(loop.StepVacuum(9, 1, 1).DetachedThisStep, Is.False);
            Assert.That(loop.TryScrape(9), Is.False);
            Assert.That(loop.TryTrackPlug(9, Vector3.Zero), Is.False);
            Assert.That((loop.Score, loop.LooseCount, complete, feedback), Is.EqualTo((1, 0, 1, 1)));
            Assert.That(loop.CreateRestarted().GetPlugState(9), Is.EqualTo(PlugState.InPore));
        }

        [Test]
        public void VacuumLeavesLoosePlugsAndOtherToolsAlone()
        {
            var session = new LoopSession(new LoopState(4), new LoopState(5));
            session.Step(4, 1, 1, false);
            session.StepVacuum(4, 1, 2);
            session.StepVacuum(5, .25f, 1);
            Assert.That(session.GetPlugState(4), Is.EqualTo(PlugState.Loose));
            Assert.That(session.GetPlugState(5), Is.EqualTo(PlugState.PartiallyExtracted));
            Assert.That(session.Step(5, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(session.LooseCount, Is.EqualTo(2));
        }
    }
}
