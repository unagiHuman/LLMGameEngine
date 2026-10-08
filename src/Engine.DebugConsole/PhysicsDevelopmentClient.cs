using System.Diagnostics;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed class PhysicsDevelopmentClient:IDisposable
{
    internal Process Process{get;}
    internal string OutputDirectory=>output;
    private readonly Task<string> error;
    private readonly string output;
    private int sequence;
    private bool disposed;
    internal DevelopmentPacket Current{get;private set;}=null!;
    internal DevelopmentReply Reply=>DevelopmentRunner.ReadReply(Current);
    internal PhysicsDevelopmentClient(string dotnet,string program,string output,string? shaders,string expectedRuntime,string? snapshot=null,string mode="exact",string? gameProfile=null,bool controllerProfile=false,bool? stabilized=null,DevelopmentLogLevel? logLevel=null,string? history=null,bool? sceneEditing=null,int? largeInitialCount=null,string? largeRecipe=null,int? largeWorkers=null)
    {
        string directory=Path.GetDirectoryName(Path.GetFullPath(program))!;
        string expectedBuild=DevelopmentFormat.Hash(string.Join('\n',Directory.GetFiles(directory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>Path.GetFileName(p)+":"+DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        this.output=output;var start=new ProcessStartInfo{FileName=program.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)?dotnet:program,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(program.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))start.ArgumentList.Add(program);
        foreach(string a in new[]{"--development-runner","--output",output})start.ArgumentList.Add(a);
        if(shaders is null)start.ArgumentList.Add("--cpu");else{start.ArgumentList.Add("--shaders");start.ArgumentList.Add(shaders);}
        if(snapshot is not null){start.ArgumentList.Add("--snapshot");start.ArgumentList.Add(snapshot);start.ArgumentList.Add("--restore-mode");start.ArgumentList.Add(mode);}
        if(gameProfile is not null){start.ArgumentList.Add("--game-profile");start.ArgumentList.Add(gameProfile);}
        if(largeInitialCount is{} count){start.ArgumentList.Add("--large-initial-count");start.ArgumentList.Add(count.ToString(System.Globalization.CultureInfo.InvariantCulture));}
        if(largeRecipe is not null){start.ArgumentList.Add("--large-recipe");start.ArgumentList.Add(largeRecipe);}
        if(largeWorkers is{} workers){start.ArgumentList.Add("--workers");start.ArgumentList.Add(workers.ToString(System.Globalization.CultureInfo.InvariantCulture));}
        if(stabilized is {} modeFlag){start.ArgumentList.Add("--stabilized");start.ArgumentList.Add(modeFlag?"true":"false");}
        if(logLevel is {} level){start.ArgumentList.Add("--log-level");start.ArgumentList.Add(level.ToString().ToLowerInvariant());}
        if(history is not null){start.ArgumentList.Add("--history");start.ArgumentList.Add(history);}
        if(sceneEditing is{} editable){start.ArgumentList.Add("--scene-editing");start.ArgumentList.Add(editable?"true":"false");}
        start.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"]="debug";
        Process=Process.Start(start)??throw new DevelopmentException("DEVELOPMENT_START");error=Process.StandardError.ReadToEndAsync();
        try{Current=Read(controllerProfile&&snapshot is not null);if(Reply.Sequence!=0||Reply.Status!="ready"||Reply.ProcessId!=Process.Id||Reply.Runtime!=expectedRuntime||Reply.BuildHash!=expectedBuild)throw new DevelopmentException("DEVELOPMENT_READY");}
        catch{Dispose();throw;}
    }
    private DevelopmentPacket Read(bool completeControllerProof=false,string action="ready")
    {
        var read=Task.Run(()=>DevelopmentWire.Read(Process.StandardOutput.BaseStream)??throw new DevelopmentException("DEVELOPMENT_EOF"));
        var limit=completeControllerProof?TimeSpan.FromMinutes(10):TimeSpan.FromSeconds(60);
        var elapsed=Stopwatch.StartNew();
        try{return read.WaitAsync(limit).GetAwaiter().GetResult();}
        catch(TimeoutException){if(!Process.HasExited)Process.Kill(true);throw new DevelopmentException($"DEVELOPMENT_RESPONSE_TIMEOUT action={action} sequence={sequence} pid={Process.Id} elapsedMs={elapsed.ElapsedMilliseconds} limitSeconds={limit.TotalSeconds}");}
        catch{if(!Process.HasExited)Process.Kill(true);throw;}
    }
    internal DevelopmentReply Send(string action,string[]? args=null,string? source=null,byte[]? state=null)
    {
        if(disposed)throw new ObjectDisposedException(nameof(PhysicsDevelopmentClient));var before=Reply;
        var request=new DevelopmentRequest(++sequence,action,args??[],source);DevelopmentWire.Write(Process.StandardInput.BaseStream,new(1,JsonSerializer.SerializeToUtf8Bytes(request,DevelopmentJson.Default.DevelopmentRequest),state??[],[]));
        var packet=Read((before.Profile=="physics-mutable-controller-v1"||before.Profile.StartsWith("physics-controller-",StringComparison.Ordinal))&&(action is "restore" or "replay"),action);var reply=DevelopmentRunner.ReadReply(packet);
        if(reply.Sequence!=sequence||reply.ProcessId!=Process.Id||reply.BuildHash!=before.BuildHash||reply.Profile!=before.Profile)throw new DevelopmentException("DEVELOPMENT_RESPONSE_IDENTITY");
        Current=packet;return reply;
    }
    internal void Stop()
    {
        if(disposed)return;
        if(!Process.HasExited)Send("exit");
        if(!Process.WaitForExit(15000)){Process.Kill(true);throw new DevelopmentException("DEVELOPMENT_STOP_TIMEOUT");}
        File.WriteAllText(Path.Combine(output,"stderr.txt"),error.GetAwaiter().GetResult());
        if(Process.ExitCode!=0)throw new DevelopmentException("DEVELOPMENT_STOP_FAILED");
    }
    public void Dispose(){if(disposed)return;try{if(!Process.HasExited)Process.Kill(true);Process.WaitForExit(10000);if(Directory.Exists(output))File.WriteAllText(Path.Combine(output,"stderr.txt"),error.GetAwaiter().GetResult());}finally{disposed=true;Process.Dispose();}}
}
