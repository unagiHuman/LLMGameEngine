using System.Diagnostics;
using System.Text.Json;
using Engine.Diagnostics;

namespace Engine.DebugConsole;

/// <summary>One bounded outstanding request. The Console does not own a live Simulation or Vulkan renderer.</summary>
internal sealed class DiagnosticClient:IDisposable
{
    private readonly Process child;private readonly string output,vertexHash,fragmentHash,runtimePath,runtimeHash;
    private readonly BuildFile[] buildFiles;private readonly string mode;private readonly Task<string> stderr;
    private int sequence,inFlight;private bool stderrSaved,poisoned;
    internal string RunId {get;}=Guid.NewGuid().ToString("D");
    internal string BuildHash {get;}
    internal ReplayTrace Reference {get;}
    internal DiagnosticFrame? LastFrame {get;private set;}
    internal RunnerReply? LastReply {get;private set;}
    internal int ProcessId=>child.Id;
    internal bool Exited=>child.HasExited;
    internal int ExitCode=>child.ExitCode;
    internal string LauncherPath {get;}
    internal string LauncherSha256 {get;}
    internal string RunnerPath {get;}
    internal string ChildOutput {get;}
    internal DiagnosticClient(string runner,string? dotnet,string scene,string input,string vertex,string fragment,string directory)
    {
        output=directory;RunnerPath=Path.GetFullPath(runner);bool core=RunnerPath.EndsWith(".dll",StringComparison.OrdinalIgnoreCase);
        if(!core&&!RunnerPath.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new DiagnosticException("RUNNER_KIND");
        if(core&&string.IsNullOrEmpty(dotnet))throw new DiagnosticException("RUNNER_DOTNET_REQUIRED");
        LauncherPath=core?Path.GetFullPath(dotnet!):RunnerPath;LauncherSha256=DiagnosticFiles.Hash(DiagnosticFiles.Read(LauncherPath,64*1024*1024));
        runtimePath=LauncherPath;runtimeHash=LauncherSha256;mode=core?"CoreCLR":"NativeAOT";
        buildFiles=DiagnosticBuild.Files(Path.GetDirectoryName(RunnerPath)!,core);BuildHash=DiagnosticBuild.Hash(buildFiles);
        vertexHash=DiagnosticFiles.Hash(DiagnosticFiles.Read(vertex));fragmentHash=DiagnosticFiles.Hash(DiagnosticFiles.Read(fragment));
        Reference=ReplayDiagnostics.Run(DiagnosticFiles.Read(scene,65536),DiagnosticFiles.Read(input,65536),BuildHash);
        // This is a validation reference replay, separate from the child-owned observed live prefix.
        ReplayDiagnostics.Write(Path.Combine(output,"console-reference-replay.json"),Reference);
        ChildOutput=Path.Combine(output,"child-run");var start=new ProcessStartInfo(LauncherPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(core)start.ArgumentList.Add(RunnerPath);
        foreach(string value in new[]{"--serve","--gpu","--scene",Path.GetFullPath(scene),"--input",Path.GetFullPath(input),"--output",ChildOutput,"--runId",RunId,"--vertex",Path.GetFullPath(vertex),"--fragment",Path.GetFullPath(fragment)})start.ArgumentList.Add(value);
        child=Process.Start(start)??throw new DiagnosticException("RUNNER_START");child.StandardInput.NewLine="\n";stderr=child.StandardError.ReadToEndAsync();
    }
    internal async Task<RunnerReply> Request(string action,CourseCheckpoint? checkpoint=null)
    {
        if(poisoned)throw new DiagnosticException("IPC_DISCONNECTED");if(Interlocked.Exchange(ref inFlight,1)!=0)throw new DiagnosticException("IPC_BUSY");
        try{return await RequestCore(action,checkpoint);}
        catch{poisoned=true;Kill();throw;}
        finally{Interlocked.Exchange(ref inFlight,0);}
    }
    private async Task<RunnerReply> RequestCore(string action,CourseCheckpoint? checkpoint)
    {
        if(child.HasExited)throw new DiagnosticException("RUNNER_EXITED");int next=++sequence;
        var request=new RunnerRequest(1,next,RunId,action,checkpoint);string json=JsonSerializer.Serialize(request,DiagnosticJsonContext.Default.RunnerRequest);
        File.WriteAllText(Path.Combine(output,"request-"+next.ToString("D4",System.Globalization.CultureInfo.InvariantCulture)+".json"),json+"\n",DiagnosticFiles.Utf8);
        await child.StandardInput.WriteLineAsync(json);await child.StandardInput.FlushAsync();
        string? line=await Task.Run(()=>DiagnosticIpc.ReadLine(child.StandardOutput,DiagnosticIpc.ReplyBytes)).WaitAsync(TimeSpan.FromSeconds(30));
        if(line is null)throw new DiagnosticException("RUNNER_EOF");RunnerReply reply=DiagnosticIpc.ParseReply(line);
        File.WriteAllText(Path.Combine(output,"reply-"+next.ToString("D4",System.Globalization.CultureInfo.InvariantCulture)+".json"),line+"\n",DiagnosticFiles.Utf8);
        if(reply.ProtocolVersion!=1||reply.Sequence!=next||reply.RunId!=RunId||reply.BuildHash!=BuildHash||reply.ProcessId!=child.Id||reply.Mode!=mode||
            !string.Equals(reply.RuntimeHostPath,runtimePath,StringComparison.OrdinalIgnoreCase)||reply.RuntimeHostSha256!=runtimeHash||!reply.BuildFiles.SequenceEqual(buildFiles)||reply.Status is not("ok" or "rejected"))throw new DiagnosticException("IPC_BINDING");
        DiagnosticFrame frame=reply.Frame??throw new DiagnosticException("IPC_FRAME_MISSING");
        _=FrameBinding.Validate(frame,Reference,BuildHash,RunId,LastFrame?.Sequence??0,afterFrameNumber:LastFrame?.FrameNumber??0,expectedVertexSha256:vertexHash,expectedFragmentSha256:fragmentHash);
        if(reply.CanonicalState!=frame.CanonicalState||reply.StateSha256!=frame.StateSha256)throw new DiagnosticException("IPC_STATE");
        LastFrame=frame;LastReply=reply;return reply;
    }
    internal void SaveLastFrame(string directory)
    {
        var frame=LastFrame??throw new DiagnosticException("FRAME_MISSING");DiagnosticFiles.NewOutput(directory);
        File.WriteAllBytes(Path.Combine(directory,"frame.rgba"),Convert.FromBase64String(frame.RgbaBase64));File.WriteAllBytes(Path.Combine(directory,"frame.png"),Convert.FromBase64String(frame.PngBase64));
        File.WriteAllText(Path.Combine(directory,"state.json"),frame.CanonicalState,DiagnosticFiles.Utf8);File.WriteAllText(Path.Combine(directory,"bundle.json"),JsonSerializer.Serialize(frame,DiagnosticJsonContext.Default.DiagnosticFrame)+"\n",DiagnosticFiles.Utf8);
        File.WriteAllBytes(Path.Combine(directory,"scene.jsonc"),Convert.FromBase64String(Reference.SourceBase64));File.WriteAllBytes(Path.Combine(directory,"input.json"),Convert.FromBase64String(Reference.InputBase64));
        // The latest flushed journal commit can be newer than the last strict full snapshot.
        _=LivePrefixJournal.Materialize(ChildOutput,Reference,RunId);
        if(File.Exists(Path.Combine(ChildOutput,"telemetry.json")))File.Copy(Path.Combine(ChildOutput,"telemetry.json"),Path.Combine(directory,"telemetry.json"),false);
        if(File.Exists(Path.Combine(ChildOutput,"live-prefix.json")))File.Copy(Path.Combine(ChildOutput,"live-prefix.json"),Path.Combine(directory,"live-prefix.json"),false);
    }
    internal void Kill()
    {
        poisoned=true;
        if(!child.HasExited){child.Kill(entireProcessTree:true);if(!child.WaitForExit(5000))throw new DiagnosticException("RUNNER_KILL_TIMEOUT");}SaveStderr();
        if(LastReply is not null&&File.Exists(Path.Combine(ChildOutput,LivePrefixJournal.FileName)))_=LivePrefixJournal.Materialize(ChildOutput,Reference,RunId);
    }
    internal void SaveStderr()
    {if(!stderrSaved&&child.HasExited){File.WriteAllText(Path.Combine(output,"runner.stderr.log"),stderr.GetAwaiter().GetResult(),DiagnosticFiles.Utf8);stderrSaved=true;}}
    public void Dispose()
    {try{Kill();}finally{child.Dispose();}}
}
