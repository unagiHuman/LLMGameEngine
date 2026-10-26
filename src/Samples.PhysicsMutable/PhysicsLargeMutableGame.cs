using System.Globalization;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

/// <summary>Current-state large game owner with bounded host history and explicit spawn reservations.</summary>
public sealed partial class PhysicsLargeMutableGame : IDevelopmentGameFork, IDevelopmentGameBoundedHistory
{
    public const string ProfileLarge1000 = "physics-large-mutable-1000-v1";
    public const string ProfileLarge4000 = "physics-large-mutable-4000-v1";
    public const string ContractId = "large-mutable-body1024-4000-protected-sentinel-plane-full-lifetimes-reusable-slots-syncburst-split256-current12m-monotonic-history64-v1";
    public const int MaximumSaveBytes = 12 * 1024 * 1024, SplitPerTick = 256, HistoryWindow = 64;
    private readonly PhysicsLargeMutableProfile profile;
    private readonly PhysicsLargeMutableRecipe recipe;
    private readonly ulong seed;
    private MutableRigidSession session;
    private int initialCount;
    private ulong sceneEpoch = 1, sceneStartOrdinal = 1, nextOrdinal;
    private long tick, commands, historySequence, score;
    private uint tickWindow, operationWindow, lastRandom;
    private Dictionary<int, LargeMutableBodyLifetime> live = [];
    private List<PendingBodyOperation> pending = [];
    private List<LargeMutableBodyLifetime> backlog = [];
    private Dictionary<uint, PendingImpulse> inputs = [];
    // Accepted containers are private and their values are immutable. Forks
    // share them until either owner writes; publication carries ownership too.
    private bool liveShared, pendingShared, backlogShared, inputsShared;
    private LargeMutableBodyLifetime? selected;
    private MutableRigidStepChangesResult? last;
    private int sleepingCount;
    private JobScheduler? jobs;
    private bool busy;
    private enum PendingBodyKind : uint { Create = 1, Destroy = 2 }
    private readonly record struct PendingBodyOperation(PendingBodyKind Kind, LargeMutableBodyLifetime Body);
    private readonly record struct PendingImpulse(LargeMutableBodyLifetime Body, PhysicsVector3 Impulse, PhysicsVector3 Offset);

    public PhysicsLargeMutableGame(PhysicsLargeMutableProfile profile,
        PhysicsLargeMutableRecipe recipe = PhysicsLargeMutableRecipe.Burst, int? initialCount = null,
        ulong seed = LargeMutableScene.DefaultSeed)
    {
        _ = LargeMutableScene.BodyCapacity(profile); LargeMutableScene.CheckRecipe(recipe);
        this.profile = profile; this.recipe = recipe; this.seed = seed;
        this.initialCount = initialCount ?? LargeMutableScene.DefaultCount(profile);
        session = LargeMutableScene.CreateSession(profile, recipe, this.initialCount, seed);
        nextOrdinal = checked((ulong)this.initialCount + 2);
        BootstrapLive(); selected = live.Count > 1 ? live[1] : null;
    }

    // This entrance receives accepted private state only. In particular Execute
    // can copy while its public owner is busy, without bypassing public guards.
    private PhysicsLargeMutableGame(PhysicsLargeMutableGame accepted)
    {
        profile = accepted.profile; recipe = accepted.recipe; seed = accepted.seed;
        session = accepted.session.Fork(); initialCount = accepted.initialCount;
        sceneEpoch = accepted.sceneEpoch; sceneStartOrdinal = accepted.sceneStartOrdinal; nextOrdinal = accepted.nextOrdinal;
        tick = accepted.tick; commands = accepted.commands; historySequence = accepted.historySequence; score = accepted.score;
        tickWindow = accepted.tickWindow; operationWindow = accepted.operationWindow; lastRandom = accepted.lastRandom;
        live = accepted.live; pending = accepted.pending; backlog = accepted.backlog; inputs = accepted.inputs;
        liveShared = accepted.liveShared = true; pendingShared = accepted.pendingShared = true;
        backlogShared = accepted.backlogShared = true; inputsShared = accepted.inputsShared = true;
        metadataWitness = accepted.metadataWitness;
        // Step results are replacement-only inside this owner. Public access
        // still returns a defensive copy of every mutable result array.
        selected = accepted.selected; last = accepted.last;
        sleepingCount = accepted.sleepingCount; jobs = accepted.jobs;
        displayToken = accepted.displayToken; displayPredecessor = accepted.displayPredecessor;
        displaySleepingBodies = accepted.displaySleepingBodies;
        CopyCanonicalSaveCache(accepted);
    }

