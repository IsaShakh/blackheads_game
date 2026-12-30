using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

namespace Blackheads.Session
{
    public enum PlugState { InPore, PartiallyExtracted, Loose, OnTissue, OnSpatula, InReservoir, InJaws, OnStrip }

    public sealed class LoopSession
    {
        // LoopState integrates the legacy 01 gesture only. Ownership and totals live in the ledger.
        private readonly Dictionary<int, LoopState> pores = new();
        private readonly Dictionary<int, Shape> shapes = new();
        private readonly SessionTarget[] targets;
        private readonly bool toolsProfile;
        private readonly List<SessionEvent> journal = new();
        private FeedbackWindow feedback = new();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<(double At, Action Invoke)> pending = new();
        private readonly Dictionary<PartKey, LandingData> pendingLandings = new();
        // A measured stroke can cross L between two samples. These are candidates only,
        // never ownership evidence. K3 still requires Landed at the actual pickup stamp.
        public IEnumerable<LandingData> ScheduledLandings => pendingLandings.Values;
        private bool notifying, draining, restarted;
        private Action afterPublication;
        private LoopState active;
        private PartLedger ledger;
        internal PartLedger Ledger => ledger ??= new PartLedger(targets);
        public Shape ShapeFor(int id) => pores.TryGetValue(id, out var pore) ? pore.Shape :
            shapes.TryGetValue(id, out var shape) ? shape : default;

        internal void SetMotion(in PartState pose, double at)
        {
            Ledger.SetMotion(pose, at);
            if (pores.TryGetValue(pose.Key.Id, out var pore)) pore.Restore(pose);
        }
        private ContactTimeline timeline;
        private double Now => Math.Max(Ledger.At, ContactTimeline.Normalize(clock.Elapsed.TotalSeconds));

        public LoopSession(LoopState pore, params LoopState[] additionalPores)
            : this(pore, additionalPores, null) { }

        public LoopSession(LoopState pore, LoopState[] additionalPores, int? layoutSeed)
        {
            active = pore ?? throw new ArgumentNullException(nameof(pore));
            if (additionalPores == null) throw new ArgumentNullException(nameof(additionalPores));
            pores.Add(pore.PoreId, pore);
            foreach (var other in additionalPores)
            {
                if (other == null) throw new ArgumentNullException(nameof(additionalPores));
                pores.Add(other.PoreId, other);
            }
            targets = new SessionTarget[pores.Count];
            int i = 0;
            foreach (int id in pores.Keys) targets[i++] = new SessionTarget(id, 1, string.Empty);
            LayoutSeed = layoutSeed;
            Journal = journal.AsReadOnly();
            journal.Add(new SessionEvent(SessionEventKind.Started, 0, InitialCount));
        }

        private LoopSession(SessionTarget[] definitions, LoopSession source, bool tools = false, int? seed = null)
        {
            toolsProfile = source?.toolsProfile ?? tools;
            targets = definitions;
            ledger = new PartLedger(targets);
            foreach (var target in targets)
            {
                if (target.Kind != 1)
                {
                    if (target.Shape.Kind != 0) shapes.Add(target.Id, target.Shape);
                    continue;
                }
                var state = source != null ? new LoopState(source.pores[target.Id]) :
                    target.Shape.Kind == 1 ? new LoopState(target.Id, target.Shape) : new LoopState(target.Id);
                pores.Add(target.Id, state);
                active ??= state;
            }
            LayoutSeed = source?.LayoutSeed ?? seed;
            Journal = journal.AsReadOnly();
            journal.Add(new SessionEvent(source == null ? SessionEventKind.Started : SessionEventKind.Restarted,
                0, InitialCount));
        }

        public static LoopSession CreateParts(params SessionTarget[] targets) => Create(targets, false, null);

        // Only the time-stamped input path may act on a validated profile, even before its first sample.
        public static LoopSession CreateTools(SessionTarget[] targets, int? seed) => Create(targets, true, seed);

