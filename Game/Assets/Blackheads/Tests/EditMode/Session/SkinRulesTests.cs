using System;
using System.Collections.Generic;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public sealed class SkinRulesTests
    {
        // Rows from the acceptance matrix, columns 01–12.
        static readonly (ToolCode Tool, string Cells)[] Expected =
        {
            (ToolCode.Loop,        "ОУФУФФФФОФФФ"),
            (ToolCode.Tissue,      "ССССССССССФФ"),
            (ToolCode.Spatula,     "УФФФФФФФООФФ"),
            (ToolCode.Vacuum,      "ОФФФФФФФОФФФ"),
            (ToolCode.Tweezers,    "УУУ——УОО—О——"),
            (ToolCode.Strip,       "ОФФФФФФОФОФФ"),
            (ToolCode.Fingers,     "ОУУФООФФОФФФ"),
            (ToolCode.VidalNeedle, "—ИИ—————————")
        };

        static readonly Role[] Roles =
        {
            Role.Direct, Role.Conditional, Role.Access, Role.Collect, Role.Surface, Role.None
        };

        static Role ExpectedRole(ToolCode tool, byte kind) =>
            Roles["ОУИСФ—".IndexOf(Expected[(int)tool - 1].Cells[kind - 1])];

        static EligibilityState Target(ToolCode tool, byte kind) => new EligibilityState
        {
            Tool = tool, Kind = kind, Active = true, Supported = true, Linked = true, Owner = Owner.Target
        };

        [TestCase(false)]
        [TestCase(true)]
        public void AllCellsAndGates(bool byKind)
        {
            var seen = new HashSet<(ToolCode, byte)>();
            var counts = new int[Roles.Length];
            for (int i = 0; i < 96; i++)
            {
                var tool = (ToolCode)(byKind ? 8 - i % 8 : 1 + i / 12);
                byte kind = (byte)(byKind ? 1 + i / 8 : 1 + i % 12);
                Assert.That(tool, Is.EqualTo(Expected[(int)tool - 1].Tool));
                Assert.That(seen.Add((tool, kind)), Is.True);
                string pair = $"{tool} × {kind:00}";
                Role actual = SkinRules.Get(tool, kind);
                Assert.That(actual, Is.EqualTo(ExpectedRole(tool, kind)), pair);
                counts[Array.IndexOf(Roles, actual)]++;

                var state = Target(tool, kind);
                bool fromRest = actual == Role.Direct || actual == Role.Surface;
                Assert.That(SkinRules.Allows(actual, state), Is.EqualTo(fromRest), pair);
                foreach (Role other in Roles)
                    if (other != actual)
                        Assert.That(SkinRules.Allows(other, state), Is.False, pair);
                state.Active = false;
                state.Linked = false;
                Assert.That(SkinRules.Allows(actual, state), Is.EqualTo(actual == Role.Surface), pair);
                state.Supported = false;
                Assert.That(SkinRules.Allows(actual, state), Is.False, pair);
            }
            Assert.That(seen.Count, Is.EqualTo(96));
            Assert.That(counts, Is.EqualTo(new[] { 16, 9, 2, 10, 44, 15 }));
        }

        [Test]
        public void ExtractionAndAccessNeedAnUnoccupiedLinkedTargetOnValidSupport()
        {
            for (byte row = 1; row <= 8; row++)
            for (byte kind = 1; kind <= 12; kind++)
            {
                var tool = (ToolCode)row;
                var role = ExpectedRole(tool, kind);
                if (role != Role.Direct && role != Role.Conditional && role != Role.Access)
                    continue;

                var ready = Target(tool, kind);
                ready.Path = tool == ToolCode.Tweezers ? .5 : 0;
                ready.SideVisible = ready.CanRelease = ready.CanScrapeFromRest = ready.CenterCrossed = true;
                ready.AccessB = role != Role.Access;
                ready.Continuation = true;
                string pair = $"{tool} × {kind:00}";
                Assert.That(SkinRules.Allows(role, ready), Is.True, pair);

                var state = ready;
                state.Supported = false;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
                state = ready;
                state.Occupied = true;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
                state = ready;
                state.Active = false;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
                state = ready;
                state.Linked = false;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
                state = ready;
                state.Owner = Owner.Jaws;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
                state = ready;
                state.Landed = true;
                Assert.That(SkinRules.Allows(role, state), Is.False, pair);
            }
        }

        [TestCase(-.01)]
        [TestCase(1.01)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidTravelCannotEnablePickupByBlade(double path)
        {
            var plug = Target(ToolCode.Spatula, 1);
            plug.Path = path;
            plug.EdgeReachable = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
        }

        [Test]
        public void BladeRequiresEligiblePlugOrReachableEdge()
        {
            var plug = Target(ToolCode.Spatula, 1);
            plug.CenterCrossed = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
            plug.CanScrapeFromRest = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.True);
            plug.CenterCrossed = false;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);

            plug.CanScrapeFromRest = false;
            plug.EdgeReachable = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
            plug.Path = .5;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.True);
            plug.EdgeReachable = false;
            plug.SideVisible = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
            plug.CenterCrossed = plug.CanScrapeFromRest = plug.EdgeReachable = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.True);
            plug.Occupied = true;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
            plug.Occupied = false;
            plug.Linked = false;
            plug.Owner = Owner.Landed;
            Assert.That(SkinRules.Allows(Role.Conditional, plug), Is.False);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void NeedleNeedsClosedDomeAndProvenContinuation(int kind)
        {
            var skin = Target(ToolCode.VidalNeedle, (byte)kind);
            Assert.That(SkinRules.Allows(Role.Access, skin), Is.False);
            skin.Continuation = true;
            Assert.That(SkinRules.Allows(Role.Access, skin), Is.True);
            skin.AccessB = true;
            Assert.That(SkinRules.Allows(Role.Access, skin), Is.False);
            skin.AccessB = false;
            skin.Path = .1;
            Assert.That(SkinRules.Allows(Role.Access, skin), Is.False);
        }

        [Test]
        public void AccessOpensBothKindsForFingersButOnlyTheSmallerOneForLoop()
        {
            var dome = Target(ToolCode.Fingers, 3);
            dome.AccessB = true;
            Assert.That(SkinRules.Allows(Role.Conditional, dome), Is.True);
            dome.Tool = ToolCode.Loop;
            Assert.That(SkinRules.Allows(Role.Conditional, dome), Is.False);
            Assert.That(SkinRules.Allows(Role.Surface, dome), Is.True);
            dome.Kind = 2;
            Assert.That(SkinRules.Allows(Role.Conditional, dome), Is.True);
            dome.Kind = 4;
            Assert.That(SkinRules.Allows(Role.Conditional, dome), Is.False);
            dome.AccessB = false;
            dome.CanRelease = true;
            Assert.That(SkinRules.Allows(Role.Conditional, dome), Is.True);
        }

        [TestCase(1, false)]
        [TestCase(2, true)]
        [TestCase(3, true)]
        [TestCase(6, false)]
        public void TweezersNeedExposedSideAfterPartialExit(int kind, bool needsAccess)
        {
            var part = Target(ToolCode.Tweezers, (byte)kind);
            part.AccessB = needsAccess;
            part.SideVisible = true;
            Assert.That(SkinRules.Allows(Role.Conditional, part), Is.False);
            part.Path = .5;
            part.SideVisible = false;
            part.EdgeReachable = true;
            Assert.That(SkinRules.Allows(Role.Conditional, part), Is.False);
            part.SideVisible = true;
            Assert.That(SkinRules.Allows(Role.Conditional, part), Is.True);
            part.AccessB = false;
            Assert.That(SkinRules.Allows(Role.Conditional, part), Is.EqualTo(!needsAccess));
        }

        [Test]
        public void TissueOnlyCollectsFreePartsAfterRegisteredLanding()
        {
            for (byte kind = 1; kind <= 10; kind++)
            {
                var part = Target(ToolCode.Tissue, kind);
                part.Linked = false;
                part.Landed = true;
                foreach (Owner owner in Enum.GetValues(typeof(Owner)))
                {
                    part.Owner = owner;
                    Assert.That(SkinRules.Allows(Role.Collect, part), Is.EqualTo(owner == Owner.Landed));
                }

                part.Owner = Owner.Landed;
                part.Landed = false;
                Assert.That(SkinRules.Allows(Role.Collect, part), Is.False);
                part.Landed = true;
                part.Linked = true;
                Assert.That(SkinRules.Allows(Role.Collect, part), Is.False);
                part.Linked = false;
                part.Supported = false;
                Assert.That(SkinRules.Allows(Role.Collect, part), Is.False);
                part.Supported = true;
                part.Occupied = true;
                Assert.That(SkinRules.Allows(Role.Collect, part), Is.False);
                part.Occupied = false;
                part.Active = false;
                Assert.That(SkinRules.Allows(Role.Collect, part), Is.False);
            }
        }

        [TestCase(0, 1)]
        [TestCase(9, 1)]
        [TestCase(1, 0)]
        [TestCase(1, 13)]
        [TestCase(255, 255)]
        public void UnknownCodesCannotAct(int tool, int kind)
        {
            var state = Target((ToolCode)tool, (byte)kind);
            Assert.That(SkinRules.Get(state.Tool, state.Kind), Is.EqualTo(Role.None));
            foreach (Role role in Roles)
                Assert.That(SkinRules.Allows(role, state), Is.False);
        }
    }
}
