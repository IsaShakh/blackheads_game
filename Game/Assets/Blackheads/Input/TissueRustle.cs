using UnityEngine;

namespace Blackheads.Gestures
{
    // A dedicated voice keeps the loop's one-shot pop independent of the tissue envelope.
    [RequireComponent(typeof(AudioSource))]
    public sealed class TissueRustle : MonoBehaviour
    {
        private const float FullSpeed = 0.12f; // metres per second
        private const float MaxVolume = 0.42f;
        private const float ResponseSeconds = 0.04f;
        private AudioSource source;
        private AudioClip rustle;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            source.loop = true;
            source.volume = 0;
            rustle = CreateClip();
            source.clip = rustle;
        }

        // Called once per frame, including stationary frames and the tail after release.
        public void Tick(float distanceMeters, float seconds, bool soundEnabled)
        {
            if (!isActiveAndEnabled) return;
            if (!soundEnabled || seconds <= 0)
            {
                Stop();
                return;
            }

            float target = MaxVolume * Mathf.Clamp01(distanceMeters / seconds / FullSpeed);
            if (target == 0 && source.volume == 0) return;
            float gain = Mathf.Lerp(source.volume, target, 1 - Mathf.Exp(-seconds / ResponseSeconds));
            if (target == 0 && gain < 0.001f)
            {
                Stop();
                return;
            }
            source.volume = gain;
            if (!source.isPlaying) source.Play();
        }

        public void Stop()
        {
            if (!source || source.volume == 0) return;
            source.volume = 0;
            source.Stop();
        }

        private void OnDisable() => Stop();
        private void OnDestroy() => Destroy(rustle);

        private static AudioClip CreateClip()
        {
            const int rate = 22050;
            var samples = new float[rate * 2];
            var noise = new System.Random(204);
            float fine = 0, soft = 0, body = 0, grain = 0, level = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                // Vary the brightness in short, soft bursts over a quieter bed of friction.
                if (i % 128 == 0) level = (float)noise.NextDouble();
                grain += (level - grain) * 0.025f;
                float white = 2 * (float)noise.NextDouble() - 1;
                fine += (white - fine) * 0.52f;
                soft += (fine - soft) * 0.16f;
                body += (soft - body) * 0.045f;
                float edge = Mathf.Min(1f, Mathf.Min(i, samples.Length - 1 - i) / 32f);
                samples[i] = edge * ((soft - body) * 0.6f + (fine - soft) * (0.12f + 0.5f * grain));
            }
            var clip = AudioClip.Create("Tissue Rustle", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
