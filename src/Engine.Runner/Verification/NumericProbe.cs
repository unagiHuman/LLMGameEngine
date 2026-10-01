using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Runner.Verification;

/// <summary>W2 numeric evidence harness. References and timing stay on the reporting side.</summary>
internal static class NumericProbe
{
    private const string SuiteVersion = "w2-numeric-probe-v1";
    private const int WarmupIterations = 1024;
    private const int MaximumFixtureBytes = 1_048_576;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static int Execute(string fixturePath)
    {
        NumericFixture fixture;
        string fixtureSha256;
        try
        {
            if (new FileInfo(fixturePath).Length > MaximumFixtureBytes)
            {
                throw new InvalidDataException("The fixture exceeds the 1 MiB input limit.");
            }

            var bytes = File.ReadAllBytes(fixturePath);
            if (bytes.Length is 0 or > MaximumFixtureBytes)
            {
                throw new InvalidDataException("The fixture must contain between 1 byte and 1 MiB.");
            }

            fixture = JsonSerializer.Deserialize(bytes, NumericJsonContext.Default.NumericFixture)
                ?? throw new InvalidDataException("The fixture must contain a JSON object.");
            ValidateFixture(fixture);
            fixtureSha256 = Hash(bytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or ArgumentException or FormatException or OverflowException)
        {
            Console.Error.WriteLine($"Numeric fixture error: {error.Message}");
            return 1;
        }

        var observations = new List<NumericObservation>();
        foreach (var test in fixture.Cases)
        {
            var expected = new ExpectedResult(test.ExpectedRaw, test.ExpectedText, test.ExpectedError);
            var actual = Capture(() => ExecuteOperation(test.Operation, test.A, test.B));
            AddObservation(observations, test.Id, test.Operation, test.A, test.B, actual, expected);
        }

        var random = new Xorshift32(uint.Parse(fixture.Seed, NumberStyles.AllowHexSpecifier, Invariant));
        for (var i = 0; i < fixture.RandomPairs; i++)
        {
            var a = random.NextInt64();
            var b = random.NextInt64();
            foreach (var operation in new[] { "add", "sub", "neg", "mul", "div" })
            {
                var expected = ReferenceOperation(operation, a, b);
                var actual = Capture(() => ExecuteOperation(operation, Text(a), Text(b)));
                AddObservation(observations, $"random-{i:D4}-{operation}", operation,
                    Text(a), Text(b), actual, expected);
            }
        }

        for (var i = 0; i < fixture.RoundTripSamples; i++)
        {
            var raw = random.NextInt64();
            var actual = Capture(() =>
            {
                var text = Fix64.FromRaw(raw).ToString();
                var rational = DecimalRational(text);
                if (rational.Numerator * Fix64.Scale != (BigInteger)raw * rational.Denominator)
                {
                    return new ActualValue(Text(raw), text, "ExactDecimalMismatch");
                }

                return new ActualValue(Text(Fix64.Parse(text).Raw), text, null);
            });
            AddObservation(observations, $"roundtrip-{i:D4}", "exact-decimal-roundtrip",
                Text(raw), null, actual, new ExpectedResult(Text(raw), null, null));
        }

        for (var i = 0; i < fixture.DecimalSamples; i++)
        {
            var input = GenerateDecimal(ref random, i);
            var rational = DecimalRational(input);
            var expectedRaw = ReferenceRaw(rational.Numerator * Fix64.Scale, rational.Denominator);
            var actual = Capture(() =>
            {
                var value = Fix64.Parse(input);
                var errorTwice = BigInteger.Abs((BigInteger)value.Raw * rational.Denominator -
                    rational.Numerator * Fix64.Scale) * 2;
                return new ActualValue(Text(value.Raw), value.ToString(),
                    errorTwice <= rational.Denominator ? null : "QuantizationErrorExceedsHalfLsb");
            });
            AddObservation(observations, $"decimal-{i:D4}", "decimal-quantization",
                input, null, actual, new ExpectedResult(Text(expectedRaw), null, null));
        }

        var previousCulture = CultureInfo.CurrentCulture;
        ActualValue localeActual;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            localeActual = Capture(() =>
            {
                var value = Fix64.Parse("1.5");
                var comma = Capture(() => new ActualValue(Text(Fix64.Parse("1,5").Raw), null, null));
                return new ActualValue(Text(value.Raw), value.ToString(),
                    comma.Error == nameof(FormatException) ? null : "LocaleGrammarMismatch");
            });
        }
        catch (Exception error)
        {
            localeActual = new ActualValue(null, null, error.GetType().Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        AddObservation(observations, "locale-de-DE", "locale-independent", "1.5", "1,5",
            localeActual, new ExpectedResult("6442450944", "1.5", null));

        var motions = fixture.Motions.Select(RunMotion).ToArray();
        var benchmarks = new[]
        {
            Measure("arithmetic", fixture.BenchmarkIterations, ArithmeticWorkload),
            Measure("one-axis-sphere-motion", fixture.BenchmarkIterations, MotionWorkload)
        };
        var payload = BuildPayload(fixtureSha256, observations, motions);
        var passed = observations.Count(item => item.Passed) + motions.Count(item => item.Passed);
        var failed = observations.Count + motions.Length - passed;
        var report = new NumericProbeReport(
            1, "engine.numeric.probe", SuiteVersion, Fix64.ContractId, fixtureSha256,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            RuntimeInformation.ProcessArchitecture.ToString(), RuntimeInformation.RuntimeIdentifier,
            Environment.Version.ToString(), failed == 0 ? "passed" : "failed", passed, failed,
            Hash(Encoding.UTF8.GetBytes(payload)), payload, observations.ToArray(), motions, benchmarks,
            [
                "This is the W2 Q32.32 prototype; adoption is deferred to W4.",
                "ARM64, macOS, Linux, Android, Quest, and iOS have not been verified by this Windows-first run.",
                "Single-axis analytic sphere motion has no collision, rotation, vector, sqrt, or normalization solver.",
                "Timing has no acceptance threshold and does not represent decimal Parse or ToString throughput.",
                "Stopwatch timing and allocation metadata are Host observations and never feed Simulation state."
            ]);
        Console.WriteLine(JsonSerializer.Serialize(report, NumericJsonContext.Default.NumericProbeReport));
        return failed == 0 ? 0 : 1;
    }

    private static ActualValue ExecuteOperation(string operation, string? a, string? b)
    {
        var value = operation switch
        {
            "parse" => Fix64.Parse(a!),
            "fromInt64" => Fix64.FromInt64(ReadInt64(a)),
            "add" => Fix64.FromRaw(ReadInt64(a)) + Fix64.FromRaw(ReadInt64(b)),
            "sub" => Fix64.FromRaw(ReadInt64(a)) - Fix64.FromRaw(ReadInt64(b)),
            "neg" => -Fix64.FromRaw(ReadInt64(a)),
            "mul" => Fix64.FromRaw(ReadInt64(a)) * Fix64.FromRaw(ReadInt64(b)),
            "div" => Fix64.FromRaw(ReadInt64(a)) / Fix64.FromRaw(ReadInt64(b)),
            "format" => Fix64.FromRaw(ReadInt64(a)),
            "motion-invalid-dt" => SphereMotion.Step(new SphereState(Fix64.Zero, Fix64.One, Fix64.One),
                Fix64.Zero, Fix64.FromRaw(ReadInt64(a))).Position,
            "motion-invalid-radius" => SphereMotion.Step(
                new SphereState(Fix64.Zero, Fix64.One, Fix64.FromRaw(ReadInt64(a))),
                Fix64.Zero, Fix64.One).Position,
            "motion-intermediate-overflow" => SphereMotion.Step(
                new SphereState(Fix64.Zero, Fix64.Zero, Fix64.One),
                Fix64.MaxValue, Fix64.FromInt64(2)).Position,
            _ => throw new InvalidDataException("Unknown numeric operation.")
        };
        return new ActualValue(Text(value.Raw), operation == "format" ? value.ToString() : null, null);
    }

    private static ExpectedResult ReferenceOperation(string operation, long a, long b)
    {
        try
        {
            var raw = operation switch
            {
                "add" => ReferenceRaw((BigInteger)a + b, BigInteger.One),
                "sub" => ReferenceRaw((BigInteger)a - b, BigInteger.One),
                "neg" => ReferenceRaw(-(BigInteger)a, BigInteger.One),
                "mul" => ReferenceRaw((BigInteger)a * b, Fix64.Scale),
                "div" => ReferenceRaw((BigInteger)a * Fix64.Scale, b),
                _ => throw new InvalidDataException("Unknown reference operation.")
            };
            return new ExpectedResult(Text(raw), null, null);
        }
        catch (Exception error) when (error is OverflowException or DivideByZeroException)
        {
            return new ExpectedResult(null, null, error.GetType().Name);
        }
    }

    // Independent oracle: magnitude division, midpoint/even decision, sign, and then range.
    // It deliberately does not call the Core arithmetic or parser helpers.
    private static long ReferenceRaw(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
        {
            throw new DivideByZeroException();
        }

        var negative = numerator.Sign * denominator.Sign < 0;
        var divisor = BigInteger.Abs(denominator);
        var magnitude = BigInteger.DivRem(BigInteger.Abs(numerator), divisor, out var remainder);
        var comparison = (remainder * 2).CompareTo(divisor);
        if (comparison > 0 || (comparison == 0 && !magnitude.IsEven))
        {
            magnitude++;
        }

        var signed = negative ? -magnitude : magnitude;
        if (signed < long.MinValue || signed > long.MaxValue)
        {
            throw new OverflowException();
        }

        return (long)signed;
    }

    private static (BigInteger Numerator, BigInteger Denominator) DecimalRational(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new FormatException("A decimal reference needs integer digits.");
        }

        var start = text[0] == '-' ? 1 : 0;
        var point = text.IndexOf('.');
        var integerEnd = point < 0 ? text.Length : point;
        if (integerEnd == start || (point >= 0 && point == text.Length - 1))
        {
            throw new FormatException("A decimal reference needs digits on both sides of its decimal point.");
        }

        var digitCount = 0;
        for (var i = start; i < text.Length; i++)
        {
            if (i == point)
            {
                continue;
            }

            if (text[i] is < '0' or > '9')
            {
                throw new FormatException("A decimal reference requires the ASCII decimal grammar.");
            }

            digitCount++;
        }

        if (digitCount is 0 or > 128)
        {
            throw new FormatException("A decimal reference requires 1 to 128 digits.");
        }

        var numerator = BigInteger.Parse(text.Replace(".", string.Empty, StringComparison.Ordinal),
            NumberStyles.AllowLeadingSign, Invariant);
        var denominator = BigInteger.Pow(10, point < 0 ? 0 : text.Length - point - 1);
        return (numerator, denominator);
    }

    private static string GenerateDecimal(ref Xorshift32 random, int sample)
    {
        var sign = (random.NextUInt32() & 1) == 0 ? string.Empty : "-";
        var integer = (random.NextUInt32() % 1_000_000).ToString(Invariant);
        var digits = new StringBuilder();
        for (var i = 0; i < 1 + sample % 40; i++)
        {
            digits.Append((char)('0' + random.NextUInt32() % 10));
        }

        return sign + integer + "." + digits;
    }

    private static MotionResult RunMotion(MotionFixture motion)
    {
        var states = new List<MotionState>();
        var maxPositionError = BigInteger.Zero;
        var maxVelocityError = BigInteger.Zero;
        var passed = true;
        string? error = null;
        try
        {
            var state = new SphereState(Fix64.Parse(motion.Position), Fix64.Parse(motion.Velocity),
                Fix64.Parse(motion.Radius));
            var acceleration = Fix64.Parse(motion.Acceleration);
            var dt = Fix64.Parse(motion.Dt);
            var x0 = DecimalReferenceRaw(motion.Position);
            var v0 = DecimalReferenceRaw(motion.Velocity);
            var radius = DecimalReferenceRaw(motion.Radius);
            var a = DecimalReferenceRaw(motion.Acceleration);
            var d = DecimalReferenceRaw(motion.Dt);
            var scale = new BigInteger(Fix64.Scale);
            var positionTolerance = new BigInteger(ReadInt64(motion.PositionToleranceRaw));
            var velocityTolerance = new BigInteger(ReadInt64(motion.VelocityToleranceRaw));
            passed = state.Position.Raw == x0 && state.Velocity.Raw == v0 && state.Radius.Raw == radius &&
                acceleration.Raw == a && dt.Raw == d;

            for (var tick = 0; tick <= motion.Ticks; tick++)
            {
                if (tick > 0)
                {
                    state = SphereMotion.Step(state, acceleration, dt);
                }

                var n = new BigInteger(tick);
                var expectedPosition = ReferenceRaw(2 * (BigInteger)x0 * scale * scale +
                    2 * (BigInteger)v0 * d * n * scale +
                    (BigInteger)a * d * d * n * n, 2 * scale * scale);
                var expectedVelocity = ReferenceRaw(v0 * scale + (BigInteger)a * d * n, scale);
                var positionError = BigInteger.Abs((BigInteger)state.Position.Raw - expectedPosition);
                var velocityError = BigInteger.Abs((BigInteger)state.Velocity.Raw - expectedVelocity);
                maxPositionError = BigInteger.Max(maxPositionError, positionError);
                maxVelocityError = BigInteger.Max(maxVelocityError, velocityError);
                var tickPassed = positionError <= positionTolerance && velocityError <= velocityTolerance &&
                    state.Radius.Raw == radius;
                passed &= tickPassed;
                states.Add(new MotionState(tick, Text(state.Position.Raw), Text(state.Velocity.Raw),
                    Text(state.Radius.Raw), Text(expectedPosition), Text(expectedVelocity),
                    positionError.ToString(Invariant), velocityError.ToString(Invariant), tickPassed));
            }

            if (motion.ExpectedFinalPositionRaw is not null)
            {
                passed &= Text(state.Position.Raw) == motion.ExpectedFinalPositionRaw;
            }

            if (motion.ExpectedFinalVelocityRaw is not null)
            {
                passed &= Text(state.Velocity.Raw) == motion.ExpectedFinalVelocityRaw;
            }
        }
        catch (Exception exception)
        {
            passed = false;
            error = exception.GetType().Name;
        }

        return new MotionResult(motion.Id, motion.Ticks, passed ? "passed" : "failed", passed,
            maxPositionError.ToString(Invariant), maxVelocityError.ToString(Invariant), error, states.ToArray());
    }

    private static long DecimalReferenceRaw(string text)
    {
        var rational = DecimalRational(text);
        return ReferenceRaw(rational.Numerator * Fix64.Scale, rational.Denominator);
    }

    private static ActualValue Capture(Func<ActualValue> action)
    {
        try
        {
            return action();
        }
        catch (Exception error)
        {
            return new ActualValue(null, null, error.GetType().Name);
        }
    }

    private static void AddObservation(List<NumericObservation> observations, string id, string operation,
        string? inputA, string? inputB, ActualValue actual, ExpectedResult expected)
    {
        var passed = actual.Raw == expected.Raw && actual.Error == expected.Error &&
            (expected.Text is null || actual.Text == expected.Text);
        observations.Add(new NumericObservation(id, operation, inputA, inputB, actual.Raw, actual.Text,
            actual.Error, expected, passed));
    }

    private static string BuildPayload(string fixtureHash, List<NumericObservation> observations,
        MotionResult[] motions)
    {
        var payload = new StringBuilder();
        payload.Append("suiteVersion=").Append(SuiteVersion).Append('\n');
        payload.Append("contractId=").Append(Fix64.ContractId).Append('\n');
        payload.Append("fixtureSha256=").Append(fixtureHash).Append('\n');
        foreach (var observation in observations)
        {
            var actual = new PayloadObservation(observation.Id, observation.Operation,
                observation.Raw, observation.Text, observation.Error);
            payload.Append("observation=")
                .Append(JsonSerializer.Serialize(actual, NumericJsonContext.Default.PayloadObservation))
                .Append('\n');
        }

        foreach (var motion in motions)
        {
            foreach (var state in motion.States)
            {
                payload.Append("motion=").Append(motion.Id).Append('\t')
                    .Append(state.Tick.ToString(Invariant)).Append('\t')
                    .Append(state.PositionRaw).Append('\t').Append(state.VelocityRaw).Append('\t')
                    .Append(state.RadiusRaw).Append('\n');
            }
        }

        return payload.ToString();
    }

    private static BenchmarkResult Measure(string name, int iterations, Func<int, ulong> workload)
    {
        var warmupChecksum = workload(WarmupIterations);
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var checksum = workload(iterations);
        var elapsed = Stopwatch.GetElapsedTime(start);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        return new BenchmarkResult(name, iterations, WarmupIterations, elapsed.TotalMilliseconds,
            Text(allocated), checksum.ToString(Invariant), warmupChecksum.ToString(Invariant));
    }

    private static ulong ArithmeticWorkload(int iterations)
    {
        var checksum = 14_695_981_039_346_656_037UL;
        for (var i = 0; i < iterations; i++)
        {
            var left = Fix64.FromRaw(Fix64.Scale + (long)(i % 997) * 4093);
            var right = Fix64.FromRaw(Fix64.Scale / 2 + (long)(i % 991) * 1013);
            var value = ((left + right) * right) - left / right;
            checksum = unchecked((checksum ^ (ulong)value.Raw) * 1_099_511_628_211UL);
        }

        return checksum;
    }

    private static ulong MotionWorkload(int iterations)
    {
        var checksum = 14_695_981_039_346_656_037UL;
        for (var i = 0; i < iterations; i++)
        {
            var state = new SphereState(Fix64.FromRaw((long)(i % 97) * Fix64.Scale),
                Fix64.FromRaw((long)(i % 31) * Fix64.Scale), Fix64.One);
            var dt = Fix64.FromRaw(Fix64.Scale / 128 + i % 17);
            var next = SphereMotion.Step(state, Fix64.FromRaw(Fix64.Scale / 4), dt);
            checksum = unchecked((checksum ^ (ulong)next.Position.Raw) * 1_099_511_628_211UL);
            checksum = unchecked((checksum ^ (ulong)next.Velocity.Raw) * 1_099_511_628_211UL);
            checksum = unchecked((checksum ^ (ulong)next.Radius.Raw) * 1_099_511_628_211UL);
        }

        return checksum;
    }

    private static void ValidateFixture(NumericFixture fixture)
    {
        if (fixture.SchemaVersion != 1 || fixture.ContractId != Fix64.ContractId || fixture.Seed != "9e3779b9")
        {
            throw new InvalidDataException("Unsupported fixture schema, contract, or seed.");
        }

        if (fixture.RandomPairs != 512 || fixture.RoundTripSamples != 256 || fixture.DecimalSamples != 256 ||
            fixture.BenchmarkIterations != 100000 || fixture.Cases is not { Length: > 0 and <= 256 } ||
            fixture.Motions is not { Length: > 0 and <= 16 })
        {
            throw new InvalidDataException("Unsupported numeric suite counts or fixture case limits.");
        }

        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in fixture.Cases)
        {
            if (test is null)
            {
                throw new InvalidDataException("A golden case cannot be null.");
            }

            ValidateId(test.Id, identifiers);
            if ((test.ExpectedRaw is null) == (test.ExpectedError is null) ||
                test.ExpectedError is not (null or "OverflowException" or "DivideByZeroException" or
                    "FormatException" or "ArgumentNullException" or "ArgumentOutOfRangeException") ||
                test.ExpectedText?.Length > 512 || test.A?.Length > 512 || test.B?.Length > 512)
            {
                throw new InvalidDataException("A golden case has invalid expectations or oversized input.");
            }

            if (test.ExpectedRaw is not null)
            {
                _ = ReadInt64(test.ExpectedRaw);
            }

            switch (test.Operation)
            {
                case "parse":
                case "motion-intermediate-overflow":
                    break;
                case "add":
                case "sub":
                case "mul":
                case "div":
                    _ = ReadInt64(test.A);
                    _ = ReadInt64(test.B);
                    break;
                case "fromInt64":
                case "neg":
                case "motion-invalid-dt":
                case "motion-invalid-radius":
                    _ = ReadInt64(test.A);
                    break;
                case "format":
                    _ = ReadInt64(test.A);
                    if (test.ExpectedText is null)
                    {
                        throw new InvalidDataException("A format golden case requires expectedText.");
                    }

                    break;
                default:
                    throw new InvalidDataException("Unknown golden operation.");
            }
        }

        foreach (var motion in fixture.Motions)
        {
            if (motion is null)
            {
                throw new InvalidDataException("A motion scenario cannot be null.");
            }

            ValidateId(motion.Id, identifiers);
            if (motion.Ticks is < 1 or > 4096 || ReadInt64(motion.PositionToleranceRaw) < 0 ||
                ReadInt64(motion.VelocityToleranceRaw) < 0)
            {
                throw new InvalidDataException("Motion ticks or raw tolerances are outside the input limits.");
            }

            _ = DecimalReferenceRaw(motion.Position);
            _ = DecimalReferenceRaw(motion.Velocity);
            _ = DecimalReferenceRaw(motion.Acceleration);
            if (DecimalReferenceRaw(motion.Radius) <= 0 || DecimalReferenceRaw(motion.Dt) <= 0)
            {
                throw new InvalidDataException("A motion scenario requires a positive represented radius and dt.");
            }

            if (motion.ExpectedFinalPositionRaw is not null)
            {
                _ = ReadInt64(motion.ExpectedFinalPositionRaw);
            }

            if (motion.ExpectedFinalVelocityRaw is not null)
            {
                _ = ReadInt64(motion.ExpectedFinalVelocityRaw);
            }
        }
    }

