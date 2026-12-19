using System.Globalization;
using System.IO;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;

namespace Blackheads.Tests
{
    public class LoopReplayTests
    {
        [TestCase(30)]
        [TestCase(60)]
        public void ThreePoresKeepTheirOwnProgressAndShareOneScore(int fps)
        {
            var bridge = new LoopState(1);
            var tip = new LoopState(2);
            var wing = new LoopState(3);
            var loop = new LoopSession(bridge, tip, wing);
            float dt = 1f / fps;
            int sounds = 0, haptics = 0, steps = 0, pulses = 0, calls = 0;
            loop.SoundRequested += () => sounds++;
            loop.HapticRequested += () => haptics++;
            loop.Stepped += result =>
            {
                steps++;
                if (result.DetachedThisStep) pulses++;
            };

            void Hold(int id, int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    var result = loop.Step(id, 1, dt, false);
                    calls++;
                    Assert.That(result.PoreId, Is.EqualTo(id));
                    Assert.That(result.DetachedThisStep, Is.EqualTo(loop.LastStep.DetachedThisStep));
                }
            }

            Hold(1, fps / 2);
            float partial = bridge.Progress;
            Assert.That(partial, Is.InRange(0.01f, 0.99f));
            Hold(2, fps);
            Assert.That(bridge.Progress, Is.EqualTo(partial));
            Assert.That(wing.Progress, Is.Zero);
            Assert.That(tip.Detached.PoreId, Is.EqualTo(2));
            Assert.That(loop.Score, Is.EqualTo(1));

            var cancelled = loop.Step(1, 1, 1, true);
            calls++;
            Assert.That(cancelled.Pressure, Is.Zero);
            Assert.That(cancelled.Progress, Is.EqualTo(partial));
            Assert.That(sounds + haptics, Is.EqualTo(2));
            Hold(1, fps);
            Hold(3, fps);
            Hold(2, fps);
            Assert.That(bridge.Detached.PoreId, Is.EqualTo(1));
            Assert.That(wing.Detached.PoreId, Is.EqualTo(3));
            Assert.That(loop.Score, Is.EqualTo(3));
            Assert.That(steps, Is.EqualTo(calls));
            Assert.That(pulses, Is.EqualTo(3));
            Assert.That(sounds, Is.EqualTo(3));
            Assert.That(haptics, Is.EqualTo(3));
        }

        [TestCase(2)]
        [TestCase(0)]
        [TestCase(99)]
        public void LeavingAPoreResetsResistanceEvenWithoutAnElapsedFrame(int nextId)
        {
            var loop = new LoopSession(new LoopState(1), new LoopState(2), new LoopState(3));
            loop.Step(1, 1, 0.2f, false);
            var moved = loop.Step(nextId, 1, 0, false);
            Assert.That(moved.PoreId, Is.EqualTo(nextId == 2 ? 2 : 0));
            Assert.That(moved.Pressure, Is.EqualTo(1));
            Assert.That(loop.Step(1, 1, 0.1f, false).Progress, Is.Zero);
        }

        [Test]
        public void DuplicatePoreIdsAreRejected()
        {
            Assert.Throws<System.ArgumentException>(() => new LoopSession(new LoopState(1), new LoopState(1)));
        }

        [Test]
        public void RecordedHoldDetachesTipOnceAtBothFrameRates()
        {
            float at30 = Replay(30);
            float at60 = Replay(60);
            TestContext.WriteLine($"TipHold: 30 Hz {at30:F4} s, 60 Hz {at60:F4} s");
            Assert.That(at30, Is.EqualTo(at60).Within(1f / 30));
        }

        private static float Replay(int fps)
        {
            var samples = File.ReadAllLines(Path.Combine(Application.dataPath,
                "Blackheads/Tests/EditMode/Session/TipHold.csv"));
            var loop = new LoopSession(new LoopState(2));
            int sounds = 0, haptics = 0, steps = 0, pulses = 0;
            float time = 0;
            loop.SoundRequested += () => sounds++;
            loop.HapticRequested += () => haptics++;
            loop.Stepped += result =>
            {
                steps++;
                if (!result.DetachedThisStep) return;
                Assert.That(result.PoreId, Is.EqualTo(2));
                Assert.That(result.Progress, Is.EqualTo(1));
                pulses++;
            };

            // Sample the end of each interval. Always deliver the final release.
            int stride = 60 / fps;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int frame = 0;
                for (int i = 1; i < samples.Length; i++)
                {
                    var fields = samples[i].Split(',');
                    Assert.That(int.Parse(fields[0]), Is.EqualTo(i));
                    bool released = fields[4] == "1";
                    if (!released && i % stride != 0) continue;
                    frame++;
                    int id = int.Parse(fields[1]);
                    float pressure = float.Parse(fields[2], CultureInfo.InvariantCulture);
                    float alignment = float.Parse(fields[3], CultureInfo.InvariantCulture);
                    var result = loop.Step(id, pressure, 1f / fps, released, alignment);
                    if (result.DetachedThisStep) time = (float)frame / fps;
                    Assert.That(sounds, Is.EqualTo(pulses));
                    Assert.That(haptics, Is.EqualTo(pulses));
                }
                Assert.That(steps, Is.EqualTo((attempt + 1) * frame));
                Assert.That(loop.LastStep.Pressure, Is.Zero);
                Assert.That(loop.Score, Is.EqualTo(1));
                Assert.That(pulses, Is.EqualTo(1));
                Assert.That(time, Is.Positive);
            }
            return time;
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void IndependentChannelsOnlyFireOnDetachment(bool sound, bool haptics)
        {
            var loop = new LoopSession(new LoopState(2)) { SoundEnabled = sound, HapticsEnabled = haptics };
            int clicks = 0, taps = 0;
            loop.SoundRequested += () => clicks++;
            loop.HapticRequested += () => taps++;
            loop.Step(0, 1, 2, false);
            loop.Step(2, 1, 0.1f, false);
            Assert.That(loop.Step(2, 1, 2, true).Pressure, Is.Zero);
            Assert.That(clicks + taps + loop.Score, Is.Zero);

            Assert.That(loop.Step(2, 1, 2, false).DetachedThisStep, Is.True);
            Assert.That(clicks, Is.EqualTo(sound ? 1 : 0));
            Assert.That(taps, Is.EqualTo(haptics ? 1 : 0));
            Assert.That(loop.Score, Is.EqualTo(1));
        }
    }
}
