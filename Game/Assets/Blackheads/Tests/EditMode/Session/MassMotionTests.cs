using System;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class MassMotionTests
    {
        const double Eps = 1e-10;

        // Control profiles in metres and active seconds, independent of the eventual art calibration.
        static Shape Profile(int kind) => kind switch
        {
            1 => new Shape(.001, .5),
            2 => Shape.Closed(.001, .5, .002, .1, .3),
            3 => Shape.Macro(.0015, .5, .002, .1, .3, .5, 2, .2, .4),
            4 => Grain(true, .0003f, .0002f),
            5 => Shape.Drop(.25, .2, .4, .2, .25),
            6 => Shape.Funnel(.002, .25, .6, .2, .4, .2, .625, .0015),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        static Shape Grain(bool enabled, float x, float y) => Shape.Grain(enabled,
            new Vector3(.0003f, .0002f, .0004f), new Vector2(x, y), .25, .2, .6);

        static LoopSession Start(int kind, Shape? shape = null) =>
            LoopSession.CreateParts(new SessionTarget(4, (byte)kind, "cheek", shape: shape ?? Profile(kind)));

        static PartState Part(LoopSession s) => s.Current.Parts.Single();
        static ToolCode First(int kind) => kind is 1 or 2 or 4 ? ToolCode.Loop : ToolCode.Fingers;

        static void Open(LoopSession s)
        {
            if (Part(s).Kind is 2 or 3)
                s.Timeline.Push(0, new Drive(Part(s).Key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
        }

        static void Load(LoopSession s, double at, ToolCode tool, double p = 1, double jaw = 0) =>
            s.Timeline.Push(at, new Drive(Part(s).Key, tool, p: p, jawOpeningMeters: jaw));

        static void End(LoopSession s, double at, ToolCode tool) =>
            s.Timeline.Push(at, new Drive(Part(s).Key, tool, action: ActionKind.Release));

        [TestCase(1, .48, .5, .425, .25, ToolCode.Fingers)]
        [TestCase(2, .45, .5, .5, .25, ToolCode.Tweezers)]
        [TestCase(3, .45, .5, .5, .8, ToolCode.Tweezers)]
        [TestCase(4, .5, .5, .5, .5, ToolCode.Loop)]
        [TestCase(5, .7, 1, .875, .1, ToolCode.Fingers)]
        [TestCase(6, .6, .625, .625, .4, ToolCode.Tweezers)]
        public void StopsAndResumesByKind(int kind, double stop, double path, double volume,
            double remaining, ToolCode tool)
        {
            var s = Start(kind);
            Open(s);
            Load(s, 0, First(kind));
            End(s, stop, First(kind));
            s.Timeline.Flush(.9);
            var saved = Part(s);
            Assert.That(saved.Linked, Is.True);
            Assert.That(saved.Path, Is.EqualTo(path).Within(Eps));
            Assert.That(saved.Volume, Is.EqualTo(volume).Within(Eps));
            Assert.That(s.Score, Is.Zero);
            Load(s, 1, tool, jaw: .002);
            s.Timeline.Flush(1 + remaining - 1e-6);
            Assert.That(Part(s).Linked, Is.True);
            s.Timeline.Flush(2);
            var detached = s.Transitions.Single(t => t.Event == EventKind.Detached);
            Assert.That(detached.At, Is.EqualTo(1 + remaining).Within(Eps));
            Assert.That(s.Transitions.Count(t => t.Event == EventKind.Completed), Is.EqualTo(1));
            Assert.That((s.Score, s.RemainingCount, s.CollectedCount), Is.EqualTo((1, 0, 0)));
            Assert.That(Part(s).Owner, Is.EqualTo(tool == ToolCode.Tweezers ? Owner.Jaws : Owner.InFlight));
            Assert.That(Part(s).Phase, Is.EqualTo(PhaseKind.Released));
            Assert.That(Part(s).AccessB, Is.EqualTo(kind == 2 || kind == 3));
            Assert.That(saved.Linked, Is.True);
        }

        [TestCase(false, false, true, false, false)]
        [TestCase(true, false, false, false, false)]
        [TestCase(true, false, true, false, true)]
        [TestCase(false, true, true, false, false)]
        [TestCase(false, true, false, true, true)]
        [TestCase(true, true, true, true, true)]
        public void BladeCrossPreservesRejectedTravel(bool direct, bool raised, bool centre, bool edge, bool ok)
        {
            var shape = new Shape(.001, .5, canScrapeFromRest: direct);
            var s = Start(1, shape);
            Load(s, 0, ToolCode.Loop);
            End(s, raised ? .48 : .1, ToolCode.Loop);
            s.Timeline.Flush(.5);
            var before = Part(s);
            var cross = new Drive(before.Key, ToolCode.Spatula, action: ActionKind.Cross,
                centerCrossed: centre, edgeReachable: edge);
            var step = TargetMotion.Advance(before, cross, shape, 0);
            Assert.That(step.Destination.HasValue, Is.EqualTo(ok));
            var tray = new Mount(before.Key, 7, Vector3.Zero, Quaternion.Identity);
            s.Timeline.Push(.6, cross, tray);
            s.Timeline.Push(.6, cross, tray);
            s.Timeline.Flush(.7);
            if (!ok)
            {
                Assert.That(step.State, Is.EqualTo(before));
                Assert.That(Part(s), Is.EqualTo(before));
                Assert.That(s.Transitions, Is.Empty);
                return;
            }
            Assert.That(step.ConsumedSeconds, Is.Zero);
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Tray));
            Assert.That(s.Current.Mounts.Single().Key, Is.EqualTo(before.Key));
            CollectionAssert.AreEqual(new[] { EventKind.Detached, EventKind.Completed, EventKind.Collected },
                s.Transitions.Select(t => t.Event));
        }

        [TestCase(1, .23, .73, ResidueKind.Pore)]
        [TestCase(2, .2, .7, ResidueKind.ShallowDepression)]
        [TestCase(3, .2, 1.25, ResidueKind.ShallowDepression)]
        [TestCase(4, .2, .8, ResidueKind.Pinpoint)]
        [TestCase(5, .2, .8, ResidueKind.Swelling)]
        [TestCase(6, .2, .8, ResidueKind.Funnel)]
        public void BoundariesAndRemainders(int kind, double delay, double exit, ResidueKind residue)
        {
            var s = Start(kind);
            Open(s);
            s.Timeline.Flush(0);
            var before = Part(s);
            var load = new Drive(before.Key, First(kind), p: 1);
            MotionStep Step(double seconds) => TargetMotion.Advance(before, load, Profile(kind), seconds);

            Assert.That(Step(delay - 1e-9).State.Path, Is.Zero);
            Assert.That(Step(delay).State.Path, Is.Zero);
            Assert.That(Step(delay + 1e-9).State.Path, Is.Positive);
            Assert.That(Step(exit - 1e-9).Destination, Is.Null);
            Assert.That(Step(exit).Destination, Is.EqualTo(Owner.InFlight));
            Assert.That(Step(exit + 10).ConsumedSeconds, Is.EqualTo(exit).Within(Eps));
            Assert.That(Part(s), Is.EqualTo(before), "A prediction must not publish or commit.");
            Assert.That(s.Score, Is.Zero);
            foreach (int ns in new[] { -1, 0, 1 })
            {
                var run = Start(kind);
                Open(run);
                Load(run, 0, First(kind));
                run.Timeline.Flush(2, exit + ns * 1e-9);
                var pose = Part(run);
                Assert.That(pose.Linked, Is.EqualTo(ns <= 0));
                Assert.That(pose.LimitPending, Is.EqualTo(ns == 0));
                Assert.That(pose.Residue, Is.EqualTo(ns > 0 ? residue : ResidueKind.None));
                if (ns == 0)
                {
                    Assert.That(run.Score, Is.Zero);
                    Load(run, 3, First(kind));
                    run.Timeline.Flush(4);
                }
                Assert.That(run.Transitions.Count(t => t.Event == EventKind.Detached), Is.EqualTo(ns >= 0 ? 1 : 0));
            }
        }

        [TestCase(2)]
        [TestCase(3)]
        public void ClosedDomeCannotBankPressureOrAcceptTheWrongTool(int kind)
        {
            var s = Start(kind);
            Load(s, 0, First(kind));
            s.Timeline.Flush(5);
            var closed = Part(s);
            Assert.That(closed.AccessB || closed.Preload > 0 || closed.Path > 0, Is.False);
            s.Timeline.Push(6, new Drive(closed.Key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
            Load(s, 6, ToolCode.Tweezers, jaw: .01);
            if (kind == 3) Load(s, 7, ToolCode.Loop);
            s.Timeline.Flush(8);
            Assert.That(Part(s).AccessB, Is.True);
            Assert.That(Part(s).Preload + Part(s).Path, Is.Zero);
            Load(s, 9, ToolCode.Fingers);
            s.Timeline.Flush(9.2);
            Assert.That(Part(s).Path, Is.Zero);
            s.Timeline.Flush(9.3);
            Assert.That(Part(s).Path, Is.Positive);
            var restart = s.CreateRestarted();
            Assert.That(Part(restart).AccessB, Is.False);
            Open(restart);
            Load(restart, 0, First(kind));
            restart.Timeline.Flush(2);
            Assert.That(restart.Score, Is.EqualTo(1));
        }

        [TestCase(.35, .90, false)]
        [TestCase(.45, .80, false)]
        [TestCase(.749999999, .80, false)]
        [TestCase(.75, .80, false)]
        [TestCase(.750000001, .499999999, true)]
        [TestCase(.95, .30, true)]
        public void MacroRegripResetsOnlyUnpassedShoulder(double stop, double remainder, bool passed)
        {
            var s = Start(3);
            Open(s);
            Load(s, 0, ToolCode.Fingers);
            s.Timeline.Flush(1, stop);
            var pose = Part(s);
            Assert.That(pose.Linked && pose.AccessB, Is.True);
            Assert.That(pose.ShoulderPassed, Is.EqualTo(passed));
            Assert.That(pose.Preload, Is.Zero);
            if (stop >= .45 && stop <= .75)
            {
                Assert.That(pose.Phase, Is.EqualTo(PhaseKind.Shoulder));
                Assert.That(pose.Path, Is.EqualTo(.5));
            }
            Load(s, 2, ToolCode.Tweezers);
            s.Timeline.Flush(4);
            Assert.That(s.Transitions.Single(t => t.Event == EventKind.Detached).At,
                Is.EqualTo(2 + remainder).Within(Eps));
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Jaws));
        }

        [TestCase(false, .0003f, .0002f)]
        [TestCase(true, .00029f, .0002f)]
        [TestCase(true, .0003f, .00019f)]
        public void WholeGrainRequiresBothAxesAndProfileFlag(bool enabled, float x, float y)
        {
            var s = Start(4, Grain(enabled, x, y));
            Load(s, 0, ToolCode.Loop);
            s.Timeline.Push(1, new Drive(Part(s).Key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
            Load(s, 2, ToolCode.Loop);
            s.Timeline.Flush(10);
            Assert.That(Part(s).Path + Part(s).Preload, Is.Zero);
            Assert.That(s.Transitions, Is.Empty);
        }

        [Test]
        public void GrainCenterAndRearPoleFollowTheSameRigidBody()
        {
            var s = Start(4);
            var shape = Profile(4);
            Assert.That(MassMotion.GrainCenterM(Part(s), shape), Is.EqualTo(-shape.GrainAxesM.Z));
            Load(s, 0, ToolCode.Loop, .625);
            s.Timeline.Flush(1);
            Assert.That(MassMotion.GrainCenterM(Part(s), shape), Is.EqualTo(0).Within(Eps));
            Assert.That(s.Score, Is.Zero);
            s.Timeline.Flush(1.6);
            Assert.That(MassMotion.GrainCenterM(Part(s), shape), Is.EqualTo(shape.GrainAxesM.Z));
            Assert.That(s.Score, Is.EqualTo(1));
        }

        [Test]
        public void DropConservesVolumeAndTheBridgeIsNotCollectible()
        {
            var s = Start(5);
            Load(s, 0, ToolCode.Fingers);
            var key = Part(s).Key;
            s.Timeline.Push(.7, new Drive(key, ToolCode.Tissue, action: ActionKind.Pickup),
                new Mount(key, 1, Vector3.Zero, Quaternion.Identity, 1, Vector3.UnitX));
            foreach (double at in new[] { .2, .4, .599999999, .6, .600000001, .7, .799999999, .8 })
            {
                s.Timeline.Flush(at);
                var pose = Part(s);
                var v = MassMotion.DropFractions(pose, Profile(5));
                Assert.That(v.Inside + v.Bridge + v.Outside, Is.EqualTo(1).Within(Eps));
                Assert.That(pose.Volume, Is.EqualTo(v.Outside).Within(Eps));
                Assert.That(pose.Linked, Is.EqualTo(at < .8));
                if (at == .4) Assert.That(v.Bridge, Is.EqualTo(.125).Within(Eps));
                if (at == .6) Assert.That(pose.Neck, Is.Zero);
                if (at == .7)
                {
                    Assert.That(pose.Phase, Is.EqualTo(PhaseKind.Neck));
                    Assert.That(v.Bridge, Is.EqualTo(.125).Within(Eps));
                    Assert.That(pose.Neck, Is.EqualTo(.5).Within(Eps));
                }
            }
            Assert.That(s.CollectedCount, Is.Zero);
            Assert.That(Part(s).Residue, Is.EqualTo(ResidueKind.Swelling));
        }

        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void NormalizedLoadIsZeroUpToItsThreshold(int kind)
        {
            var s = Start(kind);
            var part = Part(s);
            var shape = Profile(kind);
            foreach (double p in new[] { .249, .25, .251 })
            {
                var step = TargetMotion.Advance(part, new Drive(part.Key, First(kind), p), shape, .1);
                Assert.That(step.State.Preload, Is.EqualTo(Math.Max(0, (p - .25) / .75) * .1).Within(Eps));
                if (p <= .25) Assert.That(step.State, Is.EqualTo(part));
            }
        }

        [TestCase(4)]
        [TestCase(5)]
        public void ZeroEffectiveLoadClearsTheReversiblePreload(int kind)
        {
            var before = Part(Start(kind));
            var shape = Profile(kind);
            var partial = TargetMotion.Advance(before, new Drive(before.Key, First(kind), 1), shape, .15);
            var idle = TargetMotion.Advance(partial.State, new Drive(before.Key, First(kind), .25), shape, 1);
            Assert.That(idle.State, Is.EqualTo(before));
        }

        [Test]
        public void FunnelStallsOnTailAndUsesOnlyRemainingTimeAtNewRate()
        {
            var s = Start(6);
            Load(s, 0, ToolCode.Fingers, .6);
            s.Timeline.Flush(4);
            var mid = Part(s);
            Assert.That(mid.Path, Is.EqualTo(.625));
            Assert.That(MassMotion.FunnelRemainingM(mid, Profile(6)), Is.EqualTo(.00075).Within(Eps));
            Load(s, 5, ToolCode.Fingers, .8);
            s.Timeline.Flush(6);
            Assert.That(s.Transitions.Single(t => t.Event == EventKind.Detached).At, Is.EqualTo(5.4));
            Assert.That(MassMotion.FunnelRemainingM(Part(s), Profile(6)), Is.Zero);
            var continuous = Start(6);
            Load(continuous, 0, ToolCode.Fingers, .8);
            continuous.Timeline.Flush(3);
            double end = .6 / ((.8 - .25) / .75) + .2 / ((.8 - .6) / .4);
            Assert.That(continuous.Transitions.First().At, Is.EqualTo(Math.Round(end * 1e9) / 1e9));
        }

        [Test]
        public void FunnelNeedsAnExposedSideWideJawsAndFreshTension()
        {
            var s = Start(6);
            Load(s, 0, ToolCode.Tweezers, jaw: .002);
            Load(s, 1, ToolCode.Fingers);
            End(s, 1.6, ToolCode.Fingers);
            Load(s, 2, ToolCode.Tweezers, jaw: .00149);
            Load(s, 3, ToolCode.Tweezers, jaw: .0015);
            Load(s, 3.1, ToolCode.Tweezers, jaw: .00149);
            s.Timeline.Flush(3.5);
            Assert.That(Part(s).Path, Is.EqualTo(.625));
            Assert.That(Part(s).Preload, Is.Zero);
            Load(s, 4, ToolCode.Tweezers, jaw: .0015);
            s.Timeline.Flush(5);
            Assert.That(s.Transitions.Single(t => t.Event == EventKind.Detached).At, Is.EqualTo(4.4));
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Jaws));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(0)]
        public void SameLoadsKeepEveryDeadlineAndCountAcrossFrameRates(int fps)
        {
            var s = LoopSession.CreateParts(Enumerable.Range(1, 6)
                .Select(i => new SessionTarget(i, (byte)i, "cheek", shape: Profile(i))).ToArray());
            foreach (var part in s.Current.Parts.Reverse())
            {
                s.Timeline.Push(0, new Drive(part.Key, First(part.Kind), p: 1));
                if (part.Kind is 2 or 3)
                    s.Timeline.Push(0, new Drive(part.Key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
            }
            for (int i = 1; i < 2 * fps; i++) s.Timeline.Flush((double)i / fps);
            s.Timeline.Flush(2);
            var detached = s.Transitions.Where(t => t.Event == EventKind.Detached).ToArray();
            CollectionAssert.AreEqual(new[] { 2, 1, 4, 5, 6, 3 }, detached.Select(t => t.Key.Id));
            CollectionAssert.AreEqual(new[] { .7, .73, .8, .8, .8, 1.25 }, detached.Select(t => t.At));
            Assert.That(s.Transitions.Count(t => t.Event == EventKind.Completed), Is.EqualTo(1));
            Assert.That(s.GetZoneCounts("cheek"), Is.EqualTo((6, 6, 6, 0)));
        }

        [TestCase(0)]
        [TestCase(2)]
        public void MissingOrSwitchingDiagnosticPoreDropsThePreloadInTheSnapshot(int next)
        {
            var s = new LoopSession(new LoopState(1, Profile(1)), new LoopState(2));
            s.Step(1, 1, .2f, false);
            Assert.That(s.Current.Parts.Single(p => p.Key.Id == 1).Preload, Is.Positive);
            s.Step(next, 1, 0, false);
            var tip = s.Current.Parts.Single(p => p.Key.Id == 1);
            Assert.That(tip.Phase, Is.EqualTo(PhaseKind.Rest));
            s.Timeline.Push(1, new Drive(tip.Key, ToolCode.Loop, p: 1));
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.Single(t => t.Event == EventKind.Detached).At, Is.EqualTo(1.73));
        }

        [Test]
        public void VacuumReceivesPathAndSendsTheWholePlugToReservoir()
        {
            var s = Start(1);
            Load(s, 0, ToolCode.Loop);
            End(s, .48, ToolCode.Loop);
            s.Timeline.Flush(.5);
            var key = Part(s).Key;
            var intake = new Mount(key, 9, Vector3.UnitZ, Quaternion.Identity);
            s.Timeline.Push(1, new Drive(key, ToolCode.Vacuum, p: .5), intake);
            s.Timeline.Flush(1.25);
            Assert.That(Part(s).Path, Is.EqualTo(.75).Within(Eps));
            s.Timeline.Flush(2);
            Assert.That(Part(s).Owner, Is.EqualTo(Owner.Reservoir));
            Assert.That(s.Transitions.First().At, Is.EqualTo(1.5));
            Assert.That((s.Score, s.CollectedCount, s.LooseCount), Is.EqualTo((1, 1, 0)));
        }

        [TestCase(4)]
        [TestCase(5)]
        public void RampedPressureUsesOnlyAreaAboveTheFloor(int kind)
        {
            var s = Start(kind);
            s.Timeline.Push(0, new Drive(Part(s).Key, First(kind), 1, rampSeconds: .4));
            s.Timeline.Flush(.4);
            Assert.That(Part(s).Preload, Is.EqualTo(.15).Within(Eps));
            s.Timeline.Flush(.45);
            Assert.That(Part(s).Path, Is.Zero);
            s.Timeline.Flush(1.05);
            Assert.That(s.Transitions.First().At, Is.EqualTo(1.05));
        }

        [TestCase(.199999999, 1.8)]
        [TestCase(.2, 1.6)]
        [TestCase(.200000001, 1.599999999)]
        public void DropRetainsOpeningExactlyAtT(double stop, double exit)
        {
            var s = Start(5);
            Load(s, 0, ToolCode.Fingers);
            s.Timeline.Flush(.5, stop);
            Load(s, 1, ToolCode.Fingers);
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.First().At, Is.EqualTo(exit));
        }

        [Test]
        public void RejectsUnusableProfilesAndIncompatibleKeys()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Shape.Drop(1, .2, .3, .4, .2));
            Assert.Throws<ArgumentOutOfRangeException>(() => Shape.Drop(.4, .2, 0, .4, .2));
            Assert.Throws<ArgumentOutOfRangeException>(() => Shape.Funnel(.001, .5, .5, .2, .3, .4, .5, .002));
            Assert.Throws<ArgumentOutOfRangeException>(() => Shape.Closed(.001, 0, double.NaN, .1, .2));
            Assert.Throws<ArgumentException>(() => Start(1, Profile(5)));
            var part = Part(Start(1));
            var stale = new Drive(Part(Start(1)).Key, ToolCode.Loop, 1);
            Assert.That(TargetMotion.Advance(part, stale, Profile(1), 10).State, Is.EqualTo(part));
        }

        [TestCase(4, .15, 1.20)]
        [TestCase(4, .20, 1.25)]
        [TestCase(4, .35, 1.25)]
        [TestCase(5, .15, 1.20)]
        [TestCase(5, .20, 1.05)]
        [TestCase(5, .35, 1.05)]
        public void FreshRampDropsTensionButKeepsTheOpeningAndPath(int kind, double at, double exit)
        {
            var s = Start(kind);
            var shape = Profile(kind);
            var before = Part(s);
            var first = new Drive(before.Key, First(kind), p: 1);
            var ramp = new Drive(before.Key, First(kind), p: 1, rampSeconds: .4);
            var start = TargetMotion.Advance(before, first, shape, at).State;
            var prediction = TargetMotion.Advance(start, ramp, shape, 2);
            Assert.That(prediction.ConsumedSeconds + at, Is.EqualTo(exit).Within(Eps));
            s.Timeline.Push(0, first);
            s.Timeline.Push(at, ramp);
            s.Timeline.Flush(at + .1);
            Assert.That(Part(s).Path, Is.EqualTo(start.Path).Within(Eps));
            if (kind == 4 || at < .2) Assert.That(Part(s).Preload, Is.Zero.Within(Eps));
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.First().At, Is.EqualTo(exit));
        }
    }
}
