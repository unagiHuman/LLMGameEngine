using System.Security.Cryptography;
using Engine.Physics;
using Engine.Physics.SoftStep.Fast;
using Engine.Physics.SoftStep.Session;
using Engine.Simulation.Fast;

namespace Engine.Physics.SoftStep.SessionProbe;

/// <summary>
/// S5: E2 on SoftFastSession (the fast ECS). The same game as <see cref="SoftE2"/>: 40 boxes per tick from the same hash,
/// converted from the same Q32.32 values as SoftAuthoring.ToSoft converts them, onto the same static tilted floor,
/// destroyed below y = -4 and all at clearAt. So the physics world gets the same commands in the same order and its
/// Save hash is compared with S4's tick by tick. The game itself allocates nothing per tick (arrays, no LINQ).
/// The S4 'select' requests set the look of an entity; here the game picks the same kind of rows itself at the same
/// ticks (look 2), which does not change the physics.
/// </summary>
internal sealed class SoftFastE2 : IDisposable
{
    private const long S = 1L << 32;
    private readonly int perTick; private readonly long spawnUntil, clearAt; private readonly int maxBodies;
    private readonly SoftE2.Floor ramp;
    public SoftFastSession Session { get; }
    public FastColumn<int> Look { get; }
    public long Spawned { get; private set; }
    public long Destroyed { get; private set; }
    public long Tick => Session.Tick;
    public int BodyCount => Session.World.Count(Session.Bodies.Table) - (Tick > 0 ? 1 : 0);
    /// <summary>Bytes allocated on every thread during the last Session.Step.</summary>
    public long LastSessionAllocBytes { get; private set; }
    /// <summary>Bytes allocated on every thread during the last Step (game and session).</summary>
    public long LastTickAllocBytes { get; private set; }
    public FastStepStatistics LastFast { get; private set; }
    private static readonly int[] PickTicks = [100, 150, 200, 250, 300, 350, 400, 450];
    /// <summary>Check mode: every birth is also converted by SoftAuthoring.ToSoft from the old author records and compared.</summary>
    public bool CheckBirths { get; init; }

