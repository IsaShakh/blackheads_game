using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;

namespace Blackheads.Tests
{
    public class PerformanceRunTests
    {
        private const string Config = "{\"targetFps\":60,\"gitSha\":\"abcdef\"}";
        private readonly LoopSession session = new(new LoopState(1));
        private PerformanceRun run;
        private int previous;

        [SetUp]
        public void RememberRate() => previous = Application.targetFrameRate;

        [TearDown]
        public void Cleanup()
        {
            run?.Stop();
            if (File.Exists(run?.FilePath)) File.Delete(run.FilePath);
            Application.targetFrameRate = previous;
        }

        [Test]
        public void OrdinaryBuildDoesNotRecordOrChangeFrameRate()
        {
            Assert.That(PerformanceRun.Start(session, "{}", Application.temporaryCachePath), Is.Null);
            Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
            Assert.That(Resources.Load<TextAsset>("BlackheadsPerformance").text.Trim(), Is.EqualTo("{}"));
        }

        [Test]
        public void WindowsUseRealIntervalsNearestRankAndPeakBetweenMinutes()
        {
            run = PerformanceRun.Start(session, Config, Application.temporaryCachePath);
            Assert.That(run, Is.Not.Null);
            Assert.That(Application.targetFrameRate, Is.EqualTo(60));
            run.Sample(100, 1000);
            // Exactly 95% at 19 ms. The remaining 5% at 39 ms take the window to 60 s.
            for (int i = 1; i <= 3000; i++)
                run.Sample(100 + (i * 19 + System.Math.Max(i - 2850, 0) * 20) / 1000d, 1100, 5, 2);
            run.Sample(400, 9999);
            run.Sample(640, 1200);
            for (int i = 1; i < 1800; i++) run.Sample(640 + i / 30d, 1300);
            Assert.That(File.Exists(run.FilePath), Is.False);
            run.Sample(700, 1400);
            Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
            string[] rows = File.ReadAllLines(run.FilePath);
            Assert.That(rows.Length, Is.EqualTo(3));
            Assert.That(rows[1], Does.StartWith("first,3000,50.000,19.000,150,39.000,5.000,2.000,"));
            Assert.That(rows[2], Does.StartWith("last,1800,30.000,33.333,1800,33.333,NA,NA,"));
            Assert.That(rows[2], Does.Contain(",1000,9999,1400,60,1,NA,0,0,abcdef,"));
            run.Sample(710, 20000);
            Assert.That(File.ReadAllLines(run.FilePath), Is.EqualTo(rows));
        }

        [TestCase(30, 1200)]
        [TestCase(60, 2400)]
        public void FramesExactlyAtTheLimitAreNotLong(int fps, int count)
        {
            run = PerformanceRun.Start(session, "{\"targetFps\":" + fps + "}", Application.temporaryCachePath);
            const double origin = 4.002;
            for (int i = 0; i <= count; i++) run.Sample(origin + i * 60d / count, 0);
            run.Sample(origin + 540, 0);
            for (int i = 1; i <= count; i++)
                run.Sample(origin + 540 + i * 60d / count + (i == 1 ? .000001 : 0), 0);
            var rows = File.ReadAllLines(run.FilePath);
            foreach (var row in rows[1..])
            {
                var values = row.Split(',');
                Assert.That(values[1], Is.EqualTo(count.ToString()), "Exclusive end of minute");
                Assert.That(values[4], Is.EqualTo(values[0] == "first" ? "0" : "1"), "One extra microsecond");
            }
        }

        [Test]
        public void InterruptedRunRestoresLimitAndCannotProduceACompleteFile()
        {
            run = PerformanceRun.Start(session, Config, Application.temporaryCachePath);
            Assert.That(run, Is.Not.Null);
            run.Sample(0, 100);
            run.Sample(59, 150);
            run.Stop();
            run.Sample(600, 200);
            Assert.That(File.Exists(run.FilePath), Is.False);
            Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
        }
    }
}
