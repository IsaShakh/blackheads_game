using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    [RequireComponent(typeof(AudioSource))]
    public sealed class LoopFeedback : MonoBehaviour
    {
        private AudioSource source;
        private AudioClip pop;
        private LoopSession session;

        private void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            pop = CreatePop();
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
            session.SoundRequested += PlaySound;
            session.HapticRequested += Pulse;
        }

        private void Unsubscribe()
        {
            if (session == null) return;
            session.SoundRequested -= PlaySound;
            session.HapticRequested -= Pulse;
        }

        private void OnDestroy() => Destroy(pop);

        private void PlaySound() => source.PlayOneShot(pop);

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
