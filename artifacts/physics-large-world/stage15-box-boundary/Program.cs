using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

internal static class Program
{
    private const long S = Fix64.Scale;
    private const uint Floor = 1_000_000;
    private const int Ticks = 32;
    private sealed record Quality(int Tick, ContactBody[] OldBodies, ContactBody[] ModeBodies,
        double Position, uint PositionBody, double Rotation, uint RotationBody, long OldResidual, long FreshResidual,
        long Support, int NewPairs, bool NewBC, int Iterations, BigInteger OldEnergy, BigInteger ModeEnergy,
        double OldPotential, double ModePotential);
    private static readonly List<string> Checks = [];
    private static readonly List<Quality> Rows = [];
    private static readonly SortedDictionary<string, string> Hashes = new(StringComparer.Ordinal);
    private static void Check(bool valid, string name)
    { if (!valid) throw new InvalidOperationException(name); Checks.Add(name); }
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static RigidDynamicsWorld Fixture()
    {
        long b = S / 4 - S / 64;
        var geometry = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
        return new([
            RigidShapeMassProperties.CreateBody(1, S, geometry, new(0, S / 8, 0)),
            RigidShapeMassProperties.CreateBody(2, S, geometry, new(b, S / 8, 0)),
            RigidShapeMassProperties.CreateBody(3, S, geometry, new(b + S / 4 + S / 256, S / 8, 0), isStatic: true)
        ], [new(Floor, PhysicsVector3.UnitY, 0)], new(default, FrictionRaw: 0));
    }
    private static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount);
        writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length);
        foreach (var impulse in result.Events)
        {
            writer.Write(impulse.Substep); var contact = impulse.Contact;
            writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.ChildA); writer.Write(contact.ChildB); writer.Write(contact.FeatureId);
            Vector(contact.Point); Vector(contact.Normal); writer.Write(contact.PenetrationRaw);
            writer.Write(impulse.NormalImpulseRaw); Vector(impulse.TangentImpulse); writer.Write(impulse.Continuous); writer.Write(impulse.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var trigger in result.TriggerEvents)
        { writer.Write(trigger.Tick); writer.Write(trigger.Pair.ColliderA); writer.Write(trigger.Pair.ColliderB); writer.Write((uint)trigger.Kind); }
        writer.Flush(); return stream.ToArray();
    }
    private static BigInteger Dot(PhysicsVector3 a, PhysicsVector3 b)
        => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    private static BigInteger Kinetic(ContactBody[] bodies)
    {
        BigInteger sum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
            sum += body.State.Definition.MassRaw * Dot(body.State.Velocity, body.State.Velocity)
                + S * Dot(body.State.AngularMomentum, RigidContactSolver.AngularVelocity(body));
        return sum;
    }
    private static bool EnergyWithin(BigInteger oldEnergy, BigInteger modeEnergy, int bodies)
    {
        BigInteger scaleCubed = BigInteger.Pow(S, 3), delta = modeEnergy - oldEnergy;
        return oldEnergy * 100_000 >= bodies * 200 * scaleCubed
            ? delta * 100 <= oldEnergy : delta * 100_000 <= bodies * 2 * scaleCubed;
    }
    private static double Potential(ContactBody[] bodies, PhysicsVector3 gravity)
    {
        BigInteger sum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
            sum -= body.State.Definition.MassRaw * Dot(gravity, body.State.Position);
        return (double)sum / ((double)S * S * S);
    }
    private static double Rotation(PhysicsQuaternion a, PhysicsQuaternion b)
    {
        BigInteger dot = (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw + (BigInteger)a.WRaw * b.WRaw;
        BigInteger aa = (BigInteger)a.XRaw * a.XRaw + (BigInteger)a.YRaw * a.YRaw + (BigInteger)a.ZRaw * a.ZRaw + (BigInteger)a.WRaw * a.WRaw;
        BigInteger bb = (BigInteger)b.XRaw * b.XRaw + (BigInteger)b.YRaw * b.YRaw + (BigInteger)b.ZRaw * b.ZRaw + (BigInteger)b.WRaw * b.WRaw;
        double cosine = (double)BigInteger.Abs(dot) / Math.Sqrt((double)aa * (double)bb);
        return 2 * Math.Acos(Math.Clamp(cosine, 0, 1)) * 180 / Math.PI;
    }
    private static long Support(ContactBody[] bodies, RigidPlane[] planes)
    {
        long maximum = 0;
        foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
        {
            var dimensions = body.State.Definition.Dimensions; var rotation = body.State.Orientation.ToMatrix3();
            foreach (var plane in planes)
            for (int bits = 0; bits < 8; bits++)
            {
                var vertex = body.State.Position + rotation.Transform(new((bits & 1) != 0 ? dimensions.XRaw : -dimensions.XRaw,
                    (bits & 2) != 0 ? dimensions.YRaw : -dimensions.YRaw, (bits & 4) != 0 ? dimensions.ZRaw : -dimensions.ZRaw));
                maximum = Math.Max(maximum, plane.OffsetRaw - PhysicsVector3.Dot(plane.Normal, vertex).Raw);
            }
        }
        return maximum;
    }
    private static void Run()
    {
        var old = Fixture(); var mode = Fixture().WithConvergedBoxPosition16(); byte[] initial = mode.Save();
        Hashes["default/initial"] = Hash(old.Save()); Hashes["mode/initial"] = Hash(initial);
        var initialContacts = new RigidContactWorld(mode.Bodies, mode.Planes).Contacts;
        var priorPairs = initialContacts.Select(contact => (contact.BodyA, contact.BodyB)).ToHashSet();
        Check(initialContacts.Where(contact => contact.BodyA == 1 && contact.BodyB == 2).Select(contact => contact.PenetrationRaw).DefaultIfEmpty().Max() == S / 64,
            "setup-AB-overlap-Sover64");
        Check(!priorPairs.Contains((2u, 3u)), "setup-BC-gap-Sover256-no-pair");
        Check(mode.ConvergedBoxPosition16Enabled && initial.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(initial).Save()), "mode-initial-codec");
        var saves = new byte[Ticks][]; var events = new byte[Ticks][];
        for (int tick = 0; tick < Ticks; tick++)
        {
            var oldResult = old.Step(); var oldBodies = old.Bodies;
            long oldResidual = new RigidContactWorld(oldBodies, old.Planes).Contacts.Select(contact => contact.PenetrationRaw).DefaultIfEmpty().Max();
            Check(oldResidual <= S / 2048 && Support(oldBodies, old.Planes) <= S / 2048, "default-residual-support-tick" + tick);
            var result = mode.Step(); var bodies = mode.Bodies; var byId = oldBodies.ToDictionary(body => body.State.Definition.Id);
            BigInteger maximumPosition = 0; uint positionBody = 0, rotationBody = 0; double maximumRotation = 0; int dynamicCount = 0;
            foreach (var body in bodies.Where(body => !body.IsStatic && !body.IsKinematic))
            {
                dynamicCount++; var reference = byId[body.State.Definition.Id]; var delta = body.State.Position - reference.State.Position;
                BigInteger distance = Dot(delta, delta);
                if (distance > maximumPosition) { maximumPosition = distance; positionBody = body.State.Definition.Id; }
                double rotation = Rotation(body.State.Orientation, reference.State.Orientation);
                if (rotation > maximumRotation) { maximumRotation = rotation; rotationBody = body.State.Definition.Id; }
            }
            var fresh = new RigidContactWorld(bodies, mode.Planes).Contacts;
            long residual = fresh.Select(contact => contact.PenetrationRaw).DefaultIfEmpty().Max(); long support = Support(bodies, mode.Planes);
            var pairs = fresh.Select(contact => (contact.BodyA, contact.BodyB)).ToHashSet(); int newPairs = pairs.Count(pair => !priorPairs.Contains(pair));
            bool newBC = pairs.Contains((2u, 3u)) && !priorPairs.Contains((2u, 3u)); priorPairs = pairs;
            BigInteger oldEnergy = Kinetic(oldBodies), modeEnergy = Kinetic(bodies); int iterations = mode.LastConvergedBoxPositionIterationCount;
            Rows.Add(new(tick + 1, oldBodies, bodies, Math.Sqrt((double)maximumPosition) / S, positionBody, maximumRotation, rotationBody,
                oldResidual, residual, support, newPairs, newBC, iterations, oldEnergy, modeEnergy, Potential(oldBodies, old.Settings.Gravity), Potential(bodies, mode.Settings.Gravity)));
            saves[tick] = mode.Save(); events[tick] = Events(result);
            Hashes["default/tick" + tick + "/save"] = Hash(old.Save()); Hashes["default/tick" + tick + "/events"] = Hash(Events(oldResult));
            Hashes["mode/tick" + tick + "/save"] = Hash(saves[tick]); Hashes["mode/tick" + tick + "/events"] = Hash(events[tick]);
            if (tick == 0)
            {
                Check(iterations > 4, "fixture-mode-actually-corrected-more-than-four-iterations");
                Check(newPairs > 0 && newBC, "fixture-fresh-new-BC-pair-after-correction");
            }
            Check(maximumPosition <= (BigInteger)(S / 512) * (S / 512), "perDynamic-position-Sover512-tick" + tick);
            Check(maximumRotation <= .5, "sign-invariant-quaternion-half-degree-tick" + tick);
            Check(EnergyWithin(oldEnergy, modeEnergy, dynamicCount), "dynamic-energy-1percent-or10microJ-tick" + tick);
            Check(residual <= S / 2048 && support <= S / 2048, "fresh-all-contact-support-Sover2048-tick" + tick);
            Check(iterations is >= 4 and <= 64, "four-phase-iteration-count-tick" + tick);
        }
        foreach (int workers in new[] { 1, 2, 4 })
        {
            using var scheduler = new JobScheduler(workers); var world = RigidDynamicsWorld.Load(initial);
            for (int tick = 0; tick < Ticks; tick++)
            {
                var result = world.StepJobs(scheduler); byte[] save = world.Save(); byte[] eventBytes = Events(result);
                Check(save.AsSpan().SequenceEqual(saves[tick]) && eventBytes.AsSpan().SequenceEqual(events[tick]), "workers" + workers + "-exact-save-event-tick" + tick);
                Hashes["worker" + workers + "/tick" + tick + "/save"] = Hash(save); Hashes["worker" + workers + "/tick" + tick + "/events"] = Hash(eventBytes);
                if (workers == 2 && tick == 15)
                {
                    var fork = world.Fork(); int count = world.LastConvergedBoxPositionIterationCount; var forkResult = fork.Step();
                    Check(world.Save().AsSpan().SequenceEqual(save) && fork.Save().AsSpan().SequenceEqual(saves[16])
                        && Events(forkResult).AsSpan().SequenceEqual(events[16]), "mid-fork-owner-held-exact-suffix");
                    Hashes["mid-fork/save"] = Hash(fork.Save()); Hashes["mid-fork/events"] = Hash(Events(forkResult));
                    world = RigidDynamicsWorld.Load(save);
                    Check(world.ConvergedBoxPosition16Enabled && world.LastConvergedBoxPositionIterationCount == 0 && count >= 4
                        && world.Save().AsSpan().SequenceEqual(save), "mid-load-mode-count-reset-exact-save");
                }
            }
        }
    }
    private static void WriteBodies(Utf8JsonWriter writer, string name, ContactBody[] bodies)
    {
        writer.WriteStartArray(name);
        foreach (var body in bodies)
        {
            writer.WriteStartObject(); writer.WriteNumber("id", body.State.Definition.Id); writer.WriteBoolean("static", body.IsStatic);
            writer.WriteStartArray("positionRaw"); writer.WriteNumberValue(body.State.Position.XRaw); writer.WriteNumberValue(body.State.Position.YRaw); writer.WriteNumberValue(body.State.Position.ZRaw); writer.WriteEndArray();
            writer.WriteStartArray("quaternionRaw"); writer.WriteNumberValue(body.State.Orientation.XRaw); writer.WriteNumberValue(body.State.Orientation.YRaw); writer.WriteNumberValue(body.State.Orientation.ZRaw); writer.WriteNumberValue(body.State.Orientation.WRaw); writer.WriteEndArray();
            writer.WriteStartArray("velocityRaw"); writer.WriteNumberValue(body.State.Velocity.XRaw); writer.WriteNumberValue(body.State.Velocity.YRaw); writer.WriteNumberValue(body.State.Velocity.ZRaw); writer.WriteEndArray();
            writer.WriteStartArray("momentumRaw"); writer.WriteNumberValue(body.State.AngularMomentum.XRaw); writer.WriteNumberValue(body.State.AngularMomentum.YRaw); writer.WriteNumberValue(body.State.AngularMomentum.ZRaw); writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static int Main(string[] args)
    {
        string? failure = null;
        try { Run(); }
        catch (Exception error) { failure = error is RigidBodyException rigid ? rigid.Code + ": " + error.Message : error.ToString(); }
        using var stream = File.Create(args[0]); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("case", "box16-new-contact-boundary"); writer.WriteString("failure", failure);
        writer.WriteNumber("scale", S); writer.WriteNumber("requestedTicks", Ticks); writer.WriteNumber("qualityTicks", Rows.Count);
        writer.WriteStartObject("fixedLimits"); writer.WriteNumber("positionRaw", S / 512); writer.WriteNumber("quaternionDegrees", .5);
        writer.WriteNumber("freshContactSupportRaw", S / 2048); writer.WriteNumber("stopResidualRaw", 3 * S / 8192); writer.WriteNumber("kineticRelative", .01); writer.WriteNumber("kineticPerDynamicJoules", .00001); writer.WriteEndObject();
        writer.WriteStartObject("fixtureSetup"); writer.WriteNumber("ABDepthRaw", S / 64); writer.WriteNumber("BCGapRaw", S / 256); writer.WriteNumber("halfDimensionsRaw", S / 8);
        writer.WriteNumber("massRaw", S); writer.WriteNumber("gravityRaw", 0); writer.WriteNumber("frictionRaw", 0); writer.WriteBoolean("planeUnitYAtZero", true); WriteBodies(writer, "initialBodies", Fixture().Bodies); writer.WriteEndObject();
        writer.WriteStartArray("checks"); foreach (string check in Checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); foreach (var hash in Hashes) writer.WriteString(hash.Key, hash.Value); writer.WriteEndObject();
        writer.WriteStartArray("quality");
        foreach (var row in Rows)
        {
            writer.WriteStartObject(); writer.WriteNumber("tick", row.Tick); writer.WriteNumber("maxPositionMetres", row.Position); writer.WriteNumber("maxPositionBody", row.PositionBody);
            writer.WriteNumber("maxRotationDegrees", row.Rotation); writer.WriteNumber("maxRotationBody", row.RotationBody); writer.WriteNumber("oldFreshResidualRaw", row.OldResidual);
            writer.WriteNumber("freshContactMaxResidualRaw", row.FreshResidual); writer.WriteNumber("supportMaxResidualRaw", row.Support); writer.WriteNumber("newPairCount", row.NewPairs); writer.WriteBoolean("newBCPair", row.NewBC); writer.WriteNumber("positionIterations", row.Iterations);
            writer.WriteString("oldKineticExactNumerator", row.OldEnergy.ToString()); writer.WriteString("modeKineticExactNumerator", row.ModeEnergy.ToString());
            writer.WriteNumber("oldKineticJoules", (double)row.OldEnergy / (2 * (double)S * S * S)); writer.WriteNumber("modeKineticJoules", (double)row.ModeEnergy / (2 * (double)S * S * S));
            writer.WriteNumber("oldPotentialJoules", row.OldPotential); writer.WriteNumber("modePotentialJoules", row.ModePotential);
            WriteBodies(writer, "oldBodies", row.OldBodies); WriteBodies(writer, "modeBodies", row.ModeBodies); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteString("scope", "One frozen CoreCLR DLL boundary case only. Fixed thresholds, first quality failure stops; no engine rebuild, Native, Cost, Session, old fixtures, or threshold relaxation."); writer.WriteEndObject(); writer.Flush();
        return failure is null ? 0 : 1;
    }
}