    public string Profile => profile == PhysicsLargeMutableProfile.Large1000 ? ProfileLarge1000 : ProfileLarge4000;
    public string Contract => ContractId + "|" + LargeMutableScene.ContractId + "|" + MutableRigidSession.LargeWorldScaleContractId;
    public PhysicsLargeMutableProfile SelectedProfile => profile;
    public PhysicsLargeMutableRecipe Recipe => recipe;
    public ulong Seed => seed;
    public int TickHz => 64;
    public long Tick => tick;
    public long PhysicsTick => session.Tick;
    public long Score => score;
    public uint LastRandom => lastRandom;
    public long OperationCount => commands;
    public int InitialCount => initialCount;
    public int BodyCapacity => LargeMutableScene.BodyCapacity(profile);
    public int BodyCount => live.Count;
    public int SnapshotByteCapacity => MaximumSaveBytes;
    public ulong SceneEpoch => sceneEpoch;
    public ulong NextBirthOrdinal => nextOrdinal;
    public int PendingCount => session.PendingCount;
    public int ReservedBodyCount => pending.Count(p => p.Kind == PendingBodyKind.Create) + backlog.Count;
    public int BacklogCount => backlog.Count;
    public int PendingImpulseCount => inputs.Count;
    public int SleepingBodyCount => sleepingCount;
    public bool UsesBoundedHistory => true;
    public long HistoryCheckpointSequence => historySequence;
    public int WorkerCount => jobs?.WorkerCount ?? 0;
    public RigidSolverJobStatistics LastSolverJobStatistics => session.LastSolverJobStatistics;
    public MutableRigidSession Session { get { Outside(); return session.Fork(); } }
    public RigidDynamicsWorld Physics { get { Outside(); return session.Physics; } }
    public LargeMutableBodyLifetime[] CurrentBodies { get { Outside(); return live.Values.OrderBy(b => b.Slot).ToArray(); } }
    public PhysicsEntityBinding[] LiveBindings { get { Outside(); return live.Values.OrderBy(b => b.Slot)
        .Select(b => new PhysicsEntityBinding(b.Entity, b.ColliderId)).Append(new(LargeMutableScene.FloorEntity(sceneEpoch, sceneStartOrdinal), LargeMutableScene.FloorColliderId)).ToArray(); } }
    public LargeMutableBodyLifetime? SelectedBody { get { Outside(); return selected; } }
    public LargeMutableBodyLifetime[] PendingDestroyBodies { get { Outside(); return pending.Where(p => p.Kind == PendingBodyKind.Destroy).Select(p => p.Body).ToArray(); } }
    public MutableRigidStepChangesResult? LastStepChanges { get { Outside(); return last is { } value ? CloneResult(value) : null; } }
    /// <summary>Caller-owned execution resource; not part of snapshot authority.</summary>
    public void UseJobs(JobScheduler? scheduler) { Outside(); jobs = scheduler; }
    public IDevelopmentGame Fork() { Outside(); return new PhysicsLargeMutableGame(this); }
    public void SelectNext() => Execute(new("select-next", []), static (value, _) => value);
    public static DevelopmentCommand LifetimeCommand(string action, LargeMutableBodyLifetime body)
        => new(action, [body.Entity.ToString(), Text(body.Handle.Index), Text(body.Handle.Generation), Text(body.ColliderId)]);
    public static DevelopmentCommand ImpulseCommand(LargeMutableBodyLifetime body, PhysicsVector3 impulse, PhysicsVector3 offset = default)
        => new("impulse", [.. LifetimeCommand("impulse", body).Arguments,
            Text(impulse.XRaw), Text(impulse.YRaw), Text(impulse.ZRaw), Text(offset.XRaw), Text(offset.YRaw), Text(offset.ZRaw)]);

