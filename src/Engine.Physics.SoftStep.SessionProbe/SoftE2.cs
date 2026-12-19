using System.Globalization;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Js.Ecs;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Physics.SoftStep;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation;

namespace Engine.Physics.SoftStep.SessionProbe;

/// <summary>
/// E2 with contacts on SoftRigidSession: the births of Samples.ThreeJs FallingBoxes (40 per tick from a hash of
/// (tick, i), heights 5 to 5.5 m, the old author types through SoftAuthoring), falling onto a static tilted floor
/// instead of into an empty pit (spec §10.2 S7): a box of the boxes' material (friction 0.6) tilted 35 degrees about z
/// (steeper than atan 0.6 = 31 degrees, so boxes slide), its high edge 0.5 m below the births. Boxes collide with it and
/// each other, slide down and are destroyed below y = -4 (over x &lt; -1.2 the floor is below -4: those boxes are
/// destroyed before they touch it); everything is destroyed at clearAt. Request 'select'(index, generation) sets look 2.
/// <para>Heap (an extra stress record, not S7): 20 degrees, floor friction 0.05, births 3 m higher. Boxes pile up on
/// the floor to the 4,000-body cap.</para>
/// </summary>
internal sealed class SoftE2
{
    internal static readonly ComponentId LookId = ComponentId.Parse("e2000000-0000-4000-8000-000000000001");
    internal static readonly FieldId LookKind = FieldId.Parse("e2000000-0000-4000-8000-000000000101");
    internal static readonly EcsComponentSchema LookSchema = new(LookId, "look", 1, [new EcsFieldSchema(LookKind, "kind", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 3)]);
    internal readonly record struct Floor(string Name, SoftVector3 Half, SoftVector3 Center, float Degrees, float Friction, long BirthLift);
    // 35 degrees: half length 12.5 / cos 35 = 15.26 m covers x in [-12.5, 12.5]; top surface at x = 12.5 is
    // c + 0.5 / cos 35 + 12.5 tan 35 = 4.5 m, so c = -4.863.
    internal static readonly Floor Spec = new("spec", new(15.26f, 0.5f, 13f), new(0f, -4.863f, 0f), 35f, 0.6f, 0);
    internal static readonly Floor Heap = new("heap", new(13f, 0.5f, 13f), new(0f, 0.5f, 0f), 20f, 0.05f, 3);
    internal static SoftVector3 RampHalf = Spec.Half;
    public Floor Ramp { get; }
    private const long S = 1L << 32;
    private readonly int perTick; private readonly long spawnUntil, clearAt; private readonly int maxBodies;
    public SoftRigidSession Session { get; private set; }
    private readonly SortedDictionary<int, EcsEntityHandle> live = new();
    private readonly List<EcsEntityHandle> fallen = new();
    public long Tick => Session.Tick;
    public int BodyCount => live.Count;
    public long Spawned { get; private set; }
    public long Destroyed { get; private set; }
    /// <summary>S4: worker threads of the physics tick (--threads); null: the calling thread.</summary>
    internal static Engine.Core.Jobs.JobScheduler? Scheduler;
    /// <summary>S4: bytes allocated on every thread during the last Session.StepChanges (the game's own allocations excluded).</summary>
    public long LastSessionAllocBytes { get; private set; }

