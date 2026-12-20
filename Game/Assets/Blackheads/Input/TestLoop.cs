using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    // Calibration sphere only. The face supplies its own hit testing and presentation.
    internal sealed class TestLoop
    {
        private const float Radius = 0.006f;
        private const float RampSeconds = 0.4f;
        private const float SlideSpeed = 0.08f;
        private readonly Collider skin;
        private readonly Transform surface;
        private readonly Guide[] guides;
        private readonly LineRenderer rim;
        private Guide selected;
        private bool touching;
        private Vector3 point;
        private float alignment;
        private float heldSeconds;
        private float pathMeters;

        public LoopSession Session { get; private set; }
        private LoopResult LastStep => Session.LastStep;
        private int SelectedId => selected?.Id ?? 0;
        public float Alignment => alignment;

        public TestLoop(Collider skin, Transform marker)
        {
            this.skin = skin;
            surface = skin.transform;
            var bridge = new Guide(surface, 1, "Bridge");
            var tip = new Guide(surface, 2, "Tip");
            var wing = new Guide(surface, 3, "Wing");
            guides = new[] { bridge, tip, wing };
            Session = new LoopSession(new LoopState(bridge.Id), new LoopState(tip.Id), new LoopState(wing.Id));

            // Keep the orange contact visible without obscuring the center of the ring.
            marker.localScale = Vector3.one * 0.0015f;
            rim = new GameObject("Loop Rim").AddComponent<LineRenderer>();
            rim.transform.SetParent(marker, false);
            rim.gameObject.SetActive(false);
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

        public void Restart()
        {
            if (touching) Release();
            Session = Session.CreateRestarted();
            foreach (var guide in guides) guide.Reset();
        }

        public void Touch(Vector3 position)
        {
            if (touching) pathMeters += Vector3.Distance(position, point);
            else rim.gameObject.SetActive(true);
            touching = true;
            point = position;
            var previous = selected;
            selected = null;
            float nearest = Radius;
            foreach (var guide in guides)
            {
                float distance = Vector3.Distance(point, guide.Reference.position);
                if (distance >= nearest) continue;
                selected = guide;
                nearest = distance;
            }
            alignment = 1 - Mathf.SmoothStep(0, 1, nearest / Radius);
            // A finger can leave and return between two Update calls. Change contact
            // immediately without advancing extraction a second time.
            if (previous != null && previous != selected)
                Session.Step(SelectedId, LastStep.Pressure, 0, false);
            rim.transform.rotation = Quaternion.FromToRotation(Vector3.forward, point - surface.position);
        }

        public void Release()
        {
            // A tap may begin and end before the next Tick updates LastStep.
            int releasedId = SelectedId;
            if (rim) rim.gameObject.SetActive(false);
            touching = false;
            selected = null;
            alignment = 0;
            heldSeconds = 0;
            pathMeters = 0;
            Session.Step(releasedId, 0, 0, true);
        }

        public void Tick(float seconds)
        {
            if (!touching) return;
            if (seconds <= 0)
            {
                // Update still runs while paused. Consume the one-frame pulse.
                Session.Step(SelectedId, LastStep.Pressure, 0, false);
                return;
            }

            heldSeconds += seconds;
            float speed = pathMeters / seconds;
            pathMeters = 0;
            float pressure = Mathf.Clamp01(heldSeconds / RampSeconds) / (1 + speed / SlideSpeed);
            // Only the aligned fraction of the contact contributes to extraction.
            // Skin pressure remains visible even on a miss.
            var session = Session;
            // Completed may switch tools and release the current contact inside Step.
            var guide = selected;
            var result = session.Step(SelectedId, pressure, seconds, false, alignment);
            if (Session != session) return; // A completion listener may have restarted the scene.
            rim.widthMultiplier = Mathf.Lerp(0.00035f, 0.0012f, pressure);
            guide?.ShowProgress(surface, result);
            // Match the nose: pickup uses the support on the skin, not the raised display mesh.
            if (result.DetachedThisStep)
                session.TryTrackPlug(result.PoreId, LocalMeters(skin.ClosestPoint(guide.PlugPosition)));
        }

        public void Sweep(Vector3 from, Vector3 to, float radius)
        {
            var ids = Session.CollectWithTissue(LocalMeters(from), LocalMeters(to), radius);
            for (int i = 0; i < ids.Count; i++)
            {
                foreach (var guide in guides)
                {
                    if (guide.Id != ids[i]) continue;
                    guide.HidePlug();
                    break;
                }
            }
        }

        private System.Numerics.Vector3 LocalMeters(Vector3 position)
        {
            // The sphere's scale is its diameter. Undo rotation and translation only.
            var local = surface.InverseTransformDirection(position - surface.position);
            return new System.Numerics.Vector3(local.x, local.y, local.z);
        }

        private sealed class Guide
        {
            public readonly int Id;
            public readonly Transform Reference;
            private readonly Transform plug;
            private readonly Vector3 initialScale;
            public Vector3 PlugPosition => plug.position;
            public void HidePlug() => plug.gameObject.SetActive(false);

            public Guide(Transform surface, int id, string name)
            {
                Id = id;
                Reference = surface.Find($"Reference {id}");
                initialScale = Reference.localScale;
                plug = Object.Instantiate(Reference, surface);
                plug.name = name + " Plug";
                plug.localScale = initialScale * 0.75f;
                plug.gameObject.SetActive(false);
            }

            public void Reset()
            {
                Reference.localScale = initialScale;
                HidePlug();
            }

            public void ShowProgress(Transform surface, LoopResult result)
            {
                if (result.Progress <= 0 || (result.Progress == 1 && !result.DetachedThisStep)) return;
                Vector3 normal = (Reference.position - surface.position).normalized;
                Vector3 tangent = Vector3.Cross(normal, surface.up).normalized;
                plug.gameObject.SetActive(true);
                plug.rotation = Quaternion.FromToRotation(Vector3.up, normal);
                float rise = result.Progress * 0.004f;
                plug.position = Reference.position + normal * rise + tangent * (rise * result.Progress);
                if (!result.DetachedThisStep) return;

                Reference.localScale = initialScale * 0.45f;
                plug.position = Reference.position + normal * 0.001f + tangent * 0.008f;
            }
        }
    }
}
