using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class FeedbackWindowTests
    {
        static LoopSession Tips(int count) => LoopSession.CreateParts(Enumerable.Range(1, count)
            .Select(i => new SessionTarget(i, 1, "nose")).ToArray());

        static void Pop(LoopSession session, int index, double at) =>
            session.CommitGroup(at, new[] { new PartChange(session.Current.Parts[index], Owner.InFlight) });

        [Test]
        public void HalfOpenWindow()
        {
            var s = Tips(3);
            s.WindowSeconds = .2;
            int accents = 0;
            s.SoundRequested += () => accents++;
            Pop(s, 0, .1);
            Pop(s, 1, .2);
            Pop(s, 2, .3);
            var events = s.Transitions.Where(t => t.Event == EventKind.Detached).ToArray();
            Assert.That(events.Length, Is.EqualTo(3));
            Assert.That(accents, Is.EqualTo(2));
            Assert.That(FeedbackWindow.Select(events, .2).Select(f => f.Key.Id), Is.EqualTo(new[] {1, 3}));
            Assert.That(s.Score, Is.EqualTo(3));
        }

        [Test]
        public void TiePrefersDetachmentEvenWhenNeedleIsFirst()
        {
            var s = LoopSession.CreateParts(new SessionTarget(1, 2, "nose"),
                new SessionTarget(2, 1, "nose", shape: new Shape(.001, .5)));
            var keys = s.Current.Parts;
            s.Timeline.Push(.73, new Drive(keys[0].Key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
            s.Timeline.Push(0, new Drive(keys[1].Key, ToolCode.Loop, 1));
            s.Timeline.Flush(1);
            Assert.That(s.Transitions.Select(t => t.Event), Is.EqualTo(new[] {EventKind.AccessConfirmed, EventKind.Detached}));
            var cue = FeedbackWindow.Select(s.Transitions.ToArray(), .05).Single();
            Assert.That((cue.Cue, cue.Key.Id, cue.Sound, cue.Haptic), Is.EqualTo((CueKind.Detachment, 2, true, true)));
        }

        [TestCase(Owner.Jaws, CueKind.Friction, false)]
        [TestCase(Owner.Strip, CueKind.Detachment, true)]
        public void IntermediateGroupDependsOnCarrier(Owner owner, CueKind expected, bool pulse)
        {
            var s = LoopSession.CreateParts(new SessionTarget(8, 8, "cheek", 2));
            var p = s.Current.Parts[0];
            Mount? mount = owner == Owner.Strip ?
                new Mount(p.Key, 4, Vector3.Zero, Quaternion.Identity, 5, Vector3.UnitX) : null;
            var cues = new List<Feedback>();
            s.FeedbackRequested += cues.Add;
            s.CommitGroup(.5, new[] { new PartChange(p, owner, mount) });
            var first = cues.Single();
            Assert.That((s.Score, first.Cue, first.Sound, first.Haptic), Is.EqualTo((0, expected, true, pulse)));
            s.CommitGroup(.7, new[] { new PartChange(s.Current.Parts[1], Owner.Jaws) });
            Assert.That((s.Score, cues.Count, cues.Last().Cue), Is.EqualTo((1, 2, CueKind.Detachment)));
        }

        [Test]
        public void NoRequestDoesNotConsumeWindowOrReplayAfterRestart()
        {
            var s = Tips(3);
            s.SoundEnabled = s.HapticsEnabled = false;
            var seen = new List<Feedback>();
            s.FeedbackRequested += seen.Add;
            Pop(s, 0, .1);
            s.HapticsEnabled = true;
            Pop(s, 1, .101);
            Pop(s, 2, .102);
            var first = seen.Single();
            Assert.That((first.Key.Id, first.Sound, first.Haptic), Is.EqualTo((2, false, true)));
            var next = s.CreateRestarted();
            next.FeedbackRequested += seen.Add;
            Pop(next, 0, 0);
            Assert.That(seen.Count, Is.EqualTo(2));
            Assert.That(seen[1].Key.Run, Is.Not.EqualTo(first.Key.Run));
        }

        [Test]
        public void AccessIsQuietAndDoesNotPulse()
        {
            var s = LoopSession.CreateParts(new SessionTarget(2, 2, "nose"));
            var key = s.Current.Parts[0].Key;
            var cues = new List<Feedback>();
            s.FeedbackRequested += cues.Add;
            foreach (double at in new[] {.2, .5})
                s.Timeline.Push(at, new Drive(key, ToolCode.VidalNeedle, action: ActionKind.Confirm));
            s.Timeline.Flush(.8);
            var cue = cues.Single();
            Assert.That((cue.Cue, cue.Sound, cue.Haptic, s.Score), Is.EqualTo((CueKind.Access, true, false, 0)));
        }

        [Test]
        public void SignalsMatchWithOrWithoutRendering()
        {
            foreach (int fps in new[] {0, 30, 60})
            {
                var s = LoopSession.CreateParts(Enumerable.Range(1, 3).Select(i =>
                    new SessionTarget(i, 1, "nose", shape: new Shape(.001, .5))).ToArray());
                var seen = new List<Feedback>();
                s.FeedbackRequested += seen.Add;
                foreach (var p in s.Current.Parts)
                    s.Timeline.Push((p.Key.Id - 1) * .025, new Drive(p.Key, ToolCode.Loop, 1));
                for (int i = 1; i < fps; i++) if (i != fps * 3 / 4) s.Timeline.Flush((double)i / fps);
                s.Timeline.Flush(1);
                Assert.That(seen.Select(f => f.At), Is.EqualTo(new[] {.73, .78}));
                Assert.That(s.Score, Is.EqualTo(3));
            }
        }

        [Test]
        public void InvalidWindowCannotSilenceARun()
        {
            var s = Tips(1);
            foreach (double seconds in new[] {0, -1, double.NaN, double.PositiveInfinity})
                Assert.Throws<ArgumentOutOfRangeException>(() => s.WindowSeconds = seconds);
        }
    }
}
