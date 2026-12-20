using System;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class TissueSweepTests
    {
        private const float Radius = 0.002f;
        private static readonly Vector3 From = new(-0.01f, 0, 0);
        private static readonly Vector3 To = new(0.01f, 0, 0);

        [Test]
        public void FastStrokeCollectsOnlyTheEdgeHitOnceWithoutAnotherExtraction()
        {
            var tip = new LoopState(2);
            var wing = new LoopState(3);
            var loop = new LoopSession(tip, wing);
            int sounds = 0, haptics = 0, steps = 0;
            loop.SoundRequested += () => sounds++;
            loop.HapticRequested += () => haptics++;
            loop.Stepped += _ => steps++;
            Assert.That(loop.Step(2, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(loop.Step(3, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(loop.Score, Is.EqualTo(2));

            var edge = new Vector3(0, Radius, 0);
            var neighbor = new Vector3(0, -0.0021f, 0);
            Assert.That(loop.TryTrackPlug(2, edge), Is.True);
            Assert.That(loop.TryTrackPlug(3, neighbor), Is.True);
            Assert.That(Vector3.Distance(From, edge), Is.GreaterThan(Radius));
            Assert.That(Vector3.Distance(To, edge), Is.GreaterThan(Radius));

            Assert.That(loop.CollectWithTissue(To, To, Radius), Is.Empty, "An endpoint-only test misses Tip");
            var first = loop.CollectWithTissue(From, To, Radius);
            CollectionAssert.AreEqual(new[] { tip.PoreId }, first);
            Assert.That(loop.CollectWithTissue(To, From, Radius), Is.Empty);
            CollectionAssert.AreEqual(new[] { wing.PoreId }, loop.CollectWithTissue(neighbor, neighbor, Radius));
            CollectionAssert.AreEqual(new[] { tip.PoreId }, first, "Later calls must preserve the first result.");
            Assert.That((loop.Score, steps, sounds, haptics), Is.EqualTo((2, 2, 2, 2)));
            TestContext.WriteLine("20 mm sweep, radius 2 mm: [2], reverse [], neighbor [3], score 2 -> 2.");
        }

        private static DetachedPlug Detach(int id)
        {
            var state = new LoopState(id);
            state.Step(id, 1, 1, false);
            return state.Detached;
        }

        [Test]
        public void MovingLoosePlugUpdatesPositionButCannotRestoreCollectedId()
        {
            var sweep = new TissueSweep();
            var tip = Detach(2);
            sweep.Track(tip, From);
            sweep.Track(tip, To);
            Assert.That(sweep.Collect(From, From, Radius), Is.Empty);
            CollectionAssert.AreEqual(new[] { 2 }, sweep.Collect(To, To, 0));
            sweep.Track(tip, From);
            Assert.That(sweep.Collect(From, To, Radius), Is.Empty);
        }

        [Test]
        public void StrokeIncludesEndCapsButNotTheExtendedLine()
        {
            var sweep = new TissueSweep();
            sweep.Track(Detach(1), From - new Vector3(0.001f, 0, 0));
            sweep.Track(Detach(2), To + new Vector3(0.001f, 0, 0));
            sweep.Track(Detach(3), From - new Vector3(0.003f, 0, 0));
            sweep.Track(Detach(4), To + new Vector3(0.003f, 0, 0));
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, sweep.Collect(From, To, Radius));
            Assert.That(sweep.Collect(To, From, Radius), Is.Empty);
        }

        [Test]
        public void DiagonalStrokeUsesDepthAndSkipsHiddenSideOfFold()
        {
            var sweep = new TissueSweep();
            var end = new Vector3(0.01f, 0.01f, 0.01f);
            sweep.Track(Detach(1), Vector3.Zero);
            sweep.Track(Detach(2), new Vector3(0, 0, 0.001f));
            sweep.Track(Detach(3), new Vector3(0, 0, 0.004f));
            CollectionAssert.AreEqual(new[] { 1 }, sweep.Collect(-end, end, Radius, id => id != 2));
            CollectionAssert.AreEqual(new[] { 2 }, sweep.Collect(end, -end, Radius));
        }

        [Test]
        public void ZeroRadiusIncludesOnlyPointsOnTheAsymmetricStroke()
        {
            var sweep = new TissueSweep();
            var to = new Vector3(0.001f, 0, 0);
            sweep.Track(Detach(1), to);
            sweep.Track(Detach(2), new Vector3(-0.003f, 0, 0));
            sweep.Track(Detach(3), new Vector3(-0.003f, 0, 0.000001f));
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, sweep.Collect(From, to, 0));
        }

        [Test]
        public void SplittingTheStrokeAcrossFramesKeepsTheSameIds()
        {
            var first = Detach(1);
            var next = Detach(2);
            var fast = new TissueSweep();
            var slow = new TissueSweep();
            foreach (var sweep in new[] { fast, slow })
            {
                sweep.Track(first, Vector3.Zero);
                sweep.Track(next, new Vector3(0.007f, 0, 0));
            }
            var left = slow.Collect(From, Vector3.Zero, Radius);
            var right = slow.Collect(Vector3.Zero, To, Radius);
            CollectionAssert.AreEqual(new[] { 1 }, left);
            CollectionAssert.AreEqual(new[] { 2 }, right);
            CollectionAssert.AreEquivalent(new[] { left[0], right[0] }, fast.Collect(From, To, Radius));
        }

        [TestCase(.002f)]
        [TestCase(.004f)]
        [TestCase(.0045f)]
        public void DiagonalEdgeMatchesSplitStrokeAndRejectsTheNextFloatOutside(float radius)
        {
            var to = new Vector3(0.010f, 0.008f, 0);
            var middle = to / 2;
            float outside = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(radius) + 1);
            var fast = new TissueSweep();
            var split = new TissueSweep();
            foreach (var sweep in new[] { fast, split })
            {
                sweep.Track(Detach(1), middle + new Vector3(0, 0, radius));
                sweep.Track(Detach(2), middle + new Vector3(0, 0, outside));
            }
            var firstHalf = split.Collect(Vector3.Zero, middle, radius);
            CollectionAssert.AreEqual(new[] { 1 }, firstHalf);
            Assert.That(split.Collect(middle, to, radius), Is.Empty);
            CollectionAssert.AreEqual(firstHalf, fast.Collect(Vector3.Zero, to, radius));
            Assert.That(fast.Collect(to, Vector3.Zero, radius), Is.Empty);
        }

        [Test]
        public void OnlyDetachedPlugsCanBeTracked()
        {
            var sweep = new TissueSweep();
            var pore = new LoopState(2);
            pore.Step(2, 1, 0.4f, false);
            Assert.That(pore.Progress, Is.InRange(0.01f, 0.99f));
            Assert.Throws<ArgumentNullException>(() => sweep.Track(pore.Detached, Vector3.Zero));
            Assert.That(sweep.Collect(From, To, Radius), Is.Empty);
        }

        [Test]
        public void InvalidSamplesDoNotConsumeThePlug()
        {
            var sweep = new TissueSweep();
            var tip = Detach(2);
            sweep.Track(tip, Vector3.Zero);
            var invalid = new Vector3(float.NaN, 0, 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Track(tip, invalid));
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Collect(invalid, To, Radius));
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Collect(From, invalid, Radius));
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Collect(From, To, -Radius));
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Collect(From, To, float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => sweep.Collect(From, To, float.NaN));
            CollectionAssert.AreEqual(new[] { 2 }, sweep.Collect(From, To, Radius));
        }
    }
}
