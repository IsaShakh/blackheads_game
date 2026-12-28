using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class LoopFeedback : MonoBehaviour
    {
        private AudioSource source;
        private AudioSource continuous;
        private AudioClip pop, access, rustle, motor;
        private LoopSession session;
        private System.Action<Feedback> play;
        private System.Action stop;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            pop = CreatePop();
            access = CreateNoise("Needle click", .016f, .09f, .85f);
            rustle = CreateNoise("Jaw rustle", .055f, .12f, .18f);
#if UNITY_IOS && !UNITY_EDITOR
            BlackheadsPrepareHaptics();
#endif
        }

        public void Bind(LoopSession loop)
        {
            if (session == loop) return;
            Unsubscribe();
            session = loop;
            if (isActiveAndEnabled) Subscribe();
        }

        private void OnEnable() => Subscribe();
        private void OnDisable() => Unsubscribe();

        private void Subscribe()
        {
            if (session == null) return;
            // Unsubscribing during dispatch cannot change a delegate list already in flight.
            var bound = session;
            play = cue => { if (bound == session && cue.Key.Run == bound.Current.Run) Play(cue); };
            stop = () => { if (bound == session) Silence(); };
            session.FeedbackRequested += play;
            session.AudioStopped += stop;
        }

        private void Unsubscribe()
        {
            if (session == null) return;
            session.FeedbackRequested -= play;
            session.AudioStopped -= stop;
            play = null;
            stop = null;
            Silence();
            if (source) source.Stop();
        }

        private void OnDestroy()
        {
            Destroy(pop);
            Destroy(access);
            Destroy(rustle);
            if (continuous) Destroy(continuous);
            if (motor) Destroy(motor);
        }

        private void Silence()
        {
            if (continuous)
            {
                continuous.volume = 0;
                continuous.Stop();
            }
            if (source && !session.SoundEnabled) source.Stop();
        }

        private void Play(Feedback cue)
        {
            if (!isActiveAndEnabled) return;
            if (cue.Sound && session.SoundEnabled)
            {
                if (cue.Cue == CueKind.Motor)
                {
                    if (!continuous)
                    {
                        continuous = gameObject.AddComponent<AudioSource>();
                        continuous.playOnAwake = false;
                        continuous.loop = true;
                        continuous.clip = motor = VacuumInput.CreateAir();
                    }
                    continuous.volume = .28f;
                    if (!continuous.isPlaying) continuous.Play();
                }
                else source.PlayOneShot(cue.Cue == CueKind.Access ? access :
                    cue.Cue == CueKind.Friction ? rustle : pop);
            }
            if (cue.Haptic && session.HapticsEnabled) Pulse();
        }

        private static AudioClip CreateNoise(string name, float seconds, float gain, float filter)
        {
            const int rate = 22050;
            var random = new System.Random(8);
            var samples = new float[(int)(rate * seconds)];
            float value = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                value = Mathf.Lerp(value, (float)random.NextDouble() * 2 - 1, filter);
                samples[i] = gain * value * Mathf.Exp(-6f * i / samples.Length);
            }
            var clip = AudioClip.Create(name, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreatePop()
        {
            // A short descending tone with a soft attack and a quiet tail.
            const int rate = 48000;
            var samples = new float[rate / 20];
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                float envelope = Mathf.Min(1, t * 1000) * Mathf.Exp(-150 * t);
                samples[i] = 0.35f * envelope * Mathf.Sin(2 * Mathf.PI * t * (820 - 6500 * t));
            }
            var clip = AudioClip.Create("Loop Pop", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void BlackheadsPrepareHaptics();

        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void BlackheadsPlayHaptic();
#endif

        private static void Pulse()
        {
#if UNITY_IOS && !UNITY_EDITOR
            BlackheadsPlayHaptic();
#elif UNITY_ANDROID && !UNITY_EDITOR
            UnityEngine.Android.AndroidApplication.InvokeOnUIThread(() =>
            {
                var activity = UnityEngine.Android.AndroidApplication.currentActivity;
                if (activity == null) return;
                using var window = activity.Call<AndroidJavaObject>("getWindow");
                using var view = window.Call<AndroidJavaObject>("getDecorView");
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                using var effects = new AndroidJavaClass("android.view.HapticFeedbackConstants");
                string effect = version.GetStatic<int>("SDK_INT") >= 30 ? "CONFIRM" : "CLOCK_TICK";
                view.Call<bool>("performHapticFeedback", effects.GetStatic<int>(effect));
            });
#endif
        }
    }
}