        private static LoopSession Create(SessionTarget[] targets, bool tools, int? seed)
        {
            if (targets == null) throw new ArgumentNullException(nameof(targets));
            var ordered = (SessionTarget[])targets.Clone();
            Array.Sort(ordered, (a, b) => a.Id.CompareTo(b.Id));
            return new LoopSession(ordered, null, tools, seed);
        }

        // CharacterSession supplies the zones immediately after the diagnostic layout is loaded.
        public void BindOrigins(IReadOnlyDictionary<int, string> origins)
        {
            if (ledger != null) throw new InvalidOperationException("The run already has a layout.");
            for (int i = 0; i < targets.Length; i++)
            {
                int id = targets[i].Id;
                targets[i] = new SessionTarget(id, 1, origins[id]);
            }
            ledger = new PartLedger(targets);
        }

        public LoopResult LastStep { get; private set; }
        public int Score => Ledger.Score;
        public int InitialCount => targets.Length;
        public int? LayoutSeed { get; }
        public int RemainingCount => InitialCount - Score;
        public int LooseCount => Ledger.LooseCount;
        public int CollectedCount => Ledger.CollectedCount;
        public int LastDetachedId { get; private set; }
        public int LastCollectedId { get; private set; }
        public long ElapsedMilliseconds => clock.ElapsedMilliseconds;
        public IReadOnlyList<SessionEvent> Journal { get; }
        public IReadOnlyList<Transition> Transitions => Ledger.Transitions;
        public Snapshot Current => Ledger.Current;
        public bool TryRead(PartKey key, out PartState state) => Ledger.TryRead(key, out state);
        public bool CanSeat(in Mount mount, Owner destination) =>
            Ledger.TryRead(mount.Key,out var part) &&
            PartLedger.ValidTransfer(new PartChange(part,destination,mount),false);
        public ContactTimeline Timeline => timeline ??= new ContactTimeline(this);
        public bool IsComplete => RemainingCount == 0;
        private bool soundEnabled = true;
        public bool SoundEnabled
        {
            get => soundEnabled;
            set
            {
                if (soundEnabled == value) return;
                soundEnabled = value;
                if (!value) StopAudio();
            }
        }
        public bool HapticsEnabled { get; set; } = true;
        public event Action SoundRequested;
        public event Action<Feedback> FeedbackRequested;
        public double WindowSeconds { get => feedback.Seconds; set => feedback.Seconds = value; }
        public event Action AudioStopped;
        public event Action<double> MotorStopped;
        public event Action<Transition, Snapshot, Feedback> TransitionRecorded;
        bool motor;
        internal void Motor(double at, PartKey key)
        {
            if (motor || !SoundEnabled) return;
            motor = true;
            FeedbackRequested?.Invoke(new Feedback(at, key, CueKind.Motor, true, HapticsEnabled));
        }
        internal void StopMotor()
        {
            if (motor) StopAudio();
        }
        internal void StopAudio()
        {
            bool wasRunning = motor;
            motor = false;
            if (wasRunning) MotorStopped?.Invoke(timeline.ActiveSeconds);
            AudioStopped?.Invoke();
        }
        public event Action HapticRequested;
        public event Action<LoopResult> Stepped;
        public event Action<int> Completed;
        public event Action<Snapshot> GroupCommitted;

        // A recorder detached by a listener must still receive the tail of this stamp.
        // Restart discards pending gameplay, but never the cleanup of a completed group.
        public void AfterPublication(Action action)
        {
            if (notifying) afterPublication += action;
            else action();
        }

        public (int InitialCount, int Score, int LooseCount, int CollectedCount) GetZoneCounts(string origin) =>
            Ledger.ZoneCounts(origin);

        // The F8 launch scene holds this empty session in its camera, feedback and
        // presentation. Keep those bindings together, but give it a fresh run and clock.
        public void RestartEmptyTools()
        {
            if (!toolsProfile || targets.Length != 0 || notifying || draining)
                throw new InvalidOperationException("Expected an idle, empty ToolsV2 profile.");
            timeline?.Stop();
            StopAudio();
            DiscardPending();
            timeline = null;
            ledger = new PartLedger(targets);
            feedback = new FeedbackWindow { Seconds = WindowSeconds };
            journal.Clear();
            journal.Add(new SessionEvent(SessionEventKind.Restarted, 0, 0));
            clock.Restart();
        }

