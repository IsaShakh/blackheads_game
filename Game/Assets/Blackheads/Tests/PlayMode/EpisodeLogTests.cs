using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Tests
{
    public sealed class EpisodeLogTests
    {
#pragma warning disable CS0649
        [Serializable] sealed class Row
        {
            public string type, caseId, profile, SHA, build, Event, Before, After, reason, Cue, tool;
            public long run, Sequence;
            public int id, part, frame, Score, CollectedCount, RemainingCount, CarrierId;
            public double inputAt, At, u;
            public bool SoundEnabled, HapticsEnabled, Sound, Haptic, centerCrossed, edgeReachable, canScrapeFromRest;
            public Pose Previous, State;
            public Totals snapshot;
        }
        [Serializable] sealed class Pose { public string Owner, Origin; public bool Linked; public double Path; }
        [Serializable] sealed class Totals { public int Score, CollectedCount, RemainingCount; public long Sequence; }
#pragma warning restore CS0649

        readonly List<string> files = new();

        EpisodeLog Begin(LoopSession session, int capacity = 256)
        {
            var log = new EpisodeLog(session, "R5a", "synthetic-01", Revision, capacity: capacity);
            files.Add(log.FilePath);
            return log;
        }

        static string Revision => Environment.GetEnvironmentVariable("BLACKHEADS_TEST_SHA") ?? "test-sha";

        [TearDown]
        public void DeleteTemporaryTraces()
        {
            foreach (string file in files) if (!string.IsNullOrEmpty(file)) File.Delete(file);
            files.Clear();
        }

        static Row[] Read(EpisodeLog log)
        {
            log.Flush();
            Assert.That(log.FilePath, Does.StartWith(Application.persistentDataPath));
            return File.ReadLines(log.FilePath).Select(line => JsonUtility.FromJson<Row>(line)).ToArray();
        }

        static SessionTarget Tip(int id, bool direct = true) =>
            new SessionTarget(id, 1, "nose", shape: new Shape(.001, .5, direct, .0005));

        static void Cross(LoopSession s, int index, double at, bool mounted = true)
        {
            var key = s.Current.Parts[index].Key;
            var input = new Drive(key, ToolCode.Spatula, action: ActionKind.Cross, centerCrossed: true);
            Mount? seat = mounted ? new Mount(key, 7, V3.Zero, System.Numerics.Quaternion.Identity) : null;
            s.Timeline.Push(at, input, seat);
        }

        [Test]
        public void BothBladeChecksButOnlyOneTransfer()
        {
            var s = LoopSession.CreateParts(Tip(9, false), Tip(10));
            using var log = Begin(s);
            Cross(s, 0, .08000000021);
            Cross(s, 1, .09);
            s.Timeline.Flush(.2);
            var rows = Read(log);
            Assert.That((rows[0].caseId, rows[0].profile, rows[0].SHA), Is.EqualTo(("R5a", "synthetic-01", Revision)));
            Assert.That(rows[0].build, Is.Not.Empty);
            var decisions = rows.Where(r => r.type == "blade").ToArray();
            Assert.That(decisions.Select(r => r.id), Is.EqualTo(new[]{9,10}));
            Assert.That(decisions[0].reason, Is.Not.Empty);
            Assert.That(decisions[0].centerCrossed && !decisions[0].canScrapeFromRest, Is.True);
            Assert.That((decisions[1].reason, decisions[1].canScrapeFromRest), Is.EqualTo(("", true)));
            var first = rows.First(r => r.type == "drive");
            Assert.That((first.tool, first.inputAt, first.At), Is.EqualTo(("Spatula", .08000000021, .08)));
            var facts = rows.Where(r => r.type == "transition").ToArray();
            Assert.That(facts.Select(r => r.Event), Is.EqualTo(new[]{"Detached","Collected"}));
            Assert.True(facts.All(r => r.tool == "Spatula"));
            Assert.That(facts.Select(r => r.Sequence), Is.EqualTo(s.Transitions.Select(t => t.Sequence)));
            Assert.That(facts.All(r => r.id == 10 && r.part == 0 && r.frame == first.frame && r.run == s.Current.Run), Is.True);
            Assert.That((facts[0].Before, facts[0].After, facts[0].CarrierId), Is.EqualTo(("Target","Tray",7)));
            Assert.That((facts[0].Previous.Linked, facts[0].State.Linked, facts[0].State.Origin), Is.EqualTo((true,false,"nose")));
            Assert.That((facts[0].CollectedCount, facts[0].snapshot.CollectedCount), Is.EqualTo((0,1)));
            Assert.That(facts.Count(f => f.Sound || f.Haptic), Is.EqualTo(1));
            TestContext.WriteLine(File.ReadAllText(log.FilePath));
        }

        [TestCase(true,true)]
        [TestCase(true,false)]
        [TestCase(false,true)]
        [TestCase(false,false)]
        public void RebindDoesNotReplay(bool sound, bool haptic)
        {
            var s = LoopSession.CreateParts(Tip(9), Tip(10));
            s.SoundEnabled = sound;
            s.HapticsEnabled = haptic;
            using var log = Begin(s);
            var go = new GameObject("feedback");
            try
            {
                var player = go.AddComponent<LoopFeedback>();
                player.Bind(s);
                int clicks = 0, pulses = 0;
                s.SoundRequested += () => clicks++;
                s.HapticRequested += () => pulses++;
                Cross(s, 0, .1);
                Cross(s, 1, .11);
                s.Timeline.Flush(.3);
                player.enabled = false;
                player.enabled = true;
                player.Bind(null);
                player.Bind(s);
                player.Bind(s.CreateRestarted());
                var facts = Read(log).Where(r => r.type == "transition").ToArray();
                Assert.That(facts.Select(r => r.Event), Is.EqualTo(new[]{"Detached","Collected","Detached","Completed","Collected"}));
                Assert.That(facts.All(r => r.SoundEnabled == sound && r.HapticsEnabled == haptic), Is.True);
                Assert.That((clicks, pulses), Is.EqualTo((sound ? 1 : 0, haptic ? 1 : 0)));
                Assert.That((facts.Count(r => r.Sound), facts.Count(r => r.Haptic)), Is.EqualTo((clicks,pulses)));
                Assert.That(facts[3].snapshot.CollectedCount, Is.EqualTo(2));
                Assert.That((s.Score, s.CollectedCount, s.RemainingCount), Is.EqualTo((2,2,0)));
                Assert.That(s.Journal.Last().Key, Is.EqualTo(s.Transitions.Last().Key));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancelOrMissingCarrierIsNotASuccess(bool cancel)
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s);
            Cross(s, 0, .1, mounted: cancel);
            s.Timeline.Flush(.2, cancel ? .1 : null);
            var rows = Read(log);
            Assert.That(rows.Single(r => r.type == "blade").reason, Is.Not.Empty);
            Assert.False(rows.Any(r => r.type == "transition" || r.Sound || r.Haptic));
            Assert.That(s.Score, Is.Zero);
        }

        [Test]
        public void MotorStopsOnCancelMuteAndRebind()
        {
            var s = LoopSession.CreateParts(Tip(1));
            var key = s.Current.Parts[0].Key;
            using var log = Begin(s);
            var go = new GameObject("motor");
            try
            {
                var player = go.AddComponent<LoopFeedback>();
                player.Bind(s);
                void Start(double at)
                {
                    s.Timeline.Push(at, new Drive(key, ToolCode.Vacuum, 1),
                        new Mount(key, 1, V3.Zero, System.Numerics.Quaternion.Identity));
                    s.Timeline.Flush(at);
                    Assert.True(go.GetComponents<AudioSource>().Any(a => a.loop && a.volume > 0));
                }
                void Quiet() => Assert.False(go.GetComponents<AudioSource>().Any(a => a.loop && a.volume > 0));
                Start(.1);
                s.Timeline.Flush(.2, .15);
                Quiet();
                Start(.3);
                s.SoundEnabled = false;
                Quiet();
                s.SoundEnabled = true;
                Quiet();
                Start(.4);
                player.Bind(null);
                player.Bind(s);
                Quiet();
                Assert.That(s.Score, Is.Zero);
                Assert.True(Read(log).Any(r => r.type == "cancel" && r.At == .15));
            Assert.True(Read(log).Any(r => r.type == "stop" && r.At == .15));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void LostSupportKeepsExactDriveAndValidJson()
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s);
            s.Timeline.Push(.4, new Drive(s.Current.Parts[0].Key, ToolCode.Loop, double.NaN));
            s.Timeline.Flush(.5);
            Assert.That(Read(log).Single(r => r.type == "drive").reason, Is.EqualTo("support"));
            string text = File.ReadAllText(log.FilePath);
            Assert.That(text, Does.Not.Contain("NaN").And.Not.Contain("Infinity"));
            Assert.That(s.Score, Is.Zero);
        }

        [Test]
        public void LandingAndPickupKeepTheirOwnSnapshotsWithoutNewAccent()
        {
            var s = LoopSession.CreateParts(Tip(4));
            using var log = Begin(s);
            var key = s.Current.Parts[0].Key;
            s.Timeline.Push(.1, new Drive(key, ToolCode.Loop, 1));
            s.Timeline.Flush(.85);
            Assert.True(s.TryLand(new LandingData(key, .9, 7, V3.UnitX, V3.Zero, V3.UnitY, V3.UnitZ, new[]{V3.Zero})));
            s.Timeline.Push(1, new Drive(key, ToolCode.Tissue, action: ActionKind.Pickup),
                new Mount(key, 1, V3.Zero, System.Numerics.Quaternion.Identity, 9, V3.UnitZ));
            s.Timeline.Flush(1.2);
            var facts = Read(log).Where(r => r.type == "transition").ToArray();
            Assert.That(facts.Select(r => r.Event), Is.EqualTo(new[]{"Detached","Completed","Landed","Collected"}));
            Assert.That(facts.Select(r => r.tool), Is.EqualTo(new[]{"Loop","Loop","","Tissue"}));
            Assert.That(facts.Select(r => r.Previous.Owner), Is.EqualTo(new[]{"Target","Target","InFlight","Landed"}));
            Assert.That(facts.Select(r => r.At), Is.EqualTo(new[]{.83,.83,.9,1}));
            Assert.That(facts.Count(f => f.Sound || f.Haptic), Is.EqualTo(1));
            Assert.That(facts.Last().snapshot.Sequence, Is.EqualTo(s.Current.Sequence));
        }

#if UNITY_EDITOR
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator DiagnosticsFlushOnReplacementAndNeverMixPerformance()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Blackheads/Input/InputTest.unity",
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
            var panel = Object.FindFirstObjectByType<LoopDiagnostics>();
            var s = LoopSession.CreateParts(Tip(9));
            panel.Bind(s);
            var log = panel.BeginEpisode("sample", "nose", "test");
            Assert.NotNull(log);
            files.Add(log.FilePath);
            Cross(s, 0, .1);
            s.Timeline.Flush(.1);
            panel.Bind(s.CreateRestarted());
            Assert.That(Read(log).Count(r => r.type == "transition"), Is.EqualTo(3));
            panel.PerformanceConfig = "{\"targetFps\":30}";
            panel.Bind(s.CreateRestarted());
            try { Assert.Throws<InvalidOperationException>(() => panel.BeginEpisode("sample", "nose", "test")); }
            finally { panel.enabled = false; }
        }
#endif

        [Test]
        public void OverflowIsExplicitAndDoesNotAffectScore()
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s, 1);
            Cross(s, 0, .1);
            s.Timeline.Flush(.2);
            Assert.That((s.Score, s.CollectedCount), Is.EqualTo((1,1)));
            Assert.That(log.Incomplete, Is.True);
            Assert.That(Read(log).Last().type, Is.EqualTo("incomplete"));
        }
    }
}
