using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsMutable;

// One source runs against both Stage9 products. Reflection opens the existing
// private scope and invokes its normal validator; it never writes proof state.
internal static class LargeShapePoseChecks
{
    private const long S = Fix64.Scale;
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.NonPublicMethods | DynamicallyAccessedMemberTypes.NonPublicProperties)]
    private static readonly Type Receipt = Type.GetType("Engine.Physics.RigidBodyValidationReceipt, Engine.Physics", true)!;
    private static readonly MethodInfo BeginMethod = Receipt.GetMethod("Begin", HiddenStatic)!;
    private static readonly PropertyInfo CurrentProperty = Receipt.GetProperty("Current", HiddenStatic)!;
    private static readonly MethodInfo ValidateMethod = typeof(RigidContactSolver).GetMethod("Validate", HiddenStatic)!;
    private static readonly MethodInfo? PoseMethod = Receipt.GetMethod("TryReuseShapePose", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo ReuseMethod = Receipt.GetMethod("TryReuse", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly RigidGeometry Geometry = RigidGeometry.Sphere(S);
    private static readonly ContactBody A = RigidShapeMassProperties.CreateBody(1, S, Geometry, default);
    private static readonly ContactBody B = RigidShapeMassProperties.CreateBody(2, S, Geometry, new(4 * S, 0, 0), isStatic: true);
    private static readonly RigidContact Contact = new(1, 2, 1, new(S, 0, 0), PhysicsVector3.UnitX, 0);
    private sealed record Check(string Name, string Result, string Sha256);

    private static object? Current() => CurrentProperty.GetValue(null);
    private static IDisposable Begin(int capacity = 32) => (IDisposable)BeginMethod.Invoke(null, [capacity])!;
    private static void Require(bool condition, string name)
    { if (!condition) throw new InvalidOperationException("shape-pose-checks: " + name); }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static long Metric(ContactBody body) => RigidContactSolver.NormalEffectiveMass(body, B, Contact);
    private static void Prime(ContactBody? body = null) => _ = Metric(body ?? A);
    private static void Validate(ContactBody body, bool strict) => ValidateMethod.Invoke(null, [body, strict]);
    private static bool Reuses(ContactBody body, bool strict)
        => (bool)ReuseMethod.Invoke(Current(), [body, strict])!;
    private static void Pose(ContactBody body, bool expected, string name)
    {
        // The baseline has no partial receipt. This extra candidate assertion
        // is outside the common observations and does not change report hashes.
        if (PoseMethod is not null) Require((bool)PoseMethod.Invoke(Current(), [body])! == expected, name);
    }
    private static string Result(Func<string> action)
    {
        try { return "ok:" + action(); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException;
            if (error is RigidBodyException rigid) return "error:" + rigid.Code;
            throw;
        }
    }
    private static string Compare(Func<string> action, string expected, string name)
    {
        string full;
        // Capacity zero remembers neither Body validity nor orientation math.
        // It restores the outer scope even when the full validator rejects.
        using (Begin(0)) full = Result(action);
        string actual = Result(action);
        Require(actual == full, name + "-full-validator-equal");
        Require(expected == "ok" ? actual.StartsWith("ok:", StringComparison.Ordinal) : actual == "error:" + expected,
            name + "-expected-" + expected + "-actual-" + actual);
        return name + "=" + actual;
    }
    private static string Compare(ContactBody body, string expected, string name)
        => Compare(() => Metric(body).ToString(System.Globalization.CultureInfo.InvariantCulture), expected, name);
    private static string CompareValidation(ContactBody body, bool strict, string expected, string name)
        => Compare(() => { Validate(body, strict); return "validated"; }, expected, name);
    private static ContactBody State(ContactBody body, PhysicsVector3? velocity = null, PhysicsVector3? momentum = null,
        PhysicsVector3? position = null, PhysicsQuaternion? orientation = null)
        => body with { State = body.State with { Velocity = velocity ?? body.State.Velocity,
            AngularMomentum = momentum ?? body.State.AngularMomentum, Position = position ?? body.State.Position,
            Orientation = orientation ?? body.State.Orientation } };
    private static string Impact(ContactImpulseResult impact)
    {
        using var bytes = new MemoryStream(); using var writer = new BinaryWriter(bytes, Encoding.UTF8, true);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        void Body(ContactBody body)
        {
            writer.Write(body.State.Definition.Id); writer.Write((uint)body.State.Definition.Shape);
            writer.Write(body.State.Definition.MassRaw); Vector(body.State.Definition.Dimensions);
            Vector(body.State.Position); Vector(body.State.Velocity); Vector(body.State.AngularMomentum);
            writer.Write(body.State.Orientation.XRaw); writer.Write(body.State.Orientation.YRaw);
            writer.Write(body.State.Orientation.ZRaw); writer.Write(body.State.Orientation.WRaw);
            writer.Write(body.IsStatic); writer.Write(body.IsKinematic);
        }
        Body(impact.BodyA); Body(impact.BodyB); writer.Write(impact.ImpulseRaw); writer.Write(impact.EffectiveMassRaw);
        writer.Flush(); return Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray()));
    }

    internal static int Run(string[] args)
    {
        string? output = null;
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--shape-pose-checks": break;
                case "--output" when i + 1 < args.Length: output = args[++i]; break;
                default: throw new ArgumentException("Unknown or incomplete shape-pose-checks option: " + args[i]);
            }
        if (output is null || !Path.IsPathFullyQualified(output) || Path.Exists(output))
            throw new ArgumentException("Use --output with an absolute new directory.");
        Verify(output); return 0;
    }

    internal static void Verify(string output)
    {
        var checks = new List<Check>();
        void Check(string name, Func<string> action)
        {
            Require(Current() is null, name + "-initial-scope-empty");
            string result = action();
            Require(Current() is null, name + "-scope-disposed");
            checks.Add(new(name, result, Hash(result)));
        }
        Check("public-full-validation-and-impact", () =>
        {
            string reference = Result(() => Impact(RigidContactSolver.ResolveImpact(State(A, velocity: PhysicsVector3.UnitX), B, Contact, 0)));
            using var scope = Begin(); Prime();
            Require(Reuses(A, true), "public-metric-remembers-complete-strict-body");
            string actual = Result(() => Impact(RigidContactSolver.ResolveImpact(State(A, velocity: PhysicsVector3.UnitX), B, Contact, 0)));
            Require(reference == actual, "public-impact-full-body-result"); return reference;
        });
        Check("velocity-inclusive-and-over-bounds", () =>
        {
            using var scope = Begin(); var rows = new List<string>();
            foreach (long raw in new[] { 32 * S, -32 * S, 32 * S + 1, -32 * S - 1 })
            { Prime(); var body = State(A, velocity: new(raw, 0, 0)); Pose(body, true, "velocity-pose-proof"); rows.Add(Compare(body, Math.Abs(raw) <= 32 * S ? "ok" : "DYNAMICS_BOUNDS", "v" + raw)); }
            return string.Join(";", rows);
        });
        Check("deferred-momentum-inclusive-and-over-bounds", () =>
        {
            using var scope = Begin(); var rows = new List<string>();
            foreach (long raw in new[] { 4096 * S, -4096 * S, 4096 * S + 1, -4096 * S - 1 })
            { Prime(); var body = State(A, momentum: new(0, 0, raw)); Pose(body, true, "momentum-pose-proof"); rows.Add(CompareValidation(body, false, Math.Abs(raw) <= 4096 * S ? "ok" : "DYNAMICS_BOUNDS", "m" + raw)); }
            return string.Join(";", rows);
        });
        Check("first-failure-precedence-and-no-failed-stamp", () =>
        {
            using var scope = Begin(); Prime();
            var both = State(A, velocity: new(32 * S + 1, 0, 0), momentum: new(0, 0, 4096 * S + 1));
            string bounds = CompareValidation(both, false, "DYNAMICS_BOUNDS", "v-and-m");
            Require(Reuses(A, true) && !Reuses(both, false), "failed-numeric-keeps-previous-receipt");
            var definition = both with { State = both.State with { Definition = both.State.Definition with { MassRaw = 0 } } };
            string first = Compare(definition, "SHAPE_BODY_DEFINITION", "definition-before-v-m");
            string orientation = Compare(State(both, orientation: PhysicsQuaternion.Zero), "DYNAMICS_BOUNDS", "v-before-orientation");
            return bounds + ";" + first + ";" + orientation;
        });
        Check("definition-changes-fall-back", () =>
        {
            using var scope = Begin(); var rows = new List<string>();
            foreach (var definition in new[] { A.State.Definition with { MassRaw = 2 * S }, A.State.Definition with { MassRaw = 0 },
                A.State.Definition with { Shape = RigidShape.Box }, A.State.Definition with { Dimensions = new(S / 2, 0, 0) } })
            { Prime(); var body = A with { State = A.State with { Definition = definition } }; Pose(body, false, "definition-key-miss"); rows.Add(Compare(body, definition.MassRaw == 2 * S ? "ok" : "SHAPE_BODY_DEFINITION", "definition" + rows.Count)); }
            return string.Join(";", rows);
        });
        Check("position-changes-and-bounds-fall-back", () =>
        {
            using var scope = Begin(); var rows = new List<string>();
            foreach (long raw in new[] { S / 8, 1024 * S, -1024 * S, 1024 * S + 1, -1024 * S - 1 })
            { Prime(); var body = State(A, position: new(raw, 0, 0)); Pose(body, false, "position-key-miss"); rows.Add(Compare(body, Math.Abs(raw) <= 1024 * S ? "ok" : "DYNAMICS_BOUNDS", "p" + raw)); }
            return string.Join(";", rows);
        });
        Check("geometry-reference-and-definition-mismatch", () =>
        {
            using var scope = Begin(); Prime(); var equal = A with { Geometry = RigidGeometry.Sphere(S) };
            Require(!ReferenceEquals(A.Geometry, equal.Geometry), "new-equal-geometry-reference"); Pose(equal, false, "equal-geometry-key-miss");
            string legal = Compare(equal, "ok", "equal-new-geometry"); Prime(); var wrong = A with { Geometry = RigidGeometry.Sphere(S / 2) };
            Pose(wrong, false, "different-geometry-key-miss"); return legal + ";" + Compare(wrong, "SHAPE_BODY_DEFINITION", "different-geometry");
        });
        Check("orientation-change-canonical-and-unit-guards", () =>
        {
            using var scope = Begin(); Require(new PhysicsQuaternion(0, 0, S, S).TryNormalize(out var q), "legal-rotated-q");
            var rows = new List<string>();
            foreach (var orientation in new[] { q, -PhysicsQuaternion.Identity, PhysicsQuaternion.Zero, new PhysicsQuaternion(0, 0, 0, S + 64) })
            { Prime(); var body = State(A, orientation: orientation); Pose(body, false, "orientation-key-miss"); rows.Add(Compare(body, orientation == q ? "ok" : "RIGID_ORIENTATION", "q" + rows.Count)); }
            return string.Join(";", rows);
        });
        Check("deferred-success-cannot-certify-strict-angular-speed", () =>
        {
            using var scope = Begin(); Prime(); var fast = State(A, momentum: new(0, 0, 7 * S));
            string deferred = CompareValidation(fast, false, "ok", "deferred");
            Require(Reuses(fast, false) && !Reuses(fast, true), "deferred-not-strict-proof"); Pose(fast, true, "same-deferred-pose");
            return deferred + ";" + Compare(fast, "RIGID_ANGULAR_SPEED", "strict-after-deferred");
        });
        Check("strict-current-momentum-and-rounded-angular-result", () =>
        {
            using var scope = Begin(); Prime(); var slow = State(A, momentum: new(0, 0, 6 * S)); var fast = State(A, momentum: new(0, 0, 7 * S));
            Require(RigidContactSolver.AngularVelocity(slow).LengthRaw() <= 16 * S && RigidContactSolver.AngularVelocity(fast).LengthRaw() > 16 * S, "strict-test-straddles-bound");
            string legal = Compare(slow, "ok", "omega-under16"); Pose(fast, true, "changed-momentum-same-pose");
            return legal + ";" + Compare(fast, "RIGID_ANGULAR_SPEED", "omega-over16") + ";omega=" + RigidContactSolver.AngularVelocity(slow).ZRaw;
        });
        Check("static-flag-and-current-static-state", () =>
        {
            using var scope = Begin(); Prime(); var fixedBody = A with { IsStatic = true }; Pose(fixedBody, false, "static-flag-key-miss");
            // Normal mass with two static Bodies has its own later rejection.
            string legal = CompareValidation(fixedBody, true, "ok", "new-static");
            string velocity = Compare(State(fixedBody, velocity: new(64, 0, 0)), "CONTACT_STATIC_STATE", "static-v");
            string momentum = Compare(State(fixedBody, momentum: new(0, 0, S)), "CONTACT_STATIC_STATE", "static-m");
            return legal + ";" + velocity + ";" + momentum;
        });
        Check("kinematic-flag-velocity-and-momentum-guards", () =>
        {
            using var scope = Begin(); var geometry = RigidGeometry.Box(new(S, S, S));
            var fixedBody = RigidShapeMassProperties.CreateBody(1, S, geometry, default, isStatic: true);
            var kin = RigidShapeMassProperties.CreateKinematicBody(1, S, geometry, default);
            Validate(fixedBody, true); Pose(kin, false, "kinematic-flag-key-miss");
            var rows = new List<string> { CompareValidation(kin, true, "ok", "kin") };
            rows.Add(CompareValidation(State(kin, velocity: new(64, 0, 0)), true, "ok", "kin-quantized-v"));
            rows.Add(CompareValidation(State(kin, velocity: new(1, 0, 0)), true, "KINEMATIC_VELOCITY", "kin-unquantized-v"));
            rows.Add(CompareValidation(State(kin, velocity: new(8 * S + 64, 0, 0)), true, "KINEMATIC_VELOCITY", "kin-v-over8"));
            rows.Add(CompareValidation(State(kin, momentum: new(0, 0, 1)), true, "KINEMATIC_BODY", "kin-m"));
            rows.Add(CompareValidation(kin with { IsStatic = false }, true, "KINEMATIC_BODY", "kin-not-static"));
            return string.Join(";", rows);
        });
        Check("public-yaw-and-coupled-angular-rate-guards", () =>
        {
            var actor = RigidShapeMassProperties.CreateKinematicBody(1, S, RigidGeometry.Capsule(S / 8, S / 4), new(0, 4 * S, 0));
            var floor = RigidShapeMassProperties.CreateKinematicBody(2, S, RigidGeometry.Box(new(S, S, S)), default);
            var world = new RigidDynamicsWorld([actor, floor], settings: new(default), kinematicBodies: [1, 2]);
            var settings = new CapsuleControllerSettings(1);
            using var scope = Begin(); Validate(floor, true);
            string yaw = Compare(() => string.Join(",", IntegratedCapsuleController.ValidateYawRates(world, settings, [new(2, 4 * S)]).Select(r => r.YawRateRaw)), "ok", "yaw-limit");
            string badYaw = Compare(() => { _ = IntegratedCapsuleController.ValidateYawRates(world, settings, [new(2, 4 * S + 1)]); return "rates"; }, "INTEGRATED_YAW_RATE", "yaw-over-limit");
            string angular = Compare(() => string.Join(",", CoupledCapsuleControllers.ValidateAngularRates(world, [settings], [new(2, new(0, 4 * S, 0))]).Select(r => r.AngularVelocity.YRaw)), "ok", "angular-limit");
            string badAngular = Compare(() => { _ = CoupledCapsuleControllers.ValidateAngularRates(world, [settings], [new(2, new(0, 4 * S + 1, 0))]); return "rates"; }, "COUPLED_ANGULAR_RATE", "angular-over-limit");
            return yaw + ";" + badYaw + ";" + angular + ";" + badAngular;
        });
        Check("nested-and-zero-capacity-scopes-restore-owner", () =>
        {
            using var outer = Begin(); Prime(); object owner = Current()!;
            using (Begin()) { Require(!ReferenceEquals(Current(), owner) && !Reuses(A, true), "nested-fresh-proof"); Prime(); Require(Reuses(A, true), "nested-prime"); }
            Require(ReferenceEquals(Current(), owner) && Reuses(A, true), "nested-dispose-restores-owner");
            using (Begin(0)) { Prime(); Require(!Reuses(A, true), "zero-capacity-no-body-proof"); }
            Require(ReferenceEquals(Current(), owner) && Reuses(A, true), "zero-capacity-restores-owner");
            return Compare(State(A, velocity: new(S, 0, 0)), "ok", "outer-still-valid");
        });
        Check("worker-thread-receipt-isolation", () =>
        {
            using var outer = Begin(); Prime(); object owner = Current()!;
            string worker = Task.Run(() =>
            {
                Require(Current() is null, "worker-does-not-inherit-threadstatic"); string full = Result(() => Metric(A).ToString(System.Globalization.CultureInfo.InvariantCulture));
                using (Begin()) { Require(!ReferenceEquals(Current(), owner) && !Reuses(A, true), "worker-new-owner"); Prime(); Require(Reuses(A, true), "worker-validates-own-body"); }
                Require(Current() is null, "worker-disposes-own-scope"); return full;
            }).GetAwaiter().GetResult();
            Require(ReferenceEquals(Current(), owner) && Reuses(A, true), "worker-keeps-parent-proof"); return worker;
        });
        Check("public-save-load-and-independent-state", () =>
        {
            var world = new RigidDynamicsWorld([A, B], settings: new(default), scaleProfile: RigidWorldScaleProfile.Test1024);
            byte[] seed = world.Save(); string before = Convert.ToHexStringLower(SHA256.HashData(seed));
            using (Begin()) { Prime(); _ = RigidDynamicsWorld.Load(seed); Require(seed.AsSpan().SequenceEqual(world.Save()), "scope-does-not-alter-public-save"); }
            var loaded = RigidDynamicsWorld.Load(seed); loaded.Step();
            Require(before == Convert.ToHexStringLower(SHA256.HashData(world.Save())) && Current() is null, "loaded-owner-step-keeps-parent-and-no-scope");
            byte[] saved = loaded.Save(); Require(saved.AsSpan().SequenceEqual(RigidDynamicsWorld.Load(saved).Save()), "loaded-suffix-full-canonical");
            return before + ";" + Convert.ToHexStringLower(SHA256.HashData(saved));
        });
        Require(checks.Count == 16, "sixteen-aggregate-checks");
        Directory.CreateDirectory(output);
        using var file = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("checkCount", checks.Count);
        writer.WriteString("authoritySha256", Hash(string.Join("\n", checks.Select(c => c.Name + "=" + c.Sha256))));
        writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteString("result", check.Result); writer.WriteString("sha256", check.Sha256); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteString("scope", "Sixteen small aggregate checks shared by baseline3032a9a and candidate. Existing internal Begin/Validate are invoked with ordinary immutable Body values; complete public NormalEffectiveMass/ResolveImpact or Validate success issues receipts. No proof/private field writes, snapshot forging, performance window or timing input. A zero-capacity nested scope supplies the complete-validation numerical/diagnostic oracle; every scope is disposed. Candidate-only exact-pose key assertions are excluded from common hashes. Velocity and momentum have the same DYNAMICS_BOUNDS code, so their combined failure checks preserve that code without claiming to distinguish their order numerically. Public yaw/coupled input guards cover rates; the full rate/context key is additionally source-reviewed, with no transient internal Body fabrication. ThreadStatic isolation uses one Task worker. Public full Save/Load suffix and caller state remain independently owned.");
        writer.WriteEndObject();
    }
}
