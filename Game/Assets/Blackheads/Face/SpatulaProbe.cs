#if UNITY_STANDALONE_WIN && (UNITY_EDITOR || DEVELOPMENT_BUILD)
using System.Collections;
using System.IO;
using Blackheads.Gestures;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face
{
    // Opt-in check of player shaders, UI and instanced draws after TissueView
    // has submitted the normal frame. Hidden windows skip automatic rendering.
    [DefaultExecutionOrder(200)]
    internal sealed class SpatulaProbe : MonoBehaviour
    {
#if UNITY_EDITOR
        public static void Build()
        {
            if (!Application.isBatchMode) throw new System.InvalidOperationException();
            var report = UnityEditor.BuildPipeline.BuildPlayer(new[] {"Assets/Blackheads/Scenes/Nose.unity"},
                "Builds/A42/Face.exe",UnityEditor.BuildTarget.StandaloneWindows64,UnityEditor.BuildOptions.Development);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidDataException("A42 player build failed");
            Debug.Log($"A42 player built, {report.summary.totalSize} bytes");
        }
#else
        Camera capture;

        void LateUpdate()
        {
            if (capture) capture.Render();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-bladeProbe") < 0) return;
            Application.runInBackground = true;
            Application.logMessageReceived += (_, _, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error) Application.Quit(2);
            };
            FindFirstObjectByType<LoopView>().gameObject.AddComponent<SpatulaProbe>();
        }

        IEnumerator Start()
        {
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            for (int i=0; i<10; i++) yield return null;
            Time.captureDeltaTime = 1f/30;
            var loop = GetComponent<LoopView>();
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            var router = FindFirstObjectByType<GestureInput>().Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Spatula);
            var button = GameObject.Find("Spatula Tool");
            if (!button) throw new InvalidDataException("A42 missing button");
            // A hidden player has no readable swap chain.
            var buffer = RenderTexture.GetTemporary(Screen.width,Screen.height,24,
                RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            capture = loop.Camera;
            capture.enabled = false;
            capture.targetTexture = buffer;
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = loop.Camera;
            canvas.planeDistance = loop.Camera.nearClipPlane+.001f;
            Canvas.ForceUpdateCanvases();
            var pixels = new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            var end = new WaitForEndOfFrame();
            double time = 0;
            foreach (int side in new[] {1,-1})
            {
                loop.Navigate(new Vector3(side*.019f,.008f,0),.016f,true);
                for (int i=-1; i<=51; ++i)
                {
                    if (i>=0 && i<=31)
                    {
                        float x = side*(13+.4f*Mathf.Min(i,30));
                        var ray = new Ray(new Vector3(x,8,-65)*.001f,Vector3.forward);
                        if (!loop.Rest.Raycast(ray,out var hit,.2f)) throw new InvalidDataException("A42 route");
                        var phase = i==0 ? Phase.Began : i==31 ? Phase.Ended : Phase.Moved;
                        router.Handle(-1,phase,loop.Camera.WorldToScreenPoint(hit.point),time+=.005);
                    }
                    yield return end;
                    if (i is -1 or 15 or 30)
                    {
                        if (i>=0 && !loop.Blade.Visible) throw new InvalidDataException("A42 invisible blade");
                        var previous = RenderTexture.active;
                        RenderTexture.active = buffer;
                        pixels.ReadPixels(new Rect(0,0,pixels.width,pixels.height),0,0,false);
                        RenderTexture.active = previous;
                        var data = pixels.GetRawTextureData();
                        int lit = 0;
                        for (int j=0; j<data.Length; j+=300)
                            if (data[j+1]>30 && data[j+1]<250) lit++;
                        if (lit<data.Length/600) throw new InvalidDataException("A42 blank frame");
                        File.WriteAllBytes($"blade-{side}-{i}.rgb",data);
                        Debug.Log($"A42 {pixels.width}x{pixels.height} side={side} step={i} onBlade={loop.Blade.Count} score={loop.Session.Score}");
                    }
                    yield return null;
                }
            }
            loop.Camera.targetTexture = null;
            capture = null;
            RenderTexture.ReleaseTemporary(buffer);
            Application.Quit(loop.Session.Score == 4 && loop.Blade.Count == 4 ? 0 : 1);
        }
#endif
    }
}
#endif
