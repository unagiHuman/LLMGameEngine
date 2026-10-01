using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Diagnostics;

namespace Engine.DebugConsole;

internal static class DiagnosticProbe
{
    internal static int Run(string[] args)
    {
        bool probe=false;var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--diagnostic")continue;if(args[i]=="--probe"){if(probe)return 2;probe=true;continue;}
            if(i+1>=args.Length||!new[]{"--runner","--dotnet","--scene","--input","--vertex","--fragment","--output"}.Contains(args[i],StringComparer.Ordinal))return 2;
            string key=args[i];if(!options.TryAdd(key,args[++i]))return 2;
        }
        if(!new[]{"--runner","--scene","--input","--vertex","--fragment","--output"}.All(options.ContainsKey))return 2;
        var report=new DiagnosticConsoleReport{HiddenWindow=probe};string output=Path.GetFullPath(options["--output"]);bool owns=false;
        try
        {
            if(!OperatingSystem.IsWindows())throw new DiagnosticException("WINDOWS_REQUIRED");DiagnosticFiles.NewOutput(output);owns=true;
            using var host=new DiagnosticGameViewHost(options["--runner"],options.GetValueOrDefault("--dotnet"),options["--scene"],options["--input"],options["--vertex"],options["--fragment"],output,probe);
            if(!probe){host.MessageLoop();report.Status=host.LastError is null?"closed":"failed";report.Failure=host.LastError;}
            else Probe(host,output,report);
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+":"+error.Message;}
        if(owns)File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,DiagnosticConsoleJsonContext.Default.DiagnosticConsoleReport)+"\n",DiagnosticFiles.Utf8);
        Console.WriteLine(JsonSerializer.Serialize(report,DiagnosticConsoleJsonContext.Default.DiagnosticConsoleReport));return report.Status is "passed" or "closed"?0:1;
    }
    private static void Probe(DiagnosticGameViewHost host,string output,DiagnosticConsoleReport report)
    {
        void Check(string name,bool passed,string detail)=>report.Checks.Add(new(name,passed,detail));
        DiagnosticFrame initial=host.Client.LastFrame??throw new DiagnosticException("FRAME_MISSING");byte[] first=host.Rgba.ToArray();
        Check("real-hwnd-twelve-native-controls",host.HasNativeWindow&&host.ControlCount==12,"Ten native buttons, scope text, actual inspector; real hidden HWND.");
        Check("real-separate-runner-process-build-runtime",host.Client.ProcessId!=Environment.ProcessId&&host.Client.LastReply!.ProcessId==host.Client.ProcessId&&host.Client.LastReply.BuildHash==host.Client.BuildHash,"Real separate process owns live Simulation and GPU; compiled artifacts/runtime launcher independently hashed.");
        Check("initial-gpu-frame-reference-live-separated",initial.Tick==0&&initial.Origin=="vulkan-gpu-readback"&&!initial.LiveTraceComplete&&host.Client.Reference.Complete&&first.Length==262144,"Actual GPU frame starts Tick0; complete reference replay is separate from incomplete live prefix.");
        host.Click(DiagnosticGameViewHost.PauseId);host.TimerMessage();Check("pause-holds-accepted-frame",host.Client.LastFrame==initial&&first.AsSpan().SequenceEqual(host.Rgba),"Pause routes UI without requesting Simulation work.");
        host.Click(DiagnosticGameViewHost.PlayId);host.TimerMessage();host.Click(DiagnosticGameViewHost.PauseId);
        var tickOne=host.Client.LastFrame!;byte[] tickOneRgba=host.Rgba.ToArray();Check("play-step-child-then-pause",tickOne.Tick==1&&tickOne.Sequence>initial.Sequence&&!tickOneRgba.AsSpan().SequenceEqual(first),"Timer sends one real child Step; Pause holds returned canonical Tick1 readback.");
        host.Click(DiagnosticGameViewHost.CheckpointId);Check("native-checkpoint-prefix-contract",host.Client.LastReply!.Checkpoint is {Tick:1,RestoreMethod:"prefix-reconstruction-exact-validation"},"Native button requests explicit course prefix checkpoint.");
        host.Click(DiagnosticGameViewHost.RunId);var terminal=host.Client.LastFrame!;using var terminalState=JsonDocument.Parse(terminal.CanonicalState);
        Check("native-run-child-lossless-terminal",terminal.LiveTraceComplete&&terminal.Tick==host.Client.Reference.States[^1].Tick&&terminal.CanonicalState==host.Client.Reference.States[^1].CanonicalJson,"Real child consumes the fixed input, persists all lossless States and marks only terminal live run complete.");
        host.Click(DiagnosticGameViewHost.CaptureId);Check("terminal-frame-capture-linked",host.Captures.Count==1&&File.Exists(Path.Combine(host.Captures[0],"live-prefix.json")),"Terminal screenshot/state/source/input/build and actual live trace are saved together.");
        host.Click(DiagnosticGameViewHost.RestoreId);Check("native-restore-prefix-frame-exact",host.Client.LastFrame!.Tick==1&&host.Client.LastFrame.CanonicalState==tickOne.CanonicalState&&host.Client.LastFrame.LiveTraceKind=="verified-reconstructed-prefix-plus-observed-suffix"&&tickOneRgba.AsSpan().SequenceEqual(host.Rgba),"Separate Runner verifies prefix and exchanges accepted session; exact Tick1 GPU bytes restored.");
        host.Click(DiagnosticGameViewHost.ResetId);host.Click(DiagnosticGameViewHost.StepId);host.Click(DiagnosticGameViewHost.CaptureId);
        var held=host.Client.LastFrame!;byte[] heldRgba=host.Rgba.ToArray();byte[] logBefore=DiagnosticFiles.Read(Path.Combine(host.Client.ChildOutput,"telemetry.json"));
        Check("reset-step-live-prefix-incomplete",held.Tick==1&&!held.LiveTraceComplete&&heldRgba.AsSpan().SequenceEqual(tickOneRgba)&&host.Captures.Count==2,"Fresh reset+step remains an observed incomplete prefix before crash control.");
        host.Click(DiagnosticGameViewHost.KillId);host.Click(DiagnosticGameViewHost.PingId);host.TimerMessage();host.Click(DiagnosticGameViewHost.PingId);host.PaintMessage();
        Check("actual-force-kill-runner-confirmed",host.Client.Exited&&host.Client.ExitCode!=0,"Actual Process.Kill/WaitForExit; no fake crash flag.");
        Check("console-hwnd-responsive-after-kill",host.HasNativeWindow&&host.PingCount==2,"Two real native UI command routes still respond after child termination.");
        Check("last-gpu-frame-state-held-after-kill",host.Client.LastFrame==held&&heldRgba.AsSpan().SequenceEqual(host.Rgba),"Last accepted actual GPU bytes and exact State remain intact without Simulation/Renderer in Console.");
        Check("saved-log-survives-force-kill",logBefore.AsSpan().SequenceEqual(DiagnosticFiles.Read(Path.Combine(host.Client.ChildOutput,"telemetry.json")))&&File.Exists(Path.Combine(output,"runner.stderr.log")),"Already persisted telemetry and actual child stderr survive termination.");
        using(var live=DiagnosticFiles.Parse(DiagnosticFiles.Read(Path.Combine(host.Client.ChildOutput,"live-prefix.json"))))
            Check("killed-live-prefix-not-complete",!live.RootElement.GetProperty("complete").GetBoolean()&&live.RootElement.GetProperty("states").GetArrayLength()==2,"Observed Tick0..1 live prefix stays incomplete; complete precomputed reference is not substituted.");
        host.Click(DiagnosticGameViewHost.CaptureId);Check("capture-after-kill-retains-real-bytes",host.Captures.Count==3&&DiagnosticFiles.Read(Path.Combine(host.Captures[^1],"frame.rgba")).AsSpan().SequenceEqual(heldRgba),"Console can save the previously accepted real readback after Runner death.");
        Check("real-native-gdi-paint-after-kill",host.PaintCalls>0&&host.NativePaintDcCount>0&&host.GdiCopiedScanlines>0,"Actual HWND WM_PAINT copied GPU readback through real GDI DC with nonzero scanlines.");
        Check("all-ten-native-button-routes",Enumerable.Range(DiagnosticGameViewHost.PlayId,10).All(host.RoutedCommands.ContainsKey),"All ten real native button handlers exercised.");
        Check("no-native-handler-error",host.LastError is null,host.LastError??"No exception crossed native callback boundary.");
        report.Status=report.Checks.Count==19&&report.Checks.All(check=>check.Passed)?"passed":"failed";
        report.RunnerMode=host.Client.LastReply!.Mode;report.RunnerRuntimeVersion=host.Client.LastReply.RuntimeVersion;report.RunnerArchitecture=host.Client.LastReply.Architecture;
        report.RunnerProcessId=host.Client.ProcessId;report.RunnerExitCode=host.Client.ExitCode;report.RunnerPath=host.Client.RunnerPath;report.LauncherPath=host.Client.LauncherPath;report.LauncherSha256=host.Client.LauncherSha256;
        report.RunnerBuildHash=host.Client.BuildHash;report.RunnerBuildFiles=host.Client.LastReply.BuildFiles;report.RunId=host.Client.RunId;report.PaintCalls=host.PaintCalls;report.NativePaintDcCount=host.NativePaintDcCount;report.GdiCopiedScanlines=host.GdiCopiedScanlines;
        report.CaptureDirectories=host.Captures.Select(Path.GetFileName).Select(name=>name!).ToArray();
    }
}
internal sealed class DiagnosticConsoleReport
{
    public string Event {get;set;}="engine.diagnostics.console.probe";
    public string SuiteVersion {get;set;}="w19-separated-runner-win32-v1";
    public string Status {get;set;}="failed";
    public string Mode {get;set;}=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
    public string RuntimeVersion {get;set;}=Environment.Version.ToString();
    public string Architecture {get;set;}=RuntimeInformation.ProcessArchitecture.ToString();
    public bool HiddenWindow {get;set;}
    public string? RunnerMode {get;set;}
    public string? RunnerRuntimeVersion {get;set;}
    public string? RunnerArchitecture {get;set;}
    public int RunnerProcessId {get;set;}
    public int RunnerExitCode {get;set;}
    public string? RunnerPath {get;set;}
    public string? LauncherPath {get;set;}
    public string? LauncherSha256 {get;set;}
    public string? RunnerBuildHash {get;set;}
    public BuildFile[] RunnerBuildFiles {get;set;}=[];
    public string? RunId {get;set;}
    public int PaintCalls {get;set;}
    public int NativePaintDcCount {get;set;}
    public int GdiCopiedScanlines {get;set;}
    public List<DiagnosticCheck> Checks {get;set;}=[];
    public string[] CaptureDirectories {get;set;}=[];
    public string? Failure {get;set;}
    public string[] Limitations {get;set;}=["Hidden real HWND/control/paint probe; human-visible usability/DPI/keyboard unverified.","Separate Runner owns live State and actual Vulkan readback. Console performs validation reference replay only.","W11 course boxes rendered; glTF asset cook is separate and is not mesh display.","GPU timing, XR, ARM64 and mobile unverified."];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DiagnosticConsoleReport))]
internal partial class DiagnosticConsoleJsonContext:JsonSerializerContext;