    private static void ValidateId(string id, HashSet<string> identifiers)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 96 ||
            id.Any(value => value is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or
                >= '0' and <= '9' or '-' or '_' or '.')) || !identifiers.Add(id))
        {
            throw new InvalidDataException("Case ids must be unique ASCII identifiers of 1 to 96 characters.");
        }
    }

    private static long ReadInt64(string? value)
    {
        if (value is null || !long.TryParse(value, NumberStyles.AllowLeadingSign, Invariant, out var parsed) ||
            Text(parsed) != value)
        {
            throw new InvalidDataException("Raw and Int64 fixture fields require canonical decimal strings.");
        }

        return parsed;
    }

    private static string Text(long value) => value.ToString(Invariant);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private struct Xorshift32(uint seed)
    {
        private uint state = seed;

        public uint NextUInt32()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }

        public long NextInt64()
        {
            var upper = NextUInt32();
            var lower = NextUInt32();
            return unchecked((long)(((ulong)upper << 32) | lower));
        }
    }
}

internal sealed record NumericFixture(int SchemaVersion, string ContractId, string Seed, int RandomPairs,
    int RoundTripSamples, int DecimalSamples, int BenchmarkIterations, GoldenCase[] Cases, MotionFixture[] Motions);

internal sealed record GoldenCase(string Id, string Operation, string? A, string? B, string? ExpectedRaw,
    string? ExpectedError, string? ExpectedText);

