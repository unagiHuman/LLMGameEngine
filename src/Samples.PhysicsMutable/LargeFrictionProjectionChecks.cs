using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsMutable;

// Shared baseline/candidate observations. Reflection invokes existing normal
// math entry points and scopes, never writes a private proof or cache field.
internal static class LargeFrictionProjectionChecks
{
    private const long S = Fix64.Scale;
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly MethodInfo ClampMethod = typeof(RigidFrictionSolver).GetMethod("Clamp", HiddenStatic)!;
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.NonPublicMethods)]
    private static readonly Type BodyMath = Type.GetType("Engine.Physics.RigidBodyMathPreparation, Engine.Physics", true)!;
    private static readonly MethodInfo BeginMethod = BodyMath.GetMethod("Begin", HiddenStatic)!;
    private sealed record Check(string Name, int CaseCount, string Sha256);

    private static void Require(bool condition, string name)
    { if (!condition) throw new InvalidOperationException("friction-projection-checks: " + name); }
    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string Vector(PhysicsVector3 value) => $"{value.XRaw},{value.YRaw},{value.ZRaw}";
    private static string Result(Func<PhysicsVector3> action)
    {
        try { return "ok:" + Vector(action()); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException;
            if (error is RigidBodyException rigid) return "error:" + rigid.Code;
            if (error is OverflowException) return "error:OverflowException";
            throw;
        }
    }

    // The original projection's checked raw products and nearest-even division.
    // This does not call production Clamp or its new axis branch. LengthRaw is
    // the unchanged public exact magnitude contract, including its overflow.
    private static long Divide(Int128 numerator, Int128 denominator)
    {
        if (denominator <= 0) throw new RigidBodyException("DYNAMICS_DENOMINATOR");
        bool negative = numerator < 0;
        UInt128 n = negative ? (UInt128)(-(numerator + 1)) + 1 : (UInt128)numerator;
        UInt128 d = (UInt128)denominator, q = n / d, r = n % d;
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        if (negative && q == (UInt128)1 << 63) return long.MinValue;
        long magnitude = checked((long)q);
        return negative ? checked(-magnitude) : magnitude;
    }

    private static PhysicsVector3 ReferenceClamp(PhysicsVector3 tangent, PhysicsVector3 normal,
        long normalRaw, long frictionRaw)
    {
        Int128 dot = checked((Int128)tangent.XRaw * normal.XRaw + (Int128)tangent.YRaw * normal.YRaw + (Int128)tangent.ZRaw * normal.ZRaw);
        Int128 square = checked((Int128)normal.XRaw * normal.XRaw + (Int128)normal.YRaw * normal.YRaw + (Int128)normal.ZRaw * normal.ZRaw);
        tangent -= new PhysicsVector3(Divide(checked((Int128)normal.XRaw * dot), square),
            Divide(checked((Int128)normal.YRaw * dot), square), Divide(checked((Int128)normal.ZRaw * dot), square));
        long radius = Divide(checked((Int128)normalRaw * frictionRaw), S);
        long length = tangent.LengthRaw();
        if (length > radius)
            tangent = new(Divide(checked((Int128)tangent.XRaw * radius), length),
                Divide(checked((Int128)tangent.YRaw * radius), length), Divide(checked((Int128)tangent.ZRaw * radius), length));
        return tangent;
    }

    private static PhysicsVector3 Clamp(PhysicsVector3 tangent, PhysicsVector3 normal, long impulse, long friction)
        => (PhysicsVector3)ClampMethod.Invoke(null, [tangent, normal, impulse, friction])!;
    private static IDisposable Begin(ContactBody body)
        => (IDisposable)BeginMethod.Invoke(null, [new[] { body }, true])!;

    internal static int Run(string[] args)
    {
        string? output = null;
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--friction-projection-checks": break;
                case "--output" when i + 1 < args.Length: output = args[++i]; break;
                default: throw new ArgumentException("Unknown or incomplete friction-projection-checks option: " + args[i]);
            }
        if (output is null || !Path.IsPathFullyQualified(output) || Path.Exists(output))
            throw new ArgumentException("Use --output with an absolute new directory.");
        Verify(output); return 0;
    }

    private static void Verify(string output)
    {
        var checks = new List<Check>();
        void Record(string name, List<string> rows)
            => checks.Add(new(name, rows.Count, Hash(string.Join("\n", rows))));
        PhysicsVector3[] axes = [PhysicsVector3.UnitX, -PhysicsVector3.UnitX,
            PhysicsVector3.UnitY, -PhysicsVector3.UnitY, PhysicsVector3.UnitZ, -PhysicsVector3.UnitZ];
        Require(new PhysicsVector3(S, S, S).TryNormalize(out var diagonal), "diagonal-normal");
        PhysicsVector3[] tangents = [default, new(512 * S, 0, 0), new(-512 * S, 0, 0),
            new(0, 512 * S, 0), new(0, -512 * S, 0), new(0, 0, 512 * S), new(0, 0, -512 * S),
            new(512 * S, -512 * S, 512 * S), new(1, -2, 3), new(S / 3 + 1, -S / 7 - 1, S / 11 + 1)];
        var projectionRows = new List<string>();
        foreach (var normal in axes.Concat([diagonal, -diagonal]))
            foreach (var tangent in tangents)
                foreach (long impulse in new[] { 0L, S, 512 * S })
                    foreach (long friction in new[] { 0L, S / 2, 2 * S })
                    {
                        string expected = Result(() => ReferenceClamp(tangent, normal, impulse, friction));
                        string actual = Result(() => RigidFrictionSolver.ProjectImpulse(tangent, normal, impulse, friction));
                        Require(actual == expected && actual.StartsWith("ok:", StringComparison.Ordinal), "public-projection-" + projectionRows.Count + "-" + actual + "-reference-" + expected);
                        projectionRows.Add($"{Vector(normal)}:{Vector(tangent)}:{impulse}:{friction}={actual}");
                    }
        foreach (var item in new[] {
            (new PhysicsVector3(512 * S + 1, 0, 0), PhysicsVector3.UnitY, S, S, "DYNAMICS_BOUNDS"),
            (new PhysicsVector3(-512 * S - 1, 0, 0), PhysicsVector3.UnitY, S, S, "DYNAMICS_BOUNDS"),
            (PhysicsVector3.Zero, PhysicsVector3.UnitX, -1L, S, "DYNAMICS_FRICTION_PROJECTION"),
            (PhysicsVector3.Zero, PhysicsVector3.UnitX, 512 * S + 1, S, "DYNAMICS_FRICTION_PROJECTION"),
            (PhysicsVector3.Zero, PhysicsVector3.UnitX, S, -1L, "DYNAMICS_FRICTION_PROJECTION"),
            (PhysicsVector3.Zero, PhysicsVector3.UnitX, S, 2 * S + 1, "DYNAMICS_FRICTION_PROJECTION"),
            (PhysicsVector3.Zero, PhysicsVector3.Zero, S, S, "DYNAMICS_FRICTION_PROJECTION") })
        {
            string actual = Result(() => RigidFrictionSolver.ProjectImpulse(item.Item1, item.Item2, item.Item3, item.Item4));
            Require(actual == "error:" + item.Item5, "public-guard-" + actual);
            projectionRows.Add($"guard:{item.Item3}:{item.Item4}:{Vector(item.Item1)}:{Vector(item.Item2)}={actual}");
        }
        Record("public-axis-diagonal-projection-and-boundaries", projectionRows);

        PhysicsVector3[] extremes = [default, new(long.MinValue, 0, 0), new(long.MaxValue, 0, 0),
            new(0, long.MinValue, 0), new(0, long.MaxValue, 0), new(0, 0, long.MinValue), new(0, 0, long.MaxValue),
            new(long.MinValue, long.MaxValue, 1), new(long.MaxValue, long.MinValue, -1),
            new(long.MinValue, long.MinValue, long.MinValue), new(long.MaxValue, long.MaxValue, long.MaxValue)];
        var extremeRows = new List<string>();
        foreach (var normal in axes) foreach (var tangent in extremes)
        {
            string expected = Result(() => ReferenceClamp(tangent, normal, 0, 0));
            string actual = Result(() => Clamp(tangent, normal, 0, 0));
            Require(actual == expected, "internal-extreme-" + extremeRows.Count + "-" + actual + "-reference-" + expected);
            extremeRows.Add($"{Vector(normal)}:{Vector(tangent)}={actual}");
        }
        Require(extremeRows.Any(row => row.EndsWith("error:OverflowException", StringComparison.Ordinal)), "extreme-length-overflow-covered");
        Record("internal-axis-extreme-rne-and-length-overflow", extremeRows);

        var geometry = RigidGeometry.Box(new(S / 2, S / 3, S / 4));
        var body = RigidShapeMassProperties.CreateBody(1, S, geometry, default);
        Require(new PhysicsQuaternion(0, 0, S, S).TryNormalize(out var rotated), "rotated-pose");
        var moved = RigidShapeMassProperties.CreateBody(1, S, geometry, new(S / 4, 0, 0), orientation: rotated);
        var changedMomentum = RigidShapeMassProperties.CreateBody(1, S, geometry, default,
            velocity: new(S / 32, 0, 0), angularMomentum: new(S / 256, -S / 256, S / 256));
        var equalGeometry = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(geometry.Dimensions), default);
        var heavier = RigidShapeMassProperties.CreateBody(1, 2 * S, geometry, default);
        var otherGeometry = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Box(new(S / 4, S / 5, S / 6)), default);
        var input = new PhysicsVector3(S / 16 + 1, -S / 32 - 1, S / 64 + 1);
        var second = new PhysicsVector3(-S / 32 + 3, S / 64 - 5, S / 128 + 7);
        (ContactBody Body, PhysicsVector3 Input)[] requests = [(body, input), (body, input), (body, second), (body, input),
            (changedMomentum, input), (equalGeometry, input), (equalGeometry, input), (heavier, input), (heavier, input),
            (otherGeometry, input), (otherGeometry, input), (moved, input), (moved, input), (moved, second), (moved, second), (body, input)];
        var full = requests.Select(row => Result(() => RigidContactSolver.WorldInverseInertia(row.Body, row.Input))).ToArray();
        var mathRows = new List<string>();
        using (Begin(body))
            for (int i = 0; i < requests.Length; i++)
            {
                var request = requests[i];
                // Omega has a separate momentum key and may not overwrite a
                // remembered response for a different vector.
                if (request.Body == changedMomentum) _ = RigidContactSolver.AngularVelocity(request.Body);
                string actual = Result(() => RigidContactSolver.WorldInverseInertia(request.Body, request.Input));
                Require(actual == full[i] && actual.StartsWith("ok:", StringComparison.Ordinal), "body-math-request-" + i + "-" + actual);
                mathRows.Add(i + "=" + actual);
            }
        Record("body-math-last-vector-pose-ref-mass-momentum-and-repeat", mathRows);

        var huge = new PhysicsVector3(long.MaxValue, 0, 0);
        (ContactBody Body, PhysicsVector3 Input)[] retries = [(body, input), (body, huge), (body, huge),
            (body, second), (body, input), (moved, input), (moved, huge), (moved, huge),
            (moved, second), (moved, input), (body, input)];
        var retryFull = retries.Select(row => Result(() => RigidContactSolver.WorldInverseInertia(row.Body, row.Input))).ToArray();
        Require(retryFull.Count(value => value == "error:OverflowException") == 4, "four-transform-overflows");
        var retryRows = new List<string>();
        using (Begin(body))
            for (int i = 0; i < retries.Length; i++)
            {
                var request = retries[i];
                string actual = Result(() => RigidContactSolver.WorldInverseInertia(request.Body, request.Input));
                Require(actual == retryFull[i], "body-math-retry-" + i + "-" + actual + "-reference-" + retryFull[i]);
                retryRows.Add(i + "=" + actual);
            }
        Record("body-math-failed-transform-does-not-stamp-and-retry", retryRows);

        Require(checks.Count == 4, "four-aggregate-checks");
        Directory.CreateDirectory(output);
        using var file = File.Create(Path.Combine(output, "report.json"));
        using var writer = new Utf8JsonWriter(file, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteNumber("checkCount", checks.Count);
        writer.WriteString("authoritySha256", Hash(string.Join("\n", checks.Select(check => check.Name + "=" + check.Sha256))));
        writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteNumber("caseCount", check.CaseCount); writer.WriteString("sha256", check.Sha256); writer.WriteEndObject(); } writer.WriteEndArray();
        writer.WriteString("scope", "Four small aggregate baseline/candidate checks. Public ProjectImpulse uses six signed Unit axes and two normalized diagonals, inclusive public limits plus explicit first guard codes. Internal Clamp receives extreme raw axis tangents only through its existing entry; checked Int128/RNE original projection and unchanged public LengthRaw provide an independent numeric/overflow oracle. BodyMath Begin(candidate,true) is invoked and disposed normally; public WorldInverseInertia is compared with calls made outside every scope, including current pose, equal/distinct Geometry, mass, V/L, vector repetition and four failed transform retries. No private field writes, new proof injection, performance windows, snapshots, GPU or AOT certification. An equal Geometry's conservative reference-key miss is source-reviewed rather than inferred from identical numeric results.");
        writer.WriteEndObject();
    }
}
