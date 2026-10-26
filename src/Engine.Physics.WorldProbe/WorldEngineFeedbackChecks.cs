using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.WorldProbe;

// Focused managed diagnostic. Private helpers are resolved once into delegates;
// the same executable can run with the frozen predecessor or candidate DLLs.
internal static class WorldEngineFeedbackChecks
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private delegate long Metric(ContactBody a, ContactBody b, RigidContact c, PhysicsVector3 x, PhysicsVector3 y);
    private delegate long Diagonal(ContactBody a, ContactBody b, RigidContact c, PhysicsVector3 d);
    private readonly record struct MetricInput(string Label, ContactBody A, ContactBody B, RigidContact Contact, PhysicsVector3 Direction);
    private readonly record struct Sample(double Milliseconds, long Allocated, int Gen0, int Gen1, int Gen2, ulong Checksum);
    private readonly record struct WorldCoverage(int Suffixes, int FrictionEvents, int CachedFrictionRows, int WarmContactTicks, int BodyPairFrictionEvents, int BodyPairCachedFrictionRows);
    private static readonly Metric OldMetric = typeof(RigidFrictionSolver).GetMethod("Metric", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Metric>();
    private static readonly Diagonal? NewDiagonal = typeof(RigidFrictionSolver).GetMethod("MetricDiagonal", BindingFlags.Static | BindingFlags.NonPublic)?.CreateDelegate<Diagonal>();
    private static readonly Func<ulong, long> GrainRoot = Type.GetType("Engine.Physics.Grains.GrainVector, Engine.Physics", throwOnError: true)!
        .GetMethod("Root", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Func<ulong, long>>();
    private static readonly Func<ulong, long>? SmallRoot = typeof(PhysicsMath).GetMethod("SqrtNearestUInt64", BindingFlags.Static | BindingFlags.NonPublic)?.CreateDelegate<Func<ulong, long>>();

    private static long TrialMetric(MetricInput input) => NewDiagonal is null
        ? OldMetric(input.A, input.B, input.Contact, input.Direction, input.Direction)
        : NewDiagonal(input.A, input.B, input.Contact, input.Direction);
    private static string Raw(UInt128 value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Outcome(Func<long> compute)
    {
        try { return "value:" + compute().ToString(CultureInfo.InvariantCulture); }
        catch (Exception error)
        {
            while (error is TargetInvocationException reflection && reflection.InnerException is Exception inner) error = inner;
            return error.GetType().Name + (error is RigidBodyException rigid ? ":" + rigid.Code : "");
        }
    }
    private static void Append(IncrementalHash hash, string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));
    private static string Finish(IncrementalHash hash) => Convert.ToHexStringLower(hash.GetHashAndReset());

    // Independent arbitrary-precision binary search, then compare the squared
    // half-root threshold with 4*n. No floating hint or Newton recurrence.
    private static long RootOracle(UInt128 raw)
    {
        BigInteger value = BigInteger.Parse(Raw(raw), CultureInfo.InvariantCulture);
        if (value.IsZero) return 0;
        BigInteger low = 0, high = BigInteger.One << (int)((value.GetBitLength() + 1) / 2);
        while (low + 1 < high)
        {
            BigInteger middle = (low + high) / 2;
            if (middle * middle <= value) low = middle; else high = middle;
        }
        if (high * high == value) low = high;
        BigInteger doubledHalf = 2 * low + 1;
        if (4 * value > doubledHalf * doubledHalf) low++;
        return checked((long)low);
    }
    private static IEnumerable<UInt128> RootCases()
    {
        for (uint value = 0; value < 65536; value++) yield return value;
        ulong[] roots = [0, 1, 2, 3, 7, 15, 255, 256, 65535, 65536, uint.MaxValue - 1UL, uint.MaxValue,
            1UL << 32, (1UL << 32) + 1, (1UL << 48) - 1, 1UL << 48, (ulong)long.MaxValue - 1, (ulong)long.MaxValue, 1UL << 63, ulong.MaxValue - 1, ulong.MaxValue];
        foreach (ulong root in roots)
        {
            BigInteger r = root, square = r * r;
            foreach (BigInteger center in new[] { square - r, square, square + r })
                foreach (int offset in new[] { -1, 0, 1 })
                {
                    BigInteger value = center + offset;
                    if (value >= 0 && value <= BigInteger.Parse(Raw(UInt128.MaxValue), CultureInfo.InvariantCulture))
                        yield return UInt128.Parse(value.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                }
        }
        foreach (UInt128 value in new UInt128[] { ulong.MaxValue - 1, ulong.MaxValue, (UInt128)1 << 64,
            ((UInt128)1 << 64) + 1, ((UInt128)1 << 127) - 1, (UInt128)1 << 127, UInt128.MaxValue - 1, UInt128.MaxValue }) yield return value;
        ulong random = 0xa28659df73c401eb;
        ulong Next() { random ^= random << 13; random ^= random >> 7; random ^= random << 17; return random; }
        for (int i = 0; i < 1024; i++)
        {
            yield return Next();
            yield return ((UInt128)Next() << 64) | Next();
        }
    }
    private static PhysicsQuaternion Rotation(long sign = 1)
    {
        var q = new PhysicsQuaternion(sign * S / 4, S / 5, sign * S / 7, S);
        Program.Require(q.TryNormalize(out q), "feedback-rotation-normalize"); return q.Canonicalize();
    }
    private static ContactBody Body(uint id, RigidShape shape, bool geometry, long mass, PhysicsVector3 position, bool isStatic = false)
    {
        var dimensions = shape == RigidShape.Box ? new PhysicsVector3(S / 2, S / 4, S / 8) : new PhysicsVector3(S / 4, 0, 0);
        if (geometry) return RigidShapeMassProperties.CreateBody(id, mass,
            shape == RigidShape.Box ? RigidGeometry.Box(dimensions) : RigidGeometry.Sphere(dimensions.XRaw), position, orientation: Rotation(), isStatic: isStatic);
        return new(new(new(id, shape, mass, dimensions), position, default, Rotation(), default), isStatic);
    }
    private static MetricInput[] MetricCases()
    {
        var bodies = new[] { Body(17, RigidShape.Box, false, 2 * S, new(-S / 7, S / 11, S / 13)),
            Body(37, RigidShape.Box, true, 3 * S, new(S / 5, -S / 17, S / 19)),
            Body(57, RigidShape.Sphere, false, 4 * S, new(S / 3, S / 23, -S / 29)),
            Body(77, RigidShape.Sphere, true, S, new(-S / 31, S / 37, S / 41)) };
        var allBodies = bodies.Concat(bodies.Select(body => body with { IsStatic = true })).ToArray();
        var directions = new PhysicsVector3[] { default, PhysicsVector3.UnitX, -PhysicsVector3.UnitX, PhysicsVector3.UnitY,
            PhysicsVector3.UnitZ, new(S / 3, -S / 5, S / 7), new(1, -2, 3), new(long.MaxValue, 0, 0), new(long.MaxValue, long.MinValue, long.MaxValue) };
        var points = new PhysicsVector3[] { default, new(S / 2, -S / 3, S / 4), new(-2 * S, 3 * S, -4 * S), new(long.MaxValue, long.MinValue, long.MaxValue) };
        var result = new List<MetricInput>();
        foreach (ContactBody a in allBodies) foreach (ContactBody b in allBodies) foreach (PhysicsVector3 d in directions) foreach (PhysicsVector3 p in points)
            result.Add(new("raw-geometry-static-direction", a, b, new(a.State.Definition.Id, b.State.Definition.Id, 1, p, PhysicsVector3.UnitY, 0), d));
        ContactBody first = bodies[0], second = bodies[2];
        void Add(string label, ContactBody a, ContactBody b, PhysicsVector3 p, PhysicsVector3 d)
            => result.Add(new(label, a, b, new(a.State.Definition.Id, b.State.Definition.Id, 1, p, PhysicsVector3.UnitY, 0), d));
        Add("arm-subtract-overflow", first with { State = first.State with { Position = new(long.MinValue, 0, 0) } }, second, new(long.MaxValue, 0, 0), PhysicsVector3.UnitY);
        ContactBody centeredA = first with { State = first.State with { Position = default } }, centeredB = second with { State = second.State with { Position = default } };
        Add("cross-round-overflow", centeredA, centeredB, new(long.MaxValue, 0, 0), new(0, long.MaxValue, 0));
        Add("cross-accumulator-overflow", centeredA, centeredB, new(long.MaxValue, long.MaxValue, long.MaxValue), new(long.MaxValue, -long.MaxValue, long.MaxValue));
        Add("mass-zero", first with { State = first.State with { Definition = first.State.Definition with { MassRaw = 0 } } }, second, default, PhysicsVector3.UnitY);
        Add("inverse-mass-overflow", first with { State = first.State with { Definition = first.State.Definition with { MassRaw = 1 } } }, second, default, PhysicsVector3.UnitY);
        Add("raw-inertia-invalid-dimensions", first with { State = first.State with { Definition = first.State.Definition with { Dimensions = new(long.MaxValue, long.MaxValue, long.MaxValue) } } }, second, default, PhysicsVector3.UnitY);
        Add("geometry-inertia-overflow", bodies[1], second, new(8 * S, 8 * S, 8 * S), new(long.MaxValue / 64, long.MaxValue / 128, long.MaxValue / 256));
        return result.ToArray();
    }
    internal static void Verify(Utf8JsonWriter writer)
    {
        var authority = new SortedDictionary<string, string>(StringComparer.Ordinal);
        int roots = 0, narrow = 0, rootOverflow = 0;
        using var inputHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var resultHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (UInt128 value in RootCases())
        {
            string expected = Outcome(() => RootOracle(value));
            Program.Require(Outcome(() => PhysicsMath.SqrtNearest(value)) == expected, "feedback-root-oracle-" + Raw(value));
            if (value <= ulong.MaxValue)
            {
                Program.Require(Outcome(() => GrainRoot((ulong)value)) == expected, "feedback-grain-root-oracle-" + Raw(value));
                if (SmallRoot is not null) Program.Require(Outcome(() => SmallRoot((ulong)value)) == expected, "feedback-shared-root-oracle-" + Raw(value));
                narrow++;
            }
            if (expected == "OverflowException") rootOverflow++;
            roots++; Append(inputHash, Raw(value)); Append(resultHash, Raw(value) + "|" + expected);
        }
        foreach (long negative in new[] { long.MinValue, -S, -1 })
            Program.Require(Outcome(() => PhysicsMath.Sqrt(Fix64.FromRaw(negative)).Raw) == "ArgumentOutOfRangeException", "feedback-negative-fixed-root-refusal");
        Program.Require(roots > 65536 && narrow > 65536 && rootOverflow > 0, "feedback-root-corpus-covers-narrow-wide-overflow");
        authority["root/input"] = Finish(inputHash); authority["root/results"] = Finish(resultHash);
        writer.WriteNumber("rootCases", roots); writer.WriteNumber("narrowRootCases", narrow); writer.WriteNumber("overflowRootCases", rootOverflow);
        var metricInputs = MetricCases(); var outcomes = new SortedDictionary<string, int>(StringComparer.Ordinal); var focusedOutcomes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var metricCorpus = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var metricResults = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (MetricInput input in metricInputs)
        {
            string expected = Outcome(() => OldMetric(input.A, input.B, input.Contact, input.Direction, input.Direction));
            Program.Require(Outcome(() => TrialMetric(input)) == expected, "feedback-diagonal-reference-" + input.Label);
            string kind = expected.StartsWith("value:", StringComparison.Ordinal) ? "value" : expected;
            outcomes[kind] = outcomes.GetValueOrDefault(kind) + 1;
            if (input.Label != "raw-geometry-static-direction") focusedOutcomes[input.Label] = expected;
            Append(metricCorpus, input.Label + "|" + Program.Hash(MetricBytes(input)));
            Append(metricResults, input.Label + "|" + expected);
        }
        Program.Require(outcomes.GetValueOrDefault("value") > 0 && outcomes.GetValueOrDefault("OverflowException") > 0, "feedback-diagonal-valid-and-overflow-cases");
        authority["metric/input"] = Finish(metricCorpus); authority["metric/results"] = Finish(metricResults);
        writer.WriteNumber("metricCases", metricInputs.Length); writer.WriteBoolean("newDiagonalLinked", NewDiagonal is not null); writer.WriteBoolean("sharedSmallRootLinked", SmallRoot is not null);
        writer.WriteStartObject("metricOutcomeCounts"); foreach (var pair in outcomes) writer.WriteNumber(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteStartObject("focusedMetricOutcomes"); foreach (var pair in focusedOutcomes) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        var coverage = new List<WorldCoverage>();
        writer.WriteStartArray("worlds");
        foreach (var fixture in Worlds()) coverage.Add(VerifyWorld(writer, fixture.Name, fixture.World, authority));
        writer.WriteEndArray();
        Program.Require(coverage.Count == 4 && coverage.Sum(c => c.Suffixes) == 4, "feedback-all-four-worlds32-and-load-fork16-suffix-coverage");
        Program.Require(coverage.Sum(c => c.FrictionEvents) > 0 && coverage.Sum(c => c.CachedFrictionRows) > 0
            && coverage.Sum(c => c.WarmContactTicks) > 0, "feedback-actual-nonzero-friction-warm-cache-coverage");
        Program.Require(coverage.Sum(c => c.BodyPairFrictionEvents) > 0 && coverage.Sum(c => c.BodyPairCachedFrictionRows) > 0,
            "feedback-actual-body-body-nonzero-friction-cache-coverage");
        writer.WriteStartObject("authorityHashes"); foreach (var pair in authority) writer.WriteString(pair.Key, pair.Value); writer.WriteEndObject();
        writer.WriteString("scope", "Focused CoreCLR diagnostic: independent BigInteger binary-search nearest-root oracle, exact predecessor Metric(d,d) results and first exception types, bounded ordinary raw/Geometry rotated friction, body/body contacts and ball-socket contacts. Each accepted Tick retains full Save, event, complete numeric Body/Contact and serial job-stat hashes. Actual nonzero friction events/cache rows, warm contacts, body/body friction and all four worlds32 with exact midpoint Load/Fork16 suffixes are required. Any observed quality refusals retain accepted Save/Body/Contact/stat state and repeat the same refusal. No bounds or solver settings are changed; no GPU, NativeAOT or general performance certification.");
    }
    private static byte[] Binary(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true); write(writer); writer.Flush(); return stream.ToArray();
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void WriteBody(BinaryWriter writer, ContactBody body)
    {
        var s = body.State; writer.Write(s.Definition.Id); writer.Write((uint)s.Definition.Shape); writer.Write(s.Definition.MassRaw); Vector(writer, s.Definition.Dimensions);
        Vector(writer, s.Position); Vector(writer, s.Velocity); writer.Write(s.Orientation.XRaw); writer.Write(s.Orientation.YRaw); writer.Write(s.Orientation.ZRaw); writer.Write(s.Orientation.WRaw);
        Vector(writer, s.AngularMomentum); writer.Write(body.IsStatic); writer.Write(body.IsKinematic); writer.Write(body.Geometry is not null);
        if (body.Geometry is { } geometry) { writer.Write((uint)geometry.ShapeKind); Vector(writer, geometry.Dimensions); }
    }
    private static void WriteContact(BinaryWriter writer, RigidContact contact)
    {
        writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.FeatureId); Vector(writer, contact.Point); Vector(writer, contact.Normal);
        writer.Write(contact.PenetrationRaw); writer.Write(contact.ChildA); writer.Write(contact.ChildB);
    }
    private static byte[] MetricBytes(MetricInput input) => Binary(writer => { WriteBody(writer, input.A); WriteBody(writer, input.B); WriteContact(writer, input.Contact); Vector(writer, input.Direction); });
    private static byte[] Bodies(RigidDynamicsWorld world) => Binary(writer => { var rows = world.Bodies; writer.Write(rows.Length); foreach (var row in rows) WriteBody(writer, row); });
    private static byte[] Contacts(RigidDynamicsWorld world) => Binary(writer => { var rows = world.Contacts; writer.Write(rows.Length); foreach (var row in rows) WriteContact(writer, row); });
    private static string Statistics(RigidDynamicsWorld world) => string.Join("|", typeof(RigidSolverJobStatistics).GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal)
        .Select(p => p.Name + ":" + Convert.ToString(p.GetValue(world.LastSolverJobStatistics), CultureInfo.InvariantCulture)));
    private static string SnapshotDigest(RigidDynamicsWorld world) => Program.Hash(Binary(writer =>
    { byte[] save = world.Save(), bodies = Bodies(world), contacts = Contacts(world); writer.Write(save.Length); writer.Write(save); writer.Write(bodies.Length); writer.Write(bodies); writer.Write(contacts.Length); writer.Write(contacts); }));
    private static IEnumerable<(string Name, RigidDynamicsWorld World)> Worlds()
    {
        foreach (RigidShape shape in new[] { RigidShape.Box, RigidShape.Sphere })
        {
            ContactBody body = Body(17, shape, false, 2 * S, default);
            long height = -RigidCollision.Bounds(body.State).Min.YRaw;
            body = body with { State = body.State with { Position = new(0, height, 0), Velocity = new(S / 64, 0, S / 96), AngularMomentum = new(S / 4096, S / 6144, S / 8192) } };
            yield return ("raw-" + shape.ToString().ToLowerInvariant() + "-rotated-friction", new([body], [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2)));
        }
        var first = Body(17, RigidShape.Sphere, true, 2 * S, new(0, S / 4, 0));
        var second = Body(37, RigidShape.Sphere, true, 3 * S, new(0, 3 * S / 4 - RigidContactWorld.SlopRaw / 4, 0));
        first = first with { State = first.State with { Velocity = new(S / 256, 0, S / 64) } };
        second = second with { State = second.State with { Velocity = new(-S / 256, 0, -S / 96) } };
        var pair = new RigidDynamicsWorld([first, second], [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2));
        Program.Require(pair.Contacts.Any(c => c.BodyA == 17 && c.BodyB == 37), "feedback-real-body-body-contact");
        yield return ("geometry-unequalmass-body-body-plane", pair);
        var boxes = Enumerable.Range(0, 4).Select(i => RigidShapeMassProperties.CreateBody((uint)(17 + i * 20), S,
            RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(i * S, S / 8, 0), velocity: new(S / 128, 0, S / 256))).ToArray();
        var joints = Enumerable.Range(0, 2).Select(i => new JointDefinition((uint)i + 1, JointKind.BallSocket, boxes[2 * i].State.Definition.Id,
            boxes[2 * i + 1].State.Definition.Id, new(S / 2, 0, 0), new(-S / 2, 0, 0), default, default, default, default)).ToArray();
        yield return ("ordinary-joint-contact", new(boxes, [new(Floor, PhysicsVector3.UnitY, 0)], new(new(0, -S, 0), FrictionRaw: S / 2), joints: joints));
    }
    private static WorldCoverage VerifyWorld(Utf8JsonWriter writer, string name, RigidDynamicsWorld world, SortedDictionary<string, string> hashes)
    {
        byte[] initial = world.Save(); hashes[name + "/initial"] = Program.Hash(initial); string? refusal = null; int accepted = 0;
        int frictionEvents = 0, cachedFrictionRows = 0, warmContactTicks = 0, bodyPairFrictionEvents = 0, bodyPairCachedFrictionRows = 0;
        var snapshots = new string[32]; var eventHashes = new string[32]; byte[]? midpoint = null;
        for (int tick = 0; tick < 32; tick++)
        {
            string before = SnapshotDigest(world), statsBefore = Statistics(world); DynamicsStepResult result;
            try { result = world.Step(); }
            catch (RigidBodyException error) when (error.Code is "DYNAMICS_CONTACT_RESIDUAL" or "DYNAMICS_JOINT_RESIDUAL" or "DYNAMICS_DEEP_OVERLAP")
            {
                refusal = error.Code;
                Program.Require(SnapshotDigest(world) == before && Statistics(world) == statsBefore, "feedback-world-refusal-atomic-" + name);
                string? retry = null; try { world.Step(); } catch (RigidBodyException again) { retry = again.Code; }
                Program.Require(retry == refusal && SnapshotDigest(world) == before && Statistics(world) == statsBefore, "feedback-world-refusal-retry-" + name);
                hashes[name + "/refusal"] = refusal; hashes[name + "/refusedSnapshot"] = before; break;
            }
            accepted++; snapshots[tick] = SnapshotDigest(world); eventHashes[tick] = Program.Hash(Program.Events(result));
            frictionEvents += result.Events.Count(e => e.TangentImpulse != default);
            bodyPairFrictionEvents += result.Events.Count(e => e.Contact.BodyA == 17 && e.Contact.BodyB == 37 && e.TangentImpulse != default);
            PersistentContact[] cache = world.ContactCache;
            cachedFrictionRows += cache.Count(c => c.TangentImpulse != default);
            bodyPairCachedFrictionRows += cache.Count(c => c.BodyA == 17 && c.BodyB == 37 && c.TangentImpulse != default);
            if (result.WarmContactCount > 0) warmContactTicks++;
            string prefix = name + "/tick" + (tick + 1);
            hashes[prefix + "/save"] = Program.Hash(world.Save()); hashes[prefix + "/bodies"] = Program.Hash(Bodies(world));
            hashes[prefix + "/contacts"] = Program.Hash(Contacts(world)); hashes[prefix + "/events"] = eventHashes[tick];
            hashes[prefix + "/jobStats"] = Program.Hash(Encoding.UTF8.GetBytes(Statistics(world)));
            if (tick == 15) midpoint = world.Save();
        }
        bool suffixVerified = false;
        if (accepted == 32 && midpoint is not null)
        {
            var loaded = RigidDynamicsWorld.Load(midpoint); var fork = loaded.Fork(); string parent = SnapshotDigest(loaded);
            for (int tick = 16; tick < 32; tick++)
            {
                var result = fork.Step(); Program.Require(SnapshotDigest(fork) == snapshots[tick] && Program.Hash(Program.Events(result)) == eventHashes[tick], "feedback-world-fork-suffix-" + name);
                Program.Require(SnapshotDigest(loaded) == parent, "feedback-world-fork-parent-held-" + name);
            }
            for (int tick = 16; tick < 32; tick++)
            {
                var result = loaded.Step(); Program.Require(SnapshotDigest(loaded) == snapshots[tick] && Program.Hash(Program.Events(result)) == eventHashes[tick], "feedback-world-load-suffix-" + name);
            }
            suffixVerified = true;
        }
        Program.Require(accepted > 0, "feedback-world-accepted-prefix-" + name);
        writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteNumber("acceptedTicks", accepted); writer.WriteString("qualityRefusal", refusal); writer.WriteBoolean("loadAndForkSuffixVerified", suffixVerified);
        writer.WriteNumber("nonzeroFrictionEvents", frictionEvents); writer.WriteNumber("nonzeroCachedFrictionRows", cachedFrictionRows); writer.WriteNumber("warmContactTicks", warmContactTicks);
        writer.WriteNumber("bodyPairNonzeroFrictionEvents", bodyPairFrictionEvents); writer.WriteNumber("bodyPairNonzeroCachedFrictionRows", bodyPairCachedFrictionRows); writer.WriteEndObject();
        return new(suffixVerified ? 1 : 0, frictionEvents, cachedFrictionRows, warmContactTicks, bodyPairFrictionEvents, bodyPairCachedFrictionRows);
    }
    private static UInt128[] CostRoots(bool wide)
    {
        var values = new List<UInt128>();
        foreach (ulong root in new ulong[] { 1, 7, 65535, 65536, 1_000_003, 65_536_000, uint.MaxValue - 1, uint.MaxValue })
        {
            UInt128 square = (UInt128)root * root; values.Add(square - root + 1); values.Add(square); values.Add(square + root);
        }
        if (wide) values.AddRange(new UInt128[] { (UInt128)1 << 64, ((UInt128)1 << 64) + (UInt128)S, (UInt128)1 << 80, ((UInt128)1 << 96) - 1,
            ((UInt128)1 << 120) + 17, (UInt128)long.MaxValue * (UInt128)long.MaxValue });
        return values.ToArray();
    }
    internal static void Measure(Utf8JsonWriter writer)
    {
        const int warm = 10_000, samples = 32, repeats = 1024;
        writer.WriteNumber("kernelWarmCalls", warm); writer.WriteNumber("kernelSamples", samples); writer.WriteNumber("kernelRepeatsPerSample", repeats);
        writer.WriteBoolean("newDiagonalLinked", NewDiagonal is not null); writer.WriteBoolean("sharedSmallRootLinked", SmallRoot is not null);
        writer.WriteStartArray("kernelWindows");
        foreach (bool wide in new[] { false, true })
        {
            UInt128[] values = CostRoots(wide); ulong sink = 0;
            for (int i = 0; i < warm; i++) sink = unchecked(sink + (ulong)PhysicsMath.SqrtNearest(values[i % values.Length]));
            ulong Run()
            {
                ulong checksum = 0; for (int repeat = 0; repeat < repeats; repeat++) foreach (UInt128 value in values) checksum = unchecked(checksum + (ulong)PhysicsMath.SqrtNearest(value)); return checksum;
            }
            using var corpus = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); using var expected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            ulong expectedSum = 0;
            foreach (UInt128 value in values)
            {
                long root = RootOracle(value); Append(corpus, Raw(value)); Append(expected, Raw(value) + "|" + root.ToString(CultureInfo.InvariantCulture));
                expectedSum = unchecked(expectedSum + (ulong)root * repeats);
            }
            Sample[] measured = Collect(Run, samples); Program.Require(measured.All(s => s.Checksum == expectedSum), "feedback-sqrt-cost-oracle-checksum");
            WriteWindow(writer, wide ? "sqrt-mixed-UInt128" : "sqrt-UInt64", values.Length * repeats, Finish(corpus), Finish(expected), measured, sink);
        }
        var metrics = MetricCases().Where(input => input.Contact.Point == new PhysicsVector3(S / 2, -S / 3, S / 4)
            && (input.Direction == PhysicsVector3.UnitX || input.Direction == PhysicsVector3.UnitY)
            && input.Label == "raw-geometry-static-direction" && input.A.State.Definition.Id != input.B.State.Definition.Id
            && !input.A.IsStatic && !input.B.IsStatic).Take(16).ToArray();
        Program.Require(metrics.Length == 16, "feedback-metric-cost16"); ulong metricSink = 0;
        for (int i = 0; i < warm; i++) metricSink = unchecked(metricSink + (ulong)TrialMetric(metrics[i % metrics.Length]));
        ulong MetricRun()
        { ulong checksum = 0; for (int repeat = 0; repeat < repeats; repeat++) foreach (MetricInput input in metrics) checksum = unchecked(checksum + (ulong)TrialMetric(input)); return checksum; }
        using var metricCorpus = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); using var metricExpected = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        ulong metricExpectedSum = 0;
        foreach (MetricInput input in metrics)
        {
            long result = OldMetric(input.A, input.B, input.Contact, input.Direction, input.Direction);
            Program.Require(TrialMetric(input) == result, "feedback-metric-cost-reference");
            Append(metricCorpus, Program.Hash(MetricBytes(input))); Append(metricExpected, result.ToString(CultureInfo.InvariantCulture));
            metricExpectedSum = unchecked(metricExpectedSum + (ulong)result * repeats);
        }
        Sample[] metricSamples = Collect(MetricRun, samples); Program.Require(metricSamples.All(s => s.Checksum == metricExpectedSum), "feedback-metric-cost-reference-checksum");
        WriteWindow(writer, "friction-diagonal", metrics.Length * repeats, Finish(metricCorpus), Finish(metricExpected), metricSamples, metricSink);
        writer.WriteEndArray(); writer.WriteStartArray("worldWindows");
        foreach (var fixture in Worlds()) MeasureWorld(writer, fixture.Name, fixture.World);
        writer.WriteEndArray();
        writer.WriteString("scope", "Fixed small operand kernels, delegate binding/corpus/oracle/hash/JSON outside timing, 10,000 warm calls then 32 bounded samples. Ordinary representative worlds warm8/measured16, whole Step only; Save/getters/hash and untimed replay outside clocks. Natural GC/JIT, no forced GC, CPU affinity or priority. These synthetic operands are not a captured phase distribution; local timing cannot prove whole-rice gains, 64Hz, GPU, NativeAOT or cross-CPU performance.");
    }
    internal static void MeasurePaired(Utf8JsonWriter writer)
    {
        const int warm = 10_000, pairs = 32, repeats = 1024;
        // Bind both old and new signatures once. Neither timed loop dispatches
        // through TrialMetric or the optional-helper conditional.
        Metric baseline = OldMetric;
        Diagonal candidate = NewDiagonal ?? throw new InvalidOperationException("feedback-paired-new-diagonal-required");
        var inputs = MetricCases().Where(input => input.Contact.Point == new PhysicsVector3(S / 2, -S / 3, S / 4)
            && (input.Direction == PhysicsVector3.UnitX || input.Direction == PhysicsVector3.UnitY)
            && input.Label == "raw-geometry-static-direction" && input.A.State.Definition.Id != input.B.State.Definition.Id
            && !input.A.IsStatic && !input.B.IsStatic).Take(16).ToArray();
        Program.Require(inputs.Length == 16, "feedback-paired-metric-cost16");
        using var corpus = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var results = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        ulong expected = 0, baselineWarm = 0, candidateWarm = 0;
        foreach (MetricInput input in inputs)
        {
            long oldValue = baseline(input.A, input.B, input.Contact, input.Direction, input.Direction);
            Program.Require(candidate(input.A, input.B, input.Contact, input.Direction) == oldValue, "feedback-paired-result-reference");
            Append(corpus, Program.Hash(MetricBytes(input))); Append(results, oldValue.ToString(CultureInfo.InvariantCulture));
            expected = unchecked(expected + (ulong)oldValue * repeats);
        }
        for (int i = 0; i < warm; i++)
        {
            MetricInput input = inputs[i % inputs.Length]; long oldValue, newValue;
            if ((i & 1) == 0)
            {
                oldValue = baseline(input.A, input.B, input.Contact, input.Direction, input.Direction);
                newValue = candidate(input.A, input.B, input.Contact, input.Direction);
            }
            else
            {
                newValue = candidate(input.A, input.B, input.Contact, input.Direction);
                oldValue = baseline(input.A, input.B, input.Contact, input.Direction, input.Direction);
            }
            baselineWarm = unchecked(baselineWarm + (ulong)oldValue); candidateWarm = unchecked(candidateWarm + (ulong)newValue);
        }
        Program.Require(baselineWarm == candidateWarm, "feedback-paired-warm-checksum");
        ulong OldRun()
        {
            ulong checksum = 0;
            for (int repeat = 0; repeat < repeats; repeat++) foreach (MetricInput input in inputs)
                checksum = unchecked(checksum + (ulong)baseline(input.A, input.B, input.Contact, input.Direction, input.Direction));
            return checksum;
        }
        ulong NewRun()
        {
            ulong checksum = 0;
            for (int repeat = 0; repeat < repeats; repeat++) foreach (MetricInput input in inputs)
                checksum = unchecked(checksum + (ulong)candidate(input.A, input.B, input.Contact, input.Direction));
            return checksum;
        }
        var oldSamples = new Sample[pairs]; var newSamples = new Sample[pairs];
        for (int pair = 0; pair < pairs; pair++)
        {
            if ((pair & 1) == 0) { oldSamples[pair] = CollectOne(OldRun); newSamples[pair] = CollectOne(NewRun); }
            else { newSamples[pair] = CollectOne(NewRun); oldSamples[pair] = CollectOne(OldRun); }
            Program.Require(oldSamples[pair].Checksum == expected && newSamples[pair].Checksum == expected, "feedback-paired-measured-checksum");
        }
        writer.WriteNumber("warmCallsPerVariant", warm); writer.WriteNumber("pairCount", pairs); writer.WriteNumber("operandCount", inputs.Length);
        writer.WriteNumber("repeatsPerSample", repeats); writer.WriteNumber("callsPerSample", inputs.Length * repeats);
        writer.WriteString("inputSha256", Finish(corpus)); writer.WriteString("resultSha256", Finish(results));
        writer.WriteNumber("expectedSampleChecksum", expected); writer.WriteNumber("baselineWarmChecksum", baselineWarm); writer.WriteNumber("candidateWarmChecksum", candidateWarm);
        writer.WriteStartObject("baseline"); Aggregate(writer, oldSamples); writer.WriteEndObject();
        writer.WriteStartObject("candidate"); Aggregate(writer, newSamples); writer.WriteEndObject();
        writer.WriteStartArray("pairedSamples");
        for (int pair = 0; pair < pairs; pair++)
        {
            writer.WriteStartObject(); writer.WriteNumber("pair", pair); writer.WriteString("order", (pair & 1) == 0 ? "baseline-candidate" : "candidate-baseline");
            writer.WriteNumber("baselineMilliseconds", oldSamples[pair].Milliseconds); writer.WriteNumber("candidateMilliseconds", newSamples[pair].Milliseconds);
            writer.WriteNumber("candidateMinusBaselineMilliseconds", newSamples[pair].Milliseconds - oldSamples[pair].Milliseconds); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteString("scope", "One candidate assembly in one CoreCLR process: unchanged old Metric(d,d) versus private MetricDiagonal, separately bound typed delegates and symmetric loop wrappers. Same fixed16 operand corpus/repeats1024, 10,000 warm calls each and 32 pairs with alternating precedence. All values/checksums and input/output hashes agree; oracle, reflection, serialization and hashes are outside clocks. Current-thread allocation and natural collection counts retained for every sample. This diagnostic reduces separate-process, chronology and optional-dispatch effects; it does not eliminate scheduler/JIT variation or prove whole-World/rice, 64Hz, GPU, NativeAOT or cross-CPU gains. Original separate-process results remain separate artifacts.");
    }
    private static Sample CollectOne(Func<ulong> action)
    {
        long allocated = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long clock = Stopwatch.GetTimestamp(); ulong checksum = action(); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        return new(elapsed, GC.GetAllocatedBytesForCurrentThread() - allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, checksum);
    }
    private static Sample[] Collect(Func<ulong> action, int count)
    {
        var samples = new Sample[count];
        for (int i = 0; i < count; i++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long clock = Stopwatch.GetTimestamp(); ulong checksum = action(); double elapsed = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
            samples[i] = new(elapsed, GC.GetAllocatedBytesForCurrentThread() - allocated, GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2, checksum);
        }
        return samples;
    }
    private static void WriteWindow(Utf8JsonWriter writer, string name, int calls, string corpus, string expected, Sample[] samples, ulong warmSink)
    {
        writer.WriteStartObject(); writer.WriteString("workload", name); writer.WriteNumber("callsPerSample", calls); writer.WriteString("inputSha256", corpus); writer.WriteString("resultSha256", expected); writer.WriteNumber("warmChecksum", warmSink);
        Aggregate(writer, samples); writer.WriteEndObject();
    }
    private static void Aggregate(Utf8JsonWriter writer, Sample[] samples)
    {
        double[] times = samples.Select(s => s.Milliseconds).Order().ToArray(); writer.WriteNumber("meanMilliseconds", samples.Average(s => s.Milliseconds));
        writer.WriteNumber("medianMilliseconds", times[(times.Length - 1) / 2]); writer.WriteNumber("p95Milliseconds", times[(int)Math.Ceiling(.95 * times.Length) - 1]); writer.WriteNumber("maxMilliseconds", times[^1]);
        writer.WriteNumber("allocatedBytes", samples.Sum(s => s.Allocated)); writer.WriteStartArray("samples");
        foreach (Sample sample in samples)
        {
            writer.WriteStartObject(); writer.WriteNumber("wallMilliseconds", sample.Milliseconds); writer.WriteNumber("allocatedBytes", sample.Allocated);
            writer.WriteNumber("gen0", sample.Gen0); writer.WriteNumber("gen1", sample.Gen1); writer.WriteNumber("gen2", sample.Gen2); writer.WriteNumber("checksum", sample.Checksum); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static void MeasureWorld(Utf8JsonWriter writer, string name, RigidDynamicsWorld world)
    {
        byte[] initial = world.Save(); for (int i = 0; i < 8; i++) world.Step(); byte[] start = world.Save();
        ulong Run() { var result = world.Step(); return (ulong)result.Events.Length; }
        Sample[] samples = Collect(Run, 16); byte[] final = world.Save(); var replay = RigidDynamicsWorld.Load(initial);
        using var events = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); for (int i = 0; i < 24; i++) events.AppendData(Program.Events(replay.Step()));
        Program.Require(final.AsSpan().SequenceEqual(replay.Save()), "feedback-measured-world-replay-" + name);
        writer.WriteStartObject(); writer.WriteString("fixture", name); writer.WriteNumber("warmTicks", 8); writer.WriteNumber("measuredTicks", 16);
        writer.WriteString("initialSaveSha256", Program.Hash(initial)); writer.WriteString("startSaveSha256", Program.Hash(start)); writer.WriteString("finalSaveSha256", Program.Hash(final)); writer.WriteString("untimedEventTraceSha256", Finish(events));
        Aggregate(writer, samples); writer.WriteEndObject();
    }
}
