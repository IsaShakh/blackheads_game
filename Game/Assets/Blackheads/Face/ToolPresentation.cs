using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.UI;

namespace Blackheads.Face
{
    public interface IToolView
    {
        void Apply(in ToolPose pose, in Snapshot current);
        void Clear(long run);
    }

    // Only the driver advances a ToolsV2 run. Rebinding reads state without replaying transitions.
    public sealed class ToolPresentation
    {
        readonly IToolView target;
        public Snapshot Current { get; private set; }
        public ToolPose? LastPose { get; private set; }
        public ViewSample View { get; internal set; }

        public ToolPresentation(IToolView target) => this.target = target;

        public void Restore(in Snapshot current)
        {
            if (Current != null && Current.Run != current.Run)
            {
                target.Clear(Current.Run);
                LastPose = null;
            }
            Current = current;
        }

        internal void Apply(in ToolPose pose, in Snapshot current)
        {
            if (pose.Run != current.Run) return;
            Restore(current);
            LastPose = pose;
            target.Apply(pose,current);
        }

        internal void Hide()
        {
            if (Current != null) target.Clear(Current.Run);
            LastPose = null;
        }
    }

    public sealed partial class LoopView : IToolView
    {
        ToolDriver driver;
        ToolPose? pendingPose;
        internal SkinParts Parts => null;
        internal bool TryOpenTools(CharacterProfile source,SkinCatalog catalog,Placement[] sites,
            ScrapeLimits limits,float gap,IPathProbe probe) => false;
        FaceOrbit orbit;
        public ToolPresentation Presentation { get; private set; }
        public string ProfileError { get; private set; }
        Vector2? correction;
        float gain = 1;

        public bool TryOpenTools(CharacterProfile source)
        {
            if (!tools) return false;
            if (!source || !input.TryGetComponent<ToolDriver>(out var nextDriver))
                return Refuse(0,"Нет ToolsProfile или ToolDriver");
            if (!surface.transform.localToWorldMatrix.Equals(transform.localToWorldMatrix))
                return Refuse(0,"Положение головы и коллайдера различается");

            var next = Character;
            var result = source.TryStart(surface,input.Router,System.Array.Empty<Placement>(),default,0,null,ref next);
            if (!result.Valid) return Refuse(result.Id,result.Reason);
            var cameraPath = new FaceOrbit(this,next);
            if (cameraPath.Count == 0) return Refuse(0,"Нет видимых опор");

            // Nothing in the active scene is replaced until both the profile and views are valid.
            var previous = orbit;
            bool resume = previous != null && next.Layout.Support.SupportHash == Layout.Support.SupportHash;
            Disconnect();
            driver = nextDriver;
            toolsProfile = source;
            Character = next;
            Session = next.Loop;
            Layout = next.Layout;
            orbit = cameraPath;
            if (resume) orbit.Resume(previous);
            else orbit.Select(orbit.First,true);
            Presentation ??= new ToolPresentation(this);
            ProfileError = null;
            if (errorLabel) errorLabel.transform.parent.gameObject.SetActive(false);
            if (rim != null)
            {
                BindSession();
                if (isActiveAndEnabled) Connect();
            }
            return true;
        }

        void ConnectTools()
        {
            // Unbind inside Posed completes after the entire batch. TickTools retries
            // with the latest session when the old driver has released the router.
            if (driver.Current != null || !driver.isActiveAndEnabled) return;
            // Finger timestamps from the previous clock could otherwise suppress a release.
            input.Router.Reset();
            driver.Bind(input,Character,surface,view,Layout.Support);
            if (correction.HasValue) driver.SetCorrection(correction.Value,gain);
            driver.Posed += Present;
            Presentation.Restore(driver.Current);
            Presentation.View = driver.View;
            if (driver.LastPose is ToolPose pose) Present(pose);
            ShowZones();
        }

        public void SetCorrection(Vector2 offsetPx, float scale)
        {
            if (!tools || !connected) return;
            driver.SetCorrection(offsetPx,scale);
            correction = offsetPx;
            gain = scale;
            Presentation.View = driver.View;
        }

        void Present(ToolPose pose)
        {
            // GestureInput may drain the last cancellation after the scene camera is gone.
            if (!view || !surface || !connected || pose.Run != Session.Current.Run) return;
            Presentation.View = driver.View;
            Presentation.Apply(pose,driver.Current);
        }

        void DisconnectTools()
        {
            if (zoneLabel) zoneLabel.transform.parent.gameObject.SetActive(false);
            if (driver)
            {
                driver.Posed -= Present;
                driver.Unbind();
            }
            Presentation.Hide();
        }

        public bool SelectZone(string zone)
        {
            if (!tools || orbit == null || !orbit.Select(zone)) return false;
            input.Router.SetMode(GestureMode.Camera);
            ShowZones();
            return true;
        }