    public void Execute(DevelopmentCommand command, Func<long, long, long> logic)
    {
        Outside(); ArgumentNullException.ThrowIfNull(logic); DevelopmentFormat.ValidateCommand(command); busy = true;
        try
        {
            var candidate = new PhysicsLargeMutableGame(this);
            candidate.InvalidateCanonicalSaveCache();
            candidate.Apply(command, logic);
            candidate.commands = checked(candidate.commands + 1);
            candidate.RecordHistory(command.Action == "step", command.Action == "reset");
            _ = candidate.MeasureSnapshotLength();
            session = candidate.session; initialCount = candidate.initialCount;
            sceneEpoch = candidate.sceneEpoch; sceneStartOrdinal = candidate.sceneStartOrdinal; nextOrdinal = candidate.nextOrdinal;
            tick = candidate.tick; commands = candidate.commands; historySequence = candidate.historySequence; score = candidate.score;
            tickWindow = candidate.tickWindow; operationWindow = candidate.operationWindow; lastRandom = candidate.lastRandom;
            live = candidate.live; pending = candidate.pending; backlog = candidate.backlog; inputs = candidate.inputs;
            liveShared = candidate.liveShared; pendingShared = candidate.pendingShared;
            backlogShared = candidate.backlogShared; inputsShared = candidate.inputsShared;
            metadataWitness = candidate.metadataWitness;
            selected = candidate.selected; last = candidate.last; sleepingCount = candidate.sleepingCount;
            displayToken = candidate.displayToken; displayPredecessor = candidate.displayPredecessor;
            displaySleepingBodies = candidate.displaySleepingBodies;
            CopyCanonicalSaveCache(candidate);
        }
        finally { busy = false; }
    }
    private void Apply(DevelopmentCommand command, Func<long, long, long> logic)
    {
        var a = command.Arguments;
        switch (command.Action)
        {
            case "step": Count(a, 0); StepOnce(logic); break;
            case "spawn-batch": Count(a, 1); Spawn(BurstCount(a[0]), split: false); break;
            case "spawn-split": Count(a, 1); Spawn(BurstCount(a[0]), split: true); break;
            case "destroy": Count(a, 4); QueueDestroy([Resolve(a)]); break;
            case "destroy-batch":
                Count(a, 2); int count = BurstCount(a[0]);
                if (Unsigned(a[1]) != sceneEpoch) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
                var targets = live.Values.Where(b => b.Slot != 0).OrderBy(b => b.Slot).Take(count).ToArray();
                if (targets.Length != count) throw new DevelopmentException("LARGE_MUTABLE_GAME_BODY_COUNT");
                QueueDestroy(targets); break;
            case "impulse":
                Count(a, 10); var target = Resolve(a);
                if (target.Slot == 0) throw new DevelopmentException("LARGE_MUTABLE_GAME_PROTECTED");
                if (PendingDelete(target) || inputs.ContainsKey(target.ColliderId)) throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING_CONFLICT");
                var impulse = new PhysicsVector3(Raw(a[4]), Raw(a[5]), Raw(a[6]));
                var offset = new PhysicsVector3(Raw(a[7]), Raw(a[8]), Raw(a[9])); CheckInput(impulse, offset);
                OwnInputs();
                inputs.Add(target.ColliderId, new(target, impulse, offset)); break;
            case "select":
                if (a.Length == 0) selected = null;
                else { Count(a, 4); selected = Resolve(a); } break;
            case "select-next":
                Count(a, 0); var choices = live.Values.Where(b => b.Slot != 0).OrderBy(b => b.Slot).ToArray();
                selected = choices.Length == 0 ? null : choices.FirstOrDefault(b => b.Slot > (selected?.Slot ?? -1));
                if (selected is { Entity.IsValid: false }) selected = choices[0]; break;
            case "rng": Count(a, 0); lastRandom = session.NextRandomUInt32(); break;
            case "reset":
                if (a.Length > 1) throw new DevelopmentException("LARGE_MUTABLE_GAME_ARGUMENTS");
                int resetCount = a.Length == 0 ? initialCount : Integer(a[0]);
                if (resetCount < 1 || resetCount > BodyCapacity) throw new DevelopmentException("LARGE_MUTABLE_GAME_BODY_COUNT");
                ulong epoch = checked(sceneEpoch + 1), start = nextOrdinal;
                var fresh = LargeMutableScene.CreateSession(profile, recipe, resetCount, seed, epoch, start);
                session = fresh; initialCount = resetCount; sceneEpoch = epoch; sceneStartOrdinal = start;
                nextOrdinal = checked(start + (ulong)resetCount + 1);
                pending = []; backlog = []; inputs = [];
                pendingShared = backlogShared = inputsShared = false;
                BootstrapLive(); selected = live.Count > 1 ? live[1] : null;
                last = null; sleepingCount = 0; ResetDisplayOrigin(); break;
            default: throw new DevelopmentException("LARGE_MUTABLE_GAME_COMMAND");
        }
    }
    private void BootstrapLive()
    {
        live = []; liveShared = false;
        for (int slot = 0; slot < initialCount; slot++)
        {
            ulong ordinal = slot == 0 ? sceneStartOrdinal : checked(sceneStartOrdinal + (ulong)slot + 1);
            var body = LargeMutableScene.Reservation(sceneEpoch, ordinal, slot);
            if (!session.TryGetHandle(body.Entity, out var handle)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
            live.Add(slot, body with { Handle = handle });
        }
    }
    private void Spawn(int count, bool split)
    {
        // Deletes retain their current slot until the complete Step publishes.
        if ((long)live.Count + ReservedBodyCount + count > BodyCapacity) throw new DevelopmentException("LARGE_MUTABLE_GAME_CAPACITY");
        if (nextOrdinal > ulong.MaxValue - (ulong)count) throw new DevelopmentException("LARGE_MUTABLE_GAME_IDENTITY");
        var occupied = new bool[BodyCapacity];
        foreach (var body in live.Values) occupied[body.Slot] = true;
        foreach (var operation in pending) if (operation.Kind == PendingBodyKind.Create) occupied[operation.Body.Slot] = true;
        foreach (var body in backlog) occupied[body.Slot] = true;
        var reserved = new LargeMutableBodyLifetime[count]; int index = 0;
        for (int slot = 1; slot < occupied.Length && index < count; slot++)
            if (!occupied[slot]) { reserved[index] = LargeMutableScene.Reservation(sceneEpoch, nextOrdinal + (ulong)index, slot); index++; }
        if (index != count) throw new DevelopmentException("LARGE_MUTABLE_GAME_CAPACITY");
        if (split) { OwnBacklog(); backlog.AddRange(reserved); }
        else
        {
            session.QueueCreateBodies(reserved.Select(LargeMutableScene.Creation));
            OwnPending();
            pending.AddRange(reserved.Select(b => new PendingBodyOperation(PendingBodyKind.Create, b)));
        }
        nextOrdinal += (ulong)count;
    }
    private void QueueDestroy(LargeMutableBodyLifetime[] targets)
    {
        foreach (var body in targets)
        {
            if (body.Slot == 0) throw new DevelopmentException("LARGE_MUTABLE_GAME_PROTECTED");
            if (PendingDelete(body) || inputs.ContainsKey(body.ColliderId)) throw new DevelopmentException("LARGE_MUTABLE_GAME_PENDING_CONFLICT");
        }
        session.QueueDestroyBodies(targets.Select(b => b.Handle));
        OwnPending();
        pending.AddRange(targets.Select(b => new PendingBodyOperation(PendingBodyKind.Destroy, b)));
    }
    private bool PendingDelete(LargeMutableBodyLifetime body) => pending.Any(p => p.Kind == PendingBodyKind.Destroy && p.Body == body);
    private LargeMutableBodyLifetime Resolve(string[] a)
    {
        if (!EntityId.TryParse(a[0], out var id)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        long colliderRaw = Raw(a[3]);
        if (colliderRaw < 1 || colliderRaw > BodyCapacity || !live.TryGetValue((int)colliderRaw - 1, out var body)
            || body.Entity != id || body.Handle.Index != Integer(a[1]) || body.Handle.Generation != Unsigned(a[2]))
            throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        return body;
    }
    private void StepOnce(Func<long, long, long> logic)
    {
        int drain = Math.Min(backlog.Count, Math.Min(SplitPerTick, session.PendingCapacity - session.PendingCount));
        if (drain > 0)
        {
            var rows = backlog.Take(drain).ToArray(); session.QueueCreateBodies(rows.Select(LargeMutableScene.Creation));
            OwnPending(); OwnBacklog();
            pending.AddRange(rows.Select(b => new PendingBodyOperation(PendingBodyKind.Create, b))); backlog.RemoveRange(0, drain);
        }
        var kicks = inputs.Values.OrderBy(p => p.Body.ColliderId).Select(p => new BodyImpulse(p.Body.ColliderId, p.Impulse, p.Offset)).ToArray();
        var result = jobs is null ? session.StepChanges(impulses: kicks) : session.StepChangesJobs(jobs, impulses: kicks);
        var beforeByEntity = result.Ecs.DestroyedEntities.Length == 0 ? null : live.Values.ToDictionary(b => b.Entity);
        if (result.Ecs.DestroyedEntities.Length != 0 || result.Ecs.CreatedEntities.Length != 0) OwnLive();
        foreach (var destroyed in result.Ecs.DestroyedEntities)
        {
            if (!beforeByEntity!.TryGetValue(destroyed.EntityId, out var body) || body.Handle != destroyed.Handle || !live.Remove(body.Slot))
                throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
        }
        var creates = pending.Where(p => p.Kind == PendingBodyKind.Create).ToDictionary(p => p.Body.Entity, p => p.Body);
        foreach (var created in result.Ecs.CreatedEntities)
        {
            if (!creates.TryGetValue(created.Id, out var body)) throw new DevelopmentException("LARGE_MUTABLE_GAME_LIFETIME");
            live.Add(body.Slot, body with { Handle = created.Handle });
        }
        if (pending.Count != 0) { pending = []; pendingShared = false; }
        if (inputs.Count != 0) { inputs = []; inputsShared = false; }
        if (selected is { } selection && (!live.TryGetValue(selection.Slot, out var current) || current != selection)) selected = null;
        tick = checked(tick + 1); score = logic(score, 1); last = result;
        RefreshDisplaySleep();
        AdvanceDisplayOrigin();
    }
    private void OwnLive()
    {
        if (!liveShared) return;
        live = new(live); liveShared = false;
    }
    private void OwnPending()
    {
        if (!pendingShared) return;
        pending = new(pending); pendingShared = false;
    }
    private void OwnBacklog()
    {
        if (!backlogShared) return;
        backlog = new(backlog); backlogShared = false;
    }
    private void OwnInputs()
    {
        if (!inputsShared) return;
        inputs = new(inputs); inputsShared = false;
    }
    private void RecordHistory(bool stepped, bool reset)
    {
        operationWindow++; if (stepped) tickWindow++;
        if (reset || operationWindow >= HistoryWindow || tickWindow >= HistoryWindow)
        { historySequence = checked(historySequence + 1); operationWindow = tickWindow = 0; }
    }

    public DevelopmentEntity[] Inspect()
    {
        Outside(); var floor = session.Get(LargeMutableScene.FloorEntity(sceneEpoch, sceneStartOrdinal));
        var statistics = session.LastSolverJobStatistics;
        var summary = new DevelopmentEntity(floor.Id.ToString(), floor.Handle.Index, floor.Handle.Generation, "large/aggregate",
            [InspectField(1, "gameTick", Text(tick)), InspectField(2, "physicsTick", Text(session.Tick)),
             InspectField(3, "bodies", Text(live.Count)), InspectField(4, "staticBodies", "1"), InspectField(5, "dynamicBodies", Text(live.Count - 1)),
             InspectField(6, "planes", "1"), InspectField(7, "reservedBodies", Text(ReservedBodyCount)), InspectField(8, "backlog", Text(backlog.Count)),
             InspectField(9, "pendingDeletes", Text(pending.Count(p => p.Kind == PendingBodyKind.Destroy))), InspectField(10, "pendingImpulses", Text(inputs.Count)),
             InspectField(11, "sleepingBodies", Text(sleepingCount)), InspectField(12, "sceneEpoch", Text(sceneEpoch)),
             InspectField(13, "nextOrdinal", Text(nextOrdinal)), InspectField(14, "score", Text(score)), InspectField(15, "lastRandom", Text(lastRandom)),
             InspectField(16, "bodyCapacity", Text(BodyCapacity)), InspectField(17, "worldBodyCapacity", Text(RigidDynamicsWorld.GetScaleLimits(LargeMutableScene.WorldProfile(profile)).Bodies)),
             InspectField(18, "ecsEntityCapacity", Text(session.EntityCapacity)), InspectField(19, "gameSnapshotByteCapacity", Text(MaximumSaveBytes)),
             InspectField(20, "sessionSnapshotByteCapacity", Text(session.SnapshotByteCapacity)), InspectField(21, "pendingCapacity", Text(session.PendingCapacity)),
             InspectField(22, "workerCount", Text(WorkerCount)), InspectField(23, "lastVelocityIslandJobs", Text(statistics.VelocityIslandJobs)),
             InspectField(24, "lastPositionIslandJobs", Text(statistics.PositionIslandJobs)), InspectField(25, "lastVelocityJobRanges", Text(statistics.VelocityJobRanges)),
             InspectField(26, "lastPositionJobRanges", Text(statistics.PositionJobRanges)), InspectField(27, "lastJobFallbackReasons", Text((int)statistics.FallbackReasons)),
             InspectField(28, "lastCreatedEntities", Text(last?.Ecs.CreatedEntities.Length ?? 0)), InspectField(29, "lastDestroyedEntities", Text(last?.Ecs.DestroyedEntities.Length ?? 0)),
             InspectField(30, "lastComponentChanges", Text(last?.Ecs.ComponentChanges.Length ?? 0))]);
        if (selected is not { } target) return [summary];
        var entity = session.Get(target.Handle);
        var fields = entity.Components.SelectMany(c => c.Fields.Select(f => new DevelopmentField(c.ComponentId.ToString(), f.FieldId.ToString(),
            InspectSchemaName(c.ComponentId, f.FieldId), f.Value.Kind.ToString(), ValueText(f.Value), false))).ToArray();
        return [summary, new(entity.Id.ToString(), entity.Handle.Index, entity.Handle.Generation, entity.Name, fields)];
    }
    private static DevelopmentField InspectField(int field, string name, string value) => new("7e710000-0000-4000-8000-000000000001",
        "7e720000-0000-4000-8000-" + field.ToString("x12", CultureInfo.InvariantCulture), name, "Int64", value, false);
    private static string InspectSchemaName(ComponentId component, FieldId field)
    {
        var schema = component == EcsPhysicsSession.PoseComponentId ? EcsPhysicsSession.PoseSchema : EcsPhysicsSession.BindingSchema;
        return schema.Name + "." + schema.Fields.Single(f => f.Id == field).Name;
    }
    private static string ValueText(EcsValue value) => value.Kind switch
    { EcsValueKind.String => value.Text!, EcsValueKind.Boolean => value.Raw == 0 ? "false" : "true", EcsValueKind.EntityReference => value.Reference?.ToString() ?? "null", _ => Text(value.Raw) };
    private static MutableRigidStepChangesResult CloneResult(MutableRigidStepChangesResult value) => new(
        value.Dynamics with { Events = (DynamicsImpulseEvent[])value.Dynamics.Events.Clone(), TriggerEvents = (TriggerEvent[])value.Dynamics.TriggerEvents.Clone() },
        value.Ecs with { CreatedEntities = value.Ecs.CreatedEntities.Select(e => e with { Components = (EcsComponent[])e.Components.Clone() }).ToArray(),
            DestroyedEntities = (EcsEntityLifetime[])value.Ecs.DestroyedEntities.Clone(), ComponentChanges = (EcsComponentChange[])value.Ecs.ComponentChanges.Clone() },
        (MutableRigidTopologyEvent[])value.TopologyEvents.Clone());
    private void Outside() { if (busy) throw new DevelopmentException("LARGE_MUTABLE_GAME_REENTRANT"); }
    private static void Count(string[] values, int count) { if (values.Length != count) throw new DevelopmentException("LARGE_MUTABLE_GAME_ARGUMENTS"); }
    private static int BurstCount(string text)
    { int value = Integer(text); if (value is not (128 or 512 or 1000)) throw new DevelopmentException("LARGE_MUTABLE_GAME_BATCH_COUNT"); return value; }
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text(ulong value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text(uint value) => value.ToString(CultureInfo.InvariantCulture);
    private static long Raw(string text)
    { if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value) || Text(value) != text) throw new DevelopmentException("LARGE_MUTABLE_GAME_ARGUMENTS"); return value; }
    private static ulong Unsigned(string text)
    { if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value) || Text(value) != text) throw new DevelopmentException("LARGE_MUTABLE_GAME_ARGUMENTS"); return value; }
    private static int Integer(string text)
    { long value = Raw(text); if (value < int.MinValue || value > int.MaxValue) throw new DevelopmentException("LARGE_MUTABLE_GAME_ARGUMENTS"); return (int)value; }
    private static void CheckInput(PhysicsVector3 impulse, PhysicsVector3 offset)
    {
        long s = LargeMutableScene.S;
        static bool Bound(PhysicsVector3 v, long limit) => v.XRaw >= -limit && v.XRaw <= limit && v.YRaw >= -limit && v.YRaw <= limit && v.ZRaw >= -limit && v.ZRaw <= limit;
        if (impulse == default || !Bound(impulse, 32 * s) || !Bound(offset, 16 * s)) throw new DevelopmentException("LARGE_MUTABLE_GAME_INPUT");
    }
}
