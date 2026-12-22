using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Simulation.Fast.Probe;
using Foundation;
using UIKit;

namespace IosProbe;

internal static class App
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(ProbeApp));
}

[Register("ProbeApp")]
internal sealed class ProbeApp : UIApplicationDelegate
{
}

[Register("ProbeScene")]
internal sealed class ProbeScene : UIWindowSceneDelegate
{
    private static bool started;
    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        var text = new UITextView
        {
            Editable = false,
            Font = UIFont.GetMonospacedSystemFont(13, UIFontWeight.Regular),
            Text = "Running checks...",
            BackgroundColor = UIColor.SystemBackground,
        };
        Window = new UIWindow((UIWindowScene)scene) { RootViewController = new UIViewController { View = text } };
        Window.MakeKeyAndVisible();
        if (started) return;
        started = true;
        // The checks take longer than the launch watchdog should wait, so they stay off the main thread.
        var worker = new Thread(() =>
        {
            string result = Checks.Run();
            InvokeOnMainThread(() => text.Text = result);
        }, 8 * 1024 * 1024);
        worker.Start();
    }
}

internal static class Checks
{
    /// <summary>Runs every check and returns the report; the last line is PROBE PASS or PROBE FAIL.</summary>
    internal static string Run()
    {
        var output = Console.Out;
        var report = new StringWriter();
        bool passed = true;
        void Line(string value) { report.WriteLine(value); output.WriteLine(value); output.Flush(); }
        Line($"PROBE {(RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "NativeAOT")} {RuntimeInformation.FrameworkDescription} "
            + $"{RuntimeInformation.RuntimeIdentifier} {UIDevice.CurrentDevice.SystemName} {UIDevice.CurrentDevice.SystemVersion} cores {Environment.ProcessorCount}");
        try
        {
            string folder = Path.Combine(Path.GetTempPath(), "selftest-" + Guid.NewGuid().ToString("N"));
            int exit = SelfTests.Run(folder);
            Line($"PROBE selftest exit {exit}");
            passed &= exit == 0;
            Directory.Delete(folder, true);

            var captured = new StringWriter();
            Console.SetOut(captured);
            try { Calc.Main(["-1"]); }
            finally { Console.SetOut(output); }
            using var here = JsonDocument.Parse(captured.ToString());
            using var windows = JsonDocument.Parse(File.ReadAllText(NSBundle.MainBundle.PathForResource("trace-win", "json")!));
            foreach (string scene in new[] { "swarm", "cube" })
            {
                var a = Trace(windows, scene);
                var b = Trace(here, scene);
                int equal = a.Zip(b).Count(pair => pair.First == pair.Second);
                Line($"PROBE {scene} equal to Windows {equal}/{a.Length}");
                passed &= a.Length > 0 && a.Length == b.Length && equal == a.Length;
            }
        }
        catch (Exception error) { Line("PROBE " + error); passed = false; }
        Line(passed ? "PROBE PASS" : "PROBE FAIL");
        return report.ToString();
    }

    private static string[] Trace(JsonDocument document, string scene)
        => [.. document.RootElement.GetProperty(scene).GetProperty("trace").EnumerateArray().Select(hash => hash.GetString()!)];
}