        public LoopSession CreateRestarted()
        {
            timeline?.Stop();
            StopAudio();
            DiscardPending();
            if (notifying)
            {
                restarted = true;
            }
            return new LoopSession((SessionTarget[])targets.Clone(), this)
            {
                WindowSeconds = WindowSeconds,
                SoundEnabled = SoundEnabled,
                HapticsEnabled = HapticsEnabled
            };
        }

        public void CommitGroup(double at, IReadOnlyList<PartChange> changes)
        {
            // Direct diagnostic transfers carry no evidence of contact or release.
            if (!toolsProfile) CommitTimelineGroup(at, changes);
        }

        internal void CommitTimelineGroup(double at, IReadOnlyList<PartChange> changes)
        {
            if (changes == null) throw new ArgumentNullException(nameof(changes));
            at = ContactTimeline.Normalize(at);
            if (changes.Count == 0 || !double.IsFinite(at) || at < Ledger.At) return;
            var batch = new PartChange[changes.Count];
            for (int i = 0; i < batch.Length; i++) batch[i] = changes[i];
            Array.Sort(batch, (a, b) =>
            {
                int run = a.Before.Key.Run.CompareTo(b.Before.Key.Run);
                if (run != 0) return run;
                int id = a.Before.Key.Id.CompareTo(b.Before.Key.Id);
                return id != 0 ? id : a.Before.Key.Part.CompareTo(b.Before.Key.Part);
            });
            if (notifying || timeline?.IsFuture(at) == true) Defer(() => ApplyGroup(at, batch), at);
            else ApplyGroup(at, batch);
        }

        private void ApplyGroup(double at, PartChange[] batch)
        {
            int start = Transitions.Count;
            for (int i = 0; i < batch.Length; i++)
            {
                // An identical replay is harmless. Competing claims cannot pick a winner by arrival order.
                var change = batch[i];
                if (Ledger.CurrentIndex(change.Before) < 0) continue;
                bool conflict = false;
                while (i + 1 < batch.Length && batch[i + 1].Before.Key.Equals(change.Before.Key))
                {
                    var other = batch[++i];
                    if (Ledger.CurrentIndex(other.Before) < 0) continue;
                    if (change.ConflictsWith(other)) conflict = true;
                }
                if (conflict || !Ledger.Apply(at, change, false)) continue;
                // Ordinary Ended may open the jaws on the very same stamp as the last link breaks.
                if (change.OpenOnDetach)
                    Ledger.Apply(at, new PartChange(change.After, Owner.InFlight), false);
                if (change.Before.Linked && !change.After.Linked &&
                    pores.TryGetValue(change.Before.Key.Id, out var pore))
                    pore.Detach();
            }
            Ledger.UpdateSeams();
            if (Transitions.Count > start) Publish(start, timed: true);
        }

        public bool TryLand(in LandingData landing)
        {
            if (!double.IsFinite(landing.At) || pendingLandings.ContainsKey(landing.Key)) return false;
            if (notifying || timeline?.IsFuture(landing.At) == true)
            {
                if (restarted || !Ledger.CanLand(landing) || !pendingLandings.TryAdd(landing.Key, landing)) return false;
                var copy = landing;
                Defer(() =>
                {
                    pendingLandings.Remove(copy.Key);
                    TryLand(copy);
                }, copy.At);
                return true;
            }
            int start = Transitions.Count;
            if (!Ledger.Land(landing, false)) return false;
            Publish(start);
            return true;
        }

