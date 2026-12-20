using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Js.Ecs.Fast;
using Samples.FastBoids;

internal sealed class Scene : IDisposable
{
    internal const double Period = 1000 * Flock.Dt;
    private const int Limit = 4;
    internal readonly Flock Flock;
    private readonly FastRenderBridge bridge;
    private readonly nint matrices;
    private double last = -1, remainder;
    internal double Dropped { get; private set; }
    internal readonly long[] Durations = new long[Limit];
    internal int Steps { get; private set; }

    internal unsafe Scene(int count)
    {
        if (count is not (1024 or 4096 or 16384 or 32768))
            throw new ArgumentOutOfRangeException(nameof(count));
        Flock = new Flock(count, threads: 1);
        try
        {
            var pose = new FastRenderPose(Flock.Px, Flock.Py, Flock.Pz)
            {
                OrientationX = Flock.Qx, OrientationY = Flock.Qy,
                OrientationZ = Flock.Qz, OrientationW = Flock.Qw
            };
            bridge = new FastRenderBridge(Flock.World, [new FastRenderKind(0, "boid", Flock.Boids, pose)]);
            bridge.Sync();
            // FastRenderBridge owns a permanently pinned array.
            var data = bridge.Matrices(0);
            fixed (float* p = data.Span) matrices = (nint)p;
            if (matrices == 0 || data.Length != 16 * count || bridge.Count(0) != count)
                throw new InvalidOperationException();
        }
        catch { bridge?.Dispose(); Flock.Dispose(); throw; }
    }

    internal int Update(double ms)
    {
        if (!double.IsFinite(ms) || ms < 0 || ms < last || ms > 9e12) return -1;
        double elapsed = remainder + (last < 0 ? 0 : ms - last);
        double due = Math.Floor(elapsed / Period);
        int steps = (int)Math.Min(due, Limit);
        for (int i = 0; i < steps; i++)
        {
            long start = Stopwatch.GetTimestamp();
            Flock.Step();
            Durations[i] = Stopwatch.GetTimestamp() - start;
        }
        last = ms;
        remainder = elapsed - due * Period;
        Dropped += (due - steps) * Period;
        return Steps = steps;
    }

    internal nint Frame()
    {
        bridge.Write(remainder / Period);
        return matrices;
    }

    internal string Hash() => Convert.ToHexString(SHA256.HashData(Flock.World.Save()));
    public void Dispose() { bridge.Dispose(); Flock.Dispose(); }
}

internal static class Exports
{
    private static Scene? current;
    private static nint text;

    [UnmanagedCallersOnly(EntryPoint = "boids_init")]
    public static int Init(int count)
    {
        try
        {
            var next = new Scene(count);
            var old = current;
            current = next;
            old?.Dispose();
            return 1;
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_update")]
    public static int Update(double ms)
    {
        try { return current?.Update(ms) ?? -1; }
        catch { return -1; }
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_frame")]
    public static nint Frame()
    {
        try { return current?.Frame() ?? 0; }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_step_ms")]
    public static double StepMs(int index) =>
        current is { } s && (uint)index < (uint)s.Steps ? s.Durations[index] * 1000d / Stopwatch.Frequency : -1;

    [UnmanagedCallersOnly(EntryPoint = "boids_tick")]
    public static double Tick() => current?.Flock.World.Tick ?? -1;

    [UnmanagedCallersOnly(EntryPoint = "boids_side")]
    public static float Side() => current?.Flock.Side ?? 0;

    [UnmanagedCallersOnly(EntryPoint = "boids_dropped_ms")]
    public static double Dropped() => current?.Dropped ?? -1;

    // Returned UTF-8 belongs to the module until the next text result or dispose.
    private static nint Replace(string value)
    {
        nint next = Marshal.StringToCoTaskMemUTF8(value);
        Marshal.FreeCoTaskMem(text);
        return text = next;
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_hash")]
    public static nint Hash()
    {
        try { return current is null ? 0 : Replace(current.Hash()); }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_measure")]
    public static nint Measure(int count)
    {
        try { return Replace(Benchmark.Run(count)); }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "boids_dispose")]
    public static void Dispose()
    {
        current?.Dispose();
        current = null;
        Marshal.FreeCoTaskMem(text);
        text = 0;
    }
}
