using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // The face owns the session, camera and collider. Attach once after LoopView.Awake.
    public sealed class TissueInput : MonoBehaviour
    {
        // ToolsV2 follows TissueView.Radius in Nose. Keep the smaller diagnostic Attach default.
        public const float NoseRadiusM = .0035f;
        public const float DiagnosticRadiusM = .002f;
        private GestureInput input;
        private LoopSession session;
        private TissueStroke stroke;
        private TissueRustle rustle;
        private InputSettings changedSettings;
        private float travel;

        public TissuePose? Pose => stroke.Pose;
        public event Action<IReadOnlyList<TissuePickup>> Collected;

        public static TissueInput Attach(GestureInput input, LoopSession session, Transform head,
            MeshCollider surface, Camera view, float radiusMeters = DiagnosticRadiusM)
        {
            if (!input || session == null || !head || !surface || !view)
                throw new ArgumentException("Tissue requires input, session, head, skin collider and camera.");
            if (!float.IsFinite(radiusMeters) || radiusMeters <= 0)
                throw new ArgumentOutOfRangeException(nameof(radiusMeters));
            if (input.Router.TissueContact != null)
                throw new InvalidOperationException("Tissue already attached.");

            var obj = new GameObject("Tissue Input");
            obj.SetActive(false);
            obj.transform.SetParent(input.transform, false);
            var tissue = obj.AddComponent<TissueInput>();
            tissue.input = input;
            tissue.session = session;
            tissue.stroke = new TissueStroke(session, head, surface, view, radiusMeters);
            tissue.rustle = obj.AddComponent<TissueRustle>();
            input.Router.TissueContact = tissue.Contact;
            input.AddToolChoice(ToolKind.Loop, "Петля");
            input.AddToolChoice(ToolKind.Tissue, "Салфетка");
            obj.SetActive(true);
            return tissue;
        }

        // Send the point of support on the skin, in head-local metres, after landing.
        public bool TryTrackPlug(int poreId, Vector3 point) =>
            session.TryTrackPlug(poreId, new(point.x, point.y, point.z));

        private void OnEnable()
        {
            session.AudioStopped += Silence;
            var settings = InputSystem.settings;
            if (settings.disableRedundantEventsMerging) return;
            changedSettings = settings;
            settings.disableRedundantEventsMerging = true;
        }

        private void OnDisable()
        {
            session.AudioStopped -= Silence;
            Stop();
            if (changedSettings) changedSettings.disableRedundantEventsMerging = false;
            changedSettings = null;
        }

        private void OnDestroy()
        {
            if (!input) return;
            input.Router.SelectTool(ToolKind.Loop);
            input.Router.TissueContact = null;
            input.RemoveToolChoices();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) Stop();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) Stop();
        }

        private void Stop()
        {
            stroke.Release();
            Silence();
        }

        private void Silence()
        {
            travel = 0;
            if (rustle) rustle.Stop();
        }

        private void Contact(int finger, Phase phase, Vector2 screen)
        {
            if (!isActiveAndEnabled) return;
            if (phase == Phase.Canceled)
            {
                Stop();
                return;
            }
            if (phase == Phase.Ended && !Pose.HasValue) return;
            var hits = stroke.Move(screen, out float distance);
            if (Pose.HasValue) travel += distance;
            else travel = 0;
            if (phase == Phase.Ended) stroke.Release();
            if (hits.Count > 0) Collected?.Invoke(hits);
        }

        private void LateUpdate()
        {
            rustle.Tick(travel, Time.deltaTime, session.SoundEnabled);
            travel = 0;
        }
    }
}