    public SoftFastE2(int threads, Engine.Core.Jobs.JobScheduler? scheduler, bool heap = false, int perTick = 40, long spawnUntil = 480,
        long clearAt = 540, int maxBodies = 4000, bool sleep = true)
    {
        this.perTick = perTick; this.spawnUntil = spawnUntil; this.clearAt = clearAt; this.maxBodies = maxBodies;
        ramp = heap ? SoftE2.Heap : SoftE2.Spec;
        var b = new FastWorldBuilder();
        var t = b.Table("boxes", 8192);
        var bodies = SoftFastBodies.Declare(t);
        Look = t.Int("look");
        Session = SoftFastSession.Create(b, bodies, new SoftWorldSettings { Gravity = new(0f, -5f, 0f), SleepEnabled = sleep }, null, threads, scheduler);
        // The ramp: a static box (id 1), created with the first tick, look -1 (not drawn).
        Session.QueueCreateBody(SoftBodyDefinition.StaticBox(1, ramp.Half, new SoftMaterial(ramp.Friction, 0f)),
            new SoftBodyState(ramp.Center, SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), ramp.Degrees * (Engine.Numerics.Deterministic.SoftMath.Pi / 180f))))
            .Set(Look, -1);
    }

    private static ulong Mix(ulong z) { z += 0x9E3779B97F4A7C15; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9; z = (z ^ (z >> 27)) * 0x94D049BB133111EB; return z ^ (z >> 31); }

    /// <summary>One tick: picks, destroys, births, then the session step.</summary>
    public FastStepStatistics Step()
    {
        long a0 = GC.GetTotalAllocatedBytes(true);
        long tick = Tick + 1;
        var w = Session.World; var bodies = Session.Bodies;
        // A pick (as the S4 page's click at these ticks): a box row becomes look 2.
        if (Array.IndexOf(PickTicks, (int)Tick) >= 0)
        {
            int at = (int)Tick, count = BodyCount;
            if (count > 0)
            {
                int row = 1 + at * 7 % count;   // row 0 is the ramp
                var e = w.EntityAt(bodies.Table, row);
                if (w.Get(e, Look) >= 0) w.Set(e, Look, 2);
            }
        }
        var ids = w.Current(bodies.Body);
        var py = w.Current(bodies.PositionY);
        int destroyed = 0;
        for (int r = 0; r < ids.Length; r++)
        {
            if (ids[r] == 1) continue;
            if (tick >= clearAt || py[r] < -4f) { Session.QueueDestroy(w.EntityAt(bodies.Table, r)); destroyed++; }
        }
        Destroyed += destroyed;
        if (tick <= spawnUntil && tick < clearAt && BodyCount - destroyed + perTick <= maxBodies)
        {
            for (int i = 0; i < perTick; i++) Birth(tick, i);
            Spawned += perTick;
        }
        long s0 = GC.GetTotalAllocatedBytes(true);
        LastFast = Session.Step();
        long s1 = GC.GetTotalAllocatedBytes(true);
        LastSessionAllocBytes = s1 - s0;
        LastTickAllocBytes = s1 - a0;
        return LastFast;
    }

    private void Birth(long tick, int i)
    {
        ulong h = Mix((ulong)tick * 64 + (ulong)i), ordinal = (ulong)tick * 64 + (ulong)i + 16;
        const int side = 24;
        long cell = ((tick * perTick + i) * 337) % (side * side);
        long x = (cell % side - side / 2) * S + S / 2 + (long)((h & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
        long z = (cell / side - side / 2) * S + S / 2 + (long)(((h >> 16) & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
        long y = (5 + ramp.BirthLift) * S + (long)(((h >> 32) & 0xFFFF) * (ulong)(S / 2) >> 16);
        long lx = ((long)((h >> 48) & 0xFF) - 128) * (S / 1280), lz = ((long)((h >> 40) & 0xFF) - 128) * (S / 1280);
        int kind = ordinal % 50 == 0 ? 3 : (int)((h >> 58) & 1);
        uint id = checked((uint)(ordinal + 2));
        // SoftAuthoring.ToSoft of FreeRigidBody(box, mass S, half S/5) at (x, y, z), velocity (0, -3, 0), identity,
        // angular momentum (lx, 0, lz), default material: the same floats without the author records.
        float hh = SoftAuthoring.ToFloat(S / 5), mass = SoftAuthoring.ToFloat(S);
        var half = new SoftVector3(hh, hh, hh);
        var def = new SoftBodyDefinition(id, SoftShapeKind.Box, half, mass, SoftMaterial.Default, false);
        var angular = SoftAuthoring.AngularVelocity(SoftShapeKind.Box, half, mass, PhysicsQuaternion.Identity, new PhysicsVector3(lx, 0, lz));
        var state = new SoftBodyState(new(SoftAuthoring.ToFloat(x), SoftAuthoring.ToFloat(y), SoftAuthoring.ToFloat(z)),
            new(SoftAuthoring.ToFloat(PhysicsQuaternion.Identity.XRaw), SoftAuthoring.ToFloat(PhysicsQuaternion.Identity.YRaw),
                SoftAuthoring.ToFloat(PhysicsQuaternion.Identity.ZRaw), SoftAuthoring.ToFloat(PhysicsQuaternion.Identity.WRaw)),
            new(SoftAuthoring.ToFloat(0), SoftAuthoring.ToFloat(-3 * S), SoftAuthoring.ToFloat(0)), angular);
        if (CheckBirths)
        {
            var body = new ContactBody(new FreeRigidBody(new(id, RigidShape.Box, S, new(S / 5, S / 5, S / 5)), new(x, y, z), new(0, -3 * S, 0), PhysicsQuaternion.Identity, new(lx, 0, lz)));
            var (d2, s2) = SoftAuthoring.ToSoft(new BodyTopologyAddition(body));
            if (d2 != def || s2 != state) throw new InvalidOperationException($"birth {id}: the converted body differs from SoftAuthoring.ToSoft ({d2} {s2} / {def} {state})");
        }
        Session.QueueCreateBody(def, state).Set(Look, kind);
    }

    public string SaveHash() => Convert.ToHexStringLower(SHA256.HashData(Session.Save()));
    public string PhysicsHash() => Convert.ToHexStringLower(SHA256.HashData(Session.Physics.Save()));

    public void Dispose() => Session.Dispose();
}
