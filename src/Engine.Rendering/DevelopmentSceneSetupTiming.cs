#if SHADER_DEVELOPMENT_WORKER
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime;

namespace Engine.Rendering;

/// <summary>Timing for the development host's first retained scene callback.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DevelopmentSceneSetupTiming : IDisposable
{
    [ThreadStatic] private static DevelopmentSceneSetupTiming? current;
    private readonly DevelopmentSceneSetupTiming? parent;
    private readonly long started = Stopwatch.GetTimestamp();
    private readonly TimeSpan jitStarted = JitInfo.GetCompilationTime(currentThread: true);
    private readonly (long Ticks, TimeSpan Jit, int Calls)[] stages = new (long, TimeSpan, int)[Enum.GetValues<Stage>().Length];
    private bool recording;

    internal enum Stage { Mesh, Material, Instance, RetainedSnapshot, RetainedRegistration, TextureValidation, TextureCopy }
    internal static bool Active => current is not null;

    public DevelopmentSceneSetupTiming()
    {
        parent = current;
        current = this;
    }

    internal static Measurement Measure(Stage stage) => current is { recording: false } active
        ? new(active, stage)
        : default;

    internal readonly struct Measurement : IDisposable
    {
        private readonly DevelopmentSceneSetupTiming? owner;
        private readonly Stage stage;
        private readonly long started;
        private readonly TimeSpan jit;

        internal Measurement(DevelopmentSceneSetupTiming owner, Stage stage)
        {
            this.owner = owner;
            this.stage = stage;
            owner.recording = true;
            started = Stopwatch.GetTimestamp();
            jit = JitInfo.GetCompilationTime(currentThread: true);
        }

        public void Dispose()
        {
            if (owner is null) return;
            ref var observation = ref owner.stages[(int)stage];
            observation.Ticks += Stopwatch.GetTimestamp() - started;
            observation.Jit += JitInfo.GetCompilationTime(currentThread: true) - jit;
            observation.Calls++;
            owner.recording = false;
        }
    }

    public void Dispose()
    {
        if (!ReferenceEquals(current, this)) return;
        current = parent;
        double wall = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        double jit = (JitInfo.GetCompilationTime(currentThread: true) - jitStarted).TotalMilliseconds;
        double engine = 0, engineJit = 0;
        foreach (var stage in Enum.GetValues<Stage>())
        {
            var (ticks, compilation, calls) = stages[(int)stage];
            if (calls == 0) continue;
            double milliseconds = ticks * 1000d / Stopwatch.Frequency;
            engine += milliseconds;
            engineJit += compilation.TotalMilliseconds;
            Console.WriteLine(FormattableString.Invariant(
                $"GAME_DEV_SETUP_API {stage} calls={calls} wallMs={milliseconds:F3} jitMs={compilation.TotalMilliseconds:F3}"));
        }
        Console.WriteLine(FormattableString.Invariant(
            $"GAME_DEV_SETUP_BREAKDOWN wallMs={wall:F3} jitMs={jit:F3} engineMs={engine:F3} engineJitMs={engineJit:F3} otherMs={Math.Max(0, wall - engine - Math.Max(0, jit - engineJit)):F3}"));
    }
}
#endif
