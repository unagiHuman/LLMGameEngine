using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Samples.PhysicsMutable;

// The same diagnostic runs against both products. No proof or scratch field
// is edited; the existing internal integer entry point receives normal values.
internal static class LargeDynamicsDivideChecks
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.NonPublicMethods)]
    private static readonly Type MathType = Type.GetType("Engine.Physics.DynamicsMath, Engine.Physics", true)!;
    private static readonly MethodInfo Divide = MathType.GetMethod("Divide", BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static int Run(string[] args)
    {
        if (args.Length != 3 || args[0] != "--dynamics-divide-checks" || args[1] != "--output"
            || !Path.IsPathFullyQualified(args[2]) || Path.Exists(args[2]))
            throw new ArgumentException("Use --dynamics-divide-checks --output <absolute new directory>.");
        var transcript = new StringBuilder(); int count = 0, sharedFactorCases = 0;
        void Check(Int128 numerator, Int128 denominator)
        {
            string reference = Reference(numerator, denominator);
            string actual = Result(() => (long)Divide.Invoke(null, [numerator, denominator])!);
            if (actual != reference) throw new InvalidOperationException($"divide mismatch: {numerator}/{denominator}: {reference} != {actual}");
            transcript.Append(numerator.ToString(CultureInfo.InvariantCulture)).Append('/').Append(denominator.ToString(CultureInfo.InvariantCulture))
                .Append('=').Append(actual).Append('\n'); count++;
            if (denominator > 0 && (numerator & uint.MaxValue) == 0 && (denominator & uint.MaxValue) == 0
                && ((UInt128)denominator & ((UInt128)denominator - 1)) != 0) sharedFactorCases++;
        }
        Int128[] numerators = [Int128.MinValue, Int128.MinValue + 1, -((Int128)1 << 126), long.MinValue, -((Int128)1 << 63) - 1,
            -((Int128)1 << 32), -3, -1, 0, 1, 2, 3, (Int128)1 << 32, long.MaxValue, (Int128)1 << 63,
            (Int128)1 << 96, Int128.MaxValue - 1, Int128.MaxValue];
        Int128[] denominators = [Int128.MinValue, -1, 0, 1, 2, 3, 5, (Int128)3 << 32, (Int128)5 << 64,
            (Int128)3 << 96, (Int128)1 << 126, Int128.MaxValue];
        foreach (Int128 numerator in numerators) foreach (Int128 denominator in denominators) Check(numerator, denominator);
        // Every even/odd tie and its two adjacent integer values, including
        // quotients around both Int64 boundaries, with and without cancellation.
        Int128[] quotients = [0, 1, 2, 3, long.MaxValue - 1, long.MaxValue, (Int128)long.MaxValue + 1];
        Int128[] tieDenominators = [6, (Int128)6 << 32, (Int128)6 << 48];
        foreach (Int128 quotient in quotients) foreach (Int128 denominator in tieDenominators)
            foreach (int offset in new[] { -1, 0, 1 })
            {
                Int128 numerator = checked(quotient * denominator + denominator / 2 + offset);
                Check(numerator, denominator); Check(-numerator, denominator);
            }
        // Deterministic solver-scale signed Q32 products, non-power-of-two
        // determinants and denominator magnitudes above UInt64.
        ulong state = 0x10d15ea5;
        ulong Next() { unchecked { state ^= state << 13; state ^= state >> 7; state ^= state << 17; return state; } }
        for (int i = 0; i < 256; i++)
        {
            long velocity = (long)(Next() % (1UL << 34)) - (1L << 33);
            long metric = (long)(Next() % (1UL << 36)) + 1;
            Int128 numerator = checked((Int128)velocity * metric * (1L << 32));
            Int128 denominator = checked(((Int128)(Next() % (1UL << 32)) * 2 + 3) << 32);
            Check(numerator, denominator);
            Check(numerator, checked(denominator + 1));
        }
        Directory.CreateDirectory(args[2]);
        using (var file = File.Create(Path.Combine(args[2], "report.json")))
        using (var writer = new Utf8JsonWriter(file))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed");
            writer.WriteNumber("checkCount", count); writer.WriteNumber("sharedFactorCases", sharedFactorCases);
            writer.WriteString("semanticSha256", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(transcript.ToString()))));
            writer.WriteString("scope", "Independent BigInteger quotient/remainder and nearest-even oracle; existing internal Divide invoked through reflection with normal inputs. Signed extremes, invalid denominator precedence, power2/general, low32 factor matches/misses, ties and overflow at Int64 boundaries, deterministic Q32 solver products. No private fields edited, performance measurement or other numeric suite.");
            writer.WriteEndObject();
        }
        Console.WriteLine($"divide-checks passed: {count}"); return 0;
    }

    private static string Reference(Int128 numerator, Int128 denominator)
    {
        if (denominator <= 0) return "error:DYNAMICS_DENOMINATOR";
        BigInteger n = BigInteger.Abs((BigInteger)numerator), d = (BigInteger)denominator;
        BigInteger q = BigInteger.DivRem(n, d, out BigInteger r);
        if (r > d - r || r == d - r && !q.IsEven) q++;
        if (numerator < 0) q = -q;
        return q < long.MinValue || q > long.MaxValue ? "error:OverflowException" : "ok:" + q.ToString(CultureInfo.InvariantCulture);
    }
    private static string Result(Func<long> action)
    {
        try { return "ok:" + action().ToString(CultureInfo.InvariantCulture); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException is not null) error = error.InnerException;
            if (error is Engine.Physics.RigidBodyException rigid) return "error:" + rigid.Code;
            if (error is OverflowException) return "error:OverflowException";
            throw;
        }
    }
}
