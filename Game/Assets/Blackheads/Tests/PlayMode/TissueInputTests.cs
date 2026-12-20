using System.Collections;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class TissueInputTests : TouchInputFixture
    {
        private static readonly int[] FrameRates = { 30, 60 };
        private float previousDelta;

        [SetUp]
        public void SetFrameTime()
        {
            previousDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
        }

        [TearDown]
        public void RestoreFrameTime() => Time.captureDeltaTime = previousDelta;

        private Vector2 ScreenPoint(string name) =>
            view.WorldToScreenPoint(GameObject.Find(name).transform.position);

        private IEnumerator Extract(LoopSession session, int id)
        {
            var pore = ScreenPoint($"Reference {id}");
            Send(2, Phase.Began, pore);
            for (int i = 0; i < 120 && session.GetPlugState(id) != PlugState.Loose; i++)
                yield return null;
            Send(2, Phase.Ended, pore);
            yield return null;
            Assert.That(session.GetPlugState(id), Is.EqualTo(PlugState.Loose), $"Pore {id}");
        }

        [UnityTest]
        public IEnumerator FastTissueStrokeCollectsTwoLoosePlugsAndLeavesWing(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            int sounds = 0, haptics = 0;
            session.SoundRequested += () => sounds++;
            session.HapticRequested += () => haptics++;
            yield return TapToolButton(1);
            for (int id = 1; id <= 3; id++) yield return Extract(session, id);
            yield return TapButton(3, "Tissue Tool");

            // Both plugs are between events, well outside the two endpoint footprints.
            var bridge = ScreenPoint("Bridge Plug");
            var tip = ScreenPoint("Tip Plug");
            var wing = ScreenPoint("Wing Plug");
            var margin = (tip - bridge) * 0.45f;
            var start = bridge - margin;
            var end = tip + margin;
            int steps = 0;
            session.Stepped += _ => steps++;
            Send(4, Phase.Began, start);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.Loose));
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            Send(4, Phase.Moved, end);
            yield return null;
            Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.OnTissue), "Bridge");
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue), "Tip");
            Assert.That(GameObject.Find("Bridge Plug"), Is.Null);
            Assert.That(GameObject.Find("Tip Plug"), Is.Null);
            Send(4, Phase.Moved, start);
            Send(4, Phase.Ended, start);
            yield return null;
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.Loose));
            Assert.That(GameObject.Find("Wing Plug"), Is.Not.Null);
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);

            // A fresh, stationary contact can still pick up the neighbour.
            Send(5, Phase.Began, wing);
            yield return null;
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.OnTissue));
            Assert.That(GameObject.Find("Wing Plug"), Is.Null);
            Send(5, Phase.Ended, wing);
            yield return null;
            Assert.That((session.Score, sounds, haptics, steps), Is.EqualTo((3, 3, 3, 0)));
        }

        [UnityTest]
        public IEnumerator TissueDoesNotBridgeReleaseCancellationOrMiss()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var session = scene.Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");

            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            var right = plug + (plug - left);
            Send(4, Phase.Began, left);
            Send(4, Phase.Ended, left);
            Send(5, Phase.Began, right);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Separate touches");

            Send(5, Phase.Canceled, left);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(6, Phase.Began, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Cancellation");
            Send(6, Phase.Moved, Vector2.zero);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(6, Phase.Moved, right);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Lost surface contact");
            scene.enabled = false;
            scene.enabled = true;
            Send(6, Phase.Moved, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Disabled view");

            // The same two points connected without interruption must collect the plug.
            Send(6, Phase.Moved, right);
            Send(6, Phase.Ended, right);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TissueFollowsTurnsAndMissesWithinOneFrame()
        {
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");
            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            var right = plug + (plug - left);
            Send(4, Phase.Began, left);
            yield return null;

            // Each pair of moves arrives before Update. Joining just the frame endpoints would hit Tip.
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            int moves = 0;
            router.ToolContact += (_, phase, _) => { if (phase == Phase.Moved) moves++; };
            Send(4, Phase.Moved, plug + Vector2.up * (right.x - left.x));
            Send(4, Phase.Moved, right);
            yield return null;
            Assert.That(moves, Is.EqualTo(2), "Both touch samples must reach ToolContact");
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Bent stroke");
            Send(4, Phase.Moved, Vector2.zero);
            Send(4, Phase.Moved, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Miss between samples");
            Send(4, Phase.Moved, right);
            Send(4, Phase.Ended, right);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
        }

        [UnityTest]
        public IEnumerator InputTestRestoresEventMergingOnDisable()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            scene.enabled = false;
            var settings = InputSystem.settings;
            bool previous = settings.disableRedundantEventsMerging;
            try
            {
                foreach (bool disabled in new[] { false, true })
                {
                    settings.disableRedundantEventsMerging = disabled;
                    scene.enabled = true;
                    Assert.That(settings.disableRedundantEventsMerging, Is.True);
                    scene.enabled = false;
                    Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(disabled));
                }
            }
            finally
            {
                scene.enabled = false;
                settings.disableRedundantEventsMerging = previous;
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator TissueUsesFinalPositionEvenWithoutAMoveEvent()
        {
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");
            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            Send(4, Phase.Began, left);
            Send(4, Phase.Ended, plug + (plug - left));
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Assert.That(session.Score, Is.EqualTo(1));
        }
    }
}
