using System;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class FragmentMotionTests
    {
        const double Eps = 1e-10;
        static readonly double[] Lengths = { .001, .0013, .0014, .0012, .0015 };

        static StrandGroup Alpha(double seconds = .3) => new StrandGroup(.4, .001, .25, seconds, 0, 1);
        static StrandGroup Beta(double seconds = .4) => new StrandGroup(.6, .001, .25, seconds, 2, 3, 4);
        static Shape Bundle() => Shape.Bundle(Lengths, .0001, .0002, Alpha(), Beta());
        static LoopSession Start(byte kind, Shape shape, int count = 1) =>
            LoopSession.CreateParts(new SessionTarget(18, kind, "cheek", count, shape));

        static PartState Read(LoopSession s, int index = 0) => s.Current.Parts[index];
        static Mount Sheet(PartKey key) => new Mount(key, 3, Vector3.Zero, Quaternion.Identity, 5, Vector3.UnitX);
        static Mount Solid(PartKey key) => new Mount(key, 4, Vector3.Zero, Quaternion.Identity);

        static void OnlyFinal(LoopSession s)
        {
            Assert.That((s.Score, s.RemainingCount), Is.EqualTo((1, 0)));
            Assert.That(s.Transitions.Count(e => e.Event == EventKind.Detached), Is.EqualTo(1));
            Assert.That(s.Transitions.Count(e => e.Event == EventKind.Completed), Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void RemainingLinksSurviveHandoff(int first)
        {
            var s = Start(8, Bundle(), 2);
            var a = Read(s, first).Key;
            var b = Read(s, 1 - first).Key;
            s.Timeline.Push(.2, new Drive(a, ToolCode.Strip, t: 1, c: 1), Sheet(a));
            s.Timeline.Flush(.7, cancelAt: .65);
            int releasedGroups = s.Current.Parts.Count(part => !part.Linked);
            Assert.That((releasedGroups, s.Score), Is.EqualTo((1, 0)));
            Assert.That((s.CollectedCount, s.RemainingCount), Is.EqualTo((1, 1)));
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.PartReleased).At,
                Is.EqualTo(first == 0 ? .5 : .6).Within(Eps));
            s.Timeline.Push(.8, new Drive(b, ToolCode.Tissue, action: ActionKind.Pickup), Sheet(b));
            s.Timeline.Flush(1);
            Assert.That(Read(s, b.Part).Linked, Is.True);
            Assert.That(Read(s, b.Part).Path, Is.Zero);
            s.Timeline.Push(1.2, new Drive(b, ToolCode.Tweezers, t: 1, c: 1));
            s.Timeline.Flush(2);
            Assert.That(Read(s, b.Part).Owner, Is.EqualTo(Owner.Jaws));
            Assert.That(Read(s, a.Part).Owner, Is.EqualTo(Owner.Strip));
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At,
                Is.EqualTo(first == 0 ? 1.6 : 1.5).Within(Eps));
            OnlyFinal(s);
        }

        [Test]
        public void WholeAndSimultaneousGroupsKeepTheirKeysAndOneFan()
        {
            var whole = Shape.Bundle(Lengths, .0001, .0002, new StrandGroup(1, .001, .25, .4, 0, 1, 2, 3, 4));
            var pair = Shape.Bundle(Lengths, .0001, .0002, Alpha(.4), Beta());
            foreach (var shape in new[] { whole, pair })
            {
                var s = Start(8, shape, shape.Groups.Count);
                foreach (var part in s.Current.Parts.Reverse())
                    s.Timeline.Push(0, new Drive(part.Key, ToolCode.Strip, t: 1, c: 1), Sheet(part.Key));
                s.Timeline.Flush(.2);
                Assert.That(s.Current.Parts.All(p => Math.Abs(p.Path - .5) < Eps && p.Linked), Is.True);
                s.Timeline.Flush(.4);
                Assert.That(s.CollectedCount, Is.EqualTo(shape.Groups.Count));
                Assert.That(s.Current.SplitAfter, Is.Empty);
                Assert.That(s.Current.Mounts.Select(m => m.Key.Part), Is.EqualTo(Enumerable.Range(0, s.CollectedCount)));
                OnlyFinal(s);
            }
        }

        [Test]
        public void SeamStaysOpenWhenSecondGroupCatchesUp()
        {
            var s = Start(8, Bundle(), 2);
            var a = Read(s).Key;
            var b = Read(s, 1).Key;
            s.Timeline.Push(0, new Drive(a, ToolCode.Tweezers, t: 1, c: .625));
            s.Timeline.Push(0, new Drive(b, ToolCode.Tweezers, t: 1, c: 0));
            s.Timeline.Push(.3, new Drive(a, ToolCode.Tweezers, action: ActionKind.Release));
            s.Timeline.Flush(.3);
            Assert.That(Read(s).Path, Is.EqualTo(.5).Within(Eps));
            Assert.That(Read(s, 1).Path, Is.Zero);
            Assert.That(s.Current.SplitAfter, Is.EqualTo(new[] { a }));
            s.Timeline.Push(.4, new Drive(b, ToolCode.Tweezers, t: 1, c: 1));
            s.Timeline.Flush(.6);
            Assert.That(Read(s, 1).Path, Is.EqualTo(.5).Within(Eps));
            Assert.That(s.Current.SplitAfter, Is.EqualTo(new[] { a }));
            Assert.That(s.CreateRestarted().Current.SplitAfter, Is.Empty);
        }

        [Test]
        public void BundleValidatesEveryPossibleLastGroupAndFreezesItsPartition()
        {
            var lengths = (double[])Lengths.Clone();
            var indices = new[] { 0, 1 };
            var groups = new[] { new StrandGroup(.4, .001, .25, .3, indices), Beta() };
            var shape = Shape.Bundle(lengths, .0001, 0, groups);
            lengths[0] = 0;
            indices[0] = -1;
            groups[0] = default;
            Assert.That(shape.LengthsM[0], Is.EqualTo(.001));
            Assert.That(shape.Groups[0].Indices, Is.EqualTo(new[] { 0, 1 }));
            Assert.Throws<ArgumentException>(() => Start(8, shape, 1));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(Lengths, .0001, 0, Alpha()));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(Lengths, .0001, 0, Alpha(),
                new StrandGroup(.6, .001, .2, .5, 1, 3, 4)));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(Lengths, .0001, 0, Alpha(),
                new StrandGroup(.5, .001, .2, .5, 2, 3, 4)));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(Lengths, .0001, 0, Alpha(),
                new StrandGroup(.6, .001, .2, .5, 2, 3, 5)));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(Lengths, .0001, 0,
                new StrandGroup(.4, .001, .25, .3, 0), new StrandGroup(.6, .001, .25, .4, 1, 2, 3, 4)));
            Assert.Throws<ArgumentException>(() => Shape.Bundle(new[] { .001, .0013 }, .0001, 0,
                new StrandGroup(1, .001, .25, .3, 0, 1)));
        }

        static Shape Hair() => Shape.Hair(.005, .002, .001, .25, .5);

        static Drive Pull(PartKey key, double distance, double duration, double afterB = 0, double t = 1) =>
            new Drive(key, ToolCode.Tweezers, t: t, c: 1, distanceM: distance,
                intervalSeconds: duration, distanceAfterBM: afterB);

        [Test]
        public void HairNeedsNewTravelAfterFreeingB()
        {
            var s = Start(7, Hair());
            var key = Read(s).Key;
            s.Timeline.Push(0, Pull(key, .001, .3));
            s.Timeline.Flush(.15);
            Assert.That(Read(s).EndBM, Is.EqualTo(.0005).Within(Eps));
            s.Timeline.Flush(.6);
            Assert.That(Read(s).EndBM, Is.EqualTo(.001).Within(Eps));
            Assert.That(Read(s).EndAM, Is.Zero);
            Assert.That(Read(s).Linked, Is.True);
            s.Timeline.Push(.7, Pull(key, .002, .2));
            s.Timeline.Flush(1);
            Assert.That((Read(s).Owner, Read(s).EndAM), Is.EqualTo((Owner.Jaws, .002)));
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At, Is.EqualTo(.9).Within(Eps));
            OnlyFinal(s);
        }

        [Test]
        public void HairReprojectsOnlyRemainingTimeAndTruncatesAtCancel()
        {
            var shape = Hair();
            var s = Start(7, shape);
            var key = Read(s).Key;
            // q=.75: B gets half the first projection, A gets 2/3 of the new one.
            var pull = Pull(key, .004, .6, .003, .75);
            var step = FragmentMotion.Advance(Read(s), pull, shape, .6);
            Assert.That(step.State.EndBM, Is.EqualTo(.001).Within(Eps));
            Assert.That(step.State.EndAM, Is.EqualTo(.001).Within(Eps));
            Assert.That(step.Destination, Is.Null);
            s.Timeline.Push(0, pull);
            s.Timeline.Flush(1, cancelAt: .45);
            var pose = Read(s);
            Assert.That(pose.EndAM, Is.EqualTo(.0005).Within(Eps));
            Assert.That(shape.VisibleHairM(pose), Is.EqualTo(.0035).Within(Eps));
            Assert.That(FragmentMotion.Advance(pose, Pull(key, .002, .2, t: .25), shape, .2).State, Is.EqualTo(pose));
            Assert.That(FragmentMotion.Advance(pose, Pull(key, double.NaN, .2), shape, .2).State, Is.EqualTo(pose));
            Assert.Throws<ArgumentOutOfRangeException>(() => FragmentMotion.Advance(pose, pull, shape, double.NaN));
        }

        static Shape Thread() => Shape.Filament(.002, .0002, .25, .4, .8, .5);

        [Test]
        public void NeckKeepsItsOriginalRadiusBendAndVolumeOnHandoff()
        {
            var shape = Thread();
            var s = Start(9, shape);
            var key = Read(s).Key;
            var bend = new Vector3(.0003f, 0, 0);
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1, c: 1, bend: bend));
            s.Timeline.Flush(.2);
            Assert.That(Read(s).Volume, Is.EqualTo(.5).Within(Eps));
            Assert.That(Read(s).RadiusM, Is.Zero);
            s.Timeline.Flush(.4);
            var atFlow = Read(s);
            Assert.That((atFlow.Path, atFlow.Neck), Is.EqualTo((1d, 0d)));
            Assert.That(atFlow.RadiusM, Is.GreaterThan(0));
            Assert.That(atFlow.RadiusM, Is.EqualTo(.5 * shape.BodyRadiusM(atFlow)).Within(Eps));
            s.Timeline.Push(.8, new Drive(key, ToolCode.Loop, action: ActionKind.Release));
            s.Timeline.Push(.9, new Drive(key, ToolCode.Tissue, action: ActionKind.Pickup), Sheet(key));
            s.Timeline.Flush(.95);
            var half = Read(s);
            Assert.That(half.NeckRadiusM, Is.EqualTo(atFlow.RadiusM / 2).Within(Eps));
            Assert.That(half.Bend, Is.EqualTo(bend));
            Assert.That(half.Linked, Is.True);
            s.Timeline.Push(1, new Drive(key, ToolCode.Vacuum, p: 1, c: 1), Solid(key));
            s.Timeline.Flush(1.3);
            Assert.That(Read(s).Neck, Is.EqualTo(.5 + .3 / .8).Within(Eps));
            s.Timeline.Flush(2);
            Assert.That((Read(s).Owner, s.CollectedCount), Is.EqualTo((Owner.Reservoir, 1)));
            Assert.That(Read(s).Residue, Is.EqualTo(ResidueKind.FaintFill));
            foreach (var pose in new[] { atFlow, half, Read(s) })
            {
                Assert.That(pose.RadiusM, Is.EqualTo(atFlow.RadiusM));
                double a = pose.NeckRadiusM, b = shape.BodyRadiusM(pose);
                // Half-length frustum, then a round paraboloid. The neck is part of V.
                double v = Math.PI * .001 * ((a*a + a*b + b*b)/3 + b*b/2);
                Assert.That(v, Is.EqualTo(Math.PI * .0002 * .0002 * .002).Within(1e-20));
            }
            OnlyFinal(s);
        }

        [TestCase(ToolCode.Loop, Owner.InFlight)]
        [TestCase(ToolCode.Fingers, Owner.InFlight)]
        [TestCase(ToolCode.Spatula, Owner.Tray)]
        public void FlowAndNeckShareOneRamp(ToolCode tool, Owner owner)
        {
            var s = Start(9, Thread());
            var key = Read(s).Key;
            var drive = new Drive(key, tool, p: 1, c: .625, rampSeconds: .5);
            s.Timeline.Push(0, drive, tool == ToolCode.Spatula ? Solid(key) : (Mount?)null);
            // Starts at .2, plateau rate .5. Missing area is .35 seconds of plateau.
            s.Timeline.Flush(3);
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At, Is.EqualTo(2.75).Within(Eps));
            Assert.That(Read(s).Owner, Is.EqualTo(owner));
            OnlyFinal(s);
        }

        [Test]
        public void FreeCornerKeepsItsLengthUntilAnotherAlignedPull()
        {
            var shape = Shape.Flake(.2, .25, .5);
            var s = Start(10, shape);
            var key = Read(s).Key;
            var blade = ToolCode.Spatula;
            Assert.That(Read(s).Path, Is.EqualTo(.2));
            s.Timeline.Push(0, new Drive(key, blade, t: 1, c: 1), Solid(key));
            s.Timeline.Push(.1, new Drive(key, blade, t: 1, c: 0, freeCorner: true), Solid(key));
            s.Timeline.Push(.2, new Drive(key, blade, p: 1, t: 1, c: 1, freeCorner: true), Solid(key));
            s.Timeline.Flush(.3);
            Assert.That(Read(s).Path, Is.EqualTo(.2));
            s.Timeline.Push(.5, new Drive(key, blade, p: .375, t: 1, c: 1, freeCorner: true), Solid(key));
            s.Timeline.Push(.8, new Drive(key, blade, t: 1, c: 0, freeCorner: true), Solid(key));
            s.Timeline.Flush(1);
            Assert.That(Read(s).Path, Is.EqualTo(.5).Within(Eps));
            s.Timeline.Push(1.2, new Drive(key, ToolCode.Tweezers, t: 1, c: 1, freeCorner: true));
            s.Timeline.Flush(2);
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At, Is.EqualTo(1.45).Within(Eps));
            Assert.That(Read(s).Owner, Is.EqualTo(Owner.Jaws));
            Assert.That(Read(s).Residue, Is.EqualTo(ResidueKind.Texture));
            OnlyFinal(s);
        }

        [TestCase(7, .6)]
        [TestCase(8, .4)]
        [TestCase(9, 1.2)]
        [TestCase(10, .4)]
        public void ExactCancellationRequiresFreshEffectiveInput(int kind, double due)
        {
            var shape = kind switch
            {
                7 => Hair(),
                8 => Shape.Bundle(Lengths, .0001, 0, new StrandGroup(1, .001, .25, .4, 0, 1, 2, 3, 4)),
                9 => Thread(),
                _ => Shape.Flake(.2, .25, .5)
            };
            var s = Start((byte)kind, shape);
            var key = Read(s).Key;
            var tool = kind == 9 ? ToolCode.Fingers : ToolCode.Tweezers;
            var pull = kind == 7 ? Pull(key, .002, .6, .004) :
                new Drive(key, tool, p: kind == 9 ? 1 : 0, t: 1, c: 1, freeCorner: true);
            s.Timeline.Push(0, pull);
            s.Timeline.Flush(2, cancelAt: due);
            var limit = Read(s);
            Assert.That(limit.Linked && limit.LimitPending, Is.True);
            if (kind == 10) Assert.That(limit.Path, Is.LessThan(1));
            s.Timeline.Push(3, new Drive(key, tool, t: .25, c: 1, p: .25, freeCorner: true));
            s.Timeline.Flush(4);
            Assert.That(Read(s), Is.EqualTo(limit));
            Assert.That(s.Transitions, Is.Empty);
            s.Timeline.Push(5, pull);
            s.Timeline.Flush(6);
            OnlyFinal(s);
        }

        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        [TestCase(12)]
        public void SurfaceRespondsAndReturnsWithoutAnyPartOrEvent(int kind)
        {
            var s = LoopSession.CreateParts();
            var pose = FragmentMotion.Surface((byte)kind, default, .5, .8, .3, .1, .12);
            Assert.That(pose.Pressure, Is.EqualTo(.75 * (1 - Math.Exp(-3))).Within(Eps));
            Assert.That(pose.Relief, Is.EqualTo(kind == 12 ? .96 * (1 - Math.Exp(-2.5)) : 0).Within(Eps));
            var rest = FragmentMotion.Surface((byte)kind, pose, 0, 0, 5, .1, .12);
            Assert.That(rest, Is.EqualTo(default(SurfacePose)));
            var background = new PartKey(s.Current.Run, 0, 0);
            s.Timeline.Push(0, new Drive(background, ToolCode.Spatula, p: 1, t: 1, c: 1, freeCorner: true));
            s.Timeline.Flush(1);
            Assert.That(s.Current.Parts, Is.Empty);
            Assert.That(s.Transitions, Is.Empty);
            Assert.That((s.Score, s.CollectedCount, s.RemainingCount), Is.EqualTo((0, 0, 0)));
        }

        [TestCase(4, false)]
        [TestCase(5, true)]
        [TestCase(60, true)]
        [TestCase(61, false)]
        public void BundleSizeAndHiddenStrands(int count, bool valid)
        {
            var group = new StrandGroup(1, .001, 0, .5, Enumerable.Range(0, count).ToArray());
            var lengths = Enumerable.Repeat(.001, count).ToArray();
            lengths[0] = .0012;
            Assert.Throws<ArgumentException>(() => Shape.Bundle(lengths, .0001, 0, group));
            lengths[1] = .0012;
            if (valid) Assert.That(Shape.Bundle(lengths, .0001, 0, group).LengthsM.Count, Is.EqualTo(count));
            else Assert.Throws<ArgumentException>(() => Shape.Bundle(lengths, .0001, 0, group));
        }

        [Test]
        public void LateralBendDoesNotRefillAndSurvivesFlightLandingAndPickup()
        {
            var s = Start(9, Thread());
            var key = Read(s).Key;
            s.Timeline.Push(0, new Drive(key, ToolCode.Loop, p: 1, c: 1, bend: Vector3.UnitX));
            s.Timeline.Flush(.2);
            Assert.That(Read(s).Bend.Length(), Is.EqualTo(.001).Within(1e-9));
            var shift = new Vector3(-.0005f, 0, 0);
            s.Timeline.Push(.3, new Drive(key, ToolCode.Loop, p: .25, c: 1, bend: shift));
            s.Timeline.Flush(.5);
            Assert.That(Read(s).Bend, Is.EqualTo(shift));
            Assert.That(Read(s).Path, Is.EqualTo(.75).Within(Eps));
            s.Timeline.Push(.6, new Drive(key, ToolCode.Fingers, p: 1, c: 1));
            s.Timeline.Flush(2);
            var released = Read(s);
            Assert.That(s.TryLand(new LandingData(key, 2.1, 2, Vector3.UnitX, Vector3.Zero,
                Vector3.UnitZ, Vector3.UnitY, new[] { Vector3.Zero })), Is.True);
            s.Timeline.Push(2.2, new Drive(key, ToolCode.Tissue, action: ActionKind.Pickup), Sheet(key));
            s.Timeline.Flush(3);
            Assert.That(Read(s).Owner, Is.EqualTo(Owner.Tissue));
            Assert.That(Read(s).Bend, Is.EqualTo(shift));
            Assert.That(Read(s).RadiusM, Is.EqualTo(released.RadiusM));
            OnlyFinal(s);
        }

        [TestCase(ToolCode.Strip, Owner.Strip)]
        [TestCase(ToolCode.Spatula, Owner.Tray)]
        public void FreeCornerNeedsSupportAndOneCarrier(ToolCode tool, Owner owner)
        {
            var s = Start(10, Shape.Flake(.2, .25, .5));
            var key = Read(s).Key;
            var aligned = new Drive(key, tool, t: 1, c: 1, freeCorner: true);
            s.Timeline.Push(0, aligned);
            s.Timeline.Flush(1);
            Assert.That(Read(s).Path, Is.EqualTo(.2));
            s.Timeline.Push(2, aligned, owner == Owner.Strip ? Sheet(key) : Solid(key));
            s.Timeline.Flush(3);
            Assert.That((Read(s).Owner, s.CollectedCount), Is.EqualTo((owner, 1)));
            OnlyFinal(s);
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void CancelBetweenGroupDeadlinesDoesNotDependOnFrames(int fps)
        {
            var s = Start(8, Bundle(), 2);
            foreach (var part in s.Current.Parts)
                s.Timeline.Push(0, new Drive(part.Key, ToolCode.Strip, t: 1, c: 1), Sheet(part.Key));
            for (int i = 1; i < fps * .35; i++) s.Timeline.Flush((double)i / fps);
            s.Timeline.Flush(.6, cancelAt: .35);
            Assert.That((s.Score, s.CollectedCount, s.RemainingCount), Is.EqualTo((0, 1, 1)));
            Assert.That(s.Current.SplitAfter, Is.EqualTo(new[] { Read(s).Key }));
            Assert.That(Read(s, 1).Path, Is.EqualTo(.875).Within(Eps));
            s.Timeline.Push(.7, new Drive(Read(s, 1).Key, ToolCode.Tweezers, t: 1, c: 1));
            s.Timeline.Flush(1);
            Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At, Is.EqualTo(.75).Within(Eps));
            OnlyFinal(s);
        }

        [Test]
        public void IncreasingPressureStopsTheFrontOnlyWhenTractionFallsToResistance()
        {
            var s = Start(10, Shape.Flake(.2, .25, .5));
            s.Timeline.Push(0, new Drive(Read(s).Key, ToolCode.Tweezers, p: 1, t: 1, c: 1,
                rampSeconds: 1, freeCorner: true));
            s.Timeline.Flush(.3);
            Assert.That(Read(s).Path, Is.EqualTo(.68).Within(Eps));
            s.Timeline.Flush(2);
            Assert.That(Read(s).Path, Is.EqualTo(.95).Within(Eps));
            Assert.That(Read(s).Linked, Is.True);
        }

        [TestCase(1, 2)]
        [TestCase(.375, .2)]
        public void PressureRampCanReleaseOnTheSlopeOrPlateau(double p, double ramp)
        {
            // During the slow ramp the area is t - t²/3. The fast one contributes
            // .15 before the plateau, leaving .25 at half speed.
            double due = p == 1 ? (3 - Math.Sqrt(4.2)) / 2 : .7;
            foreach (bool cancel in new[] { false, true })
            {
                var s = Start(10, Shape.Flake(.2, .25, .5));
                s.Timeline.Push(0, new Drive(Read(s).Key, ToolCode.Tweezers, p: p, t: 1, c: 1,
                    rampSeconds: ramp, freeCorner: true));
                s.Timeline.Flush(due - 1e-8);
                Assert.That(Read(s).Linked, Is.True);
                s.Timeline.Flush(3, cancelAt: cancel ? due : (double?)null);
                if (cancel)
                {
                    Assert.That(Read(s).Linked && Read(s).LimitPending, Is.True);
                    Assert.That(s.Score, Is.Zero);
                }
                else
                {
                    OnlyFinal(s);
                    Assert.That(s.Transitions.Single(e => e.Event == EventKind.Detached).At,
                        Is.EqualTo(due).Within(5e-10));
                }
            }
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void EqualAxialSpeedsKeepZeroSlackSeamClosedAtEveryFrameRate(int fps)
        {
            var shape = Shape.Bundle(Lengths, .0001, 0, Alpha(.3), Beta(.2));
            var s = Start(8, shape, 2);
            foreach (var part in s.Current.Parts)
            {
                double contact = part.Key.Part == 0 ? 1 : .75;
                s.Timeline.Push(0, new Drive(part.Key, ToolCode.Strip, t: 1, c: contact), Sheet(part.Key));
            }
            for (int i = 1; i < fps * .3; i++) s.Timeline.Flush((double)i / fps);
            s.Timeline.Flush(.3);
            Assert.That(s.Current.SplitAfter, Is.Empty);
            Assert.That(s.CollectedCount, Is.EqualTo(2));
            OnlyFinal(s);
        }
    }
}
