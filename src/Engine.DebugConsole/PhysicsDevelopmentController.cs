using Engine.Development;

namespace Engine.DebugConsole;

internal sealed class PhysicsDevelopmentController:IDisposable
{
    internal PhysicsDevelopmentClient Client{get;private set;}
    private readonly string root,project,runtime,output;
    private readonly string? shaders;
    private readonly string? gameProfile;
    private readonly bool controllerProfile;
    private readonly bool? stabilized;
    private readonly DevelopmentLogLevel? logLevel;
    private readonly string? history;
    private readonly bool? sceneEditing;
    private readonly int? largeInitialCount,largeWorkers;
    private readonly string? largeRecipe;
    internal DevelopmentLogLevel LogLevel=>logLevel??DevelopmentLogLevel.Detailed;
    private string program;
    private int generation;
    private int reloadAttempt;
    internal PhysicsDevelopmentController(string root,string project,string runtime,string output,string? shaders,string? program=null,string? snapshot=null,string? gameProfile=null,bool controllerProfile=false,bool? stabilized=null,DevelopmentLogLevel? logLevel=null,string? history=null,bool? sceneEditing=null,int? largeInitialCount=null,string? largeRecipe=null,int? largeWorkers=null)
    {
        this.largeInitialCount=largeInitialCount;this.largeRecipe=largeRecipe;this.largeWorkers=largeWorkers;
        this.root=root;this.project=project;this.runtime=runtime;this.output=output;this.shaders=shaders;this.gameProfile=gameProfile;this.controllerProfile=controllerProfile;this.stabilized=stabilized;this.logLevel=logLevel??(gameProfile is "dynamic16" or "joint18" or "yaw17" or "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28" or "ragdoll" or "ragdoll-mixed" or "ragdoll-mixed-converged" or "ragdoll-mixed-coupled"?DevelopmentLogLevel.Test:(DevelopmentLogLevel?)null);this.history=history;this.sceneEditing=sceneEditing;
        this.program=program??PhysicsDevelopmentBuild.Build(root,project,runtime,Path.Combine(output,"initial-build"));
        Client=Start(this.program,snapshot,"exact",initialLaunch:true);
    }
    private PhysicsDevelopmentClient Start(string executable,string? snapshot,string mode,bool initialLaunch=false)=>new(Path.Combine(root,".tools","dotnet","dotnet.exe"),executable,Path.Combine(output,"runner-"+(++generation).ToString("D4")),shaders,runtime,snapshot,mode,gameProfile,controllerProfile,stabilized,logLevel,history,sceneEditing,initialLaunch?largeInitialCount:null,largeRecipe,largeWorkers);
    internal void Reload(string? source=null)
    {
        int attempt=checked(++reloadAttempt);
        Client.Send("pause");byte[] state=Client.CurrentStateSpan.ToArray();string saved=Path.Combine(output,"candidate-"+attempt+".devhost");File.WriteAllBytes(saved,state);
        string candidateProgram=source is null?program:PhysicsDevelopmentBuild.Build(root,project,runtime,Path.Combine(output,"reload-build-"+attempt),source);
        PhysicsDevelopmentClient? candidate=null;
        try
        {
            candidate=Start(candidateProgram,saved,source is null?"exact":"code-change");
            if(source is null&&!candidate.CurrentStateSpan.SequenceEqual(state))throw new DevelopmentException("DEVELOPMENT_RESTART_STATE");
            if(source is not null)
            {
                var old=GameBytes(state);var restored=GameBytes(candidate.CurrentStateSpan);if(!old.AsSpan().SequenceEqual(restored))throw new DevelopmentException("DEVELOPMENT_RELOAD_GAME_STATE");
                if(candidate.Reply.SimEpoch!=Client.Reply.SimEpoch+1||candidate.CurrentSource!=source)throw new DevelopmentException("DEVELOPMENT_RELOAD_CODE");
            }
            if(!candidate.CurrentImageSpan.SequenceEqual(Client.CurrentImageSpan))throw new DevelopmentException("DEVELOPMENT_RELOAD_IMAGE");
            var previous=Client;Client=candidate;candidate=null;program=candidateProgram;
            try{previous.Stop();}
            catch(Exception e){File.WriteAllText(Path.Combine(output,"retire-"+generation+".txt"),e.ToString());}
            finally{previous.Dispose();}
        }
        finally{candidate?.Dispose();}
    }
    internal static byte[] GameBytes(byte[] state)
        =>GameBytes(state.AsSpan());
    internal static byte[] GameBytes(ReadOnlySpan<byte> state)
    {int metadata=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(state[12..]);int length=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(state[16..]);return state.Slice(24+metadata,length).ToArray();}
    internal void Close(){Client.Stop();File.WriteAllBytes(Path.Combine(output,"final.devhost"),Client.CurrentStateSpan.ToArray());}
    public void Dispose()=>Client.Dispose();
}
