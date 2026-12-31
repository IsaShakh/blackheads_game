#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;

namespace Blackheads.Tests
{
    // Adapter to the existing internal replay entry points in Blackheads.Input.
    // Keep the friend assemblies unchanged. Never use wall time for a review gesture.
    internal sealed class ReviewTrace : IDisposable
    {
        const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly PropertyInfo Capture = typeof(GestureInput).GetProperty("Capture",Internal);
        static readonly MethodInfo Record = typeof(ToolDriver).GetMethod("Record",Internal);
        static readonly MethodInfo Select = typeof(GestureRouter).GetMethod("SelectTool",Internal);
        static readonly MethodInfo Mode = typeof(GestureRouter).GetMethod("SetMode",Internal);
        readonly ToolDriver driver;
        readonly GestureInput input;
        readonly EpisodeLog log;
        readonly string file;
        readonly long run;
        readonly int fps;
        static readonly PropertyInfo Playback = typeof(EpisodeLog).GetProperty("PlaybackFrame",Internal);
        static readonly PropertyInfo Clock = typeof(ToolDriver).GetProperty("UseReplayClock",Internal);
        readonly bool previousClock;
        public double PoseAt { get; private set; }
        public int PoseCount { get; private set; }

        public ReviewTrace(ToolDriver driver,string root,string name,int fps)
        {
            this.driver = driver;
            this.fps = fps;
            input = driver.GetComponent<GestureInput>();
            Assert.IsNull(Capture.GetValue(input));
            run = driver.Current.Run;
            previousClock = (bool)Clock.GetValue(driver);
            if (root != null)
            {
                var p = driver.Prepared;
                file = Path.Combine(root,"journals",name+".jsonl");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                Assert.IsFalse(File.Exists(file));
                log = new EpisodeLog(p.Session.Loop,"V1-"+name,"Face02",
                    Environment.GetEnvironmentVariable("A723_SHA"),4096,p.Session,JsonUtility.ToJson(p.Settings),
                    replayFps:fps,sourceRun:run,placements:p.Sites);
                Capture.SetValue(input,log);
            }
            Clock.SetValue(driver,true);
            driver.Posed += Observe;
        }

        void Observe(ToolPose pose)
        {
            Assert.AreEqual(run,pose.Run);
            PoseCount++;
            PoseAt = pose.At;
        }

        public void Frame(double at)
        {
            if (log==null) return;
            Playback.SetValue(log,(int)Math.Ceiling(at*fps-1e-8));
            log.Flush();
        }

        public void Zone(LoopView loop,double at,string zone)
        {
            // The public menu entry records wall time (including PNG encoding).
            // Capture the same zone command through K8 at the actual replay boundary.
            var changed=driver.Character.ActiveZoneId!=zone;
            Frame(at);
            if (log!=null) Capture.SetValue(input,null);
            try { Assert.IsTrue(loop.SelectZone(zone)); }
            finally { if (log!=null) Capture.SetValue(input,log); }
            if (changed) Record.Invoke(driver,new object[]{"zone",at,default(TouchSample),zone});
        }

        public void Choose(double at,ToolCode tool)
        {
            Frame(at);
            Mode.Invoke(input.Router,new object[]{GestureMode.Tool,at});
            Select.Invoke(input.Router,new object[]{(ToolKind)((int)tool-1),at});
            Record.Invoke(driver,new object[]{"view",at,default(TouchSample),null});
        }

        public void Hide(double at) => Mode.Invoke(input.Router,new object[]{GestureMode.Camera,at});

        public void Send(TouchSample t,double at)
        {
            Frame(at);
            var sample = new TouchSample(t.Id,t.Phase,t.Px,at,t.Ui,t.Passive,t.Arrival);
            Record.Invoke(driver,new object[]{"touch",at,sample,null});
            input.Router.Handle(t.Id,t.Phase,t.Px,at,t.Ui);
        }

        public void Dispose()
        {
            driver.Posed -= Observe;
            Clock.SetValue(driver,previousClock);
            if (log==null) return;
            if (ReferenceEquals(Capture.GetValue(input),log)) Capture.SetValue(input,null);
            log.Dispose();
            Assert.IsFalse(log.Incomplete);
            File.Copy(log.FilePath,file,false);
            File.Delete(log.FilePath); // Only the GUID file created above.
        }
    }

