using System.Collections.Generic;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class InputModeTests
    {
        private GestureRouter router;
        private List<(int, Phase)> contacts;
        private static readonly Vector2 Left = new(100, 200);
        private static readonly Vector2 Right = new(300, 200);

        [SetUp]
        public void SetUp()
        {
            router = new GestureRouter();
            contacts = new();
            router.ToolContact += (id, phase, point) => contacts.Add((id, phase));
        }

        [TestCase(1, 2, false)]
        [TestCase(2, 1, false)]
        [TestCase(1, 2, true)]
        [TestCase(2, 1, true)]
        public void PinchThenSwitchRequiresNewTouches(int lifted, int held, bool switchDuringPinch)
        {
            router.Handle(1, Phase.Began, Left, 0);
            router.Handle(2, Phase.Began, Right, 0.1);
            router.Handle(2, Phase.Moved, Right * 2, 0.2);
            if (switchDuringPinch) router.SetMode(GestureMode.Tool);
            router.Handle(lifted, Phase.Ended, Left, 0.3);
            if (!switchDuringPinch) router.SetMode(GestureMode.Tool);
            router.Handle(held, Phase.Moved, Right, 0.4);
            // Even a new finger cannot start a gesture while the old one is down.
            router.Handle(3, Phase.Began, Left, 0.5);
            router.Handle(held, Phase.Ended, Right, 0.6);
            router.Handle(3, Phase.Moved, Right, 0.7);
            router.Handle(3, Phase.Ended, Right, 0.8);
            Assert.That(contacts, Is.Empty, "A pinch leaked into the tool");

            router.Handle(held, Phase.Began, Left, 0.9);
            router.Handle(held, Phase.Moved, Right, 1);
            router.Handle(held, Phase.Ended, Right, 1.1);
            Assert.That(contacts, Is.EqualTo(new[] {
                (held, Phase.Began), (held, Phase.Moved), (held, Phase.Ended)
            }));
        }

        [Test]
        public void SwitchingToolsCancelsThePreviousToolOnceAndRequiresFreshContact()
        {
            var routed = new List<(ToolKind, Phase)>();
            router.ToolContact += (_, phase, _) => routed.Add((router.SelectedTool, phase));
            router.SetMode(GestureMode.Tool);
            router.Handle(1, Phase.Began, Left, 0);
            router.SelectTool(ToolKind.Loop);
            router.Handle(1, Phase.Moved, Right, 0.1);
            router.SelectTool(ToolKind.Tissue);
            router.Handle(1, Phase.Moved, Left, 0.2);
            router.Handle(2, Phase.Began, Right, 0.3);
            router.Handle(1, Phase.Ended, Left, 0.4);
            router.Handle(2, Phase.Moved, Left, 0.5);
            router.Handle(2, Phase.Ended, Left, 0.6);
            router.Handle(3, Phase.Began, Left, 0.7);
            router.SelectTool(ToolKind.Loop);
            router.Handle(3, Phase.Ended, Left, 0.8);
            Assert.That(routed, Is.EqualTo(new[] {
                (ToolKind.Loop, Phase.Began), (ToolKind.Loop, Phase.Moved),
                (ToolKind.Loop, Phase.Canceled), (ToolKind.Tissue, Phase.Began),
                (ToolKind.Tissue, Phase.Canceled)
            }));
        }

        [Test]
        public void ChoosingTissueInCameraPreservesCameraGesturesAndSurvivesModeChanges()
        {
            int turns = 0;
            router.Rotate += _ => turns++;
            router.SelectTool(ToolKind.Tissue);
            router.Handle(1, Phase.Began, Left, 0);
            router.Handle(1, Phase.Moved, Right, 0.1);
            router.Handle(1, Phase.Ended, Right, 0.2);
            Assert.That(turns, Is.EqualTo(1));
            Assert.That(contacts, Is.Empty);
            router.SetMode(GestureMode.Tool);
            router.SetMode(GestureMode.Camera);
            router.SetMode(GestureMode.Tool);
            router.Handle(2, Phase.Began, Left, 0.3);
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Tissue));
            Assert.That(contacts, Is.EqualTo(new[] { (2, Phase.Began) }));
        }

        [Test]
        public void UiPressDraggedOntoSurfaceNeverStartsContact()
        {
            router.SetMode(GestureMode.Tool);
            router.Handle(1, Phase.Began, Left, 0, overUi: true);
            router.Handle(1, Phase.Moved, Right, 0.1);
            router.Handle(1, Phase.Ended, Right, 0.2);
            Assert.That(contacts, Is.Empty);
        }

        [Test]
        public void SwitchingAwayCancelsContactOnceAndBlocksRotation()
        {
            var rotations = 0;
            router.Rotate += _ => rotations++;
            router.SetMode(GestureMode.Tool);
            router.Handle(1, Phase.Began, Left, 0);
            router.SetMode(GestureMode.Camera);
            router.Handle(1, Phase.Moved, Right, 0.1);
            router.Handle(1, Phase.Ended, Right, 0.2);
            Assert.That(contacts, Is.EqualTo(new[] { (1, Phase.Began), (1, Phase.Canceled) }));
            Assert.That(rotations, Is.Zero);
            router.Handle(2, Phase.Began, Left, 0.3);
            router.Handle(2, Phase.Moved, Right, 0.4);
            Assert.That(rotations, Is.EqualTo(1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SecondTouchCancelsSingleFingerTool(bool overUi)
        {
            router.SetMode(GestureMode.Tool);
            router.Handle(1, Phase.Began, Left, 0);
            router.Handle(2, Phase.Began, Right, 0.1, overUi);
            router.Handle(2, Phase.Ended, Right, 0.2);
            router.Handle(1, Phase.Moved, Right, 0.3);
            router.Handle(1, Phase.Ended, Right, 0.4);
            Assert.That(contacts, Is.EqualTo(new[] { (1, Phase.Began), (1, Phase.Canceled) }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InterruptionRequiresFreshBegin(bool systemCancel)
        {
            router.SetMode(GestureMode.Tool);
            router.Handle(1, Phase.Began, Left, 0);
            if (systemCancel)
                router.Handle(1, Phase.Canceled, Left, 0.1);
            else
                router.Reset();
            router.Handle(1, Phase.Moved, Right, 0.2);
            router.Handle(1, Phase.Ended, Right, 0.3);
            router.Handle(1, Phase.Began, Left, 0.4);
            Assert.That(contacts, Is.EqualTo(new[] {
                (1, Phase.Began), (1, Phase.Canceled), (1, Phase.Began)
            }));
        }

        [Test]
        public void CameraDragPinchAndThirdFingerAreExclusive()
        {
            var turns = new List<Vector2>();
            var zooms = new List<float>();
            router.Rotate += turns.Add;
            router.Zoom += zooms.Add;
            router.Handle(1, Phase.Began, Left, 0);
            router.Handle(1, Phase.Moved, Left + Vector2.up * 50, 0.1);
            router.Handle(1, Phase.Moved, Left, 0.2);
            router.Handle(2, Phase.Began, Right, 0.3);
            router.Handle(2, Phase.Moved, new Vector2(500, 200), 0.4);
            router.Handle(3, Phase.Began, Right, 0.5);
            router.Handle(3, Phase.Ended, Right, 0.6);
            router.Handle(2, Phase.Moved, Right, 0.7);
            router.Handle(1, Phase.Ended, Left, 0.8);
            router.Handle(2, Phase.Moved, Left, 0.9);
            Assert.That(turns, Is.EqualTo(new[] { Vector2.up * 50, Vector2.down * 50 }));
            Assert.That(zooms, Is.EqualTo(new[] { 2f }));
            Assert.That(contacts, Is.Empty);
        }

        [Test]
        public void DoubleTapFocusRequiresTwoNearbyShortCameraTaps()
        {
            var focus = new List<Vector2>();
            router.Focus += focus.Add;
            void Tap(Vector2 p, double t)
            {
                router.Handle(1, Phase.Began, p, t);
                router.Handle(1, Phase.Ended, p, t + 0.05);
            }
            Tap(Left, 0);
            Tap(Right, 0.1);
            Tap(Right, 1);
            router.Handle(1, Phase.Began, Right, 1.1);
            router.Handle(1, Phase.Moved, Left, 1.15);
            router.Handle(1, Phase.Ended, Right, 1.2);
            Tap(Right, 1.3);
            router.SetMode(GestureMode.Tool);
            Tap(Right, 1.4);
            router.SetMode(GestureMode.Camera);
            Tap(Right, 1.5);
            Assert.That(focus, Is.Empty);
            Tap(Right + Vector2.up, 1.6);
            Assert.That(focus, Is.EqualTo(new[] { Right + Vector2.up }));
        }
    }
}
