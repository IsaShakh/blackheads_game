using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Blackheads.Session;
using UnityEngine;
using Vec = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    // Opt-in diagnostic capture. Subscribe to calculation events, not to the render loop.
    // Unity's JSON serializer omits readonly fields, so project the immutable data explicitly.
    public sealed class EpisodeLog : IDisposable
    {
        readonly LoopSession session;
        readonly string caseId;
        readonly int capacity;
        readonly List<string> pending = new();
        StreamWriter writer;
        long lastSequence;
        int poseIndex;
        readonly int replayFps;
        readonly CharacterSession character;
        internal int PlaybackFrame { get; set; }
        bool closing, disposed;
        public string FilePath { get; }
        public bool Incomplete { get; private set; }

        public EpisodeLog(LoopSession session, string caseId, string profile, string sha, int capacity = 256,
            CharacterSession character = null, string parameters = "", int replayFps = 0, long sourceRun = 0,
            IEnumerable<Placement> placements = null)
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (character != null && character.Loop != session) throw new ArgumentException(nameof(character));
            this.caseId = caseId;
            this.replayFps = replayFps;
            this.character = character;
            this.capacity = capacity;
            FilePath = Path.Combine(Application.persistentDataPath, $"episode-{Guid.NewGuid():N}.jsonl");
            var initial = session.Current;
            lastSequence = initial.Sequence;
            try
            {
                writer = new StreamWriter(FilePath, false, new UTF8Encoding(false));
                writer.WriteLine(JsonUtility.ToJson(new Header {
                    type = "header", caseId = caseId, profile = profile, SHA = sha, build = Application.version,
                    buildGuid = Application.buildGUID, device = SystemInfo.deviceModel,
                    fps = replayFps > 0 ? replayFps : Application.targetFrameRate,
                    sourceRun = sourceRun == 0 ? initial.Run : sourceRun, run = initial.Run,
                    frame = replayFps > 0 ? 0 : Time.frameCount, seed = session.LayoutSeed?.ToString() ?? "",
                    SoundEnabled = session.SoundEnabled, HapticsEnabled = session.HapticsEnabled,
                    zone = character?.ActiveZoneId,
                    backgrounds = placements?.Where(p=>!p.Active).Select(p=>new Background {
                        kind=p.Kind, zone=p.Zone, site=p.Site, triangle=p.Anchor.Triangle,
                        weights=p.Anchor.Weights, radiusM=p.RadiusM }).ToArray(),
                    sites = character == null ? null : Enumerable.Range(0,character.Layout.Count)
                        .Select(i=>new Site(character.Layout[i])).ToArray(),
                    meshVersion = character?.MeshVersion, masksVersion = character?.MasksVersion,
                    controlPointsVersion = character?.ControlPointsVersion, supportHash = character?.Layout.Support?.SupportHash,
                    windowSeconds = session.WindowSeconds, parameters = parameters, snapshot = new State(initial),
                    targets = initial.Parts.Where(p => p.Key.Part == 0).Select(p => new Target(p, session.ShapeFor(p.Key.Id))).ToArray()
                }));
            }
            catch (Exception e) when (FileError(e)) { Fail(); return; }

            session.TransitionRecorded += Record;
            session.Timeline.DriveRecorded += OnDrive;
            session.Timeline.Cancelled += OnCancel;
            session.FeedbackRequested += OnFeedback;
            session.MotorStopped += OnMotorStopped;
        }

        public void Write(in Transition item, in Snapshot snapshot)
        {
            // Give automatic recording with actual channel decisions priority over a manual
            // echo from a GroupCommitted listener. Sequence deduplication handles either order.
            var fact = item;
            var group = snapshot;
            session.AfterPublication(() => Record(fact, group, default));
        }

        void Record(Transition item, Snapshot snapshot, Feedback request)
        {
            if (Incomplete || disposed || item.Sequence <= lastSequence || item.Key.Run != session.Current.Run ||
                snapshot.Run != item.Key.Run || snapshot.Sequence < item.Sequence) return;
            lastSequence = item.Sequence;
            Append(new Fact {
                type = "transition", run = item.Key.Run, id = item.Key.Id, part = item.Key.Part,
                Sequence = item.Sequence, At = item.At, Event = item.Event.ToString(), tool = item.Tool.ToString(),
                Before = item.Before.ToString(), After = item.After.ToString(), CarrierId = item.State.CarrierId,
                Previous = new Pose(item.Previous), State = new Pose(item.State),
                Score = item.Score, CollectedCount = item.CollectedCount, RemainingCount = item.RemainingCount,
                LooseCount = item.LooseCount, snapshot = new State(snapshot),
                Cue = request.Cue.ToString(), Sound = request.Sound, Haptic = request.Haptic,
                SoundEnabled = request.SoundEnabled, HapticsEnabled = request.HapticsEnabled
            });
        }

        void OnDrive(DriveTrace sample)
        {
            var d = sample.Input;
            Append(new Input {
                type = "drive", run = d.Key.Run, id = d.Key.Id, part = d.Key.Part, At = sample.At,
                inputAt = sample.InputAt, tool = d.Tool.ToString(), action = d.Action.ToString(), reason = sample.Reason,
                P = Number(d.P), T = Number(d.T), C = Number(d.C), DistanceM = Number(d.DistanceM),
                RampSeconds = Number(d.RampSeconds), RampElapsed = Number(d.RampElapsed), FallSeconds = Number(d.FallSeconds),
                JawOpeningMeters = Number(d.JawOpeningMeters),
                IntervalSeconds = Number(d.IntervalSeconds), DistanceAfterBM = Number(d.DistanceAfterBM),
                MeasuredRate = Number(d.MeasuredRate),
                Bend = d.Bend.HasValue ? XYZ(d.Bend.Value) : null, hasBend = d.Bend.HasValue, hasMount = sample.Mount.HasValue,
                Valid = d.Valid, FreeCorner = d.FreeCorner, centerCrossed = d.CenterCrossed,
                edgeReachable = d.EdgeReachable, Mount = sample.Mount.HasValue ? new Seat(sample.Mount.Value) : null
            });
            if (d.Tool == ToolCode.Spatula && d.Action == ActionKind.Cross && sample.State.Kind == 1)
                WriteBladeCheck(d.Key, sample.At, sample.State.Path, sample.CanScrapeFromRest,
                    d.CenterCrossed, d.EdgeReachable, sample.Reason);
        }

        // T4 can also report a rejected candidate for which there will be no Drive.
        public void WriteBladeCheck(PartKey key, double at, double u, bool canScrapeFromRest,
            bool centerCrossed, bool edgeReachable, string reason)
        {
            if (key.Run != session.Current.Run) return;
            if (!double.IsFinite(at) || !double.IsFinite(u)) throw new ArgumentOutOfRangeException();
            Append(new Blade {
                type = "blade", run = key.Run, id = key.Id, part = key.Part, At = at, u = u,
                canScrapeFromRest = canScrapeFromRest, centerCrossed = centerCrossed,
                edgeReachable = edgeReachable, reason = reason ?? ""
            });
        }

        void OnCancel(double at) => Append(new Entry { type = "cancel", run = session.Current.Run, At = at });
        void OnMotorStopped(double at) => Append(new Entry { type = "stop", run = session.Current.Run, At = at });

        void OnFeedback(Feedback cue)
        {
            // One-shots are already attached to their transition.
            if (cue.Cue == CueKind.Motor)
                Append(new Channels { type = "motor", run = cue.Key.Run, id = cue.Key.Id, part = cue.Key.Part,
                    At = cue.At, Cue = cue.Cue.ToString(), SoundEnabled = cue.SoundEnabled,
                    HapticsEnabled = cue.HapticsEnabled, Sound = cue.Sound });
        }

        internal void WriteInput(string kind, double at, GestureRouter router, in ViewSample view,
            in TouchSample touch, string detail)
        {
            Append(new Gesture {
                type = kind, run = session.Current.Run, At = at, detail = detail,
                arrival = touch.Arrival == 0 ? Time.realtimeSinceStartupAsDouble : touch.Arrival,
                id = touch.Id, touchId = touch.Id, inputAt = touch.At, reason = kind=="miss" ? detail : null,
                phase = touch.Phase.ToString(), px = touch.Px, ui = touch.Ui, passive = touch.Passive,
                mode = router.Mode.ToString(), tool = router.SelectedTool.ToString(), view = view.View,
                projection = view.Projection, headToWorld = view.HeadToWorld, rect = view.Rect,
                safeArea = view.SafeArea, dpi = view.Dpi, offsetPx = view.OffsetPx, gain = view.Gain
            });
        }

        internal void WritePose(in ToolPose pose)
        {
            if (pose.Run != session.Current.Run) return;
            Append(new Contact {
                type = "pose", run = pose.Run, At = pose.At, tool = pose.Tool.ToString(), poseIndex = ++poseIndex,
                id = pose.Key?.Id ?? 0, part = pose.Key?.Part ?? 0, Valid = pose.Valid,
                Center = pose.Center, Normal = pose.Normal, Tangent = pose.Tangent, Speed = pose.Speed,
                CarrierId = pose.CarrierId, Points = pose.Points, Factors = pose.Factors,
                PickupKeys = pose.PickupKeys?.Select(k=>new Split { id=k.Id, part=k.Part }).ToArray(),
                Blade = pose.Blade is SpatulaSample blade ? new Edge(blade) : null
            });
        }

        [Serializable] sealed class Contact : Keyed
        {
            public string tool;
            public int poseIndex;
            public Vector3 Center, Normal, Tangent;
            public Vector3[] Points;
            public float[] Factors;
            public float Speed;
            public int CarrierId;
            public bool Valid;
            public Split[] PickupKeys;
            public Edge Blade;
        }

        [Serializable] sealed class Edge
        {
            public Vector3 Center, Normal, Direction, Left, Right;
            public float Force, Speed;
            public int[] Ids;
            public bool Touching;
            public Edge(SpatulaSample s)
            {
                Center=s.Center; Normal=s.Normal; Direction=s.Direction; Left=s.Left; Right=s.Right;
                Force=s.Force; Speed=s.Speed; Ids=s.Ids?.ToArray(); Touching=s.Touching;
            }
        }

        [Serializable] sealed class Gesture : Entry
        {
            public string mode, tool, phase, detail, reason;
            public double arrival, inputAt;
            public int id, touchId;
            public bool ui, passive;
            public Vector2 px, offsetPx;
            public Matrix4x4 view, projection, headToWorld;
            public Rect rect, safeArea;
            public float dpi, gain;
        }

        void Append(Entry row)
        {
            if (disposed || Incomplete) return;
            if (pending.Count == capacity)
            {
                Incomplete = true;
                row = new Entry { type = "incomplete", run = row.run, At = row.At };
            }
            row.caseId = caseId;
            // Router changes and gaps can be recorded between display ticks.
            // A delayed publication may be later, never earlier than its stamp.
            row.frame = replayFps > 0
                ? Math.Max(PlaybackFrame,(int)Math.Ceiling(row.At*replayFps-1e-8))
                : Time.frameCount;
            row.zone = character?.ActiveZoneId;
            row.normalizedAt = Math.Round(row.At,9,MidpointRounding.AwayFromZero);
            pending.Add(JsonUtility.ToJson(row));
        }

        public void Flush()
        {
            if (writer == null) return;
            try
            {
                foreach (string line in pending) writer.WriteLine(line);
                pending.Clear();
                writer.Flush();
            }
            catch (Exception e) when (FileError(e)) { Fail(); }
        }

        static bool FileError(Exception e) => e is IOException or UnauthorizedAccessException;

        void Fail()
        {
            Incomplete = true;
            pending.Clear();
            Close();
        }

        void Close()
        {
            try { writer?.Dispose(); }
            catch (Exception e) when (FileError(e)) { Incomplete = true; }
            writer = null;
        }

        public void Dispose()
        {
            if (closing) return;
            closing = true;
            session.AfterPublication(Finish);
        }

        void Finish()
        {
            disposed = true;
            session.TransitionRecorded -= Record;
            session.Timeline.DriveRecorded -= OnDrive;
            session.Timeline.Cancelled -= OnCancel;
            session.FeedbackRequested -= OnFeedback;
            session.MotorStopped -= OnMotorStopped;
            Flush();
            Close();
        }

        // Even a rejected Drive must produce valid JSON. Non-finite components carry no load.
        static double Number(double v) => double.IsFinite(v) ? v : 0;
        static float Number(float v) => float.IsFinite(v) ? v : 0;
        static float[] XYZ(Vec v) => new[] { Number(v.X), Number(v.Y), Number(v.Z) };

        [Serializable] class Entry
        {
            public string type, caseId, zone;
            public long run;
            public int frame;
            public double At, normalizedAt;
        }
        [Serializable] sealed class Site
        {
            public int id, triangle;
            public Vector3 weights, position, normal;
            public Site(NoseLayout.Target target)
            {
                id=target.Id; triangle=target.Triangle; weights=target.Weights;
                position=target.Position; normal=target.Normal;
            }
        }
        [Serializable] sealed class Background
        {
            public string zone;
            public int kind, site, triangle;
            public float radiusM;
            public Vector3 weights;
        }
        [Serializable] sealed class Header : Entry
        {
            public long sourceRun;
            public bool SoundEnabled, HapticsEnabled;
            public Site[] sites;
            public Background[] backgrounds;
            public string SHA, build, buildGuid, profile, seed, device, parameters;
            public string meshVersion, masksVersion, controlPointsVersion, supportHash;
            public int fps;
            public double windowSeconds;
            public State snapshot;
            public Target[] targets;
        }
        [Serializable] class Keyed : Entry { public int id, part; }
        [Serializable] class Channels : Keyed
        {
            public bool SoundEnabled, HapticsEnabled, Sound, Haptic;
            public string Cue;
        }
        [Serializable] sealed class Fact : Channels
        {
            public string Event, Before, After, tool;
            public int CarrierId, Score, CollectedCount, RemainingCount, LooseCount;
            public long Sequence;
            public Pose Previous, State;
            public State snapshot;
        }
        [Serializable] sealed class Input : Keyed
        {
            public string tool, action, reason;
            public double inputAt, P, T, C, DistanceM, RampSeconds, RampElapsed, FallSeconds;
            public double JawOpeningMeters, IntervalSeconds, DistanceAfterBM;
            public double MeasuredRate;
            public bool Valid, centerCrossed, edgeReachable, FreeCorner, hasBend, hasMount;
            public float[] Bend;
            public Seat Mount;
        }
        [Serializable] sealed class Blade : Keyed
        {
            public double u;
            public bool canScrapeFromRest, centerCrossed, edgeReachable;
            public string reason;
        }
        [Serializable] sealed class Target
        {
            public int id, Kind;
            public double DepthMeters, Hardness, MouthDiameterMeters, Delay, FirstSeconds, Threshold;
            public double SecondDelay, SecondSeconds, TailThreshold, Split, BridgeShare, BodyWidthM;
            public double LengthM, HiddenAM, HiddenBM, InitialFree, PortionRadiusM, BaseRatio, SeamSlackM;
            public double[] LengthsM;
            public Group[] Groups;
            public float[] GrainAxesM, ApertureM;
            public bool CanScrapeFromRest, CanRelease;

            public Target(PartState part, Shape s)
            {
                id = part.Key.Id;
                Kind = part.Kind;
                DepthMeters = s.DepthMeters;
                Hardness = s.Hardness;
                MouthDiameterMeters = s.MouthDiameterMeters;
                Delay = s.Delay;
                FirstSeconds = s.FirstSeconds;
                SecondDelay = s.SecondDelay;
                SecondSeconds = s.SecondSeconds;
                Threshold = s.Threshold;
                TailThreshold = s.TailThreshold;
                Split = s.Split;
                BridgeShare = s.BridgeShare;
                BodyWidthM = s.BodyWidthM;
                GrainAxesM = XYZ(s.GrainAxesM);
                ApertureM = new[] { s.ApertureM.X, s.ApertureM.Y };
                LengthM = s.LengthM;
                HiddenAM = s.HiddenAM;
                HiddenBM = s.HiddenBM;
                InitialFree = s.InitialFree;
                PortionRadiusM = s.PortionRadiusM;
                BaseRatio = s.BaseRatio;
                SeamSlackM = s.SeamSlackM;
                LengthsM = s.LengthsM?.ToArray();
                Groups = s.Groups?.Select(g => new Group { Indices = g.Indices.ToArray(),
                    DepthM = g.DepthM, Share = g.Share, Threshold = g.Threshold, Seconds = g.Seconds }).ToArray();
                CanScrapeFromRest = s.CanScrapeFromRest;
                CanRelease = s.CanRelease;
            }
        }
        [Serializable] sealed class Group
        {
            public double DepthM, Share, Threshold, Seconds;
            public int[] Indices;
        }
        [Serializable] sealed class Split { public int id, part; }
        [Serializable] sealed class State
        {
            public long Sequence;
            public double At;
            public int Score, CollectedCount, RemainingCount, LooseCount;
            public Pose[] Parts;
            public Seat[] Mounts;
            public Landing[] Landings;
            public Split[] SplitAfter;

            public State(Snapshot s)
            {
                Sequence = s.Sequence;
                At = s.At;
                Score = s.Score;
                CollectedCount = s.CollectedCount;
                RemainingCount = s.RemainingCount;
                LooseCount = s.LooseCount;
                Parts = s.Parts.Select(p => new Pose(p)).ToArray();
                Mounts = s.Mounts.Select(m => new Seat(m)).ToArray();
                Landings = s.Landings.Select(l => new Landing(l)).ToArray();
                SplitAfter = s.SplitAfter.Select(k => new Split { id = k.Id, part = k.Part }).ToArray();
            }
        }
        [Serializable] sealed class Pose
        {
            public int id, part, Kind, CarrierId;
            public string Origin, Owner, Phase;
            public double Path, Volume, Preload, Neck, RadiusM, EndAM, EndBM;
            public bool Linked, AccessB, LimitPending, ShoulderPassed;
            public float[] Bend;

            public Pose(PartState p)
            {
                id = p.Key.Id;
                part = p.Key.Part;
                Kind = p.Kind;
                Origin = p.Origin;
                Owner = p.Owner.ToString();
                Phase = p.Phase.ToString();
                CarrierId = p.CarrierId;
                Path = p.Path;
                Volume = p.Volume;
                Preload = p.Preload;
                Neck = p.Neck;
                EndAM = p.EndAM;
                EndBM = p.EndBM;
                Bend = XYZ(p.Bend);
                RadiusM = p.RadiusM;
                Linked = p.Linked;
                AccessB = p.AccessB;
                LimitPending = p.LimitPending;
                ShoulderPassed = p.ShoulderPassed;
            }
        }
        [Serializable] sealed class Seat
        {
            public int id, part, CarrierId, Slot, Triangle;
            public float[] LocalM, Rotation, Weights;

            public Seat(Mount m)
            {
                id = m.Key.Id;
                part = m.Key.Part;
                CarrierId = m.CarrierId;
                Slot = m.Slot;
                Triangle = m.Triangle;
                Weights = XYZ(m.Weights);
                LocalM = XYZ(m.LocalM);
                Rotation = new[] {Number(m.Rotation.X), Number(m.Rotation.Y), Number(m.Rotation.Z), Number(m.Rotation.W)};
            }
        }
        [Serializable] sealed class Landing
        {
            public int id, part, Triangle;
            public double At;
            public float[] Weights, PointM, Normal, Tangent, FootprintM;
            public Landing(LandingData l)
            {
                id = l.Key.Id;
                part = l.Key.Part;
                Triangle = l.Triangle;
                At = l.At;
                Weights = XYZ(l.Weights);
                PointM = XYZ(l.PointM);
                Normal = XYZ(l.Normal);
                Tangent = XYZ(l.Tangent);
                FootprintM = l.FootprintM.SelectMany(XYZ).ToArray();
            }
        }
    }
}
