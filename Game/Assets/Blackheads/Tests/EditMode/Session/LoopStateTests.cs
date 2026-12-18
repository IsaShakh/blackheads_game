using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class LoopStateTests
    {
        private const int Tip = 2;
        private const float Frame = 1f / 60;

        [TestCase(0)]
        [TestCase(3)]
        public void MissCanPressSkinButNeverExtracts(int id)
        {
            var loop = new LoopState(Tip);
            var result = loop.Step(id, 1, 10, false);

            Assert.That(result.PoreId, Is.Zero);
            Assert.That(result.Pressure, Is.EqualTo(1));
            Assert.That(result.DetachedThisStep, Is.False);
            Assert.That(loop.Progress, Is.Zero);
            Assert.That(loop.Detached, Is.Null);
        }

        [Test]
        public void CancellationDropsPressureEvenOnPotentialDetachmentFrame()
        {
            var loop = new LoopState(Tip);
            var partial = loop.Step(Tip, 1, 0.45f, false);
            Assert.That(partial.Progress, Is.InRange(0.01f, 0.99f));

            var cancelled = loop.Step(Tip, 1, 5, true);
            Assert.That(cancelled.Pressure, Is.Zero);
            Assert.That(cancelled.Progress, Is.EqualTo(partial.Progress));
            Assert.That(cancelled.DetachedThisStep, Is.False);
            Assert.That(loop.Step(Tip, 0, 5, false).Progress, Is.EqualTo(partial.Progress));
            Assert.That(loop.IsCleared, Is.False);
            Assert.That(loop.Detached, Is.Null);
        }

        [TestCase(0, 1f)]
        [TestCase(Tip, 0f)]
        public void ReleasingOrMissingCannotStoreUpInitialResistance(int id, float pressure)
        {
            var loop = new LoopState(Tip, hardness: 1);
            for (int i = 0; i < 10; i++)
            {
                loop.Step(Tip, 1, 0.15f, false);
                loop.Step(id, pressure, Frame, false);
            }
            Assert.That(loop.Progress, Is.Zero);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void HoldingAndRepeatingOnClearedPoreDetachesOnlyOnce(int fps)
        {
            var loop = new LoopState(Tip, lengthMeters: 0.002f);
            int count = 0;
            DetachedPlug first = null;
            for (int gesture = 0; gesture < 2; gesture++)
            {
                for (int i = 0; i < 2 * fps; i++)
                {
                    var result = loop.Step(Tip, 1, 1f / fps, false);
                    Assert.That(result.Progress, Is.InRange(0f, 1f));
                    if (!result.DetachedThisStep) continue;
                    Assert.That(result.PoreId, Is.EqualTo(Tip));
                    Assert.That(result.Progress, Is.EqualTo(1));
                    first ??= loop.Detached;
                    count++;
                }
                Assert.That(loop.Step(Tip, 0, 0, true).DetachedThisStep, Is.False);
            }
            Assert.That(count, Is.EqualTo(1));
            Assert.That(loop.IsCleared, Is.True);
            Assert.That(loop.Detached, Is.SameAs(first));
            Assert.That(first.PoreId, Is.EqualTo(Tip));
            Assert.That(first.LengthMeters, Is.EqualTo(0.002f));
        }

        [Test]
        public void HardnessDelaysStartAndDepthIncreasesTravelTime()
        {
            var soft = new LoopState(Tip, hardness: 0);
            var hard = new LoopState(Tip, hardness: 1);
            Assert.That(soft.Step(Tip, 1, 0.2f, false).Progress, Is.Positive);
            Assert.That(hard.Step(Tip, 1, 0.2f, false).Progress, Is.Zero);
            Assert.That(hard.Step(Tip, 0.25f, 5f, false).DetachedThisStep, Is.True);

            var shallow = new LoopState(Tip, depthMeters: 0.0005f);
            var deep = new LoopState(Tip, depthMeters: 0.002f);
            Assert.That(shallow.Step(Tip, 1, 0.7f, false).DetachedThisStep, Is.True);
            Assert.That(deep.Step(Tip, 1, 0.7f, false).DetachedThisStep, Is.False);
            Assert.That(deep.Progress, Is.Positive);
        }

        [Test]
        public void PressureIsBoundedAndInvalidTimeCannotAdvanceExtraction()
        {
            var loop = new LoopState(Tip);
            Assert.That(loop.Step(Tip, 2, 0, false).Pressure, Is.EqualTo(1));
            Assert.That(loop.Step(Tip, -1, 5, false).Pressure, Is.Zero);
            Assert.That(loop.Step(Tip, float.NaN, 5, false).Pressure, Is.Zero);
            loop.Step(Tip, 1, -1, false);
            loop.Step(Tip, 1, float.PositiveInfinity, false);
            Assert.That(loop.Progress, Is.Zero);
            Assert.That(loop.Step(Tip, 1, 2, false).DetachedThisStep, Is.True);
        }

        [Test]
        public void SamePressAtThirtyAndSixtyHertzDetachesWithinOneSlowFrame()
        {
            float Run(int fps)
            {
                var loop = new LoopState(Tip);
                for (int i = 1; i <= 2 * fps; i++)
                {
                    var result = loop.Step(Tip, 0.8f, 1f / fps, false);
                    if (!result.DetachedThisStep) continue;
                    Assert.That(result.PoreId, Is.EqualTo(Tip));
                    return (float)i / fps;
                }
                Assert.Fail("No detachment during the hold.");
                return 0;
            }

            var at30 = Run(30);
            var at60 = Run(60);
            TestContext.WriteLine($"Tip: 30 Hz {at30:F4} s, 60 Hz {at60:F4} s");
            Assert.That(at30, Is.EqualTo(at60).Within(1f / 30));
        }
    }
}
