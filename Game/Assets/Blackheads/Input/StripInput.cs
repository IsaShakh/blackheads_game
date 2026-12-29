using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // One gesture places the strip. Only a fresh touch on the dry tab can peel it.
    public sealed partial class StripInput : IToolHandler
    {
        const double DrySeconds = .8;
        readonly Dictionary<int,Target> sites = new();
        StripSheet preview;
        Vector2 first, previous;
        float depth;
        double clock, finished = double.PositiveInfinity;
        double discardAt = double.PositiveInfinity;
        bool placing, publish, release;
        List<(double At, Drive Load, Mount Seat)> measured;
        public StripSheet Sheet => character.Sheet;
        public string LastRejection { get; private set; }

        internal StripInput(GestureInput input, CharacterSession character,MeshCollider rest,Camera camera,
            SupportQuery support,ToolDriver driver)
        {
            this.input = input;
            this.character = character;
            this.rest = rest;
            this.camera = camera;
            this.support = support;
            this.driver = driver;
            head = rest.transform;
            clock = character.Loop.Timeline.ActiveSeconds;
            for (int i=0;i<character.Layout.Count;i++)
            {
                var site = character.Layout[i];
                sites.Add(site.Id,site);
            }
            if (Sheet!=null)
            {
                publish = true;
                if (input.Router.SelectedTool!=ToolKind.Strip) Dismiss(clock,true);
            }
        }

        internal void Dismiss(double at,bool immediate)
        {
            if (immediate)
            {
                publish |= Sheet!=null || placing;
                character.Sheet = preview = null;
                placing = false;
                discardAt = double.PositiveInfinity;
            }
            else discardAt = Math.Min(discardAt,at);
        }
        internal void ZoneChanged() => publish |= Sheet!=null;

        void Tick(double at)
        {
            if (Sheet!=null && Sheet.Zone==character.ActiveZoneId && Sheet.Ready<1)
            {
                Sheet.Ready = Math.Min(1,Sheet.Ready+Math.Max(0,at-clock)/DrySeconds);
                if (Sheet.Ready>1-1e-9) Sheet.Ready = 1;
                publish = true;
            }
            clock = at;
        }

        // The tab belongs to material, not to the pixel at which it was grabbed.
        static Vector3 Tab(StripSheet sheet)
        {
            float free = (float)(sheet.Position(0)+sheet.Position(1));
            return sheet.Site.Position+sheet.Along*(free-.007f)+
                sheet.Site.Normal*(.0001f+.0002f*(float)sheet.Ready);
        }

        bool OnTab(Vector2 px, StripSheet sheet)
        {
            var tab = Tab(sheet);
            depth = Pixel(tab).z;
            var delta = Local(px,depth)-tab;
            return Visible(tab) && Mathf.Abs(Vector3.Dot(delta,sheet.Along))<=.00135f &&
                Mathf.Abs(Vector3.Dot(delta,sheet.Across))<=.00235f;
        }

        void Stop()
        {
            if (Sheet==null) return;
            Sheet.Held = false;
            Sheet.Front.Relax();
        }

        public void Process(in ToolSpan span,ToolFrame output)
        {
            Tick(span.To);
            publish = true;
            var phase = span.Current[0].Phase;
            var px = span.WorkingPx[0];
            bool ending = phase==Phase.Ended || span.Cancel;
            if (phase==Phase.Began)
            {
                if (discardAt<=span.To) Dismiss(span.To,true);
                LastRejection = null;
                first = previous = px;
                placing = Sheet==null;
                if (!placing)
                {
                    if (Sheet.Ready==1 && !Sheet.Back && Check(Sheet) && OnTab(px,Sheet))
                        Sheet.Held = true;
                    else output.Reason = LastRejection = "tab";
                    return;
                }
            }
            if (placing)
            {
                preview = span.Cancel || !camera || !head || !rest ? null : Place(first,px-first);
                if (preview==null) output.Reason = LastRejection = "sheet";
                if (ending)
                {
                    if (!span.Cancel && preview!=null)
                    {
                        Capture(preview);
                        character.Sheet = preview;
                        character.StripSequence = preview.Id;
                    }
                    placing = false;
                    preview = null;
                }
                return;
            }
            if (Sheet==null) return;
            if (Sheet.Held && !Sheet.Back && span.To>span.From)
            {
                if ((!span.Cancel || span.VisiblePrefix) && Check(Sheet) && Visible(Tab(Sheet)))
                {
                    var delta = Local(px,depth)-Local(previous,depth);
                    double along = Vector3.Dot(delta,Sheet.Along);
                    double across = Vector3.Dot(delta,Sheet.Across);
                    finished = Sheet.Front.Advance(span,output,Sheet,along,across);
                    measured = output.StripLoads;
                    previous = px;
                }
                else
                {
                    measured = new();
                    Stop();
                    output.Reason = LastRejection = "support";
                }
            }
            if (ending)
            {
                Stop();
                release = true;
            }
        }

        internal void Submit(double from,double at)
        {
            if (measured!=null)
                character.Loop.Timeline.MeasureStrip(from,at,measured,release);
            measured = null;
        }

        internal void Committed(double at,bool cancel,List<ToolPose> poses)
        {
            Tick(at);
            if (discardAt<=at || ToolDriver.SameStamp(discardAt,at)) Dismiss(at,true);
            if (Sheet!=null)
            {
                if (finished<=at && !(cancel && ToolDriver.SameStamp(at,finished)))
                {
                    Sheet.Back = true;
                    Stop();
                }
                if (Sheet.Back && release && !cancel) character.Sheet = null;
                if (cancel) Stop();
            }
            release = false;
            finished = double.PositiveInfinity;
            if (!publish) return;
            publish = false;
            var sheet = preview ?? Sheet;
            var run = character.Loop.Current.Run;
            if (sheet==null || sheet.Zone!=character.ActiveZoneId)
            {
                poses.Insert(0,new ToolPose(run,at,ToolCode.Strip,null,default,default,default,null,null,0,0,false));
                return;
            }
            var points = new Vector3[sheet.Grid.Length+1];
            points[0] = Tab(sheet);
            sheet.Grid.CopyTo(points,1);
            var factors = new[]{(float)sheet.Ready,sheet.Back ? 1f : 0f,
                (float)sheet.Position(0),(float)sheet.Position(1),
                (float)sheet.Tension(0),(float)sheet.Tension(1)};
            poses.Add(new ToolPose(run,at,ToolCode.Strip,null,sheet.Site.Position,sheet.Site.Normal,
                sheet.Along,points,factors,0,sheet.Id,true));
        }
    }
}
