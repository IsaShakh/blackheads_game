using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class ContactTimelineTests
    {
        [Test]
        public void RoundedProgressIsNotAnIrreversibleRelease()
        {
            var loop = new LoopState(4, depthMeters: .001f);
            double limit = .23 + (double).001f / .002;
            Assert.That((double).73f, Is.LessThan(limit));
            var result = loop.Step(4, 1, .73f, false);
            Assert.That(result.Progress, Is.EqualTo(1f));
            Assert.That(result.DetachedThisStep || loop.IsCleared, Is.False);
            Assert.That(loop.Step(4, 1, .000001f, false).DetachedThisStep, Is.True);
        }

        static LoopSession Tip(int id = 4, bool scrape = false) =>
            new LoopSession(new LoopState(id, new Shape(.001, .5, canScrapeFromRest: scrape)));

        static PartState Part(LoopSession session) => session.Current.Parts.Single();

        static void Half(LoopSession s)
        {
            var key = Part(s).Key;
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1, rampSeconds: .4));
            s.Timeline.Push(.68, new Drive(key, ToolCode.Loop, action: ActionKind.Release));
        }

        static void Play(LoopSession s, int fps, double end, double? cancel = null)
        {
            for (int i = 1; fps > 0 && (double)i / fps < (cancel ?? end); i++)
                s.Timeline.Flush((double)i / fps, null);
            s.Timeline.Flush(end, cancel);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(0)]
        public void CancelBeforeAtAfterLimit(int fps)
        {
            var scores = new List<int>();
            foreach (double tc in new[] { 1.249, 1.250, 1.251 })
            {
                var s = Tip();
                Half(s);
                s.Timeline.Push(1, new Drive(Part(s).Key, ToolCode.Tweezers, p: 1));
                Play(s, fps, 1.3, tc);
                scores.Add(s.Score);
                var part = Part(s);
                if (tc < 1.25)
                {
                    Assert.That(part.Path, Is.EqualTo(.998).Within(1e-12));
                    Assert.That(part.Linked && !part.LimitPending, Is.True);
                }
                else if (tc == 1.25)
                {
                    Assert.That(part.Linked && part.LimitPending, Is.True);
                    Assert.That(part.Path, Is.EqualTo(1));
                }
                else
                {
                    Assert.That(s.Transitions.Single(x => x.Event == EventKind.Detached).At, Is.EqualTo(1.25));
                    Assert.That(part.Owner, Is.EqualTo(Owner.InFlight));
                }
            }
            CollectionAssert.AreEqual(new[] { 0, 0, 1 }, scores);
        }

        [Test]
        public void RampResistanceAndTravelAreIntegratedOnce()
        {
            var s = Tip();
            Half(s);
            var key = Part(s).Key;
            s.Timeline.Push(1, new Drive(key, ToolCode.Tweezers, p: 1));
            s.Timeline.Push(1.3, new Drive(key, ToolCode.Tweezers, action: ActionKind.Release));
            s.Timeline.Flush(.43);
            Assert.That(Part(s).Path, Is.EqualTo(0).Within(1e-14));
            s.Timeline.Flush(.68);
            Assert.That(Part(s).Path, Is.EqualTo(.5).Within(1e-12));
            Assert.That(Part(s).Volume, Is.EqualTo(.425).Within(1e-12));
            s.Step(4, 1, 1, false);
            s.Timeline.Flush(.68);
            Assert.That(s.Score, Is.Zero);
            s.Timeline.Flush(1.1);
            Assert.That(Part(s).Path, Is.EqualTo(.7).Within(1e-12));
            Assert.That(Part(s).Volume, Is.EqualTo(.637).Within(1e-12));
            s.Timeline.Flush(1.25);
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Jaws));
            s.Timeline.Flush(1.3);
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.InFlight));
            CollectionAssert.AreEqual(new[] { 1.25, 1.25, 1.3 }, s.Transitions.Select(t => t.At));
        }

        [Test]
        public void ActualFloatDepthMovesTheDeadlineByNanoseconds()
        {
            double end = Math.Round((.23 + (double).001f / .002) * 1e9) / 1e9;
            Assert.That(end, Is.GreaterThan(.73));
            foreach (int offset in new[] { -1, 0, 1 })
            {
                var pore = new LoopState(4);
                var session = new LoopSession(pore);
                session.Timeline.Push(0, new Drive(Part(session).Key, ToolCode.Loop, p: 1));
                session.Timeline.Flush(1, end + offset / 1e9);
                Assert.That(Part(session).LimitPending, Is.EqualTo(offset == 0));
                Assert.That(pore.IsCleared, Is.EqualTo(offset > 0));
                Assert.That(pore.Travel, Is.EqualTo(Part(session).Path));
                if (offset > 0) Assert.That(session.Transitions.First().At, Is.EqualTo(end));
            }
        }

        static Mount Tray(PartKey key) => new Mount(key, 1, Vector3.Zero, Quaternion.Identity);

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        public void PickupConfirmationAndCrossRespectTheSameBoundary(int offset)
        {
            var s = LoopSession.CreateParts(new SessionTarget(1, 1, "nose"),
                new SessionTarget(2, 2, "cheek"), new SessionTarget(3, 1, "nose"));
            var parts = s.Current.Parts;
            var loose = parts[0].Key;
            var needle = parts[1].Key;
            var blade = parts[2].Key;
            s.CommitGroup(.01, new[] { new PartChange(parts[0], Owner.InFlight) });
            Assert.That(s.TryLand(new LandingData(loose, .02, 1, Vector3.UnitX, Vector3.Zero,
                Vector3.UnitY, Vector3.UnitZ, new[] { Vector3.One })), Is.True);
            var cloth = new Mount(loose, 1, Vector3.One, Quaternion.Identity, 3, Vector3.UnitY);
            s.Timeline.Push(.03, new Drive(blade, ToolCode.Loop, p: 1));
            s.Timeline.Push(.3, new Drive(blade, ToolCode.Loop, action: ActionKind.Release));
            s.Timeline.Flush(.3);
            double partial = s.Current.Parts[2].Path;
            Assert.That(partial, Is.Positive);
            var confirm = new Drive(needle, ToolCode.VidalNeedle, action: ActionKind.Confirm);
            s.Timeline.Push(.35, new Drive(blade, ToolCode.Spatula, action: ActionKind.Cross,
                edgeReachable: true), Tray(blade));
            s.Timeline.Push(.35, confirm);
            s.Timeline.Push(.35, confirm);
            s.Timeline.Push(.35, new Drive(loose, ToolCode.Tissue, action: ActionKind.Pickup), cloth);
            s.Timeline.Flush(.4, .35 + offset * .001);
            s.Timeline.Flush(.8);
            parts = s.Current.Parts;
            Assert.That(parts[1].AccessB, Is.EqualTo(offset > 0));
            Assert.That(parts[0].Owner, Is.EqualTo(offset > 0 ? Owner.Tissue : Owner.Landed));
            Assert.That(parts[2].Owner, Is.EqualTo(offset > 0 ? Owner.Tray : Owner.Target));
            Assert.That(parts[2].LimitPending, Is.False);
            if (offset <= 0) Assert.That(parts[2].Path, Is.EqualTo(partial));
            Assert.That(s.CollectedCount, Is.EqualTo(offset > 0 ? 2 : 0));
            Assert.That(s.Transitions.Count(t => t.Event == EventKind.AccessConfirmed),
                Is.EqualTo(offset > 0 ? 1 : 0));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LossOfSupportBeatsEndAndNeedsFreshPositiveEffort(bool reverse)
        {
            var s = Tip();
            var key = Part(s).Key;
            var positive = new Drive(key, ToolCode.Loop, p: 1);
            var end = new Drive(key, ToolCode.Loop, action: ActionKind.Release);
            var invalid = new Drive(key, ToolCode.Loop, valid: false);
            s.Timeline.Push(0, positive);
            s.Timeline.Push(.73, reverse ? invalid : end);
            s.Timeline.Push(.73, reverse ? end : invalid);
            s.Timeline.Flush(.8);
            Assert.That(Part(s).Linked && Part(s).LimitPending, Is.True);
            s.Timeline.Push(.9, new Drive(key, ToolCode.Loop, p: 0));
            s.Timeline.Push(1, positive);
            s.Timeline.Flush(1);
            Assert.That(s.Score, Is.Zero);
            s.Timeline.Flush(1.01);
            Assert.That(s.Score, Is.EqualTo(1));
            Assert.That(Part(s).LimitPending, Is.False);
        }

        [Test]
        public void EndedKeepsLastValidIntervalAndLastBladeCross()
        {
            var s = Tip();
            var key = Part(s).Key;
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1));
            s.Timeline.Push(.73, new Drive(key, ToolCode.Loop, action: ActionKind.Release));
            s.Timeline.Flush(1);
            Assert.That(s.Transitions.First().At, Is.EqualTo(.73));
            var blade = Tip(scrape: true);
            key = Part(blade).Key;
            blade.Timeline.Push(.2, new Drive(key, ToolCode.Spatula, action: ActionKind.Release));
            blade.Timeline.Push(.2, new Drive(key, ToolCode.Spatula, action: ActionKind.Cross,
                centerCrossed: true), Tray(key));
            blade.Timeline.Flush(.2);
            Assert.That(Part(blade).Owner, Is.EqualTo(Owner.Tray));
            Assert.That(blade.CollectedCount, Is.EqualTo(1));
        }

        [Test]
        public void RejectsNonFiniteAndRetrogradeTimeBeforeChangingTheRun()
        {
            var s = Tip();
            var input = new Drive(Part(s).Key, ToolCode.Loop, p: 1);
            var t = s.Timeline;
            t.Push(.1, input);
            t.Flush(.2);
            var snapshot = s.Current;
            foreach (double time in new[] { double.NaN, double.PositiveInfinity, -.1, .15 })
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => t.Push(time, input));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.Flush(time));
                Assert.Throws<ArgumentOutOfRangeException>(() => t.Flush(1, time));
            }
            Assert.That(s.Current, Is.SameAs(snapshot));
            t.Flush(.83);
            Assert.That(s.Score, Is.EqualTo(1));
        }

        [TestCase(0, true)]
        [TestCase(30, false)]
        [TestCase(60, true)]
        public void BatchByCalculatedTimeThenKeyOnce(int fps, bool reverse)
        {
            var s = new LoopSession(new LoopState(2, new Shape(.001, .5)),
                new LoopState(3, new Shape(.0005, .5)), new LoopState(1, new Shape(.001, .5)));
            var inputs = s.Current.Parts.Select(part => new Drive(part.Key, ToolCode.Loop, p: 1)).ToArray();
            var groups = new List<Snapshot>();
            s.GroupCommitted += groups.Add;
            if (reverse) Array.Reverse(inputs);
            foreach (var input in inputs)
            {
                s.Timeline.Push(0, input);
                s.Timeline.Push(0, input);
            }
            Play(s, fps, 1);
            CollectionAssert.AreEqual(new[] { 3, 1, 2, 2 }, s.Transitions.Select(x => x.Key.Id));
            CollectionAssert.AreEqual(new[] { .48, .73, .73, .73 }, s.Transitions.Select(x => x.At));
            CollectionAssert.AreEqual(new[] { 1, 3 }, groups.Select(x => x.Score));
            Assert.That(groups[0].Parts.Single(p => p.Key.Id == 1).Path, Is.EqualTo(.5).Within(1e-12));
            Assert.That(s.Transitions.Last().Event, Is.EqualTo(EventKind.Completed));
        }

        [Test]
        public void RecordedSamplesSurviveSkippedDisplayWithoutChangingTheRelease()
        {
            var rows = File.ReadAllLines(Path.Combine(UnityEngine.Application.dataPath,
                "Blackheads/Tests/EditMode/Session/TipHold.csv"));
            (double path, IReadOnlyList<Transition> events) Replay(int fps)
            {
                int id = int.Parse(rows[1].Split(',')[1]);
                var s = new LoopSession(new LoopState(id));
                var key = Part(s).Key;
                double path = 0;
                for (int i = 1; i < rows.Length; i++)
                {
                    var row = rows[i].Split(',');
                    Assert.That(int.Parse(row[1]), Is.EqualTo(key.Id));
                    var p = double.Parse(row[2], CultureInfo.InvariantCulture);
                    var alignment = double.Parse(row[3], CultureInfo.InvariantCulture);
                    var action = row[4] == "1" ? ActionKind.Release : ActionKind.Load;
                    double at = (int.Parse(row[0]) - 1) / 60d;
                    s.Timeline.Push(at, new Drive(key, ToolCode.Loop, p: p * alignment, action: action));
                    if (i == 43)
                    {
                        s.Timeline.Flush(at);
                        path = Part(s).Path;
                    }
                    else if (fps != 0 && i % (60 / fps) == 0 && i != 56) s.Timeline.Flush(at);
                }
                s.Timeline.Flush(2);
                Assert.That(s.Score, Is.EqualTo(1));
                return (path, s.Transitions);
            }

            var baseline = Replay(0);
            Assert.That(baseline.path, Is.InRange(.01, .99));
            CollectionAssert.AreEqual(new[] { EventKind.Detached, EventKind.Completed },
                baseline.events.Select(t => t.Event));
            Assert.That(baseline.events.All(t => t.Key.Id == 2 && t.Key.Part == 0), Is.True);
            TestContext.WriteLine($"TipHold timeline: u(0.7)={baseline.path:R}, E={baseline.events[0].At:R}");
            foreach (int fps in new[] { 30, 60 })
            {
                var replay = Replay(fps);
                Assert.That(replay.path, Is.EqualTo(baseline.path).Within(1e-12));
                CollectionAssert.AreEqual(
                    baseline.events.Select(t => (t.Event, t.Key.Id, t.Key.Part, t.At, t.After, t.Score)),
                    replay.events.Select(t => (t.Event, t.Key.Id, t.Key.Part, t.At, t.After, t.Score)));
            }
        }

        [Test]
        public void JawOpensOnAnOrdinaryEndAtTheExactLimit()
        {
            var s = Tip();
            Half(s);
            var key = Part(s).Key;
            var seen = new List<Snapshot>();
            s.GroupCommitted += seen.Add;
            s.Timeline.Push(1, new Drive(key, ToolCode.Tweezers, p: 1));
            s.Timeline.Push(1.25, new Drive(key, ToolCode.Tweezers, action: ActionKind.Release));
            s.Timeline.Flush(1.3);
            Assert.That(seen.Single().Parts[0].Owner, Is.EqualTo(Owner.InFlight));
            CollectionAssert.AreEqual(new[] { EventKind.Detached, EventKind.Completed, EventKind.FlightStarted },
                s.Transitions.Select(t => t.Event));
            Assert.That(s.Transitions.All(t => t.At == 1.25), Is.True);
        }

        [Test]
        public void ResistanceRestartsAfterGapAndRampCanFinishBeforePlateau()
        {
            var s = Tip();
            var key = Part(s).Key;
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1));
            s.Timeline.Push(.2, new Drive(key, ToolCode.Loop, valid: false));
            s.Timeline.Push(1, new Drive(key, ToolCode.Loop, p: 1, rampSeconds: 2));
            s.Timeline.Flush(4);
            double exact = 1 + Math.Sqrt(2 * 2 * .73);
            Assert.That(s.Transitions.First().At, Is.EqualTo(Math.Round(exact * 1e9) / 1e9));
        }

        [Test]
        public void RestartInListenerStopsOldHistoryAndKeepsNewRunIndependent()
        {
            var old = Tip();
            LoopSession next = null;
            old.Completed += _ => next = old.CreateRestarted();
            Half(old);
            var key = Part(old).Key;
            old.Timeline.Push(1, new Drive(key, ToolCode.Tweezers, p: 1));
            old.Timeline.Push(1.3, new Drive(key, ToolCode.Tweezers, action: ActionKind.Release));
            old.Timeline.Flush(2);
            Assert.That(Part(old).Owner, Is.EqualTo(Owner.Jaws));
            next.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1));
            next.Timeline.Flush(2);
            Assert.That(Part(next).Path, Is.Zero);
            next.Timeline.Push(3, new Drive(Part(next).Key, ToolCode.Loop, p: 1));
            next.Timeline.Flush(4);
            Assert.That(next.Transitions.First().At, Is.EqualTo(3.73));
        }

        [Test]
        public void ConflictingLoadsCannotLeaveResistanceForAnUnrelatedHold()
        {
            var s = Tip();
            var key = Part(s).Key;
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1));
            s.Timeline.Push(.2, new Drive(key, ToolCode.Loop, p: .1));
            s.Timeline.Push(.2, new Drive(key, ToolCode.Loop, p: .9));
            s.Timeline.Push(.5, new Drive(key, ToolCode.Loop, p: 1));
            s.Timeline.Flush(.6);
            Assert.That(Part(s).Path, Is.Zero);
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.First().At, Is.EqualTo(1.23));
        }

        static LoopSession TwoHolds()
        {
            var s = new LoopSession(new LoopState(1, new Shape(.0005, .5)),
                new LoopState(2, new Shape(.001, .5)));
            foreach (var part in s.Current.Parts)
                s.Timeline.Push(0, new Drive(part.Key, ToolCode.Loop, p: 1));
            return s;
        }

        [Test]
        public void FutureLandingCannotOvertakeAnEarlierRelease()
        {
            var s = TwoHolds();
            var key = s.Current.Parts[0].Key;
            var landing = new LandingData(key, .8, 1, Vector3.UnitX, Vector3.Zero,
                Vector3.UnitY, Vector3.UnitZ, new[] { Vector3.One });
            s.GroupCommitted += snapshot =>
            {
                if (snapshot.At == .48) Assert.That(s.TryLand(landing), Is.True);
            };
            s.Timeline.Flush(.6);
            Assert.That(s.Current.Landings, Is.Empty);
            Assert.That(s.TryLand(landing), Is.False);
            s.Timeline.Flush(1);
            Assert.That(s.Score, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { .48, .73, .73, .8 }, s.Transitions.Select(t => t.At));
            Assert.That(s.Current.Landings.Single().Key, Is.EqualTo(key));
        }

        [Test]
        public void ReleasePushedByListenerPrecedesPreviouslyQueuedLaterSample()
        {
            var s = TwoHolds();
            var key = s.Current.Parts[1].Key;
            var end = new Drive(key, ToolCode.Loop, action: ActionKind.Release);
            s.Timeline.Push(.9, end);
            s.GroupCommitted += snapshot =>
            {
                if (snapshot.At == .48) s.Timeline.Push(.6, end);
            };
            s.Timeline.Flush(1);
            Assert.That(s.Score, Is.EqualTo(1));
            Assert.That(s.Current.Parts[1].Path, Is.EqualTo(.74).Within(1e-12));
        }

        [TestCase(0, 1.73)]
        [TestCase(1, 1.499999999)]
        public void FragmentedLoadMustExceedResistanceBeforeItCanSurviveRelease(int extraNs, double expected)
        {
            var s = Tip();
            var key = Part(s).Key;
            var load = new Drive(key, ToolCode.Loop, p: 1);
            for (int i = 0; i < 23; i++) s.Timeline.Push(i / 100d, load);
            s.Timeline.Push(.23 + extraNs / 1e9, new Drive(key, ToolCode.Loop, action: ActionKind.Release));
            s.Timeline.Push(1, load);
            s.Timeline.Flush(.4);
            Assert.That(Part(s).Path > 0, Is.EqualTo(extraNs > 0));
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.First().At, Is.EqualTo(expected));
        }

        [Test]
        public void LandingAndPickupUseOneNanosecondClock()
        {
            var s = Tip();
            var part = Part(s);
            s.CommitGroup(.7000000001, new[] { new PartChange(part, Owner.InFlight) });
            var landing = new LandingData(part.Key, .8000000001, 1, Vector3.UnitX, Vector3.Zero,
                Vector3.UnitY, Vector3.UnitZ, new[] { Vector3.One });
            Assert.That(s.TryLand(landing), Is.True);
            var cloth = new Mount(part.Key, 1, Vector3.One, Quaternion.Identity, 3, Vector3.UnitY);
            s.Timeline.Push(.8000000002, new Drive(part.Key, ToolCode.Tissue, action: ActionKind.Pickup), cloth);
            s.Timeline.Flush(1);
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Tissue));
            CollectionAssert.AreEqual(new[] { .7, .7, .8, .8 }, s.Transitions.Select(t => t.At));
        }
    }
}
