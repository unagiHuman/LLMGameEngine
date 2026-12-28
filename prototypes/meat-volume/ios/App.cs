using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Platform.Ios;
using Foundation;
using UIKit;
using PointerSample = Engine.Gameplay.PointerSample;

namespace MeatVolumePrototype.Ios;

internal static class App
{
    private static void Main(string[] args)
    {
        string[] all = NSProcessInfo.ProcessInfo.Arguments; int soak = Array.IndexOf(all, "--soak"), seconds = soak > 0 ? int.Parse(all[soak + 1]) : 0;
        IosGameHost.Run(args, () => new MeatPhone(all.Contains("--self-test") || seconds > 0, seconds, Array.IndexOf(all, "--fine") is >= 0 and var fine ? ["--fine", all[fine + 1]] : ["--fine", "1280"]));
    }
}

/// <summary>The evening on an iPhone. With <paramref name="check"/> it plays itself, measured, for one evening or until <paramref name="seconds"/> have passed.</summary>
internal sealed partial class MeatPhone(bool check, int seconds, string[] extra) : IosGame
{
    private Thread? thread;
    private volatile Exception? failure;
    private long watchedAt;

    public override void Start()
    {
        PhoneWindow.Show(Screen.Layer); UIApplication.SharedApplication.IdleTimerDisabled = true; // meat roasts for a while without a touch
        var soft = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Soft); var firm = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Rigid); MeatProgram.Tap = strong => UIApplication.SharedApplication.BeginInvokeOnMainThread(() => { var hand = strong > .7f ? firm : soft; hand.ImpactOccurred(strong); hand.Prepare(); });
        thread = new(Play, 16 << 20) { IsBackground = true, Name = "game" }; thread.Start();
    }
    public override void Frame(IReadOnlyList<PointerSample> pointers, double passed)
    {
        if (failure is { } error) throw new InvalidOperationException(error.ToString(), error);
        PhoneWindow.Touch(pointers, Screen.Width, Screen.Height); Audio = MeatSound.Playing;
        if (check && Stopwatch.GetElapsedTime(watchedAt).TotalSeconds > 15) { watchedAt = Stopwatch.GetTimestamp(); Print("PROBE " + State()); }
    }
    public override void Suspend() => PhoneWindow.Pause();
    public override void Resume() => PhoneWindow.Go();
    public override void MemoryLow() => Print("PROBE memory warning, " + State());
    public override void Stop() { PhoneWindow.Close(); thread?.Join(5000); }

    private void Play()
    {
        try
        {
            pthread_set_qos_class_self_np(0x21, 0); // what the player waits for
            if (!check) { while (PhoneWindow.Running) { string next = MeatProgram.Next ?? MeatStage.Home; MeatProgram.Next = null; MeatProgram.Run([.. next.Split(' '), .. extra]); } return; } // leaving a game leads back to the choice of stages
            string documents = NSSearchPath.GetDirectories(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0], home = Path.Combine(documents, "check");
            if (Directory.Exists(home)) Directory.Delete(home, true); Directory.CreateDirectory(home);
            long began = Stopwatch.GetTimestamp(); bool ok = true; int round = 0;
            do { ok &= MeatProgram.Run(["nightcheck", Path.Combine(home, "night-" + ++round), "--window", "--visible", .. extra]) == 0; Print($"PROBE evening {round}: {(ok ? "ok" : "failed")}, {Stopwatch.GetElapsedTime(began).TotalSeconds:F0} s, {State()}"); }
            while (ok && Stopwatch.GetElapsedTime(began).TotalSeconds < seconds);
            Print(ok ? "PROBE PASS" : "PROBE FAIL");
        }
        catch (Exception error) { failure = error; }
    }
    private static void Print(string line) => Console.WriteLine(line);
    private static string State() => $"memory {Footprint() >> 20} MB, heat {NSProcessInfo.ProcessInfo.ThermalState}, collections {GC.CollectionCount(0)}/{GC.CollectionCount(2)}";
    /// <summary>phys_footprint of TASK_VM_INFO: the memory iOS counts against the app.</summary>
    private static unsafe long Footprint() { byte* info = stackalloc byte[512]; uint count = 93; return task_info(task_self_trap(), 22, info, &count) == 0 ? *(long*)(info + 144) : 0; }
    [LibraryImport("/usr/lib/libSystem.dylib")] private static unsafe partial int task_info(uint task, int flavor, void* info, uint* count);
    [LibraryImport("/usr/lib/libSystem.dylib")] private static partial uint task_self_trap();
    [LibraryImport("/usr/lib/libSystem.dylib")] private static partial int pthread_set_qos_class_self_np(uint kind, int relative);
}