        // Finish the complete group, including its diagnostic events, before invoking any user code.
        private void Publish(int start, LoopResult? step = null, bool timed = false)
        {
            int completedId = 0;
            int end = Transitions.Count;
            for (int i = start; i < end; i++)
            {
                var t = Transitions[i];
                SessionEventKind kind;
                switch (t.Event)
                {
                    case EventKind.PartReleased: kind = SessionEventKind.PartReleased; break;
                    case EventKind.Detached: kind = SessionEventKind.Detached; LastDetachedId = t.Key.Id; break;
                    case EventKind.Completed: kind = SessionEventKind.Completed; completedId = t.Key.Id; break;
                    case EventKind.Collected: kind = SessionEventKind.Collected; LastCollectedId = t.Key.Id; break;
                    default: continue; // Access, flight and landing are in Transitions only.
                }
                journal.Add(new SessionEvent(kind, ElapsedMilliseconds, InitialCount, t));
            }

            notifying = true;
            try
            {
                if (end != start) GroupCommitted?.Invoke(Current);
                // Diagnostic v1 steps use wall time, so separate gestures there keep their own pop.
                int winner = timed && !restarted ?
                    feedback.Choose(Transitions, start, end, SoundEnabled, HapticsEnabled) : -1;
                for (int i = start; i < end; i++)
                {
                    var item = Transitions[i];
                    var cue = FeedbackWindow.Request(item, timed ? i == winner : item.Event == EventKind.Detached,
                        SoundEnabled && !restarted, HapticsEnabled && !restarted);
                    TransitionRecorded?.Invoke(item, Current, cue);
                    if (restarted || !(cue.Sound || cue.Haptic)) continue;
                    FeedbackRequested?.Invoke(cue);
                    if (cue.Cue != CueKind.Detachment || restarted) continue;
                    if (cue.Sound) SoundRequested?.Invoke();
                    if (!restarted && cue.Haptic && HapticsEnabled) HapticRequested?.Invoke();
                }
                if (!restarted && step.HasValue) Stepped?.Invoke(step.Value);
                if (!restarted && completedId != 0) Completed?.Invoke(completedId);
            }
            catch
            {
                DiscardPending();
                throw;
            }
            finally
            {
                notifying = false;
                restarted = false;
                var finished = afterPublication;
                afterPublication = null;
                finished?.Invoke();
            }

            DrainPending(timeline?.HasHistory == true ? Ledger.At : double.PositiveInfinity);
        }

        internal double? NextPending => pending.Count == 0 ? null : pending[pending.Count - 1].At;

        // Preserve future work across frames. The timeline visits its stamp alongside input and motion.
        internal void DrainPending(double through)
        {
            if (draining || pending.Count == 0) return;
            draining = true;
            try
            {
                while (NextPending <= through)
                {
                    int last = pending.Count - 1;
                    var action = pending[last].Invoke;
                    pending.RemoveAt(last);
                    action();
                }
            }
            catch
            {
                DiscardPending();
                throw;
            }
            finally { draining = false; }
        }

        private void DiscardPending()
        {
            pending.Clear();
            pendingLandings.Clear();
        }

        private void Defer(Action action, double at = double.PositiveInfinity)
        {
            if (restarted) return;
            // Drain earliest first from the end. Keep FIFO for ties and untimed diagnostic calls.
            int i = pending.Count;
            while (i > 0 && pending[i - 1].At <= at) i--;
            pending.Insert(i, (at, action));
        }

        // The int API is intentionally limited to single open comedones.
        public PlugState? GetPlugState(int poreId)
        {
            if (!pores.ContainsKey(poreId)) return null;
            var part = Ledger.Single(poreId);
            return part.Owner switch
            {
                Owner.Target => part.Volume > 0 ? PlugState.PartiallyExtracted : PlugState.InPore,
                Owner.Tissue => PlugState.OnTissue,
                Owner.Tray => PlugState.OnSpatula,
                Owner.Reservoir => PlugState.InReservoir,
                Owner.Jaws => PlugState.InJaws,
                Owner.Strip => PlugState.OnStrip,
                _ => PlugState.Loose
            };
        }

        public bool TryTrackPlug(int poreId, Vector3 position)
        {
            if (toolsProfile || timeline?.HasHistory == true) return false;
            if (!pores.ContainsKey(poreId)) return false;
            var part = Ledger.Single(poreId);
            if (part.Owner != Owner.InFlight && part.Owner != Owner.Landed) return false;
            TissueSweep.CheckPoint(position, nameof(position));
            if (notifying)
            {
                Defer(() => TryTrackPlug(poreId, position));
                return !restarted;
            }
            int start = Transitions.Count;
            var landing = new LandingData(part.Key, Now, -1, default, position, default, default,
                Array.Empty<Vector3>());
            if (!Ledger.Land(landing, true)) return false;
            if (Transitions.Count != start) Publish(start);
            return true;
        }