internal sealed record MotionFixture(string Id, string Position, string Velocity, string Radius,
    string Acceleration, string Dt, int Ticks, string PositionToleranceRaw, string VelocityToleranceRaw,
    string? ExpectedFinalPositionRaw, string? ExpectedFinalVelocityRaw);

internal sealed record ActualValue(string? Raw, string? Text, string? Error);
internal sealed record ExpectedResult(string? Raw, string? Text, string? Error);
internal sealed record NumericObservation(string Id, string Operation, string? InputA, string? InputB,
    string? Raw, string? Text, string? Error, ExpectedResult Expected, bool Passed);
internal sealed record PayloadObservation(string Id, string Operation, string? Raw, string? Text, string? Error);
internal sealed record MotionState(int Tick, string PositionRaw, string VelocityRaw, string RadiusRaw,
    string ExpectedPositionRaw, string ExpectedVelocityRaw, string PositionErrorRaw, string VelocityErrorRaw, bool Passed);
internal sealed record MotionResult(string Id, int Ticks, string Status, bool Passed, string MaxPositionErrorRaw,
    string MaxVelocityErrorRaw, string? Error, MotionState[] States);
internal sealed record BenchmarkResult(string Name, int Iterations, int WarmupIterations,
    double ElapsedMilliseconds, string AllocatedBytes, string Checksum, string WarmupChecksum);
internal sealed record NumericProbeReport(int SchemaVersion, string Event, string SuiteVersion, string ContractId,
    string FixtureSha256, string Mode, string Architecture, string RuntimeIdentifier, string RuntimeVersion,
    string Status, int PassedCases, int FailedCases, string RawFingerprint, string RawPayload,
    NumericObservation[] Observations, MotionResult[] Motions, BenchmarkResult[] Benchmarks, string[] Limitations);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16)]
[JsonSerializable(typeof(NumericFixture))]
[JsonSerializable(typeof(NumericProbeReport))]
[JsonSerializable(typeof(PayloadObservation))]
internal partial class NumericJsonContext : JsonSerializerContext;
