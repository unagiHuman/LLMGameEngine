using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Commands;
using Engine.Simulation;

namespace Engine.DebugConsole;

internal static class Program
{
    private static int Main(string[] args)
    {
        if(args.Contains("--console-build-cache-probe",StringComparer.Ordinal))return ConsoleBuildCacheProbe.Run(args);
        if(args.Contains("--large-client-cost",StringComparer.Ordinal))return PhysicsDevelopmentClientCostChecks.Run(args);
        if(args.Contains("--physics-development",StringComparer.Ordinal))return PhysicsDevelopmentProgram.Run(args);
#if ENABLE_GAME_DEVELOPMENT
        if(args.Contains("--development-stream-suite",StringComparer.Ordinal))return DevelopmentStreamSuite.Run(args);
        if(args.Contains("--development-transport-control",StringComparer.Ordinal))return DevelopmentTransportControl.Run(args);
        if(args.Contains("--game-development",StringComparer.Ordinal))return DevelopmentConsole.Run(args);
#endif
        if(args.Contains("--diagnostic",StringComparer.Ordinal))return DiagnosticProbe.Run(args);
        if (args.Contains("--course", StringComparer.Ordinal)) return CourseProbe.Run(args);
        if (args.Length == 1 && args[0] == "--help")
        {
            Console.WriteLine("GameView: --scene <source> --vertex <spv> --fragment <spv> --output <newdir> [--probe --cli <Engine.Cli.exe> --patch <json>] [--commit <verified-sha40>]"); return 0;
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal); bool probe = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--probe") { if (probe) return 2; probe = true; continue; }
            if (i + 1 >= args.Length || !new[] { "--scene", "--vertex", "--fragment", "--output", "--cli", "--patch", "--commit" }.Contains(args[i], StringComparer.Ordinal)) return 2;
            string option = args[i]; if (!values.TryAdd(option, args[++i])) return 2;
        }
        if (!new[] { "--scene", "--vertex", "--fragment", "--output" }.All(values.ContainsKey) || probe && (!values.ContainsKey("--cli") || !values.ContainsKey("--patch"))) return 2;
        string? commit = values.TryGetValue("--commit", out string? sourceCommit) ? sourceCommit : null;
        if (commit is not null && (commit.Length != 40 || commit.Any(c => c is not (>= '0' and <= '9' or >= 'a' and <= 'f')))) return 2;
        string output = Path.GetFullPath(values["--output"]);
        var report = new GameViewProbeReport
        {
            Mode = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeVersion = Environment.Version.ToString(),
            Architecture = RuntimeInformation.ProcessArchitecture.ToString(), RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
            HiddenWindow = probe, SourceCommit = commit
        };
        bool ownsOutput = false;
        try
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The W8 native UI adapter supports Windows only.");
            if (File.Exists(output) || Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            { Console.Error.WriteLine("Output directory must be new or empty; existing evidence was not changed."); return 2; }
            Directory.CreateDirectory(output); ownsOutput = true;
            string controlledScene = probe ? Path.Combine(output, "scene.jsonc") : Path.GetFullPath(values["--scene"]);
            if (probe) File.Copy(values["--scene"], controlledScene, overwrite: false);
            using var host = new GameViewHost(controlledScene, values["--vertex"], values["--fragment"], output, commit, hidden: probe);
            if (!probe) { host.MessageLoop(); report.Status = host.LastError is null ? "closed" : "failed"; report.Failure = host.LastError; }
            else RunProbe(host, controlledScene, values["--cli"], values["--patch"], output, report);
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.GetType().Name + ": " + e.Message; }
        if (ownsOutput) File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ConsoleJsonContext.Default.GameViewProbeReport) + "\n");
        Console.WriteLine(JsonSerializer.Serialize(report, ConsoleJsonContext.Default.GameViewProbeReport));
        return report.Status is "passed" or "closed" ? 0 : 1;
    }

    private static void RunProbe(GameViewHost host, string scene, string cli, string patch, string output, GameViewProbeReport report)
    {
        byte[] initial = host.Rgba.ToArray();
        Check(report, "real-native-window-and-eight-controls", host.HasNativeWindow && host.CoreControlCount == 8 && host.NativeHierarchyCount == 2, "The eight original W8 controls remain: six buttons, hierarchy and read-only saved/runtime inspector.");
        Check(report, "initial-fixed-pixels", Near(Pixel(initial, 80, 128), [242, 89, 38, 255]) && Near(Pixel(initial, 176, 128), [38, 140, 242, 255]) &&
            Near(Pixel(initial, 0, 0), [5, 6, 10, 255]), "Frozen selected/unselected proxy centers and background.");
        host.Click(GameViewHost.CaptureId);
        Check(report, "capture-button-saves-frame-bundle", host.CaptureDirectories.Count == 1 && File.Exists(Path.Combine(host.CaptureDirectories[0], "bundle.json")), "Real BM_CLICK routed capture to lossless GPU bytes and State bundle.");
        RunRuntimeProbe(host, scene, cli, output, initial, report);
        host.Click(GameViewHost.PauseId); host.TimerMessage(); host.TimerMessage();
        Check(report, "pause-keeps-tick-zero", host.Session.Tick == 0 && !host.Session.IsPlaying, "Paused timer messages preserve Tick.");
        host.Click(GameViewHost.StepId);
        Check(report, "step-advances-exactly-one-tick", host.Session.Tick == 1 && host.Session.SelectedRuntime?.PositionRaw == -12_670_153_524,
            "One step applies v=3 times quantized dt raw71582788.");
        Check(report, "step-real-frame-changed", !initial.AsSpan().SequenceEqual(host.Rgba), "State movement changed GPU readback bytes.");
        string inspector = host.ReadNativeInspector();
        Check(report, "native-inspector-saved-runtime-separated", inspector.Contains("Position raw: -12884901888", StringComparison.Ordinal) &&
            inspector.Contains("Position raw: -12670153524", StringComparison.Ordinal), "Actual native static control text contains saved and current Runtime values.");
        host.Click(GameViewHost.PlayId); host.TimerMessage();
        Check(report, "play-timer-advances", host.Session.IsPlaying && host.Session.Tick == 2, "Play routes timer into common RuntimeSession.");
        host.Click(GameViewHost.PauseId); host.TimerMessage();
        Check(report, "pause-after-play-holds", !host.Session.IsPlaying && host.Session.Tick == 2, "Simulation stays paused after Play.");
        host.SelectIndex(1);
        Check(report, "hierarchy-selection-and-inspector", host.Session.SelectedRuntime?.Name == "Anchor" && host.ReadNativeInspector().Contains("Anchor", StringComparison.Ordinal), "Native hierarchy notification selects stable UUID.");
        host.SelectIndex(0); host.Click(GameViewHost.ResetId);
        Check(report, "reset-restores-saved-motion-tick-zero", host.Session.Tick == 0 && host.Session.SelectedRuntime?.PositionRaw == -12_884_901_888 && !host.Session.IsPlaying,
            "World.Reset restores saved motion; generation history is retained.");
        Check(report, "reset-visible-pixels-restored", initial.AsSpan().SequenceEqual(host.Rgba), "Allocator generation differences do not affect the debug image.");
        host.PaintMessage();
        Check(report, "native-paint-route-with-real-dc", host.PaintCalls > 0 && host.NativePaintDcCount > 0 && host.GdiCopiedScanlines > 0, "Hidden HWND WM_PAINT ran the GDI readback canvas with nonzero copied scanlines.");
        InvokeCli(cli, scene, patch, output, report);
        host.Click(GameViewHost.ReloadId);
        byte[] patched = host.Rgba;
        Check(report, "cli-save-reload-updates-revision-position", host.Session.SavedScene.Revision == 8 && host.Session.Tick == 0 &&
            host.Session.SelectedRuntime?.PositionRaw == -4_294_967_296 && host.Session.SelectedRuntime?.Name == "CLI Patched Ball", "Actual CLI patch saved revision8 and Reload selected new source.");
        Check(report, "cli-edit-changes-real-frame", !initial.AsSpan().SequenceEqual(patched) &&
            Near(Pixel(patched, 112, 128), [242, 89, 38, 255]) && Near(Pixel(patched, 80, 128), [5, 6, 10, 255]) &&
            Near(Pixel(patched, 176, 128), [38, 140, 242, 255]), "Frozen patched center, vacated center and unchanged Anchor match actual GPU pixels.");
        host.Click(GameViewHost.CaptureId);
        report.CaptureDirectories = host.CaptureDirectories.Select(Path.GetFileName).Select(name => name!).ToArray();
        Check(report, "frame-bundle-state-image-build-linked", host.Bundle.Tick == "0" && host.Bundle.SceneRevision == "8" &&
            host.Bundle.StateSha256 == host.Session.CaptureState().Sha256 && host.Bundle.RgbaSha256 == FrameBundle.Hash(host.Rgba) &&
            host.Bundle.AppArtifacts.Length > 0 && host.Bundle.RuntimeHost is not null, "FrameBundle links exact State, RGBA, saved source revision and actual app/runtime artifact hashes.");
        Check(report, "all-native-button-routes-hit", Enumerable.Range(GameViewHost.PlayId, 6).All(id => host.RoutedCommands.ContainsKey(id)), "Six real button controls reached their WM_COMMAND Handler.");
        Check(report, "no-native-handler-error", host.LastError is null, host.LastError ?? "No exception crossed native callback boundaries.");
        report.RoutedCommands = host.RoutedCommands.Select(item => new ButtonRoute(item.Key, item.Value)).OrderBy(item => item.Id).ToArray();
        report.PaintCalls = host.PaintCalls; report.NativePaintDcCount = host.NativePaintDcCount; report.GdiCopiedScanlines = host.GdiCopiedScanlines;
        report.Status = report.Checks.All(c => c.Passed) ? "passed" : "failed";
    }
    private static void RunRuntimeProbe(GameViewHost host, string scene, string cli, string output, byte[] initial, GameViewProbeReport report)
    {
        byte[] source = File.ReadAllBytes(scene); EntityHandle oldHandle = host.Session.SelectedRuntime!.Handle;
        string initialState = host.Session.CaptureState().CanonicalJson;
        Check(report, "runtime-native-edit-controls", host.ControlCount == 10 && host.HasNativeRuntimeControls && host.ReadNativeRuntimePosition() == "-3",
            "Native decimal EDIT and Apply runtime BUTTON extend the original eight controls.");
        host.SetRuntimePositionDraft("-2"); host.Click(GameViewHost.ApplyRuntimeId);
        RuntimeEditResult applied = host.LastRuntimeEdit ?? throw new InvalidOperationException("Runtime Apply did not reach its Handler.");
        string editedState = host.Session.CaptureState().CanonicalJson;
        File.WriteAllText(Path.Combine(output, "runtime-ui-edit.json"), JsonSerializer.Serialize(applied, ConsoleJsonContext.Default.RuntimeEditResult) + "\n");
        Check(report, "runtime-ui-edit-preserves-saved-source", applied.Success && applied.Handler == "Engine.Commands.RuntimeSession.Edit" &&
            host.Session.Tick == 0 && host.Session.SelectedRuntime?.PositionRaw == -8_589_934_592 && host.Session.SelectedSaved?.PositionRaw == -12_884_901_888 &&
            host.Session.SavedScene.Revision == 7 && source.AsSpan().SequenceEqual(File.ReadAllBytes(scene)), "BM_CLICK applies position -2 only to Runtime; saved -3, revision7 and original source bytes remain exact.");
        Check(report, "runtime-edit-fixed-pixels", !initial.AsSpan().SequenceEqual(host.Rgba) &&
            Near(Pixel(host.Rgba, 96, 128), [242, 89, 38, 255]) && Near(Pixel(host.Rgba, 79, 128), [5, 6, 10, 255]) &&
            Near(Pixel(host.Rgba, 176, 128), [38, 140, 242, 255]), "Runtime-only proxy moved from x80 to frozen x96; vacated sample x79 cleared and Anchor stayed blue.");
        host.Click(GameViewHost.CaptureId);
        Check(report, "runtime-capture-state-image-saved-linked", host.CaptureDirectories.Count == 2 && host.Bundle.SceneRevision == "7" &&
            host.Bundle.CanonicalState == editedState && host.Bundle.SavedSourceSha256 == FrameBundle.Hash(source), "Runtime capture records edited State with unchanged saved revision/source.");
        host.Click(GameViewHost.ResetId);
        Check(report, "runtime-reset-restores-saved-frame", host.Session.Tick == 0 && !host.Session.IsPlaying &&
            host.Session.SelectedRuntime?.PositionRaw == -12_884_901_888 && host.Session.SelectedRuntime?.VelocityRaw == 12_884_901_888 &&
            host.Session.SelectedRuntime?.RadiusRaw == 8_589_934_592 && initial.AsSpan().SequenceEqual(host.Rgba) &&
            source.AsSpan().SequenceEqual(File.ReadAllBytes(scene)), "Reset restores authoring motion and actual initial image without saving the experiment.");
        host.Click(GameViewHost.CaptureId);
        Check(report, "runtime-reset-capture-linked", host.CaptureDirectories.Count == 3 && host.Bundle.CanonicalState == host.Session.CaptureState().CanonicalJson &&
            host.Bundle.RgbaSha256 == FrameBundle.Hash(initial), "Reset capture links its newer generation State to original visible pixels.");
        CanonicalWorldState before = host.Session.CaptureState();
        RuntimeEditResult staleHandle = host.Session.EditSelected("0", new(Position: "-2"), oldHandle);
        Check(report, "runtime-old-handle-rejected-state-held", Rejected(staleHandle, "ENTITY_HANDLE_STALE", before) && host.Session.CaptureState() == before,
            "Reset-invalidated handle cannot mutate Runtime and preserves all canonical State.");
        RuntimeEditResult radius = host.Session.EditSelected("0", new(Position: "-2", Radius: "0"));
        Check(report, "runtime-radius-zero-no-partial-state", Rejected(radius, "RUNTIME_RADIUS_RANGE", before) && host.Session.CaptureState() == before,
            "Invalid radius rejects the entire position/radius candidate.");
        RuntimeEditResult tick = host.Session.EditSelected("1", new(Position: "-2"));
        Check(report, "runtime-stale-tick-rejected-state-held", Rejected(tick, "TICK_CONFLICT", before) && host.Session.CaptureState() == before,
            "A stale expected Tick preserves Runtime State.");
        InvokeRuntimeCli(cli, scene, output, initialState, editedState, source, report);
        host.SetRuntimePositionDraft("NaN"); host.Click(GameViewHost.ApplyRuntimeId);
        Check(report, "runtime-ui-invalid-decimal-state-frame-held", host.LastRuntimeEdit is not null &&
            Rejected(host.LastRuntimeEdit, "RUNTIME_POSITION_DECIMAL", before) && host.Session.CaptureState() == before && initial.AsSpan().SequenceEqual(host.Rgba),
            "Native Apply reports an invalid decimal and preserves displayed State/pixels.");
        host.Click(GameViewHost.ResetId);
        host.SetRuntimePositionDraft("-2"); host.Click(GameViewHost.StepId);
        CanonicalWorldState stepped = host.Session.CaptureState(); byte[] steppedImage = host.Rgba.ToArray();
        host.Click(GameViewHost.ApplyRuntimeId);
        Check(report, "runtime-ui-stale-draft-state-frame-held", host.LastRuntimeEdit is not null &&
            Rejected(host.LastRuntimeEdit, "TICK_CONFLICT", stepped) && host.Session.CaptureState() == stepped && steppedImage.AsSpan().SequenceEqual(host.Rgba),
            "A draft from Tick0 is rejected after a native Step; no partial State or frame replacement occurs.");
        host.Click(GameViewHost.ResetId);
    }
    private static bool Rejected(RuntimeEditResult result, string code, CanonicalWorldState expected) =>
        !result.Success && result.Status == "rejected" && result.Diagnostics.Length == 1 && result.Diagnostics[0].Code == code && result.State == expected;
    private static void InvokeRuntimeCli(string executable, string scene, string output, string initialState, string editedState, byte[] source, GameViewProbeReport report)
    {
        var start = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "runtime", "--scene", scene, "--entity", "20000000-0000-4000-8000-000000000001", "--position", "-2", "--expectedTick", "0", "--output", Path.Combine(output, "cli-runtime") })
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start the Runtime CLI child.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(); Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(entireProcessTree: true); throw new TimeoutException("CLI runtime exceeded 30 seconds."); }
        string json = stdout.GetAwaiter().GetResult(), diagnostic = stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(output, "cli-runtime.stdout.json"), json); File.WriteAllText(Path.Combine(output, "cli-runtime.stderr.log"), diagnostic);
        using JsonDocument result = JsonDocument.Parse(json); JsonElement root = result.RootElement;
        report.RuntimeCli = new(Path.GetFullPath(executable), FrameBundle.Hash(File.ReadAllBytes(executable)), process.Id, process.ExitCode);
        Check(report, "actual-cli-runtime-same-handler-exact-state", process.ExitCode == 0 && root.GetProperty("success").GetBoolean() &&
            root.GetProperty("edit").GetProperty("handler").GetString() == "Engine.Commands.RuntimeSession.Edit" &&
            root.GetProperty("beforeState").GetProperty("canonicalJson").GetString() == initialState &&
            root.GetProperty("editedState").GetProperty("canonicalJson").GetString() == editedState,
            "Separate CLI and native UI use the same Handler and produce identical complete Tick0 canonical edited State.");
        using JsonDocument reset = JsonDocument.Parse(root.GetProperty("resetState").GetProperty("canonicalJson").GetString()!);
        JsonElement restored = reset.RootElement.GetProperty("slots")[0];
        Check(report, "actual-cli-runtime-source-preserved-reset", root.GetProperty("sourceBytesUnchanged").GetBoolean() &&
            root.GetProperty("sourceSha256Before").GetString() == FrameBundle.Hash(source) && root.GetProperty("sourceSha256After").GetString() == FrameBundle.Hash(source) &&
            root.GetProperty("sceneRevision").GetString() == "7" && restored.GetProperty("positionRaw").GetString() == "-12884901888" &&
            source.AsSpan().SequenceEqual(File.ReadAllBytes(scene)), "CLI runtime state artifacts are new files; source bytes/revision stay exact and Reset restores saved position.");
    }
    private static void InvokeCli(string executable, string scene, string patch, string output, GameViewProbeReport report)
    {
        var start = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "patch", "--scene", scene, "--patch", Path.GetFullPath(patch) }) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start the CLI child.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(); Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(entireProcessTree: true); throw new TimeoutException("CLI patch exceeded 30 seconds."); }
        string json = stdout.GetAwaiter().GetResult(), diagnostic = stderr.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(output, "cli-patch.stdout.json"), json); File.WriteAllText(Path.Combine(output, "cli-patch.stderr.log"), diagnostic);
        using JsonDocument result = JsonDocument.Parse(json);
        report.Cli = new(Path.GetFullPath(executable), FrameBundle.Hash(File.ReadAllBytes(executable)), process.Id, process.ExitCode);
        Check(report, "actual-cli-process-patch-success", process.ExitCode == 0 && result.RootElement.GetProperty("status").GetString() == "applied" &&
            result.RootElement.GetProperty("currentRevision").GetString() == "8", "Separate CLI executable returned JSON applied revision8.");
    }
    private static byte[] Pixel(byte[] rgba, int x, int y) => rgba.AsSpan((y * 256 + x) * 4, 4).ToArray();
    private static bool Near(byte[] actual, byte[] expected) => actual.Zip(expected).All(pair => Math.Abs(pair.First - pair.Second) <= 2);
    private static void Check(GameViewProbeReport report, string name, bool passed, string detail) => report.Checks.Add(new(name, passed, detail));
}
internal sealed record GameViewCheck(string Name, bool Passed, string Detail);
internal sealed record ButtonRoute(int Id, int Count);
internal sealed record CliProcessEvidence(string Executable, string Sha256, int ProcessId, int ExitCode);
internal sealed class GameViewProbeReport
{
    public string Event { get; set; } = "engine.gameview.probe";
    public string SuiteVersion { get; set; } = "w8-win32-gameview-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = "";
    public string RuntimeVersion { get; set; } = "";
    public string Architecture { get; set; } = "";
    public string RuntimeIdentifier { get; set; } = "";
    public bool HiddenWindow { get; set; }
    public string? SourceCommit { get; set; }
    public CliProcessEvidence? Cli { get; set; }
    public string RuntimeSuiteVersion { get; set; } = "w10-runtime-separation-ui-v1";
    public CliProcessEvidence? RuntimeCli { get; set; }
    public int PaintCalls { get; set; }
    public int NativePaintDcCount { get; set; }
    public int GdiCopiedScanlines { get; set; }
    public List<GameViewCheck> Checks { get; set; } = [];
    public string[] CaptureDirectories { get; set; } = [];
    public ButtonRoute[] RoutedCommands { get; set; } = [];
    public string? Failure { get; set; }
    public string[] Limitations { get; set; } = ["Real hidden Win32 controls/message routes and actual Vulkan image readback are exercised.", "Human-visible appearance, keyboard/DPI/accessibility and manual usability remain unverified.", "One-axis triangular debug proxies; no 3D scene renderer, swapchain or HMD loop.", "State/GPU/image artifacts are sampled synchronously on one UI thread."];
}
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FrameBundle))]
[JsonSerializable(typeof(GameViewProbeReport))]
[JsonSerializable(typeof(RuntimeEditResult))]
[JsonSerializable(typeof(CourseFrameBundle))]
[JsonSerializable(typeof(CourseProbeReport))]
[JsonSerializable(typeof(DepthControlReport))]
[JsonSerializable(typeof(Engine.Course.CourseCommandResult))]
internal partial class ConsoleJsonContext : JsonSerializerContext;
