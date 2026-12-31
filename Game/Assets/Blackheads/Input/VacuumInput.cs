using System;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    public readonly struct VacuumSample
    {
        public readonly Vector3 Center, Normal;
        public readonly float Seal, Suction, Progress;
        public readonly float Applied, Neck;
        public readonly int SupportMask;
        public readonly int TargetId, CollectedId;

        internal VacuumSample(Vector3 center, Vector3 normal, float seal, float suction, int id, LoopResult step)
            : this(center,normal,seal,suction,id,step.Pressure,step.Progress,step.DetachedThisStep,0,0) { }

        internal VacuumSample(Vector3 center, Vector3 normal, float seal, float suction, int id, float applied,
            float progress, bool collected, int supportMask, float neck)
        {
            Center = center;
            Normal = normal;
            Seal = seal;
            Suction = suction;
            Applied = applied;
            SupportMask = supportMask;
            Neck = neck;
            TargetId = id;
            Progress = progress;
            CollectedId = collected ? id : 0;
        }
    }

    [RequireComponent(typeof(AudioSource))]
    public sealed partial class VacuumInput : MonoBehaviour, IToolHandler
    {
        public const float Radius = .003f;
        private const float Gap = .00065f;
        private const int Supports = 24;
        private GestureInput input;
        private CharacterSession character;
        private FaceContact face;
        private AudioSource motor;
        private AudioClip air;
        private bool held;
        private Vector2 screen;

        public VacuumSample Current { get; private set; }
        public event Action<VacuumSample> Sampled;

        public static VacuumInput Attach(GestureInput input, CharacterSession character, MeshCollider surface,
            Camera view, TextAsset eligibility)
        {
            if (!input || character?.Loop == null || !surface || !view || !eligibility)
                throw new ArgumentException("Vacuum requires a populated face, rest mesh, gates and camera.");
            if (input.Router.VacuumContact != null)
                throw new InvalidOperationException("Vacuum already attached.");
            var contact = new FaceContact(character, surface, view, eligibility);
            var nozzle = Create(input,character);
            nozzle.face = contact;
            input.Router.VacuumContact = nozzle.Contact;
            input.AddToolChoice(ToolKind.Vacuum, "Вакуум");
            nozzle.gameObject.SetActive(true);
            return nozzle;
        }

        static VacuumInput Create(GestureInput input, CharacterSession character)
        {
            var obj = new GameObject("Vacuum Input");
            obj.SetActive(false);
            obj.transform.SetParent(input.transform, false);
            var nozzle = obj.AddComponent<VacuumInput>();
            nozzle.input = input;
            nozzle.character = character;
            nozzle.motor = obj.GetComponent<AudioSource>();
            nozzle.motor.playOnAwake = false;
            nozzle.motor.loop = true;
            nozzle.motor.volume = 0;
            if (!input.ReplayOverlay) nozzle.motor.clip = nozzle.air = CreateAir();
            return nozzle;
        }

        private void Contact(int finger, Phase phase, Vector2 position)
        {
            if (!isActiveAndEnabled) return;
            if (phase is Phase.Ended or Phase.Canceled)
            {
                Release();
                return;
            }
            if (phase == Phase.Began) held = true;
            if (!held) return;
            screen = position;
            Apply(0);
        }

        // A stationary finger may generate no input events. Integrate once per frame.
        private void LateUpdate()
        {
            if (held) Apply(Mathf.Min(Time.unscaledDeltaTime, .05f));
        }

        private float SealAt(Vector3 center, Vector3 normal)
        {
            var axisHint = Mathf.Abs(normal.y) > .9f ? Vector3.right : Vector3.up;
            var x = Vector3.Cross(normal, axisHint).normalized;
            var y = Vector3.Cross(normal, x);
            int seated = 0;
            for (int i = 0; i < Supports; i++)
            {
                float angle = 2 * Mathf.PI * i / Supports;
                var edge = center + Radius * (x * Mathf.Cos(angle) + y * Mathf.Sin(angle));
                if (face.Hit(face.Project(edge), out var point, out var axis) &&
                    Vector3.Dot(axis, normal) >= FaceContact.MinCosine && (point - edge).sqrMagnitude <= Gap * Gap)
                    seated++;
            }
            return (float)seated / Supports;
        }

        private int FindTarget(Vector3 center, Vector3 normal, out float weight)
        {
            weight = 0;
            int id = 0;
            for (int i = 0; i < character.Layout.Count; i++)
            {
                var pore = character.Layout[i];
                var offset = pore.Position - center;
                float depth = Vector3.Dot(offset, normal);
                float radial = (offset - normal * depth).sqrMagnitude / (Radius * Radius);
                if (radial >= 1 || 1 - radial <= weight || Mathf.Abs(depth) > Gap ||
                    Vector3.Dot(normal, pore.Normal) < FaceContact.MinCosine ||
                    character.Loop.GetPlugState(pore.Id) is not (PlugState.InPore or PlugState.PartiallyExtracted))
                    continue;
                if (!face.Hit(face.Project(pore.Position), out var visible, out _) ||
                    (visible - pore.Position).sqrMagnitude > .00005f * .00005f) continue;
                weight = 1 - radial;
                id = pore.Id;
            }
            return id;
        }

        private void Apply(float seconds)
        {
            if (!face.Hit(screen, out var center, out var normal))
            {
                BreakSeal();
                return;
            }
            float seal = SealAt(center, normal);
            float suction = Mathf.InverseLerp(2f / 3, 1, seal);
            float weight = 0;
            int id = suction > 0 ? FindTarget(center, normal, out weight) : 0;
            var step = character.Loop.StepVacuum(id, suction * weight, seconds);
            // Completion can synchronously cancel the gesture and silence the motor.
            if (held) Publish(new VacuumSample(center, normal, seal, suction, id, step));
        }

        private void Release()
        {
            held = false;
            BreakSeal();
        }

        private void BreakSeal()
        {
            character.Loop.StepVacuum(0, 0, 0);
            Publish(default);
        }

        private void Publish(VacuumSample sample)
        {
            Current = sample;
            float level = character.Loop.SoundEnabled ? sample.Suction : 0;
            motor.volume = .28f * level;
            motor.pitch = .75f + .5f * level;
            if (level == 0)
            {
                if (motor.isPlaying) motor.Stop();
            }
            else if (!motor.isPlaying) motor.Play();
            Sampled?.Invoke(sample);
        }

        private void OnEnable()
        {
            character.Loop.AudioStopped += Silence;
            if (routed) input.Router.SelectionChanged += CheckSelection;
        }

        private void Silence()
        {
            motor.volume = 0;
            motor.Stop();
        }

        private void OnDisable()
        {
            character.Loop.AudioStopped -= Silence;
            if (routed)
            {
                if (input) input.Router.SelectionChanged -= CheckSelection;
                Silence();
                return;
            }
            if (!held) return;
            if (input && input.Router.SelectedTool == ToolKind.Vacuum) input.Router.Cancel();
            if (held) Release();
        }

        private void OnDestroy()
        {
            if (air) Destroy(air);
            if (!input || routed) return;
            if (input.Router.SelectedTool == ToolKind.Vacuum) input.Router.SelectTool(ToolKind.Loop);
            input.Router.VacuumContact = null;
            input.RemoveToolChoice(ToolKind.Vacuum);
        }

        internal static AudioClip CreateAir()
        {
            const int rate = 22050;
            var data = new float[rate];
            var random = new System.Random(51);
            float flow = 0;
            for (int i = 0; i < rate; i++)
            {
                flow += .16f * ((float)random.NextDouble() * 2 - 1 - flow);
                data[i] = flow * Mathf.Min(1, Mathf.Min(i, rate - 1 - i) / 32f);
            }
            var clip = AudioClip.Create("Vacuum air", rate, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
