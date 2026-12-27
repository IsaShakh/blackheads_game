using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class PartLedgerTests
    {
        static LoopSession Bundle()
        {
            var session = LoopSession.CreateParts(new SessionTarget(41, 8, "nose", 2));
            Assert.That(session.Current.Parts.Count, Is.EqualTo(2), "Two parts share one target ID");
            return session;
        }

        static PartChange Attach(PartState part, Owner carrier, int sheet = 1) =>
            new PartChange(part, carrier, new Mount(part.Key, sheet, Vector3.UnitX, Quaternion.Identity,
                7, new Vector3(.25f, .25f, .5f)));

        static LandingData Landing(PartKey key, double at) =>
            new LandingData(key, at, 12, Vector3.UnitX, Vector3.One, Vector3.UnitZ, Vector3.UnitY,
                new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY });

        static void Counts(Snapshot s, int score, int collected, int loose)
        {
            Assert.That((s.Score, s.CollectedCount, s.RemainingCount, s.LooseCount),
                Is.EqualTo((score, collected, 1 - score, loose)));
        }

        [Test]
        public void SplitOwnersAndFinalCallback()
        {
            var session = Bundle();
            var start = session.Current;
            var a = start.Parts[0];
            var b = start.Parts[1];
            var first = Attach(a, Owner.Strip, 3);
            int completed = 0;
            session.Completed += id =>
            {
                completed++;
                Assert.That(id, Is.EqualTo(41));
                Counts(session.Current, 1, 1, 0);
                Assert.That(session.Current.Parts[1].Owner, Is.EqualTo(Owner.Jaws));
            };

            session.CommitGroup(1, new[] { first });
            var split = session.Current;
            Counts(split, 0, 1, 0);
            Assert.That(split.Parts[0].Owner, Is.EqualTo(Owner.Strip));
            Assert.That(split.Parts[1].Linked, Is.True);
            Assert.That(session.Journal.Last().LooseCount, Is.Zero);
            Assert.That(session.GetZoneCounts("nose").CollectedCount, Is.EqualTo(1));
            session.CommitGroup(1, new[] { first });
            session.CommitGroup(2, new[] { new PartChange(b, Owner.Jaws) });
            Counts(session.Current, 1, 1, 0);
            Assert.That(session.TryLand(Landing(b.Key, 2)), Is.False);
            session.CommitGroup(3, new[] { new PartChange(session.Current.Parts[1], Owner.InFlight) });
            Counts(session.Current, 1, 1, 1);
            session.CommitGroup(3, new[] { Attach(session.Current.Parts[1], Owner.Tissue) });
            Counts(session.Current, 1, 1, 1);
            Assert.That(session.TryLand(Landing(b.Key, 4)), Is.True);
            Assert.That(session.TryLand(Landing(b.Key, 4)), Is.False);
            var landed = session.Current;
            Assert.That(landed.Landings.Single().Key, Is.EqualTo(b.Key));
            var pickup = Attach(landed.Parts[1], Owner.Tissue);
            session.CommitGroup(5, new[] { pickup });
            session.CommitGroup(6, new[] { pickup, first });
            Counts(session.Current, 1, 2, 0);
            Assert.That(session.Current.Landings, Is.Empty);
            Assert.That(session.Current.Mounts.Count, Is.EqualTo(2));
            Assert.That(session.Current.Parts[1].Origin, Is.EqualTo("nose"));
            Assert.That(session.Journal.Last().LooseCount, Is.Zero);
            Assert.That(completed, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[]
            {
                EventKind.PartReleased, EventKind.Collected, EventKind.Detached, EventKind.Completed,
                EventKind.FlightStarted, EventKind.Landed, EventKind.Collected
            }, session.Transitions.Select(t => t.Event));
            Counts(start, 0, 0, 0);
            Counts(split, 0, 1, 0);
            Assert.That(landed.Landings.Count, Is.EqualTo(1));
        }

        [Test]
        public void SimultaneousReleasePublishesOneFinalSnapshotInKeyOrder()
        {
            var session = Bundle();
            var parts = session.Current.Parts;
            var a = Attach(parts[0], Owner.Strip);
            var b = Attach(parts[1], Owner.Strip);
            var seen = new List<Snapshot>();
            session.GroupCommitted += seen.Add;
            int completed = 0;
            session.Completed += _ => completed++;
            session.CommitGroup(.125, new[] { b, a, a });
            session.CommitGroup(.125, new[] { b, a });
            Counts(seen.Single(), 1, 2, 0);
            Assert.That(completed, Is.EqualTo(1));
            CollectionAssert.AreEqual(new[]
            {
                EventKind.PartReleased, EventKind.Collected, EventKind.Detached,
                EventKind.Completed, EventKind.Collected
            }, session.Transitions.Select(t => t.Event));
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 1, 1 }, session.Transitions.Select(t => t.Key.Part));
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 1, 2 }, session.Transitions.Select(t => t.CollectedCount));
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 1, 1 }, session.Transitions.Select(t => t.Score));
            Assert.That(session.Transitions.All(t => t.At == .125), Is.True);
            Assert.That(session.Transitions.Last().Sequence, Is.EqualTo(seen[0].Sequence));
            var oldMounts = seen[0].Mounts;
            CollectionAssert.AreEqual(new[] { 0, 1 }, oldMounts.Select(m => m.Slot));
            Assert.That(oldMounts[0].Key, Is.EqualTo(parts[0].Key));
            Assert.That(oldMounts[0].Triangle, Is.EqualTo(7));
            Assert.That(oldMounts[0].Weights, Is.EqualTo(new Vector3(.25f, .25f, .5f)));
            session.GroupCommitted -= seen.Add;
            CollectionAssert.AreEquivalent(oldMounts, session.Current.Mounts);
            Assert.That(session.CollectedCount, Is.EqualTo(2));
        }

        [Test]
        public void RestartFromCompletedDropsQueuedWorkAndRejectsOldRun()
        {
            var old = Bundle();
            var start = old.Current;
            LoopSession next = null;
            int completed = 0;
            old.Completed += _ =>
            {
                completed++;
                var drop = new PartChange(old.Current.Parts[1], Owner.InFlight);
                old.CommitGroup(2, new[] { drop });
                next = old.CreateRestarted();
                old.CommitGroup(3, new[] { drop });
            };
            old.CommitGroup(1, new[] { Attach(start.Parts[0], Owner.Strip),
                new PartChange(start.Parts[1], Owner.Jaws) });
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(old.Current.Parts[1].Owner, Is.EqualTo(Owner.Jaws));
            Assert.That(next.Current.Run, Is.Not.EqualTo(start.Run));
            Assert.That(next.Current.Parts.Count, Is.EqualTo(2));
            next.CommitGroup(2, new[] { Attach(start.Parts[0], Owner.Strip) });
            Assert.That(next.TryLand(Landing(start.Parts[1].Key, 3)), Is.False);
            Counts(next.Current, 0, 0, 0);
            Assert.That(next.Transitions, Is.Empty);
            Assert.That(next.Current.Mounts, Is.Empty);
            Assert.That(next.Journal.Single().Kind, Is.EqualTo(SessionEventKind.Restarted));
        }

        [Test]
        public void BadPlacementsCannotCreateDuplicateOrBackgroundParts()
        {
            var target = new SessionTarget(4, 1, "nose");
            Assert.Throws<ArgumentException>(() => LoopSession.CreateParts(target, target));
            Assert.Throws<ArgumentException>(() => LoopSession.CreateParts(new SessionTarget(0, 8, "nose")));
            Assert.Throws<ArgumentException>(() => LoopSession.CreateParts(new SessionTarget(7, 11, "nose")));
            Assert.Throws<ArgumentException>(() => LoopSession.CreateParts(new SessionTarget(7, 1, "nose", 2)));
            Assert.Throws<ArgumentException>(() => LoopSession.CreateParts(new SessionTarget(7, 8, "nose", 0)));
        }

        [Test]
        public void SeparateCarriersKeepTheirOwnSlotsAndOriginalZones()
        {
            var session = LoopSession.CreateParts(new SessionTarget(42, 1, "cheek"),
                new SessionTarget(41, 8, "nose", 2));
            var parts = session.Current.Parts;
            var vacuum = new Mount(parts[2].Key, 1, Vector3.UnitZ, Quaternion.Identity);
            session.GroupCommitted += s =>
            {
                var a = session.GetZoneCounts("nose");
                var b = session.GetZoneCounts("cheek");
                Assert.That(a.InitialCount + b.InitialCount, Is.EqualTo(2));
                Assert.That(a.Score + b.Score, Is.EqualTo(s.Score));
                Assert.That(a.CollectedCount + b.CollectedCount, Is.EqualTo(s.CollectedCount));
                Assert.That(a.LooseCount + b.LooseCount, Is.EqualTo(s.LooseCount));
            };
            session.CommitGroup(1, new[] { Attach(parts[0], Owner.Strip, 5) });
            Assert.That(session.GetZoneCounts("nose"), Is.EqualTo((1, 0, 0, 1)));
            session.CommitGroup(2, new[] { new PartChange(parts[2], Owner.Reservoir, vacuum),
                Attach(parts[1], Owner.Strip, 6) });
            Assert.That(session.GetZoneCounts("nose"), Is.EqualTo((1, 1, 0, 2)));
            Assert.That(session.GetZoneCounts("cheek"), Is.EqualTo((1, 1, 0, 1)));
            Assert.That(session.GetZoneCounts("empty"), Is.EqualTo((0, 0, 0, 0)));
            var mounts = session.Current.Mounts;
            CollectionAssert.AreEqual(new[] { 5, 6, 1 }, mounts.Select(m => m.CarrierId));
            Assert.That(mounts.All(m => m.Slot == 0), Is.True);
            Assert.That(mounts[2].Triangle, Is.EqualTo(-1));
            Assert.That(mounts[2].LocalM, Is.EqualTo(Vector3.UnitZ));
            Assert.That(session.Transitions.Single(t => t.Event == EventKind.Completed).Key.Id, Is.EqualTo(42));
        }

        [Test]
        public void RejectsWrongKeyInvalidSupportAndTransfersBetweenCarriers()
        {
            var session = Bundle();
            var parts = session.Current.Parts;
            var a = parts[0];
            var b = parts[1];
            Assert.That(session.TryScrape(41), Is.False);
            Assert.That(session.Step(41, 1, 2, false).DetachedThisStep, Is.False);
            session.CommitGroup(1, new[] { new PartChange(a, Owner.Strip) });
            session.CommitGroup(1, new[] { new PartChange(a, Owner.Strip, Attach(b, Owner.Strip).Mount) });
            session.CommitGroup(1, new[] { new PartChange(a, Owner.Strip,
                new Mount(a.Key, 1, Vector3.Zero, Quaternion.Identity, 0, Vector3.One)) });
            session.CommitGroup(1, new[] { new PartChange(a, Owner.Tray,
                new Mount(a.Key, 1, Vector3.Zero, Quaternion.Identity)) });
            session.CommitGroup(1, new[] { new PartChange(a, Owner.Landed) });
            session.CommitGroup(1, new[] { Attach(a, Owner.Tissue) });
            Assert.That(session.Transitions, Is.Empty);
            session.CommitGroup(2, new[] { Attach(a, Owner.Strip) });
            session.CommitGroup(3, new[] { Attach(session.Current.Parts[0], Owner.Tissue) });
            session.CommitGroup(3, new[] { new PartChange(session.Current.Parts[0], Owner.InFlight) });
            Assert.That(session.Current.Parts[0].Owner, Is.EqualTo(Owner.Strip));
            Counts(session.Current, 0, 1, 0);
        }

        [Test]
        public void LandingIsImmutableAndValidatedOncePerPart()
        {
            var session = Bundle();
            var b = session.Current.Parts[1];
            session.CommitGroup(1, new[] { new PartChange(b, Owner.Jaws) });
            session.CommitGroup(2, new[] { new PartChange(session.Current.Parts[1], Owner.InFlight) });
            Assert.That(session.TryLand(Landing(b.Key, 1)), Is.False);
            Assert.That(session.TryLand(Landing(b.Key, double.NaN)), Is.False);
            Assert.That(session.TryLand(new LandingData(b.Key, 3, -1, Vector3.Zero, Vector3.Zero,
                Vector3.UnitZ, Vector3.UnitY, new[] { Vector3.One })), Is.False);
            var contour = new[] { Vector3.One, Vector3.UnitX, Vector3.UnitY };
            var landing = new LandingData(b.Key, 3, 1, Vector3.UnitY, Vector3.One, Vector3.UnitZ,
                Vector3.UnitX, contour);
            Assert.That(session.TryLand(landing), Is.True);
            contour[0] = Vector3.Zero;
            Assert.That(session.Current.Landings[0].FootprintM[0], Is.EqualTo(Vector3.One));
            Assert.That(session.TryTrackPlug(41, Vector3.Zero), Is.False);
            Assert.That(session.CollectWithTissue(Vector3.One, Vector3.One, 1), Is.Empty);
            Assert.That(session.GetZoneCounts("nose"), Is.EqualTo((1, 0, 1, 0)));
        }

        [Test]
        public void CallbackWorkWaitsForAllListenersAndUsesOriginalRequest()
        {
            var session = Bundle();
            var parts = session.Current.Parts;
            var seen = new List<int>();
            session.GroupCommitted += s =>
            {
                if (s.CollectedCount != 1) return;
                var next = new[] { Attach(parts[1], Owner.Strip) };
                session.CommitGroup(2, next);
                next[0] = default;
            };
            session.GroupCommitted += s =>
            {
                Assert.That(session.Current, Is.SameAs(s));
                seen.Add(s.CollectedCount);
            };
            session.CommitGroup(1, new[] { Attach(parts[0], Owner.Strip) });
            CollectionAssert.AreEqual(new[] { 1, 2 }, seen);
        }

        [Test]
        public void TwoLandedPartsOfOneIdCanBeCollectedTogetherOnlyOnce()
        {
            var session = Bundle();
            for (int i = 0; i < 2; i++)
            {
                var part = session.Current.Parts[i];
                session.CommitGroup(3 * i + 1, new[] { new PartChange(part, Owner.Jaws) });
                session.CommitGroup(3 * i + 2, new[] { new PartChange(session.Current.Parts[i], Owner.InFlight) });
                Assert.That(session.TryLand(Landing(part.Key, 3 * i + 3)), Is.True);
            }
            var landed = session.Current;
            Counts(landed, 1, 0, 2);
            var a = Attach(landed.Parts[0], Owner.Tissue);
            var b = Attach(landed.Parts[1], Owner.Tissue);
            session.CommitGroup(7, new[] { b, a, b });
            session.CommitGroup(8, new[] { a, b });
            Counts(session.Current, 1, 2, 0);
            Assert.That(session.Current.Landings, Is.Empty);
            CollectionAssert.AreEqual(new[] { 0, 1 }, session.Current.Mounts.Select(m => m.Slot));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConflictingOwnersAtOneInstantDoNotDependOnDeliveryOrder(bool reverse)
        {
            var session = Bundle();
            var a = session.Current.Parts[0];
            var strip = Attach(a, Owner.Strip);
            var jaws = new PartChange(a, Owner.Jaws);
            session.CommitGroup(.25, reverse ? new[] { jaws, strip } : new[] { strip, jaws });
            Assert.That(session.Current.Parts[0].Linked, Is.True);
            Assert.That(session.Transitions, Is.Empty);
            Assert.That(session.Current.Mounts, Is.Empty);
        }

        [Test]
        public void ReentrantLandingCanBeReservedOnlyOnce()
        {
            var session = new LoopSession(new LoopState(1));
            session.Completed += _ =>
            {
                var data = Landing(session.Current.Parts[0].Key, session.Current.At + 1);
                Assert.That(session.TryLand(data), Is.True);
                Assert.That(session.TryLand(data), Is.False);
                Assert.That(session.Current.Landings.Count, Is.Zero);
            };
            session.Step(1, 1, 1, false);
            Assert.That(session.Current.Landings.Count, Is.EqualTo(1));
            Assert.That(session.Transitions.Count(t => t.Event == EventKind.Landed), Is.EqualTo(1));
        }

        [Test]
        public void FailedListenerCannotLeakQueuedWorkIntoAnUnrelatedGroup()
        {
            var session = Bundle();
            var b = session.Current.Parts[1];
            void Fail(Snapshot s)
            {
                session.CommitGroup(3, new[] { Attach(b, Owner.Strip) });
                throw new InvalidOperationException();
            }
            session.GroupCommitted += Fail;
            Assert.Throws<InvalidOperationException>(() =>
                session.CommitGroup(1, new[] { new PartChange(session.Current.Parts[0], Owner.Jaws) }));
            session.GroupCommitted -= Fail;
            session.CommitGroup(2, new[] { new PartChange(session.Current.Parts[0], Owner.InFlight) });
            Assert.That(session.Current.Parts[1].Linked, Is.True);
            Counts(session.Current, 0, 0, 1);
        }

        [Test]
        public void LegacyRebindAcknowledgesTheSamePositionWithoutAnotherLanding()
        {
            var session = new LoopSession(new LoopState(4));
            session.Step(4, 1, 1, false);
            Assert.That(session.TryTrackPlug(4, Vector3.One), Is.True);
            var landed = session.Current;
            Assert.That(session.TryTrackPlug(4, Vector3.One), Is.True);
            Assert.That(session.Current, Is.SameAs(landed));
            Assert.That(session.TryTrackPlug(4, Vector3.UnitY), Is.True);
            Assert.That(session.Transitions.Count(t => t.Event == EventKind.Landed), Is.EqualTo(1));
            Assert.That(session.Current.Landings.Single().PointM, Is.EqualTo(Vector3.UnitY));
            CollectionAssert.AreEqual(new[] { 4 }, session.CollectWithTissue(Vector3.Zero, Vector3.UnitY, 0));
            Counts(session.Current, 1, 1, 0);
            Assert.That(session.Current.Mounts.Single().Key, Is.EqualTo(landed.Parts[0].Key));
        }

        [Test]
        public void EmptyContactsDoNotAllocateOnEveryFrame()
        {
            var session = new LoopSession(new LoopState(4));
            void Tick()
            {
                session.Step(0, 1, .01f, false);
                session.StepVacuum(0, 1, .01f);
                session.TryScrape(0);
                session.CollectWithTissue(Vector3.Zero, Vector3.UnitY, .001f);
            }

            for (int i = 0; i < 10; i++) Tick();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Tick();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
        }

        [TestCase(7)]
        [TestCase(8)]
        [TestCase(10)]
        public void FlightWithoutLoopOrFingerRouteMustStartInJaws(int kind)
        {
            var session = LoopSession.CreateParts(new SessionTarget(5, (byte)kind, "cheek"));
            var part = session.Current.Parts.Single();
            session.CommitGroup(1, new[] { new PartChange(part, Owner.InFlight) });
            Counts(session.Current, 0, 0, 0);
            Assert.That(session.Transitions, Is.Empty);
            session.CommitGroup(2, new[] { new PartChange(part, Owner.Jaws) });
            Counts(session.Current, 1, 0, 0);
            session.CommitGroup(3, new[] { new PartChange(session.Current.Parts.Single(), Owner.InFlight) });
            Counts(session.Current, 1, 0, 1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StaleTravelCannotShadowACurrentRelease(bool staleFirst)
        {
            var session = new LoopSession(new LoopState(1));
            var stale = new PartChange(session.Current.Parts[0], Owner.InFlight);
            session.Step(1, 1, .4f, false);
            var part = session.Current.Parts[0];
            Assert.That(part.Phase, Is.EqualTo(PhaseKind.Partial));
            var current = new PartChange(part, Owner.InFlight);
            session.CommitGroup(1, staleFirst ? new[] { stale, current } : new[] { current, stale });
            Counts(session.Current, 1, 0, 1);
            Assert.That(session.Transitions.Count(t => t.Event == EventKind.Detached), Is.EqualTo(1));
        }

        [Test]
        public void ReentrantLandingsAreCommittedInTimeOrder()
        {
            var session = LoopSession.CreateParts(new SessionTarget(1, 1, "nose"),
                new SessionTarget(2, 1, "cheek"));
            var parts = session.Current.Parts;
            session.Completed += _ =>
            {
                Assert.That(session.TryLand(Landing(parts[0].Key, 3)), Is.True);
                Assert.That(session.TryLand(Landing(parts[1].Key, 2)), Is.True);
                Assert.That(session.Current.Landings, Is.Empty);
            };
            session.CommitGroup(1, new[] { new PartChange(parts[0], Owner.InFlight),
                new PartChange(parts[1], Owner.InFlight) });
            Assert.That(session.Current.Landings.Count, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[] { 2d, 3d }, session.Transitions
                .Where(t => t.Event == EventKind.Landed).Select(t => t.At));
        }
    }
}