    public SoftE2(bool heap = false, int perTick = 40, long spawnUntil = 480, long clearAt = 540, int maxBodies = 4000, bool sleep = true)
    {
        this.perTick = perTick; this.spawnUntil = spawnUntil; this.clearAt = clearAt; this.maxBodies = maxBodies;
        Ramp = heap ? Heap : Spec; RampHalf = Ramp.Half;
        Session = new SoftRigidSession(new SoftWorldSettings { Gravity = new(0f, -5f, 0f), SleepEnabled = sleep }, null, [LookSchema], seed: 5,
            ecsProfile: EcsScaleProfile.Test8192);
        Session.Scheduler = Scheduler;
        // The ramp: a static box entity (id 1), created with the first tick.
        Session.QueueCreateBody(new EcsEntityDefinition(EntityId.Parse("e2000000-0000-4000-9000-000000000001"), "ramp", []),
            SoftBodyDefinition.StaticBox(1, Ramp.Half, new SoftMaterial(Ramp.Friction, 0f)),
            new SoftBodyState(Ramp.Center, SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), Ramp.Degrees * (Engine.Numerics.Deterministic.SoftMath.Pi / 180f))));
    }

    private SoftE2(SoftRigidSession session, SoftE2 from)
    {
        perTick = from.perTick; spawnUntil = from.spawnUntil; clearAt = from.clearAt; maxBodies = from.maxBodies; Ramp = from.Ramp;
        Session = session; Spawned = from.Spawned; Destroyed = from.Destroyed;
        Session.Scheduler = Scheduler;
        foreach (var p in from.live) live[p.Key] = p.Value;
        fallen.AddRange(from.fallen);
    }

    /// <summary>The same game continued from a session save (Save→Load check).</summary>
    public SoftE2 Reloaded() => new(SoftRigidSession.Load(Session.Save()), this);

    private static ulong Mix(ulong z) { z += 0x9E3779B97F4A7C15; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9; z = (z ^ (z >> 27)) * 0x94D049BB133111EB; return z ^ (z >> 31); }

    /// <summary>One tick: requests, destroys, births, then the physics + ECS step.</summary>
    public SoftRigidStepChangesResult Step(IReadOnlyList<EcsBridgeRequest> requests)
    {
        long tick = Tick + 1;
        foreach (var r in requests)
        {
            if (r.Name != "select" || r.Args.Length != 2) continue;
            var h = new EcsEntityHandle(r.Args[0], (uint)r.Args[1]);
            if (live.TryGetValue(h.Index, out var cur) && cur == h)
                Session.QueueSet(h, new EcsComponent(LookId, [new EcsFieldValue(LookKind, EcsValue.FromInt64(2))]));
        }
        var destroy = tick >= clearAt ? live.Values.ToList() : fallen.Where(h => live.TryGetValue(h.Index, out var c) && c == h).Distinct().OrderBy(h => h.Index).ToList();
        if (destroy.Count > 0) Session.QueueDestroyBodies(destroy);
        if (tick <= spawnUntil && tick < clearAt && live.Count - destroy.Count + perTick <= maxBodies)
        {
            var births = new List<MutableRigidBodyCreation>(perTick);
            for (int i = 0; i < perTick; i++)
            {
                ulong h = Mix((ulong)tick * 64 + (ulong)i), ordinal = (ulong)tick * 64 + (ulong)i + 16;
                const int side = 24;
                long cell = ((tick * perTick + i) * 337) % (side * side);
                long x = (cell % side - side / 2) * S + S / 2 + (long)((h & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                long z = (cell / side - side / 2) * S + S / 2 + (long)(((h >> 16) & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
                long y = (5 + Ramp.BirthLift) * S + (long)(((h >> 32) & 0xFFFF) * (ulong)(S / 2) >> 16);
                long lx = ((long)((h >> 48) & 0xFF) - 128) * (S / 1280), lz = ((long)((h >> 40) & 0xFF) - 128) * (S / 1280);
                long kind = ordinal % 50 == 0 ? 3 : (long)((h >> 58) & 1);
                var body = new ContactBody(new FreeRigidBody(new(checked((uint)(ordinal + 2)), RigidShape.Box, S, new(S / 5, S / 5, S / 5)), new(x, y, z), new(0, -3 * S, 0), PhysicsQuaternion.Identity, new(lx, 0, lz)));
                births.Add(new(new EcsEntityDefinition(EntityId.Parse($"e2000000-0000-4000-8000-{ordinal:x12}"), "box/" + ordinal.ToString(CultureInfo.InvariantCulture),
                    [new EcsComponent(LookId, [new EcsFieldValue(LookKind, EcsValue.FromInt64(kind))])]), new BodyTopologyAddition(body)));
            }
            Session.QueueCreateBodies(births);
            Spawned += perTick;
        }
        long alloc0 = GC.GetTotalAllocatedBytes(true);
        var result = Session.StepChanges();
        LastSessionAllocBytes = GC.GetTotalAllocatedBytes(true) - alloc0;
        fallen.Clear();
        foreach (var d in result.Ecs.DestroyedEntities) if (live.Remove(d.Handle.Index)) Destroyed++;
        foreach (var c in result.Ecs.CreatedEntities) if (c.Components.Any(x => x.ComponentId == LookId)) live[c.Handle.Index] = c.Handle;
        foreach (var c in result.Ecs.ComponentChanges)
            if (c.ComponentId == EcsPhysicsSession.PoseComponentId && c.Component is { } p && p.Get(EcsPhysicsSession.PositionYField).Raw < -4 * S) fallen.Add(c.Handle);
        return result;
    }

    public string SaveHash() => Convert.ToHexStringLower(SHA256.HashData(Session.Save()));

    public Dictionary<string, object> Describe() => new()
    {
        ["perTick"] = perTick, ["spawnUntil"] = spawnUntil, ["clearAt"] = clearAt, ["maxBodies"] = maxBodies, ["live"] = live.Count,
        ["spawned"] = Spawned, ["destroyed"] = Destroyed, ["floor"] = FormattableString.Invariant($"{Ramp.Name}: static box half {Ramp.Half.X}x{Ramp.Half.Y}x{Ramp.Half.Z} at y {Ramp.Center.Y}, {Ramp.Degrees} deg about z, friction {Ramp.Friction}, births +{Ramp.BirthLift} m"),
    };

    internal static EcsRenderBridge Bridge(SoftE2 game) => new(game.Session.Schemas, EcsRenderPose.Physics,
        [EcsRenderKind.WhereField(0, "orange", new(LookId, LookKind), 0, 4096),
         EcsRenderKind.WhereField(1, "blue", new(LookId, LookKind), 1, 4096),
         EcsRenderKind.WhereField(2, "selected", new(LookId, LookKind), 2, 256),
         EcsRenderKind.WhereField(3, "chrome", new(LookId, LookKind), 3, 512)],
        [("select", 2)]);
}
