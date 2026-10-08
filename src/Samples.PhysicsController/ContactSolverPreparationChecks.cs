using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

// The four World fixtures use only public APIs. Candidate-only math safety
// checks also enter the private phase scope, without changing their input.
internal static class ContactSolverPreparationChecks
{
    private const long S = Fix64.Scale;
    private const int TickCount = 16;
    private readonly record struct TickResult(long Tick, string StateSha256, string EventSha256,
        int Events, int WarmContacts, int ContinuousImpacts);
    private sealed class CaseResult(string name)
    {
        internal readonly string Name = name;
        internal readonly List<TickResult> Ticks = new(TickCount);
        internal bool Passed;
        internal string Stage = "create", FailureCode = "", FailureDetail = "", InitialSha256 = "", FinalSha256 = "";
        internal int InitialBytes, FinalBytes;
        internal bool HadNormalImpulse, HadTangentImpulse;
    }

    internal static IReadOnlyList<string> Run(string output)
    {
        Directory.CreateDirectory(output);
        if (File.Exists(Path.Combine(output, "report.json"))) throw new ArgumentException("new report output required");
        var results = new List<CaseResult>();
        foreach (string name in new[] { "rotating-sliding-box-plane", "capsule-plane",
            "mixed-mass-compound-static-box", "ball-hinge-plane-chain" })
            results.Add(EmitWorld(name, output));
        var bodyMathSafety = ContactBodyMathPreparationChecks.Run();

        bool refusalPassed = false;
        string refusalCode = "", refusalBefore = "", refusalAfter = "";
        try
        {
            var world = Create("rotating-sliding-box-plane");
            var before = world.Save(); refusalBefore = Hash(before);
            try { _ = world.Step(impulses: [new(1, new(33 * S, 0, 0), default)]); }
            catch (RigidBodyException e) { refusalCode = e.Code; }
            var after = world.Save(); refusalAfter = Hash(after);
            refusalPassed = refusalCode == "DYNAMICS_BOUNDS" && world.Tick == 0 && before.AsSpan().SequenceEqual(after);
        }
        catch (Exception e) { refusalCode = e is RigidBodyException rigid ? rigid.Code : e.GetType().Name; }

        bool passed = results.All(r => r.Passed) && refusalPassed;
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("status", passed ? "passed" : "failed");
            writer.WriteString("fixture", "contact-solver-preparation-public-v1");
            writer.WriteNumber("ticksPerCase", TickCount);
            writer.WriteString("eventEncoding", "little-endian full DynamicsStepResult: ordered contact events and fields, warm/CCD/discard counts, ordered trigger events; v1");
            writer.WriteStartArray("bodyMathSafety");
            foreach (var check in bodyMathSafety) writer.WriteStringValue(check);
            writer.WriteEndArray();
            writer.WriteStartArray("cases");
            foreach (var result in results)
            {
                writer.WriteStartObject(); writer.WriteString("name", result.Name);
                writer.WriteBoolean("passed", result.Passed); writer.WriteString("stage", result.Stage);
                if (!result.Passed)
                { writer.WriteString("failureCode", result.FailureCode); writer.WriteString("failureDetail", result.FailureDetail); }
                writer.WriteString("initialSha256", result.InitialSha256); writer.WriteNumber("initialBytes", result.InitialBytes);
                writer.WriteString("finalSha256", result.FinalSha256); writer.WriteNumber("finalBytes", result.FinalBytes);
                writer.WriteBoolean("hadNormalImpulse", result.HadNormalImpulse); writer.WriteBoolean("hadTangentImpulse", result.HadTangentImpulse);
                writer.WriteStartArray("ticks");
                foreach (var tick in result.Ticks)
                {
                    writer.WriteStartObject(); writer.WriteNumber("tick", tick.Tick);
                    writer.WriteString("stateSha256", tick.StateSha256); writer.WriteString("eventSha256", tick.EventSha256);
                    writer.WriteNumber("events", tick.Events); writer.WriteNumber("warmContacts", tick.WarmContacts);
                    writer.WriteNumber("continuousImpacts", tick.ContinuousImpacts); writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartObject("inputRefusal"); writer.WriteBoolean("passed", refusalPassed);
            writer.WriteString("code", refusalCode); writer.WriteString("beforeSha256", refusalBefore);
            writer.WriteString("afterSha256", refusalAfter); writer.WriteEndObject(); writer.WriteEndObject();
        }
        if (!passed) throw new InvalidOperationException("contact-solver-preparation-failed; inspect report.json");
        return results.Select(r => "contact-solver-preparation-" + r.Name).Append("contact-solver-preparation-input-refusal-keeps-all-bytes")
            .Concat(bodyMathSafety).ToArray();
    }

    private static CaseResult EmitWorld(string name, string output)
    {
        var result = new CaseResult(name);
        try
        {
            var world = Create(name);
            var initial = world.Save(); result.InitialSha256 = Hash(initial); result.InitialBytes = initial.Length;
            byte[] eventPayload = [];
            for (int i = 0; i < TickCount; i++)
            {
                result.Stage = "step-" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var step = world.Step(); eventPayload = Encode(step);
                result.HadNormalImpulse |= step.Events.Any(e => e.NormalImpulseRaw != 0);
                result.HadTangentImpulse |= step.Events.Any(e => e.TangentImpulse != default);
                result.Stage = "save-" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var saved = world.Save();
                result.Ticks.Add(new(world.Tick, Hash(saved), Hash(eventPayload), step.Events.Length,
                    step.WarmContactCount, step.ContinuousImpactCount));
            }
            result.Stage = "final-save";
            var final = world.Save(); result.FinalSha256 = Hash(final); result.FinalBytes = final.Length;
            File.WriteAllBytes(Path.Combine(output, name + ".final.physics"), final);
            File.WriteAllBytes(Path.Combine(output, name + ".final.events"), eventPayload);
            if (!RigidDynamicsWorld.Load(final).Save().AsSpan().SequenceEqual(final))
                throw new InvalidOperationException("final canonical state mismatch");
            if (!result.HadNormalImpulse || !result.HadTangentImpulse)
                throw new InvalidOperationException("fixture did not exercise normal and friction impulses");
            result.Stage = "complete"; result.Passed = true;
        }
        catch (Exception e)
        {
            result.FailureCode = e is RigidBodyException rigid ? rigid.Code : e.GetType().Name;
            result.FailureDetail = e.Message.Length <= 256 ? e.Message : e.Message[..256];
        }
        return result;
    }

    private static RigidDynamicsWorld Create(string name)
    {
        ContactBody Body(uint id, long mass, RigidGeometry geometry, PhysicsVector3 position,
            PhysicsVector3 velocity = default, PhysicsVector3 momentum = default, bool isStatic = false)
            => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity,
                angularMomentum: momentum, isStatic: isStatic);
        var floor = new RigidPlane(100, PhysicsVector3.UnitY, 0);
        if (name == "rotating-sliding-box-plane")
        {
            var box = RigidGeometry.Box(new(S / 2, S / 2, S / 2));
            return new([Body(1, S, box, new(0, S / 2 + S / 512, 0),
                new(S / 4, -S / 2, 0), new(0, S / 64, 0))], [floor],
                new(new(0, -2 * S, 0), S / 8, S / 4, true));
        }
        if (name == "capsule-plane")
        {
            var capsule = RigidGeometry.Capsule(S / 4, S / 4);
            return new([Body(1, 3 * S / 2, capsule, new(0, S / 2 + S / 512, 0),
                new(S / 4, -S / 8, 0))], [floor], new(new(0, -2 * S, 0), S / 16, S / 8, true));
        }
        if (name == "mixed-mass-compound-static-box")
        {
            var child = RigidGeometry.Box(new(S / 8, S / 8, S / 8));
            var offset = new PhysicsVector3(S / 4, S / 8, 0);
            var compound = RigidGeometry.Compound([
                new(1, child, offset, PhysicsQuaternion.Identity, S),
                new(2, child, -offset, PhysicsQuaternion.Identity, S)]);
            if (compound.UnitInverseInertia.M12Raw == 0) throw new InvalidOperationException("non-diagonal compound required");
            var support = RigidGeometry.Box(new(2 * S, S / 4, S));
            return new([
                Body(1, 5 * S / 3, compound, new(-S, S / 4 + S / 512, 0), new(S / 16, -S / 8, 0)),
                Body(2, 13 * S / 4, compound, new(S, S / 4 + S / 512, 0), new(-S / 16, -S / 8, 0)),
                Body(90, 4 * S, support, new(0, -S / 4, 0), isStatic: true)],
                settings: new(new(0, -2 * S, 0), S / 16, S / 4, true));
        }
        if (name == "ball-hinge-plane-chain")
        {
            var box = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
            var ball = new JointDefinition(1, JointKind.BallSocket, 1, 2, new(S / 2, 0, 0), new(-S / 2, 0, 0),
                default, default, default, default);
            var hinge = new JointDefinition(2, JointKind.Hinge, 2, 3, new(S / 2, 0, 0), new(-S / 2, 0, 0),
                PhysicsVector3.UnitY, PhysicsVector3.UnitY, PhysicsVector3.UnitX, PhysicsVector3.UnitX);
            return new([
                Body(1, S, box, new(-S, S / 4, 0), new(S / 256, 0, 0)),
                Body(2, 2 * S, box, new(0, S / 4, 0), new(S / 256, 0, 0)),
                Body(3, 3 * S, box, new(S, S / 4, 0), new(S / 256, 0, 0))],
                [floor], new(new(0, -S, 0), 0, S / 8, true), [ball, hinge]);
        }
        throw new ArgumentOutOfRangeException(nameof(name));
    }

    private static byte[] Encode(DynamicsStepResult result)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false, true), true);
        writer.Write(1u);
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount);
        writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length);
        foreach (var e in result.Events)
        {
            writer.Write(e.Substep); var c = e.Contact;
            writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.FeatureId);
            Write(writer, c.Point); Write(writer, c.Normal); writer.Write(c.PenetrationRaw);
            writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(e.NormalImpulseRaw);
            Write(writer, e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length);
        foreach (var e in result.TriggerEvents)
        {
            writer.Write(e.Tick); writer.Write((uint)e.Kind);
            writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB);
        }
        writer.Flush(); return stream.ToArray();
    }

    private static void Write(BinaryWriter writer, PhysicsVector3 vector)
    { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
