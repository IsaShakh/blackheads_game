using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Calibration sphere only. Reference 2 stands in for Tip until the face is available.
    internal sealed class TestLoop
    {
        private const float Radius = 0.006f;
        private const float RampSeconds = 0.4f;
        private const float SlideSpeed = 0.08f;
        private readonly LoopState state = new(2);
        private readonly Transform surface;
        private readonly Transform tip;
        private readonly Transform plug;
        private readonly LineRenderer rim;
        private readonly Vector3 initialScale;
        private bool touching;
        private Vector3 point;
        private float alignment;
        private float heldSeconds;
        private float pathMeters;

        public LoopSession Session { get; }
        private LoopResult LastStep => Session.LastStep;
        public float Alignment => alignment;

        public TestLoop(Transform surface, Transform marker)
        {
            Session = new LoopSession(state);
            this.surface = surface;
            tip = surface.Find("Reference 2");
            initialScale = tip.localScale;
            plug = Object.Instantiate(tip, surface);
            plug.name = "Tip Plug";
            plug.gameObject.SetActive(false);

            // Keep the orange contact visible without obscuring the center of the ring.
            marker.localScale = Vector3.one * 0.0015f;
            rim = new GameObject("Loop Rim").AddComponent<LineRenderer>();
            rim.transform.SetParent(marker, false);
            rim.sharedMaterial = marker.GetComponent<Renderer>().sharedMaterial;
            rim.useWorldSpace = false;
            rim.loop = true;
            rim.generateLightingData = true;
            rim.positionCount = 48;
            float radius = Radius / marker.lossyScale.x;
            for (int i = 0; i < rim.positionCount; i++)
            {
                float angle = 2 * Mathf.PI * i / rim.positionCount;
                rim.SetPosition(i, radius * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0));
            }
        }

        public void Touch(Vector3 position)
        {
            if (touching) pathMeters += Vector3.Distance(position, point);
            touching = true;
            point = position;
            float distance = Vector3.Distance(point, tip.position);
            alignment = 1 - Mathf.SmoothStep(0, 1, distance / Radius);
            // A finger can leave and return between two Update calls.
            if (alignment == 0) Session.Step(0, LastStep.Pressure, 0, false);
            rim.transform.rotation = Quaternion.FromToRotation(Vector3.forward, point - surface.position);
        }

        public void Release()
        {
            touching = false;
            alignment = 0;
            heldSeconds = 0;
            pathMeters = 0;
            Session.Step(LastStep.PoreId, 0, 0, true);
        }

        public void Tick(float seconds)
        {
            if (!touching) return;
            if (seconds <= 0)
            {
                // Update still runs while paused. Consume the one-frame pulse.
                Session.Step(LastStep.PoreId, LastStep.Pressure, 0, false);
                return;
            }

            heldSeconds += seconds;
            float speed = pathMeters / seconds;
            pathMeters = 0;
            float pressure = Mathf.Clamp01(heldSeconds / RampSeconds) / (1 + speed / SlideSpeed);
            // Only the aligned fraction of the contact contributes to extraction.
            // Skin pressure remains visible even on a miss.
            int id = alignment > 0 ? state.PoreId : 0;
            Session.Step(id, pressure, seconds, false, alignment);
            rim.widthMultiplier = Mathf.Lerp(0.00035f, 0.0012f, pressure);
            ShowProgress();
        }

        private void ShowProgress()
        {
            if (state.Progress <= 0 || (state.IsCleared && !LastStep.DetachedThisStep)) return;
            Vector3 normal = (tip.position - surface.position).normalized;
            Vector3 tangent = Vector3.Cross(normal, surface.up).normalized;
            plug.gameObject.SetActive(true);
            plug.rotation = Quaternion.FromToRotation(Vector3.up, normal);
            plug.localScale = initialScale * 0.75f;
            float rise = state.Progress * 0.004f;
            plug.position = tip.position + normal * rise + tangent * (rise * state.Progress);
            if (!LastStep.DetachedThisStep) return;

            tip.localScale = initialScale * 0.45f;
            plug.position = tip.position + normal * 0.001f + tangent * 0.008f;
        }
    }
}
