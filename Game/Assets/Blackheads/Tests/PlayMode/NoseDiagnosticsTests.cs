#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Blackheads.Face;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class NoseDiagnosticsTests
    {
        [UnityTest]
        public IEnumerator DenseDetachAndPickupReachDiagnosticsAndFeedbackOnce()
        {
            var previousDelta = Time.captureDeltaTime;
            var journalLines = new List<string>();
            void Capture(string message, string trace, LogType type)
            {
                if (message.StartsWith("[LoopSession]")) journalLines.Add(message);
            }
            try
            {
                Time.captureDeltaTime = 1f / 60;
                var table = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Blackheads/Input/NoseLayout.json");
                Assert.That(table, Is.Not.Null);
                LoopView.EditorLayoutForNextLoad = table.text;
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                    new LoadSceneParameters(LoadSceneMode.Single));
                yield return null;

                var loop = Object.FindFirstObjectByType<LoopView>();
                var serializedView = new SerializedObject(loop);
                Assert.That(serializedView.FindProperty("denseBindings").objectReferenceValue, Is.SameAs(table));
                Assert.That(serializedView.FindProperty("mode").enumValueIndex,
                    Is.EqualTo((int)LoopView.LayoutMode.GameOnLaunch));
                var input = Object.FindFirstObjectByType<GestureInput>();
                var diagnostics = Object.FindFirstObjectByType<LoopDiagnostics>();
                var session = loop.Session;
                Assert.That(session.InitialCount, Is.EqualTo(430));
                Assert.That(session.LayoutSeed, Is.EqualTo(20261220));

                int sounds = 0, vibrations = 0;
                session.SoundRequested += () => sounds++;
                session.HapticRequested += () => vibrations++;
                var router = input.Router;
                router.SetMode(GestureMode.Tool);

                const int id = 381;
                Vector2 At(Vector3 local) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(local));
                var pore = At(loop.Pore(id).Target.Position);
                Application.logMessageReceived += Capture;
                router.Handle(-1, Phase.Began, pore, 0);
                for (int frame = 0; frame < 120 && session.Score == 0; frame++) yield return null;
                router.Handle(-1, Phase.Ended, pore, 2);
                Assert.That((session.Score, sounds, vibrations), Is.EqualTo((1, 1, 1)));

                for (int frame = 0; frame < 60 && !session.TryGetLoosePosition(id, out _); frame++)
                    yield return null;
                Assert.That(session.TryGetLoosePosition(id, out var support), Is.True);
                var landing = At(new Vector3(support.X, support.Y, support.Z));
                router.SelectTool(ToolKind.Tissue);
                for (int pass = 0; pass < 2; pass++)
                {
                    router.Handle(-1, Phase.Began, landing, 3 + pass);
                    router.Handle(-1, Phase.Ended, landing, 3.1 + pass);
                    yield return null;
                }

                diagnostics.Toggle();
                Assert.That((session.Score, session.CollectedCount, session.Journal.Count, sounds, vibrations),
                    Is.EqualTo((1, 1, 3, 1, 1)));
                Assert.That(journalLines, Has.Count.EqualTo(2));
                Assert.That(journalLines[0], Does.Match(
                    @"^\[LoopSession\] t=\d+ms event=Detached id=381 initial=430 score=1 remaining=429 loose=1 collected=0$"));
                Assert.That(journalLines[1], Does.Match(
                    @"^\[LoopSession\] t=\d+ms event=Collected id=381 initial=430 score=1 remaining=429 loose=0 collected=1$"));
                Assert.That(Readout("Remaining"), Is.EqualTo("Осталось 429"));
                Assert.That(Readout("Loose"), Is.EqualTo("Свободно 0"));
                Assert.That(Readout("Pickup"), Is.EqualTo("Подбор ID 381"));
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                LoopView.EditorLayoutForNextLoad = null;
                Time.captureDeltaTime = previousDelta;
            }
        }

        private static string Readout(string name) =>
            GameObject.Find("Diagnostic " + name).GetComponent<Text>().text;
    }
}
#endif
