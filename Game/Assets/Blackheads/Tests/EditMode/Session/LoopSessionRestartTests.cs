using System.Collections.Generic;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class LoopSessionRestartTests
    {
        [Test]
        public void SinglePoreCompletesAfterStepAndLastPickupDoesNotRepeatIt()
        {
            var session = new LoopSession(new LoopState(17));
            var events = new List<string>();
            session.Stepped += step =>
            {
                if (step.DetachedThisStep) events.Add($"detached {step.PoreId}");
            };
            session.Completed += id =>
            {
                Assert.That(session.IsComplete, Is.True);
                Assert.That(session.RemainingCount, Is.Zero);
                Assert.That(session.Score, Is.EqualTo(1));
                Assert.That(session.GetPlugState(id), Is.EqualTo(PlugState.Loose));
                events.Add($"completed {id}");
            };

            session.Step(0, 1, 2, false);
            session.Step(17, 1, .4f, false);
            session.Step(17, 1, 2, true);
            Assert.That(session.IsComplete, Is.False);
            Assert.That(events, Is.Empty);
            Assert.That(session.Step(17, 1, 1, false).DetachedThisStep, Is.True);
            CollectionAssert.AreEqual(new[] { "detached 17", "completed 17" }, events);
            Assert.That(session.TryTrackPlug(17, Vector3.Zero), Is.True);
            CollectionAssert.AreEqual(new[] { 17 }, session.CollectWithTissue(Vector3.Zero, Vector3.Zero, .001f));
            Assert.That(session.CollectWithTissue(Vector3.Zero, Vector3.Zero, .001f), Is.Empty);
            Assert.That(session.Step(17, 1, 1, false).DetachedThisStep, Is.False);
            Assert.That(session.GetPlugState(17), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(1));
            Assert.That(events.Count, Is.EqualTo(2));

            session.HapticsEnabled = false;
            var next = session.CreateRestarted();
            Assert.That(next.HapticsEnabled, Is.False);
            Assert.That(next.GetPlugState(17), Is.EqualTo(PlugState.InPore));
            Assert.That(next.RemainingCount, Is.EqualTo(1));
            Assert.That(next.Step(17, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(next.IsComplete, Is.True);
            Assert.That(events.Count, Is.EqualTo(2), "Old listeners must not follow a new session.");
        }

        [Test]
        public void RestartDropsPartialLooseAndCollectedStateButKeepsPoreSettings()
        {
            var original = new LoopSession(new LoopState(8), new LoopState(42),
                new LoopState(91, depthMeters: .002f, hardness: .8f)) { SoundEnabled = false };
            int oldSteps = 0;
            original.Stepped += _ => oldSteps++;
            original.Step(8, 1, 1, false);
            original.TryTrackPlug(8, Vector3.Zero);
            original.CollectWithTissue(Vector3.Zero, Vector3.Zero, .001f);
            original.Step(42, 1, 1, false);
            original.TryTrackPlug(42, Vector3.One);
            float partial = original.Step(91, 1, .6f, false).Progress;
            Assert.That(partial, Is.InRange(.01f, .99f));

            var next = original.CreateRestarted();
            Assert.That(next, Is.Not.SameAs(original));
            Assert.That(next.SoundEnabled, Is.False);
            Assert.That(next.HapticsEnabled, Is.True);
            Assert.That(next.IsComplete, Is.False);
            Assert.That(next.LastStep, Is.EqualTo(default(LoopResult)));
            Assert.That((next.Score, next.RemainingCount), Is.EqualTo((0, 3)));
            foreach (int id in new[] { 8, 42, 91 })
            {
                Assert.That(next.GetPlugState(id), Is.EqualTo(PlugState.InPore));
                Assert.That(next.TryGetLoosePosition(id, out _), Is.False);
                Assert.That(next.TryTrackPlug(id, Vector3.Zero), Is.False);
            }
            Assert.That(next.CollectWithTissue(Vector3.Zero, Vector3.One, .001f), Is.Empty);
            Assert.That(next.Step(91, 1, .6f, false).Progress, Is.EqualTo(partial));
            Assert.That(next.Step(8, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(next.TryTrackPlug(8, Vector3.One), Is.True);
            CollectionAssert.AreEqual(new[] { 8 }, next.CollectWithTissue(Vector3.One, Vector3.One, .001f));
            Assert.That(oldSteps, Is.EqualTo(3));
            Assert.That(original.GetPlugState(8), Is.EqualTo(PlugState.OnTissue));
            Assert.That(original.TryGetLoosePosition(42, out _), Is.True);
            Assert.That(original.LastStep.Progress, Is.EqualTo(partial));
        }
    }
}
