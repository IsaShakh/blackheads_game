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
        [Serializable] sealed class Totals
        {
            public int Score, CollectedCount, RemainingCount;
            public long Sequence;
            public Split[] SplitAfter;
        }
        [Serializable] sealed class Split { public int id, part; }
        [Serializable] sealed class Metadata { public Target[] targets; public Totals snapshot; }
        [Serializable] sealed class Target
        {
            public double SecondSeconds, SeamSlackM;
            public double[] LengthsM;
            public Group[] Groups;
        }
        [Serializable] sealed class Group { public int[] Indices; public double Seconds; }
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

        static StreamReader OpenReader(EpisodeLog log)
        {
            log.Flush();
            Assert.That(log.FilePath, Does.StartWith(Application.persistentDataPath));
            // Flush leaves the writer open. Windows requires the reader to share write access.
            return new StreamReader(File.Open(log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        }

        static Row[] Read(EpisodeLog log)
        {
            using var reader = OpenReader(log);
            var rows = new List<Row>();
            while (reader.ReadLine() is string line) rows.Add(JsonUtility.FromJson<Row>(line));
            return rows.ToArray();
        }

        static string ReadText(EpisodeLog log)
        {
            using var reader = OpenReader(log);
            return reader.ReadToEnd();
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
        public void ReaderAllowsOpeningTheJournalForAppend()
        {
            // Mono on macOS checks the share mode of the first handle.
            // Open the reader first to catch a reader that denies write access.
            var log = Begin(LoopSession.CreateParts(Tip(9)));
            log.Dispose();
            using var reader = OpenReader(log);
            using var writer = File.Open(log.FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
            Assert.That(reader.BaseStream.CanWrite, Is.False);
            Assert.That(writer.CanWrite, Is.True);
        }

        [Test]
        public void ReadingBetweenFlushesKeepsTheEpisodeOpen()
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s);
            Assert.That(Read(log).Single().type, Is.EqualTo("header"));
            Cross(s, 0, .1);
            s.Timeline.Flush(.2);
            var rows = Read(log);
            Assert.That(rows.Count(r => r.type == "header"), Is.EqualTo(1));
            Assert.That(rows.Where(r => r.type == "transition").Select(r => r.Event),
                Is.EqualTo(new[] { "Detached", "Completed", "Collected" }));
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
            TestContext.WriteLine(ReadText(log));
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
            string text = ReadText(log);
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
        public void RebindingInsideSignalCannotPlayAnOldRun()
        {
            var s = LoopSession.CreateParts(Tip(9));
            var go = new GameObject("old subscription");
            try
            {
                var player = go.AddComponent<LoopFeedback>();
                s.FeedbackRequested += _ => player.Bind(null);
                player.Bind(s);
                Cross(s, 0, .1);
                Assert.DoesNotThrow(() => s.Timeline.Flush(.2));
                Assert.That(s.Score, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ClosingInsidePublicationKeepsEntireGroup(bool restart)
        {
            var s = LoopSession.CreateParts(Tip(9));
            var log = Begin(s);
            if (restart) s.GroupCommitted += _ => { s.CreateRestarted(); log.Dispose(); };
            else s.FeedbackRequested += _ => log.Dispose();
            Cross(s, 0, .1);
            s.Timeline.Flush(.2);
            var facts = Read(log).Where(r => r.type == "transition").ToArray();
            Assert.That(facts.Select(r => r.Event), Is.EqualTo(new[] {"Detached","Completed","Collected"}));
            Assert.That(facts.Count(f => f.Sound), Is.EqualTo(restart ? 0 : 1));
        }

        [Test]
        public void RefusedLoadsAndConflictingPickupsKeepReasons()
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s);
            var p = s.Current.Parts[0];
            s.Timeline.Push(.01, new Drive(p.Key, ToolCode.Tweezers, 1));
            s.Timeline.Push(.02, new Drive(p.Key, ToolCode.Vacuum, 1));
            s.Timeline.Push(.1, new Drive(p.Key, ToolCode.Loop, 1));
            s.Timeline.Flush(.85);
            Assert.True(s.TryLand(new LandingData(p.Key, .9, 7, V3.UnitX, V3.Zero, V3.UnitY, V3.UnitZ, new[]{V3.Zero})));
            foreach (int id in new[]{1, 2})
                s.Timeline.Push(1, new Drive(p.Key, ToolCode.Tissue, action: ActionKind.Pickup),
                    new Mount(p.Key, id, V3.Zero, System.Numerics.Quaternion.Identity, 9, V3.UnitZ));
            s.Timeline.Flush(1.2);
            Assert.That(s.CollectedCount, Is.Zero);
            Assert.That(Read(log).Where(r => r.type == "drive").Select(r => r.reason),
                Is.EqualTo(new[]{"ineligible","mount","","conflict","conflict"}));
        }

        [Test]
        public void HeaderPreservesShapeAndPermanentSeams()
        {
            var lengths = Enumerable.Repeat(.002, 5).ToArray();
            var bundle = Shape.Bundle(lengths, .0001, .0002, new StrandGroup(.4,.001,.25,.3,0,1),
                new StrandGroup(.6,.001,.25,.4,2,3,4));
            var s = LoopSession.CreateParts(new SessionTarget(5,5,"nose",shape: Shape.Drop(.25,.2,.4,.6,.25)),
                new SessionTarget(8,8,"nose",2,bundle));
            var key = s.Current.Parts[1].Key;
            s.Timeline.Push(0, new Drive(key,ToolCode.Tweezers,t:1,c:1));
            s.Timeline.Flush(.15);
            Assert.That(s.Current.SplitAfter.Single(), Is.EqualTo(key));
            using var log = Begin(s);
            using var reader = OpenReader(log);
            var header = JsonUtility.FromJson<Metadata>(reader.ReadLine());
            Assert.That(header.targets[0].SecondSeconds, Is.EqualTo(.6));
            Assert.That(header.targets[1].SeamSlackM, Is.EqualTo(.0002));
            Assert.That(header.targets[1].LengthsM, Is.EqualTo(lengths));
            Assert.That(header.targets[1].Groups[1].Indices, Is.EqualTo(new[]{2,3,4}));
            Assert.That(header.targets[1].Groups[1].Seconds, Is.EqualTo(.4));
            var seam = header.snapshot.SplitAfter.Single();
            Assert.That((seam.id,seam.part), Is.EqualTo((8,0)));
        }

        [Test]
        public void ExplicitWriteInsideGroupDoesNotReplaceRequests()
        {
            var s = LoopSession.CreateParts(Tip(9));
            using var log = Begin(s);
            s.GroupCommitted += snapshot => log.Write(s.Transitions[0], snapshot);
            Cross(s, 0, .1);
            s.Timeline.Flush(.2);
            var row = Read(log).Single(r => r.Event == "Detached");
            Assert.True(row.SoundEnabled && row.HapticsEnabled && row.Sound && row.Haptic);
        }

        [Test]
        public void VacuumWithZeroLoadCannotStartMotorOnFilament()
        {
            var s = LoopSession.CreateParts(new SessionTarget(9,9,"nose",
                shape: Shape.Filament(.001,.0002,.25,.5,.5,.4)));
            var key = s.Current.Parts[0].Key;
            var cues = new List<Feedback>();
            s.FeedbackRequested += cues.Add;
            s.Timeline.Push(.1, new Drive(key, ToolCode.Vacuum, p:0, c:1),
                new Mount(key,1,V3.Zero,System.Numerics.Quaternion.Identity));
            s.Timeline.Flush(.2);
            Assert.False(cues.Any(cue => cue.Cue == CueKind.Motor));
        }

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
