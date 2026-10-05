using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsWalk;

internal sealed record DevelopmentExit(string Status,int ProcessId,string Runtime,string BuildHash,string? Failure,ForwardNativeResources? Resources);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DevelopmentExit))]
internal partial class DevelopmentReportJson:JsonSerializerContext;
internal static class DevelopmentProgram
{
    internal static int Run(string[] args)
    {
        string? output=null,shaders=null,snapshot=null;bool cpu=false;string mode="exact";
        for(int i=0;i<args.Length;i++)switch(args[i])
        {case "--development-runner":break;case "--output":output=args[++i];break;case "--shaders":shaders=args[++i];break;case "--snapshot":snapshot=args[++i];break;case "--restore-mode":mode=args[++i];break;case "--cpu":cpu=true;break;default:throw new ArgumentException("Unknown development option "+args[i]);}
        if(output is null||mode is not("exact" or "code-change")||!cpu&&shaders is null)throw new ArgumentException("Development runner requires --output and --shaders or --cpu.");
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new ArgumentException("Output must be new.");Directory.CreateDirectory(output);
        ForwardRenderer? renderer=null;IDevelopmentCode? code=null;string? failure=null;
        string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        var products=Directory.GetFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal);
        string build=DevelopmentFormat.Hash(string.Join('\n',products.Select(p=>Path.GetFileName(p)+":"+DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        try
        {
            string source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Content","PhysicsWalkLogic.cs"),DevelopmentFormat.Utf8);
            if(DevelopmentFormat.Hash(source)!=DevelopmentCompiledIdentity.LogicSha256)throw new DevelopmentException("WALK_COMPILED_LOGIC_IDENTITY");
            byte[]? saved=snapshot is null?null:File.ReadAllBytes(snapshot);
#if NATIVE_AOT_PHYSICS_DEVELOPMENT
            if(saved is not null&&mode=="exact"&&DevelopmentOwner.SourceOf(saved)!=source)throw new DevelopmentException("WALK_NATIVE_RESTORE_CODE");
            code=new DevelopmentNativeCode(source);
#else
            if(saved is not null&&mode=="exact")source=DevelopmentOwner.SourceOf(saved);
            code=new DevelopmentCoreCode(source,output);
#endif
            var game=new PhysicsWalkEcsGame();var owner=saved is null?new DevelopmentOwner(game,source):DevelopmentOwner.Load(saved,game,code.Step,mode=="exact");
            if(saved is not null&&mode=="code-change")owner=owner.PrepareCode(source);
            PhysicsWalkPresentation? presentation=null;
            if(!cpu)
            {
                var paths=new ForwardShaderPaths(Path.Combine(shaders!,"forward.vert.spv"),Path.Combine(shaders!,"forward.frag.spv"),Path.Combine(shaders!,"shadow.vert.spv"),Path.Combine(shaders!,"ui.vert.spv"),Path.Combine(shaders!,"ui.frag.spv"),Path.Combine(shaders!,"forward.frag.spv.reflection.json"));
                renderer=new(paths);presentation=new(build);
            }
            var runner=new DevelopmentRunner(owner,code,(current,canonical,epoch)=>
            {
                if(renderer is null)return [];
                var typed=(PhysicsWalkEcsGame)current;var frame=presentation!.Frame(typed.Walk);
                frame=frame with{Binding=frame.Binding with{CanonicalState=canonical,StateSha256=DevelopmentFormat.Hash(canonical),SimEpoch=checked((uint)epoch)},Ui=[..frame.Ui,new UiQuad(.03f,.03f,.01f+.002f*(typed.Score%100),.02f,new(0.2f,0.8f,0.3f,1))]};
                return renderer.CaptureDevelopment(frame).ColorRgba;
            },output,build,runtime);
            runner.Run(Console.OpenStandardInput(),Console.OpenStandardOutput());
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            try{renderer?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{code?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            File.WriteAllText(Path.Combine(output,"exit.json"),JsonSerializer.Serialize(new DevelopmentExit(failure is null?"passed":"failed",Environment.ProcessId,runtime,build,failure,renderer?.Resources()),DevelopmentReportJson.Default.DevelopmentExit));
        }
        return failure is null?0:1;
    }
}
