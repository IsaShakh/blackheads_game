using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class PlugLifecycleTests
    {
        private const int Tip = 2, Wing = 3;
        private static readonly Vector3 Left = new(-0.01f, 0, 0);
        private static readonly Vector3 Right = new(0.01f, 0, 0);
        private const float Radius = 0.002f;

        [Test]
        public void OnlyDetachmentScoresAcrossTheWholeLifecycle()
        {
            var pore = new LoopState(Tip);
            var session = new LoopSession(pore);
            int sounds = 0, pulses = 0, steps = 0;
            session.SoundRequested += () => sounds++;
            session.HapticRequested += () => pulses++;
            session.Stepped += _ => steps++;

            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.InPore));
            Assert.That(session.TryTrackPlug(Tip, Left), Is.False);
            session.Step(Tip, 1, 0.1f, false);
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.InPore));
            var partial = session.Step(Tip, 1, 0.3f, false);
            Assert.That(partial.Progress, Is.InRange(0.01f, 0.99f));
            var cancel = session.Step(Tip, 1, 1, true);
            Assert.That(cancel.Progress, Is.EqualTo(partial.Progress));
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.PartiallyExtracted));
            Assert.That(session.TryTrackPlug(Tip, Right), Is.False);
            Assert.That(session.CollectWithTissue(Left, Right, Radius), Is.Empty);
            Assert.That((session.Score, sounds, pulses), Is.EqualTo((0, 0, 0)));

            var result = session.Step(Tip, 1, 1, false);
            Assert.That(result.DetachedThisStep, Is.True);
            var plug = pore.Detached;
            Assert.That(plug.PoreId, Is.EqualTo(Tip));
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.Loose));
            Assert.That((session.Score, sounds, pulses), Is.EqualTo((1, 1, 1)));
            // Until the view supplies a position, the origin must not act as a hit.
            Assert.That(session.CollectWithTissue(Left, Right, Radius), Is.Empty);
            Assert.That(session.TryTrackPlug(result.PoreId, Vector3.Zero), Is.True);
            CollectionAssert.AreEqual(new[] { Tip }, session.CollectWithTissue(Left, Right, Radius));
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.TryTrackPlug(Tip, Right), Is.False);
            Assert.That(session.CollectWithTissue(Right, Left, Radius), Is.Empty);
            Assert.That(session.LastStep, Is.EqualTo(result));
            Assert.That(steps, Is.EqualTo(4));

            Assert.That(session.Step(Tip, 1, 1, false).DetachedThisStep, Is.False);
            Assert.That(pore.Detached, Is.SameAs(plug));
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.OnTissue));
            Assert.That((session.Score, sounds, pulses), Is.EqualTo((1, 1, 1)));
        }

        [Test]
        public void LatestPositionsAndVisibilityDetermineWhichPlugsMoveToTheTissue()
        {
            var session = new LoopSession(new LoopState(Tip), new LoopState(Wing));
            session.Step(Tip, 1, 1, false);
            session.Step(Wing, 1, 1, false);
            session.TryTrackPlug(Tip, Left);
            session.TryTrackPlug(Tip, Right);
            session.TryTrackPlug(Wing, Right);

            Assert.That(session.CollectWithTissue(Left, Left, Radius), Is.Empty);
            var hits = session.CollectWithTissue(Left, Right, Radius, id => id == Tip);
            CollectionAssert.AreEqual(new[] { Tip }, hits);
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.GetPlugState(Wing), Is.EqualTo(PlugState.Loose));
            CollectionAssert.AreEqual(new[] { Wing }, session.CollectWithTissue(Right, Left, Radius));
            Assert.That(session.GetPlugState(Wing), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(2));
        }

        [Test]
        public void MissesAndUnregisteredIdsCannotPlaceTheActivePlug()
        {
            var session = new LoopSession(new LoopState(Tip));
            session.Step(Tip, 1, 1, false);
            foreach (int id in new[] { 0, -1, Wing })
            {
                Assert.That(session.GetPlugState(id), Is.Null);
                Assert.That(session.TryTrackPlug(id, Left), Is.False);
            }
            Assert.That(session.CollectWithTissue(Left, Right, Radius), Is.Empty);
            Assert.That(session.GetPlugState(Tip), Is.EqualTo(PlugState.Loose));
        }

        [Test]
        public void SessionsWithTheSamePoreIdCollectIndependently()
        {
            var first = new LoopSession(new LoopState(Tip));
            var second = new LoopSession(new LoopState(Tip));
            foreach (var session in new[] { first, second })
            {
                session.Step(Tip, 1, 1, false);
                session.TryTrackPlug(Tip, Left);
            }
            CollectionAssert.AreEqual(new[] { Tip }, first.CollectWithTissue(Left, Right, Radius));
            Assert.That(second.GetPlugState(Tip), Is.EqualTo(PlugState.Loose));
            CollectionAssert.AreEqual(new[] { Tip }, second.CollectWithTissue(Left, Right, Radius));
            Assert.That(first.CollectWithTissue(Left, Right, Radius), Is.Empty);
        }
    }
}
