using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsMutableController;

internal sealed record DevelopmentExit(string Status,int ProcessId,string Runtime,string BuildHash,string? Failure,
    ForwardNativeResources? Resources,PhysicsMutableControllerCaptureObservation[]? Captures);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DevelopmentExit))]
internal partial class DevelopmentReportJson:JsonSerializerContext;
internal static class DevelopmentProgram
{
    internal static int Run(string[] args)
    {
        string? output=null,shaders=null,snapshot=null;bool cpu=false;string mode="exact";
        for(int i=0;i<args.Length;i++)switch(args[i])
        {case "--development-runner":break;case "--output":output=args[++i];break;case "--shaders":shaders=args[++i];break;case "--snapshot":snapshot=args[++i];break;case "--restore-mode":mode=args[++i];break;case "--cpu":cpu=true;break;
            case "--game-profile":if(args[++i]!="controller")throw new ArgumentException("Controller runner requires controller profile.");break;default:throw new ArgumentException("Unknown development option "+args[i]);}
        if(output is null||mode is not("exact" or "code-change")||!cpu&&shaders is null)throw new ArgumentException("Use --development-runner --output <new> --shaders <directory> (or --cpu).");
        output=Path.GetFullPath(output);if(Path.Exists(output))throw new ArgumentException("Output must be new.");Directory.CreateDirectory(output);
        PhysicsMutableControllerCapture? capture=null;IDevelopmentCode? code=null;string? failure=null;string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        string build=DevelopmentFormat.Hash(string.Join('\n',Directory.GetFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>Path.GetFileName(p)+":"+DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        try
        {
            string source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Content","PhysicsMutableControllerLogic.cs"),DevelopmentFormat.Utf8);
            if(DevelopmentFormat.Hash(source)!=DevelopmentCompiledIdentity.LogicSha256)throw new DevelopmentException("MUTCGAME_COMPILED_LOGIC_IDENTITY");
            byte[]? saved=snapshot is null?null:File.ReadAllBytes(snapshot);
#if NATIVE_AOT_PHYSICS_DEVELOPMENT
            if(saved is not null&&mode=="exact"&&DevelopmentOwner.SourceOf(saved)!=source)throw new DevelopmentException("MUTCGAME_NATIVE_RESTORE_CODE");
            code=new DevelopmentNativeCode(source);
#else
            if(saved is not null&&mode=="exact")source=DevelopmentOwner.SourceOf(saved);code=new DevelopmentCoreCode(source,output);
#endif
            var owner=saved is null?new DevelopmentOwner(new PhysicsMutableControllerGame(),source):DevelopmentOwner.Load(saved,new PhysicsMutableControllerGame(),code.Step,mode=="exact");
            if(saved is not null&&mode=="code-change")owner=owner.PrepareCode(source);
            DevelopmentRunner runner;
            if(!cpu){capture=new(ShaderPaths(shaders!),build);runner=new(owner,code,capture,output,build,runtime);}
            else runner=new(owner,code,(_,_,_)=>[],output,build,runtime);
            runner.Run(Console.OpenStandardInput(),Console.OpenStandardOutput());
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            try{capture?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{code?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            File.WriteAllBytes(Path.Combine(output,"exit.json"),JsonSerializer.SerializeToUtf8Bytes(new DevelopmentExit(failure is null?"passed":"failed",Environment.ProcessId,runtime,build,failure,capture?.Resources(),capture?.Observations),DevelopmentReportJson.Default.DevelopmentExit));
        }
        return failure is null?0:1;
    }
    internal static ForwardShaderPaths ShaderPaths(string directory)=>new(Path.Combine(directory,"forward.vert.spv"),Path.Combine(directory,"forward.frag.spv"),Path.Combine(directory,"shadow.vert.spv"),Path.Combine(directory,"ui.vert.spv"),Path.Combine(directory,"ui.frag.spv"),Path.Combine(directory,"forward.frag.spv.reflection.json"));
}
