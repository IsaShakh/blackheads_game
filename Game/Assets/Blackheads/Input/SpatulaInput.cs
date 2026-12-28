using System;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class SpatulaInput : MonoBehaviour
    {
        private GestureInput input;
        private CharacterSession character;
        private SpatulaStroke stroke;
        private AudioSource slide;
        private AudioClip scrape;
        private bool moved;

        public event Action<SpatulaSample> Sampled;
        public SpatulaSample Current => stroke.Current;

        public static SpatulaInput Attach(GestureInput input, CharacterSession character, MeshCollider surface,
            Camera view, TextAsset eligibility)
        {
            if (!input || character == null || character.Loop == null || !surface || !view || !eligibility)
                throw new ArgumentException("Spatula requires a populated face, rest mesh, gates and camera.");
            if (input.Router.SpatulaContact != null)
                throw new InvalidOperationException("Spatula already attached.");
            var stroke = new SpatulaStroke(character, surface, view, eligibility);
            var obj = new GameObject("Spatula Input");
            obj.SetActive(false);
            obj.transform.SetParent(input.transform, false);
            var blade = obj.AddComponent<SpatulaInput>();
            blade.input = input;
            blade.character = character;
            blade.stroke = stroke;
            blade.slide = obj.GetComponent<AudioSource>();
            PrepareSlide(blade.slide);
            blade.scrape = blade.slide.clip;
            input.Router.SpatulaContact = blade.Contact;
            input.AddToolChoice(ToolKind.Spatula, "Лопатка");
            obj.SetActive(true);
            return blade;
        }

        private void Contact(int finger, Phase phase, Vector2 screen)
        {
            if (!isActiveAndEnabled) return;
            if (phase == Phase.Began) stroke.Begin(screen, input.Router.ContactTime);
            if (phase is Phase.Moved or Phase.Ended) stroke.Move(screen, input.Router.ContactTime);
            if (phase is Phase.Ended or Phase.Canceled) stroke.Release();
        }

        private void Respond(SpatulaSample sample)
        {
            moved = sample.Touching && sample.Speed > 0;
            if (!moved || !character.Loop.SoundEnabled) Silence();
            else PlaySlide(slide, sample.Force);
            Sampled?.Invoke(sample);
        }

        private void LateUpdate()
        {
            if (!moved) stroke.Hold();
            if (!character.Loop.SoundEnabled) Silence();
            moved = false;
        }

        private void Silence()
        {
            if (!slide || slide.volume == 0) return;
            slide.volume = 0;
            slide.Stop();
        }

        private void OnEnable()
        {
            if (stroke != null) stroke.Sampled += Respond;
            if (character != null) character.Loop.AudioStopped += Silence;
        }

        private void OnDisable()
        {
            if (stroke == null) return;
            character.Loop.AudioStopped -= Silence;
            if (input && input.Router.SelectedTool == ToolKind.Spatula) input.Router.Cancel();
            stroke.Release();
            stroke.Sampled -= Respond;
            Silence();
        }

        private void OnDestroy()
        {
            if (scrape) Destroy(scrape);
            if (!input) return;
            if (input.Router.SelectedTool == ToolKind.Spatula) input.Router.SelectTool(ToolKind.Loop);
            input.Router.SpatulaContact = null;
            input.RemoveToolChoice(ToolKind.Spatula);
        }

        internal static void PrepareSlide(AudioSource source)
        {
            source.playOnAwake = false;
            source.loop = true;
            source.volume = 0;
            source.clip = CreateSlide();
        }

        internal static void PlaySlide(AudioSource source, float force)
        {
            source.volume = .32f * force;
            source.pitch = .7f + .65f * force;
            if (!source.isPlaying) source.Play();
        }

        private static AudioClip CreateSlide()
        {
            const int rate = 22050;
            var samples = new float[rate];
            var random = new System.Random(42);
            float low = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                float white = (float)random.NextDouble() * 2 - 1;
                low += (white - low) * .24f;
                samples[i] = (white - low) * Mathf.Min(1, Mathf.Min(i, samples.Length - 1 - i) / 32f);
            }
            var clip = AudioClip.Create("Spatula slide", rate, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