        void IToolView.Apply(in ToolPose pose, in Snapshot current) => pendingPose = pose;

        void IToolView.Clear(long run)
        {
            if (Presentation.Current?.Run != run) return;
            pendingPose = null;
            touching = wire.enabled = false;
            Pressure = 0;
            point = axis = default;
            Draw();
        }

        void TickTools(float seconds)
        {
            UpdateProfileControls();
            if (!driver || !driver.isActiveAndEnabled)
            {
                if (Presentation.LastPose.HasValue) Presentation.Hide();
                return;
            }
            if (driver.Current == null)
            {
                Presentation.Hide();
                ConnectTools();
            }
            if (driver.Current?.Run != Session.Current.Run) return;
            if (orbit.Zone != Character.ActiveZoneId) SelectZone(Character.ActiveZoneId);
            if (input.Router.Mode == GestureMode.Camera) orbit.Move(seconds);
            else orbit.Stop();
            Presentation.View = driver.View;
            Presentation.Restore(driver.Current);
            if (pendingPose is not ToolPose pose) return;
            pendingPose = null;
            // Reuse the accepted rim for surface contact. No picking, correction or Session.Step here.
            point = pose.Center;
            axis = pose.Normal;
            touching = wire.enabled = pose.Valid && pose.Tool == ToolCode.Loop && rim.Fit(point,axis);
            Pressure = touching && pose.Factors.Length > 2 ? pose.Factors[2] : 0;
            Draw();
        }

        Text errorLabel, zoneLabel;
        Transform diagnosticPanel;

        void UpdateProfileControls()
        {
            bool expanded = diagnosticPanel && diagnosticPanel.gameObject.activeInHierarchy;
            if (zoneLabel)
            {
                var panel = zoneLabel.transform.parent.gameObject;
                bool visible = connected && !expanded;
                if (panel.activeSelf != visible) panel.SetActive(visible);
            }
            if (errorLabel && ProfileError != null)
            {
                var rect = (RectTransform)errorLabel.transform.parent;
                rect.anchoredPosition = new Vector2(0,expanded ? -242 : -64);
            }
        }

        bool Refuse(int id,string reason)
        {
            ProfileError = $"ID {id} · {reason}";
            if (!errorLabel) errorLabel = Panel("Profile Error",0,-64,358,68);
            errorLabel.transform.parent.gameObject.SetActive(true);
            errorLabel.text = "Профиль не загружен\n"+ProfileError;
            UpdateProfileControls();
            return false;
        }

        void ShowZones()
        {
            if (!zoneLabel)
            {
                zoneLabel = Panel("Face Zones",-58,-10,242,44);
                var diagnostics = input.GetComponentInChildren<LoopDiagnostics>();
                if (diagnostics) diagnosticPanel = diagnostics.transform.Find("Diagnostics Panel");
                Arrow(-1,"<");
                Arrow(1,">");
            }
            UpdateProfileControls();
            zoneLabel.text = orbit.Zone switch
            {
                "nose" => "Нос", "left-cheek" => "Левая щека", "right-cheek" => "Правая щека",
                _ => orbit.Zone
            };

            void Arrow(int step,string glyph)
            {
                var arrow = Instantiate(zoneLabel,zoneLabel.transform.parent);
                arrow.name = step < 0 ? "Previous Zone" : "Next Zone";
                arrow.rectTransform.sizeDelta = new Vector2(48,44);
                arrow.rectTransform.anchoredPosition = new Vector2(97*step,0);
                arrow.text = glyph;
                arrow.fontSize = 23;
                arrow.raycastTarget = true;
                var button = arrow.gameObject.AddComponent<Button>();
                button.targetGraphic = arrow;
                button.onClick.AddListener(() => SelectZone(orbit.Neighbour(step)));
            }
        }

        Text Panel(string title,float x,float y,float w,float h)
        {
            var root = input.GetComponentInChildren<Canvas>().transform.Find("Safe Area");
            var panel = new GameObject(title,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
            panel.transform.SetParent(root,false);
            var rect = panel.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f,1);
            rect.sizeDelta = new Vector2(w,h);
            rect.anchoredPosition = new Vector2(x,y);
            panel.color = new Color32(27,44,61,237);
            panel.raycastTarget = false;
            var label = new GameObject("Label",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(rect,false);
            label.rectTransform.sizeDelta = new Vector2(w-(h==44 ? 96 : 12),h);
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = 16;
            label.resizeTextForBestFit = true;
            label.resizeTextMaxSize = 16;
            label.raycastTarget = false;
            return label;
        }

        void RemoveProfileControls()
        {
            if (zoneLabel) Free(zoneLabel.transform.parent.gameObject);
            if (errorLabel) Free(errorLabel.transform.parent.gameObject);
        }
    }
}
