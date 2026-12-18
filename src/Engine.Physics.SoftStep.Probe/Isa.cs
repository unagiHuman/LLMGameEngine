using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>
/// Instruction-set report and a small measurement for the S4 decision: a contact-row
/// kernel (normal impulse with soft scales and clamp, 16k rows, SoA) in scalar,
/// Vector128 and Vector256, bit-compared. Vector256 lives only in this probe.
/// </summary>
internal static class Isa
{
    private const int N = 16384;

    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);
        var c = CultureInfo.InvariantCulture;
        var s = new StringBuilder();
        s.AppendLine($"runtime {Program.Runtime()} {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
        s.AppendLine($"Vector128.IsHardwareAccelerated {Vector128.IsHardwareAccelerated}");
        s.AppendLine($"Vector256.IsHardwareAccelerated {Vector256.IsHardwareAccelerated}");
        s.AppendLine($"Sse2 {Sse2.IsSupported} Sse41 {Sse41.IsSupported} Sse42 {Sse42.IsSupported} Avx {Avx.IsSupported} Avx2 {Avx2.IsSupported} Fma {Fma.IsSupported} Avx512F {Avx512F.IsSupported}");

        var rnd = new uint[1] { 7 };
        float Next() { rnd[0] = rnd[0] * 1664525u + 1013904223u; return (rnd[0] >> 8) * (1f / 16777216f); }
        float[] vn = new float[N], bias = new float[N], mass = new float[N], acc = new float[N];
        for (int i = 0; i < N; i++) { vn[i] = Next() * 2f - 1f; bias[i] = Next() * 0.1f - 0.05f; mass[i] = 0.5f + Next(); acc[i] = Next(); }
        float ms = 0.9385f, isc = 0.0615f;

        float[] a1 = (float[])acc.Clone(), a2 = (float[])acc.Clone(), a3 = (float[])acc.Clone();
        double tScalar = Time(() => Scalar(vn, bias, mass, a1, ms, isc));
        double t128 = Time(() => V128(vn, bias, mass, a2, ms, isc));
        double t256 = Time(() => V256(vn, bias, mass, a3, ms, isc));
        bool same128 = a1.AsSpan().SequenceEqual(a2), same256 = a1.AsSpan().SequenceEqual(a3);
        s.AppendLine(string.Format(c, "kernel rows={0} ns/row scalar={1:F3} vector128={2:F3} vector256={3:F3} (median of 31 runs x 200 passes)", N, tScalar, t128, t256));
        s.AppendLine($"bits scalar==vector128 {same128} scalar==vector256 {same256}");
        File.WriteAllText(Path.Combine(output, $"isa-{Program.Runtime()}.txt"), s.ToString());
        Console.Write(s.ToString());
        return same128 && same256 ? 0 : 6;
    }

    private static double Time(Action pass)
    {
        for (int i = 0; i < 50; i++) pass();
        var samples = new double[31];
        for (int r = 0; r < samples.Length; r++)
        {
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < 200; i++) pass();
            samples[r] = (Stopwatch.GetTimestamp() - t) * 1e9 / Stopwatch.Frequency / (200.0 * N);
        }
        Array.Sort(samples);
        return samples[samples.Length / 2];
    }

    private static void Scalar(float[] vn, float[] bias, float[] mass, float[] acc, float ms, float isc)
    {
        for (int i = 0; i < vn.Length; i++)
        {
            float impulse = -mass[i] * ms * (vn[i] + bias[i]) - isc * acc[i];
            float total = acc[i] + impulse;
            total = total > 0f ? total : 0f;
            acc[i] = total * 0.999f;
        }
    }

    private static void V128(float[] vn, float[] bias, float[] mass, float[] acc, float ms, float isc)
    {
        var Ms = Vector128.Create(ms); var Is = Vector128.Create(isc); var K = Vector128.Create(0.999f);
        for (int i = 0; i < vn.Length; i += 4)
        {
            var a = Vector128.LoadUnsafe(ref acc[i]);
            var impulse = -Vector128.LoadUnsafe(ref mass[i]) * Ms * (Vector128.LoadUnsafe(ref vn[i]) + Vector128.LoadUnsafe(ref bias[i])) - Is * a;
            var total = a + impulse;
            total = Vector128.ConditionalSelect(Vector128.GreaterThan(total, Vector128<float>.Zero), total, Vector128<float>.Zero);
            (total * K).StoreUnsafe(ref acc[i]);
        }
    }

    private static void V256(float[] vn, float[] bias, float[] mass, float[] acc, float ms, float isc)
    {
        var Ms = Vector256.Create(ms); var Is = Vector256.Create(isc); var K = Vector256.Create(0.999f);
        for (int i = 0; i < vn.Length; i += 8)
        {
            var a = Vector256.LoadUnsafe(ref acc[i]);
            var impulse = -Vector256.LoadUnsafe(ref mass[i]) * Ms * (Vector256.LoadUnsafe(ref vn[i]) + Vector256.LoadUnsafe(ref bias[i])) - Is * a;
            var total = a + impulse;
            total = Vector256.ConditionalSelect(Vector256.GreaterThan(total, Vector256<float>.Zero), total, Vector256<float>.Zero);
            (total * K).StoreUnsafe(ref acc[i]);
        }
    }
}
