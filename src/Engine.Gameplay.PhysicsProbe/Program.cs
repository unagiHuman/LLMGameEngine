using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;

internal static class Program
{
    private const long S = Fix64.Scale;
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static readonly List<(string Scenario, long Tick, string Hash)> Trace = [];
    private static readonly List<(string Scenario, double Milliseconds, long Allocation, long Penetration)> Observations = [];
    private static long R(string value) => Fix64.Parse(value).Raw;
    private static RawVector V(long x = 0, long y = 0, long z = 0) => new(x * S, y * S, z * S);
    private static PhysicsSphere Body(uint id, RawVector position, RawVector velocity = default, long radius = S / 2, long mass = S, long restitution = 0, long friction = S / 2) => new(id, position, velocity, radius, mass, restitution, friction);
    private static PhysicsFoundationSettings Zero(bool floor = false, long friction = S / 2) => new(default, floor, FloorFrictionRaw: friction);
    private static DeterministicPhysicsWorld World(PhysicsSphere[] bodies, PhysicsFoundationSettings? settings = null, PhysicsStaticBox[]? boxes = null) => new(bodies, boxes ?? [], settings ?? Zero());
    private static void Check(string name, bool condition)
    {
        Checks.Add((name, condition)); if (!condition) throw new InvalidOperationException("Check failed: " + name);
    }
    private static void Reject(string name, Action action, string code)
    {
        string? actual = null; try { action(); } catch (PhysicsFoundationException e) { actual = e.Code; }
        Check(name, actual == code);
    }
    private static void AtomicReject(string name, DeterministicPhysicsWorld world, Action action, string code)
    {
        byte[] before = world.Save(); Reject(name, action, code); Check(name + "-atomic", before.AsSpan().SequenceEqual(world.Save()));
    }
    public static int Main(string[] args)
    {
        string? output = null, restore = null;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--output" && i + 1 < args.Length) output = args[++i];
            else if (args[i] == "--restore" && i + 1 < args.Length) restore = args[++i];
            else { Console.Error.WriteLine("Usage: --output <new directory> [--restore <snapshot.bin>]"); return 2; }
        if (output is null || Directory.Exists(output) || File.Exists(output)) { Console.Error.WriteLine("A new output directory is required."); return 2; }
        Directory.CreateDirectory(output); string? failure = null;
        try
        {
            if (restore is not null)
            {
                var world = DeterministicPhysicsWorld.Load(File.ReadAllBytes(restore));
                RunTrace("restart", world, 128); File.WriteAllBytes(Path.Combine(output, "final.bin"), world.Save());
            }
            else { RunTests(output); }
        }
        catch (Exception ex) { failure = ex.ToString(); }
        File.WriteAllLines(Path.Combine(output, "trace.tsv"), Trace.Select(x => x.Scenario + "\t" + x.Tick.ToString(CultureInfo.InvariantCulture) + "\t" + x.Hash), new UTF8Encoding(false));
        WriteReport(Path.Combine(output, "report.json"), failure);
        Console.WriteLine(failure is null ? "Physics foundation checks passed: " + Checks.Count : failure);
        return failure is null ? 0 : 1;
    }
    private static void RunTests(string output)
    {
        var body = Body(1, V(0, 10), V(2, -1, 3)); var uniform = World([body]);
        RunTrace("uniform", uniform, 64); var actual = uniform.Bodies[0];
        Check("uniform-analytic-position", actual.Position == V(2, 9, 3)); Check("uniform-analytic-velocity", actual.Velocity == body.Velocity);
        var falling = World([Body(1, V(0, 10))], new(V(0, -8), false)); RunTrace("free-fall", falling, 64);
        Check("free-fall-analytic-position", falling.Bodies[0].Position == V(0, 6)); Check("free-fall-analytic-velocity", falling.Bodies[0].Velocity == V(0, -8));

        var collision = World([Body(1, new(-S / 2, 0, 0), V(1), restitution: S, friction: 0), Body(2, new(S / 2, 0, 0), V(-1), restitution: S, friction: 0)]);
        var contact = collision.DetectContacts().Single(); Check("sphere-axis-contact-normal", contact.Normal == V(-1)); Check("sphere-axis-contact-point", contact.Point == default); Check("sphere-axis-touch-depth", contact.PenetrationRaw == 0);
        collision.Step(); actual = collision.Bodies[0]; var second = collision.Bodies[1];
        Check("elastic-velocity-exchange", Int128.Abs(actual.Velocity.XRaw + S) <= 64 && Int128.Abs(second.Velocity.XRaw - S) <= 64);
        Check("elastic-momentum", Int128.Abs((Int128)actual.Velocity.XRaw + second.Velocity.XRaw) <= 64);
        Check("elastic-energy", Int128.Abs((Int128)actual.Velocity.XRaw * actual.Velocity.XRaw + (Int128)second.Velocity.XRaw * second.Velocity.XRaw - (Int128)2 * S * S) <= (Int128)256 * S);
        Check("elastic-separation", actual.Position.XRaw < -S / 2 && second.Position.XRaw > S / 2);
        var unequal = World([Body(1, new(-S / 2, 0, 0), V(1), mass: 16 * S, restitution: S, friction: 0), Body(2, new(S / 2, 0, 0), V(-1), restitution: S, friction: 0)]);
        unequal.Step(); var heavy = unequal.Bodies[0]; var light = unequal.Bodies[1];
        Check("unequal-mass-analytic", Int128.Abs((Int128)heavy.Velocity.XRaw - (Fix64.FromInt64(13) / Fix64.FromInt64(17)).Raw) <= 64 && Int128.Abs((Int128)light.Velocity.XRaw - (Fix64.FromInt64(47) / Fix64.FromInt64(17)).Raw) <= 64);
        Check("unequal-mass-momentum", Int128.Abs((Int128)heavy.Velocity.XRaw * 16 + light.Velocity.XRaw - 15 * S) <= 1024);
        var inelastic = World([Body(1, new(-S / 2, 0, 0), V(1), friction: 0), Body(2, new(S / 2, 0, 0), V(-1), friction: 0)]); inelastic.Step();
        Check("inelastic-rest", inelastic.Bodies.All(b => b.Velocity == default));
        var coincident = World([Body(5, default), Body(2, default)]); Check("coincident-rule", coincident.DetectContacts().Single().Normal == V(1)); coincident.Step();
        Check("coincident-correction", coincident.Bodies[0].Position.XRaw > coincident.Bodies[1].Position.XRaw && Distance(coincident.Bodies[0].Position, coincident.Bodies[1].Position) >= S - 4);
        var justOutside = World([Body(1, default), Body(2, new(S + 1, 0, 0))]); Check("sphere-before-contact", justOutside.DetectContacts().Length == 0);

        var box = new PhysicsStaticBox(12, default, V(1, 1, 1)); var inside = World([Body(3, default)], boxes: [box]); var boxContact = inside.DetectContacts().Single();
        Check("box-inside-tie", boxContact.Feature == 0 && boxContact.Normal == V(-1) && boxContact.PenetrationRaw == 3 * S / 2); inside.Step();
        Check("box-inside-ejection", Int128.Abs(inside.Bodies[0].Position.XRaw + 3 * S / 2) <= 4);
        var wallBounce = World([Body(3, new(3 * S / 2, 0, 0), V(-1), restitution: S, friction: 0)], boxes: [box]); wallBounce.Step();
        Check("static-wall-restitution", Int128.Abs(wallBounce.Bodies[0].Velocity.XRaw - S) <= 4);
        var face = World([Body(3, new(3 * S / 2, 0, 0))], boxes: [box]); Check("box-face-normal", face.DetectContacts().Single().Normal == V(1));
        var corner = World([Body(3, new(R("1.25"), R("1.25"), 0))], boxes: [box]); var cornerContact = corner.DetectContacts().Single();
        Check("box-corner-unit", Int128.Abs((Int128)Distance(cornerContact.Normal, default) - S) <= 4); Check("box-corner-direction", cornerContact.Normal.XRaw == cornerContact.Normal.YRaw && cornerContact.Normal.XRaw > 0);
        var plane = World([Body(1, new(0, S / 2, 0))], Zero(true)); Check("floor-contact", plane.DetectContacts().Single().Normal == V(0, 1));

        var rest = World([Body(1, new(0, S / 2, 0))], new(V(0, -8))); RunTrace("floor-rest", rest, 256);
        Check("floor-rest-position", Int128.Abs((Int128)rest.Bodies[0].Position.YRaw - S / 2) <= 4); Check("floor-rest-velocity", rest.Bodies[0].Velocity == default);
        Check("floor-retained-impulse", rest.Contacts.Single().NormalImpulseRaw > 0);
        Check("floor-friction-cone", rest.Contacts.All(c => Distance(c.TangentImpulse, default) <= c.NormalImpulseRaw / 2 + 4));
        var slide = World([Body(1, new(0, S / 2, 0), V(2))], new(V(0, -8))); RunTrace("floor-friction", slide, 64);
        Check("friction-stops-slide", slide.Bodies[0].Velocity.XRaw == 0); Check("friction-limited-travel", slide.Bodies[0].Position.XRaw > R("0.4") && slide.Bodies[0].Position.XRaw < R("0.6"));
        var noFriction = World([Body(1, new(0, S / 2, 0), V(2), friction: 0)], new(V(0, -8))); RunTrace("floor-no-friction", noFriction, 64); Check("no-friction-preserves-slide", noFriction.Bodies[0].Velocity.XRaw == 2 * S);

        var stack = MakeStack(); RunTrace("stack", stack, 256);
        Check("stack-penetration-budget", stack.DetectContacts().All(c => c.PenetrationRaw <= DeterministicPhysicsWorld.MaximumPenetrationRaw));
        Check("stack-height-budget", stack.Bodies.Select((b, i) => Int128.Abs((Int128)b.Position.YRaw - (S / 2 + i * S)) <= R("0.002")).All(x => x));
        var replay = MakeStack(); RunTrace("checkpoint-prefix", replay, 128); byte[] checkpoint = replay.Save(); File.WriteAllBytes(Path.Combine(output, "checkpoint.bin"), checkpoint);
        var resumed = DeterministicPhysicsWorld.Load(checkpoint); Check("checkpoint-complete-byte-roundtrip", checkpoint.AsSpan().SequenceEqual(resumed.Save()));
        for (int i = 0; i < 128; i++) { replay.Step(); resumed.Step(); Check("checkpoint-tick-" + i, replay.Save().AsSpan().SequenceEqual(resumed.Save())); }
        Check("checkpoint-matches-uninterrupted", replay.Save().AsSpan().SequenceEqual(stack.Save()));
        var restart = DeterministicPhysicsWorld.Load(checkpoint); RunTrace("restart", restart, 128); File.WriteAllBytes(Path.Combine(output, "restart-expected.bin"), restart.Save());
        var reverse = new DeterministicPhysicsWorld(MakeStack().Bodies.Reverse(), [], new(V(0, -8))); RunTrace("permuted", reverse, 256); Check("insertion-order-independent", reverse.Save().AsSpan().SequenceEqual(stack.Save()));

        var isolated = DeterministicPhysicsWorld.Load(checkpoint); var publicBodies = isolated.Bodies; publicBodies[0] = publicBodies[0] with { Id = 99 }; var publicContacts = isolated.Contacts; publicContacts[0] = default;
        var publicBytes = isolated.Save(); publicBytes[0] = 0; Check("public-arrays-isolated", isolated.Save().AsSpan().SequenceEqual(checkpoint));
        var outputStep = isolated.Step([new(1, V(1))]); Check("impulse-applied-and-tick", outputStep.Tick == 129 && isolated.Bodies[0].Velocity.XRaw > 0);
        isolated.Restore(checkpoint); Check("restore-accepted-whole-state", isolated.Save().AsSpan().SequenceEqual(checkpoint));
        var nonCanonical = (byte[])checkpoint.Clone(); int bodyOffset = FirstBodyOffset(nonCanonical); byte[] firstBody = nonCanonical.AsSpan(bodyOffset, 84).ToArray(); nonCanonical.AsSpan(bodyOffset + 84, 84).CopyTo(nonCanonical.AsSpan(bodyOffset, 84)); firstBody.CopyTo(nonCanonical, bodyOffset + 84); Digest(nonCanonical);
        AtomicReject("snapshot-body-order", isolated, () => isolated.Restore(nonCanonical), "PHYSICS_SNAPSHOT_CANONICAL");

        Reject("empty-world", () => World([]), "PHYSICS_WORLD_BOUNDS"); Reject("body-id-reserved", () => World([Body(0, default)]), "PHYSICS_BODY");
        Reject("duplicate-id", () => World([Body(1, default), Body(1, V(2))]), "PHYSICS_DUPLICATE_ID");
        Reject("body-box-id-conflict", () => World([Body(12, V(2))], boxes: [box]), "PHYSICS_DUPLICATE_ID");
        Reject("world-body-limit", () => World(Enumerable.Range(1, 65).Select(i => Body((uint)i, V(i, 10))).ToArray()), "PHYSICS_WORLD_BOUNDS");
        Reject("mass-bounds", () => World([Body(1, default, mass: S / 2)]), "PHYSICS_BODY");
        Reject("radius-bounds", () => World([Body(1, default, radius: 1)]), "PHYSICS_BODY");
        Reject("material-bounds", () => World([Body(1, default, restitution: S + 1)]), "PHYSICS_MATERIAL");
        Reject("gravity-bounds", () => World([Body(1, default)], new(V(0, -17))), "PHYSICS_WORLD_BOUNDS");
        AtomicReject("input-unknown-id", isolated, () => isolated.Step([new(99, default)]), "PHYSICS_BODY_ID");
        AtomicReject("input-duplicate", isolated, () => isolated.Step([new(1, default), new(1, default)]), "PHYSICS_INPUT");
        AtomicReject("input-order", isolated, () => isolated.Step([new(2, default), new(1, default)]), "PHYSICS_INPUT");
        AtomicReject("input-bounds", isolated, () => isolated.Step([new(1, V(33))]), "PHYSICS_INPUT");
        var boundary = World([Body(1, V(1024, 10), V(32))]); AtomicReject("step-boundary", boundary, () => boundary.Step(), "PHYSICS_BOUNDS");
        var corrupted = (byte[])checkpoint.Clone(); corrupted[20] ^= 1; AtomicReject("snapshot-hash", isolated, () => isolated.Restore(corrupted), "PHYSICS_SNAPSHOT_HASH");
        AtomicReject("snapshot-size", isolated, () => isolated.Restore(new byte[DeterministicPhysicsWorld.MaximumSnapshotBytes + 1]), "PHYSICS_SNAPSHOT_BOUNDS");
        var schemaBad = (byte[])checkpoint.Clone(); schemaBad[8] = 2; Digest(schemaBad); AtomicReject("snapshot-contract", isolated, () => isolated.Restore(schemaBad), "PHYSICS_SNAPSHOT_CONTRACT");
        var badContact = (byte[])checkpoint.Clone(); int firstContact = FirstContactOffset(badContact); BitConverter.GetBytes((uint)999).CopyTo(badContact, firstContact); Digest(badContact);
        AtomicReject("snapshot-reference", isolated, () => isolated.Restore(badContact), "PHYSICS_SNAPSHOT_CONTACT");
        var ownerWorld = World([Body(1, default)]); string? ownerCode = null; var thread = new Thread(() => { try { ownerWorld.Save(); } catch (PhysicsFoundationException e) { ownerCode = e.Code; } }); thread.Start(); thread.Join(); Check("owner-thread-boundary", ownerCode == "PHYSICS_OWNER_THREAD");

        BroadphaseOracle(); QueryTests(); Measure64();
    }
    private static DeterministicPhysicsWorld MakeStack() => World([Body(1, new(0, S / 2, 0)), Body(2, new(0, 3 * S / 2, 0)), Body(3, new(0, 5 * S / 2, 0))], new(V(0, -8)));
    private static long Distance(RawVector a, RawVector b) => checked((long)SpherePhysics.SqrtNearest(SpherePhysics.SquaredDistance(a, b)));
    private static void RunTrace(string scenario, DeterministicPhysicsWorld world, int ticks)
    {
        var watch = Stopwatch.StartNew(); long allocation = GC.GetAllocatedBytesForCurrentThread(), depth = 0;
        for (int i = 0; i < ticks; i++) { var step = world.Step(); depth = Math.Max(depth, step.MaximumPenetrationRaw); Trace.Add((scenario, step.Tick, step.SnapshotSha256)); }
        Observations.Add((scenario, watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocation, depth));
    }
    private static bool Overlap(PhysicsAabb a, PhysicsAabb b) => a.Minimum.XRaw <= b.Maximum.XRaw && b.Minimum.XRaw <= a.Maximum.XRaw && a.Minimum.YRaw <= b.Maximum.YRaw && b.Minimum.YRaw <= a.Maximum.YRaw && a.Minimum.ZRaw <= b.Maximum.ZRaw && b.Minimum.ZRaw <= a.Maximum.ZRaw;
    private static void BroadphaseOracle()
    {
        uint rng = 0x9e3779b9;
        uint Next() { rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5; return rng; }
        for (int seed = 0; seed < 24; seed++)
        {
            var bodies = Enumerable.Range(1, 24).Select(i => Body((uint)i, V((long)(Next() % 12) - 6, (long)(Next() % 12) - 6, (long)(Next() % 12) - 6), radius: S)).ToArray();
            var boxes = Enumerable.Range(1, 8).Select(i => new PhysicsStaticBox((uint)(100 + i), V((long)(Next() % 12) - 6, (long)(Next() % 12) - 6, (long)(Next() % 12) - 6), V(1, 2, 1))).ToArray();
            var proxies = bodies.Select(b => (b.Id, Dynamic: true, Bounds: DeterministicPhysicsWorld.Bounds(b))).Concat(boxes.Select(b => (b.Id, Dynamic: false, Bounds: DeterministicPhysicsWorld.Bounds(b)))).ToArray();
            var expected = new List<PhysicsPair>(); for (int i = 0; i < proxies.Length; i++) for (int j = i + 1; j < proxies.Length; j++) if ((proxies[i].Dynamic || proxies[j].Dynamic) && Overlap(proxies[i].Bounds, proxies[j].Bounds)) expected.Add(proxies[i].Id < proxies[j].Id ? new(proxies[i].Id, proxies[j].Id) : new(proxies[j].Id, proxies[i].Id));
            var actual = World(bodies, boxes: boxes).BroadphasePairs(); Check("broadphase-bruteforce-" + seed, actual.SequenceEqual(expected.OrderBy(p => p.First).ThenBy(p => p.Second)));
            Check("broadphase-permutation-" + seed, actual.SequenceEqual(World(bodies.Reverse().ToArray(), boxes: boxes.Reverse().ToArray()).BroadphasePairs()));
        }
    }
    private static void Measure64()
    {
        var bodies = Enumerable.Range(1, 64).Select(i => Body((uint)i, new((i % 8) * 2 * S, S / 2, (i / 8) * 2 * S))).ToArray();
        var world = World(bodies, new(V(0, -8))); RunTrace("64-sphere-floor", world, 64);
        Check("64-sphere-floor-rest", world.Bodies.All(b => b.Velocity == default && Int128.Abs((Int128)b.Position.YRaw - S / 2) <= 4));
    }
    private static void QueryTests()
    {
        var world = World([Body(7, V(3, 2), radius: S)], new(default, true), [new(11, V(6, 2), V(1, 1, 1))]); byte[] before = world.Save();
        var sphere = world.Raycast(V(0, 2), V(1), 10 * S); Check("ray-sphere-analytic", sphere is { BodyId: 7, DistanceRaw: 2 * S } && sphere.Value.Point == V(2, 2) && sphere.Value.Normal == V(-1));
        var clipped = world.Raycast(V(0, 2), V(1), S); Check("ray-distance-clip", clipped is null);
        var miss = world.Raycast(V(0, 5), V(1), 10 * S); Check("ray-sphere-box-miss", miss is null);
        var box = world.Raycast(V(5, 5), V(0, -1), 10 * S); Check("ray-box-before-floor", box is { BodyId: 11, DistanceRaw: 2 * S } && box.Value.Normal == V(0, 1));
        var floor = world.Raycast(V(0, 5), V(0, -1), 10 * S); Check("ray-floor-analytic", floor is { BodyId: 0, DistanceRaw: 5 * S });
        Check("ray-sphere-inside", world.Raycast(V(3, 2), V(1), 10 * S) is { BodyId: 7, DistanceRaw: 0, Normal.XRaw: -S });
        Check("ray-box-inside", world.Raycast(V(6, 2), V(1), 10 * S) is { BodyId: 11, DistanceRaw: 0, Normal.XRaw: -S });
        Check("ray-floor-inside", world.Raycast(V(0, -1), V(0, 1), 10 * S) is { BodyId: 0, DistanceRaw: 0, Normal.YRaw: S });
        var diagonalWorld = World([Body(4, V(3, 4), radius: S)]); var diagonal = diagonalWorld.Raycast(default, new(R("0.6"), R("0.8"), 0), 10 * S);
        Check("ray-diagonal-sphere-analytic", diagonal is not null && Int128.Abs((Int128)diagonal.Value.DistanceRaw - 4 * S) <= 16 && Int128.Abs((Int128)Distance(diagonal.Value.Normal, default) - S) <= 4);
        var tied = World([Body(9, V(3), radius: S), Body(2, V(3), radius: S)]); Check("ray-body-id-tie", tied.Raycast(default, V(1), 10 * S)?.BodyId == 2);
        var almostParallel = World([Body(7, V(20, 20))], boxes: [new(11, default, V(1, 1, 1))]); Check("ray-near-parallel-no-overflow", almostParallel.Raycast(V(-4), new(1, S, 0), 4 * S) is null);
        Check("overlap-sphere-and-box", world.OverlapSphere(V(4, 2), S).SequenceEqual(new uint[] { 7, 11 }));
        Check("overlap-floor", world.OverlapSphere(new(0, S / 2, 0), S).SequenceEqual(new uint[] { 0 }));
        Check("overlap-miss", world.OverlapSphere(V(10, 10), S).Length == 0);
        AtomicReject("ray-invalid-direction", world, () => world.Raycast(default, V(2), S), "PHYSICS_QUERY_BOUNDS");
        AtomicReject("overlap-invalid-radius", world, () => world.OverlapSphere(default, S * 9), "PHYSICS_QUERY_BOUNDS");
        Check("queries-read-only", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void Digest(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32);
    private static int FirstContactOffset(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes)); reader.ReadBytes(8); reader.ReadInt32(); reader.ReadString(); reader.ReadInt64(); reader.ReadBytes(24 + 1 + 24);
        int bodies = reader.ReadInt32(); reader.ReadBytes(bodies * 84); int boxes = reader.ReadInt32(); reader.ReadBytes(boxes * 68); reader.ReadInt32(); return checked((int)reader.BaseStream.Position);
    }
    private static int FirstBodyOffset(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes)); reader.ReadBytes(8); reader.ReadInt32(); reader.ReadString(); reader.ReadInt64(); reader.ReadBytes(24 + 1 + 24); reader.ReadInt32(); return checked((int)reader.BaseStream.Position);
    }
    private static void WriteReport(string path, string? failure)
    {
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true }); writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure); writer.WriteNumber("processId", Environment.ProcessId); writer.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT"); writer.WriteString("rid", RuntimeInformation.RuntimeIdentifier); writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString()); writer.WriteString("contract", DeterministicPhysicsWorld.Contract); writer.WriteString("numericContract", Fix64.ContractId); writer.WriteNumber("traceTicks", Trace.Count);
        writer.WriteStartArray("checks"); foreach (var item in Checks) { writer.WriteStartObject(); writer.WriteString("name", item.Name); writer.WriteBoolean("passed", item.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteStartArray("observations"); foreach (var item in Observations) { writer.WriteStartObject(); writer.WriteString("scenario", item.Scenario); writer.WriteNumber("wallMilliseconds", item.Milliseconds); writer.WriteNumber("allocatedBytes", item.Allocation); writer.WriteNumber("maximumResidualPenetrationRaw", item.Penetration); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
    }
}
