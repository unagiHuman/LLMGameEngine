using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsMutable;

internal static class LargeContactLocalChecks
{
    private static readonly MethodInfo Local = typeof(RigidDynamicsWorld).GetMethod("Local", BindingFlags.Static | BindingFlags.NonPublic)!;
    internal static int Run(string[] args)
    {
        if (args.Length != 3 || args[0] != "--contact-local-checks" || args[1] != "--output"
            || !Path.IsPathFullyQualified(args[2]) || Path.Exists(args[2]))
            throw new ArgumentException("Use --contact-local-checks --output <absolute new directory>.");
        const long s = Fix64.Scale;
        var geometry = RigidGeometry.Box(new(s / 8, s / 4, s / 2));
        var q = new PhysicsQuaternion(s / 5, -s / 4, s / 3, s); q.TryNormalize(out q);
        var diagonal = new PhysicsQuaternion(s / 2, s / 2, s / 2, s / 2);
        PhysicsQuaternion[] orientations = [PhysicsQuaternion.Identity, -PhysicsQuaternion.Identity, q, -q,
            diagonal, -diagonal, new(0, 0, 0, s + 31), new(0, 0, 0, s + 33), default,
            new(long.MinValue, 0, 0, s), new(0, long.MinValue, 0, s), new(0, 0, long.MinValue, s),
            new(long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue)];
        PhysicsVector3[] points = [default, new(3 * s, -2 * s, s / 17), new(s / 2, -s / 7, s / 3),
            new(long.MinValue, long.MaxValue, 0)];
        var transcript = new StringBuilder(); int count = 0;
        foreach (bool shaped in new[] { false, true }) foreach (var orientation in orientations) foreach (var point in points)
        {
            var body = new ContactBody(new(new(1, RigidShape.Box, s, new(s / 8, s / 4, s / 2)),
                new(s / 2, -s / 7, s / 3), default, orientation, default), Geometry: shaped ? geometry : null);
            // Invoke twice, then change the raw pose and point. Shared geometry
            // matrix reuse must not turn either change into a stale transform.
            for (int pass = 0; pass < 3; pass++)
            {
                var input = pass == 2 ? body with { State = body.State with { Position = new(-s, s / 11, s / 13) } } : body;
                string expected = Result(() => input.State.Orientation.Conjugate().Rotate(point - input.State.Position));
                string actual = Result(() => (PhysicsVector3)Local.Invoke(null, [input, point])!);
                if (expected != actual) throw new InvalidOperationException($"contact local mismatch: {shaped}/{orientation}/{point}/{pass}: {expected} != {actual}");
                transcript.Append(shaped).Append('/').Append(orientation).Append('/').Append(point).Append('/').Append(pass)
                    .Append('=').Append(actual).Append('\n'); count++;
            }
        }
        Directory.CreateDirectory(args[2]); using var file = File.Create(Path.Combine(args[2], "report.json"));
        using var writer = new Utf8JsonWriter(file); writer.WriteStartObject(); writer.WriteString("status", "passed");
        writer.WriteNumber("checkCount", count);
        writer.WriteString("semanticSha256", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(transcript.ToString()))));
        writer.WriteString("scope", "Original conjugate/point-subtract/Rotate oracle versus existing private Local invoked with normal inputs. Raw/shaped, signed identity, general3D rotation, norm64 boundary, malformed quaternion, conjugate-first and point-difference overflow, shared Geometry repeated matrix hits and changed Position. No private field writes, Body-validity certification or performance measurement.");
        writer.WriteEndObject(); Console.WriteLine($"contact-local-checks passed: {count}"); return 0;
    }
    private static string Result(Func<PhysicsVector3> action)
    {
        try { var value = action(); return string.Create(CultureInfo.InvariantCulture, $"ok:{value.XRaw},{value.YRaw},{value.ZRaw}"); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException;
            if (error is ArgumentOutOfRangeException range) return "error:ArgumentOutOfRangeException:" + range.ParamName;
            if (error is OverflowException) return "error:OverflowException";
            if (error is RigidBodyException rigid) return "error:" + rigid.Code;
            throw;
        }
    }
}