    [Serializable] internal sealed class ReviewFrame
    {
        public int sample, movie, id, part, kind, site, poseIndex, score, remaining, collected, landings;
        public string stage, tool, zone, side;
        public long run, lastSequence;
        public double at, snapshotAt, poseAt;
        public bool validPose;
        public Vector3 focus, normal, toolCenter;
        public float[] factors;
        public Matrix4x4 view, head, projection;
        public long[] events;
        public Fact[] keys;

        [Serializable] internal sealed class Fact
        {
            public long Sequence;
            public double At;
            public int id, part, Score, CollectedCount, RemainingCount, CarrierId;
            public string Event, Before, After, tool;

            public Fact(Transition t)
            {
                Sequence=t.Sequence;
                At=t.At;
                id=t.Key.Id;
                part=t.Key.Part;
                Event=t.Event.ToString();
                Before=t.Before.ToString();
                After=t.After.ToString();
                tool=t.Tool.ToString();
                Score=t.Score;
                CollectedCount=t.CollectedCount;
                RemainingCount=t.RemainingCount;
                CarrierId=t.State.CarrierId;
            }
        }
        public Piece[] pieces;
        public EpisodeReview.Shot[] shots;

        [Serializable] internal sealed class Piece
        {
            public int id, part, kind, carrier;
            public string phase, owner, origin, attachment, representation;
            public bool accessB, linked, visible;
            public double path, preload, volume, neck;
            public Vector3 local;
            public Quaternion rotation;

            public Piece(SkinParts.Body body,Snapshot current)
            {
                var p = body.State;
                id=p.Key.Id;
                part=p.Key.Part;
                kind=p.Kind;
                phase=p.Phase.ToString();
                owner=p.Owner.ToString();
                origin=p.Origin;
                accessB=p.AccessB;
                linked=p.Linked;
                path=p.Path;
                preload=p.Preload;
                volume=p.Volume;
                neck=p.Neck;
                carrier=p.CarrierId;
                visible=body.Renderer.enabled && body.Renderer.gameObject.activeInHierarchy;
                local=body.Renderer.transform.localPosition;
                rotation=body.Renderer.transform.localRotation;
                representation=visible ? "mesh" : "hidden";
                if (!visible && p.Linked && p.Kind is 2 or 3)
                {
                    representation="dome";
                    local=body.Site.Position;
                    rotation=body.Site.Rotation;
                }
                foreach (var m in current.Mounts)
                    if (m.Key.Equals(p.Key))
                        attachment=FormattableString.Invariant($"mount {m.CarrierId} slot {m.Slot} xyz {m.LocalM} rotation {m.Rotation} tri {m.Triangle} weights {m.Weights}");
                foreach (var l in current.Landings)
                    if (l.Key.Equals(p.Key))
                        attachment=FormattableString.Invariant($"landing {l.At:R} point {l.PointM} normal {l.Normal} tri {l.Triangle} weights {l.Weights}");
            }
        }
    }

    [Serializable] internal sealed class ReviewSeries
    {
        public string layout, caseId, sha, unity, platform, gpu, casesHash, episodesHash, shapesHash, sheetHash;
        public int fps, seed;
        public long run;
        public List<Step> inputs = new();
        public List<ReviewFrame> frames = new();

        [Serializable] internal sealed class Step
        {
            public int id, part;
            public string tool, side, zone;
            public double start, end;
            public Matrix4x4 view, projection, head;
            public Rect rect, safeArea;
            public float dpi, gain;
            public Vector2 offset;
            public Touch[] touches;
        }

        [Serializable] internal sealed class Touch
        {
            public int id;
            public double at;
            public Vector2 px;
            public string phase;
        }

        public void Add(RouteStep step,Route route,string zone,double start)
        {
            var v = step.Frame;
            inputs.Add(new Step { start=start,end=start+step.Seconds+.35,tool=step.Tool.ToString(),
                id=route.Id,part=step.Part,zone=zone,side=route.Side,view=v.View,projection=v.Projection,
                head=v.HeadToWorld,rect=v.Rect,safeArea=v.SafeArea,dpi=v.Dpi,gain=v.Gain,offset=v.OffsetPx,
                touches=step.Samples.Select(t=>new Touch { id=t.Id,at=start+t.At,px=t.Px,phase=t.Phase.ToString() }).ToArray() });
        }
    }
}
#endif
