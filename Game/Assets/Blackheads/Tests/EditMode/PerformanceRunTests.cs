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
            if (File.Exists(run?.FramesPath)) File.Delete(run.FramesPath);
            if (File.Exists(run?.IntervalsPath)) File.Delete(run.IntervalsPath);
            if (File.Exists(run?.FilePath)) File.Delete(run.FilePath);
            Application.targetFrameRate = previous;
        }

        [Test]
        public void DeviceFramesKeepFastContactAndIdleInOrder()
        {
            run = PerformanceRun.Start(session,Config,Application.temporaryCachePath,shortWindow:true);
            var contact = new PerformanceRun.Marker("contact","jaw",ToolKind.Vacuum,PhaseKind.Neck);
            var idle = new PerformanceRun.Marker("idle","nose",ToolKind.Loop,null);
            for (int n=0;n<=330;n++) run.Sample(n*.01,120,marker:n==90 ? contact : idle);
            var path = Path.Combine(Application.temporaryCachePath,Path.GetFileName(run.FilePath).Replace("window-","frames-"));
            Assert.IsTrue(File.Exists(path));
            var rows = File.ReadAllLines(path);
            Assert.AreEqual(241,rows.Length);
            StringAssert.Contains(",90,900000000,10000000,0,0,\"contact\",\"jaw\",Vacuum,Neck,",rows[1]);
            StringAssert.Contains(",91,910000000,10000000,0,0,\"idle\",\"nose\",Loop,NA,",rows[2]);
            Assert.AreEqual(1,File.ReadAllLines(run.IntervalsPath).Length);
        }

        [Test]
        public void DeviceWindowSkipsWarmupAndReportsExactly240Intervals()
        {
            run = PerformanceRun.Start(session,Config,Application.temporaryCachePath,shortWindow:true);
            run.Sample(0,100);
            for (int n=1;n<=90;n++) run.Sample(n,150);
            double now = 90;
            for (int n=1;n<=239;n++) run.Sample(now+=n*.001,200);
            Assert.IsFalse(File.Exists(run.FilePath));
            Assert.IsFalse(File.Exists(run.IntervalsPath));
            run.Sample(now+.240,220);
            Assert.That(Path.GetFileName(run.FilePath),Does.StartWith("window-"));
            string[] rows = File.ReadAllLines(run.FilePath);
            Assert.AreEqual(2,rows.Length);
            StringAssert.StartsWith("sample,240,8.299,228.000,215,240.000,NA,NA,",rows[1]);
            StringAssert.EndsWith(",warmup_frames,p50_ms,p99_ms,over_budget",rows[0]);
            StringAssert.EndsWith(",90,120.000,238.000,224",rows[1]);
            var slow = File.ReadAllLines(run.IntervalsPath);
            Assert.AreEqual(225,slow.Length);
            StringAssert.Contains(",106,90136000000,17000000,1,0,",slow[1]);
            Assert.AreEqual(previous,Application.targetFrameRate);
        }

        [Test]
        public void DeviceWindowDoesNotProduceResultsWhenInterrupted()
        {
            run = PerformanceRun.Start(session,Config,Application.temporaryCachePath,shortWindow:true);
            for (int i=0;i<330;i++) run.Sample(i*.02,100);
            run.Stop();
            run.Sample(600,150);
            Assert.IsFalse(File.Exists(run.FramesPath));
            Assert.IsFalse(File.Exists(run.FilePath));
            Assert.IsFalse(File.Exists(run.IntervalsPath));
            Assert.AreEqual(previous,Application.targetFrameRate);
        }

        [Test]
        public void IntervalBelongsToItsStartEvenAcrossAWindowBoundary()
        {
            run=PerformanceRun.Start(session,Config,Application.temporaryCachePath);
            var contact=new PerformanceRun.Marker("contact","cheek",ToolKind.Tweezers,PhaseKind.Neck);
            var idle=new PerformanceRun.Marker("idle","nose",ToolKind.Loop,null);
            run.Sample(2,100,marker:idle);
            run.Sample(61.99,100,marker:contact);
            run.Sample(62.02,120,4,double.NaN,idle);
            run.Sample(542,120,marker:contact);
            run.Sample(542.02,120,0,1.25,idle);
            run.Sample(602,100);
            var rows=File.ReadAllLines(run.FilePath);
            Assert.That(rows[1],Does.StartWith("first,2,").And.EndWith(",2"));
            Assert.That(rows[2],Does.StartWith("last,2,").And.EndWith(",2"));
            StringAssert.EndsWith(",0,30.000,59990.000,2",rows[1]);
            StringAssert.EndsWith(",0,20.000,59980.000,2",rows[2]);
            var intervals=File.ReadAllLines(run.IntervalsPath);
            Assert.AreEqual(6,intervals.Length,"Also retain slow intervals between the windows");
            StringAssert.EndsWith(",1,59990000000,30000000,1,1,\"contact\",\"cheek\",Tweezers,Neck,4,NA",intervals[2]);
            StringAssert.Contains(",2,60020000000,479980000000,1,1,\"idle\",\"nose\",Loop,NA,",intervals[3]);
            StringAssert.EndsWith(",3,540000000000,20000000,1,0,\"contact\",\"cheek\",Tweezers,Neck,NA,1.25",intervals[4]);
        }

        [TestCase(60,20)]
        [TestCase(30,40)]
        public void SeparatesBudgetFromLongFrames(int fps,int ms)
        {
            run=PerformanceRun.Start(session,"{\"targetFps\":"+fps+"}",Application.temporaryCachePath);
            run.Sample(0,100);
            run.Sample(ms*.001,100);
            for(int t=ms+10;t<=600000;t+=10) run.Sample(t*.001,100);
            var report=File.ReadAllLines(run.FilePath);
            Assert.That(report[0],Does.EndWith(",over_budget"));
            string[] first=report[1].Split(',');
            Assert.AreEqual((1,0),(int.Parse(first[^1]),int.Parse(first[4])));
            Assert.That(report[2],Does.EndWith(",0"));
            string[] slow=File.ReadAllLines(run.IntervalsPath);
            Assert.AreEqual(2,slow.Length);
            StringAssert.Contains(",1,0,",slow[1]);
            StringAssert.EndsWith(",NA,NA",slow[1]);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void IdealPeriodHasNoFalseOverruns(int fps)
        {
            run=PerformanceRun.Start(session,"{\"targetFps\":"+fps+"}",Application.temporaryCachePath);
            for(int i=0;i<=600*fps;i++) run.Sample(4.002+i/(double)fps,100);
            foreach(var row in File.ReadAllLines(run.FilePath)[1..]) StringAssert.EndsWith(",0",row);
            Assert.AreEqual(1,File.ReadAllLines(run.IntervalsPath).Length);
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
            Assert.That(File.Exists(run.IntervalsPath), Is.False);
            Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
        }
    }
}