        public bool TryGetLoosePosition(int poreId, out Vector3 position)
        {
            position = default;
            return pores.ContainsKey(poreId) && Ledger.TryPosition(poreId, out position);
        }

        public IReadOnlyList<int> CollectWithTissue(Vector3 from, Vector3 to, float radius,
            Predicate<int> isVisible = null)
        {
            if (toolsProfile || timeline?.HasHistory == true) return Array.Empty<int>();
            if (notifying)
            {
                Defer(() => CollectWithTissue(from, to, radius, isVisible));
                return Array.Empty<int>();
            }
            var segment = new TissueSweep.Segment(from, to, radius);
            List<int> hits = null;
            foreach (var landing in Ledger.Landings)
            {
                int id = landing.Key.Id;
                if (!pores.ContainsKey(id) || !segment.Touches(landing.PointM)) continue;
                if (isVisible != null && !isVisible(id)) continue;
                (hits ??= new List<int>()).Add(id);
            }
            if (hits == null) return Array.Empty<int>();
            int start = Transitions.Count;
            double at = Now;
            foreach (int id in hits) TransferPlug(id, Owner.Tissue, at);
            Publish(start);
            return hits;
        }

        // v1 has no carrier mesh binding. Triangle -1 marks its point-only diagnostic mounts.
        private void TransferPlug(int id, Owner owner, double at)
        {
            var part = Ledger.Single(id);
            Mount? mount = owner == Owner.InFlight ? null : new Mount(part.Key, 0, Vector3.Zero, Quaternion.Identity);
            Ledger.Apply(at, new PartChange(part, owner, mount, false, owner == Owner.InFlight ? ToolCode.Loop : null), true);
        }

        public bool TryScrape(int poreId)
        {
            if (toolsProfile || timeline?.HasHistory == true) return false;
            if (!pores.TryGetValue(poreId, out var pore) || pore.IsCleared) return false;
            if (notifying)
            {
                Defer(() => TryScrape(poreId));
                return false;
            }
            int start = Transitions.Count;
            pore.Detach();
            TransferPlug(poreId, Owner.Tray, Now);
            Publish(start);
            return true;
        }

        public LoopResult StepVacuum(int poreId, float suction, float seconds) =>
            Advance(poreId, suction, seconds, false, true);

        public LoopResult Step(int poreId, float pressure, float seconds, bool cancelled, float alignment = 1) =>
            Advance(poreId, pressure, seconds * Math.Clamp(alignment, 0, 1), cancelled, false);

        private LoopResult Advance(int poreId, float pressure, float seconds, bool cancelled, bool vacuum)
        {
            // A diagnostic render tick must not apply the same recorded load a second time.
            if (toolsProfile || timeline?.HasHistory == true)
                return pores.TryGetValue(poreId, out var observed)
                    ? new LoopResult(poreId, 0, observed.Progress, false) : default;
            if (notifying)
            {
                Defer(() => Advance(poreId, pressure, seconds, cancelled, vacuum));
                return default;
            }
            if (active != null && active.PoreId != poreId)
            {
                active.ResetResistance();
                var previous = Ledger.Single(active.PoreId);
                Ledger.SetMotion(active.Pose(previous, false), Ledger.At);
                if (pores.TryGetValue(poreId, out var target)) active = target;
            }
            var result = active?.Step(poreId, pressure, seconds, cancelled) ?? default;
            int start = Transitions.Count;
            if (result.DetachedThisStep)
                TransferPlug(poreId, vacuum ? Owner.Reservoir : Owner.InFlight, Now);
            else if (result.PoreId != 0)
                Ledger.SetMotion(active.Pose(Ledger.Single(poreId), false), Ledger.At);
            if (!vacuum) LastStep = result;
            if (!vacuum || result.DetachedThisStep) Publish(start, vacuum ? null : result);
            return result;
        }
    }
}
