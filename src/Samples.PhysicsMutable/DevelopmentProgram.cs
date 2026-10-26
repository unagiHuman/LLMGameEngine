using System.Runtime.CompilerServices;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsMutable;

internal sealed record DevelopmentExit(string Status,int ProcessId,string Runtime,string BuildHash,string? Failure,ForwardNativeResources? Resources,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] PhysicsMutableCaptureObservation[]? Captures=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] PhysicsLargeMutableCaptureObservation[]? LargeCaptures=null);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DevelopmentExit))]
internal partial class DevelopmentReportJson:JsonSerializerContext;
internal static class DevelopmentProgram
{
    internal static int Run(string[] args)
    {
        string? output=null,shaders=null,snapshot=null;bool cpu=false;string mode="exact",gameProfile="authoring";
        PhysicsLargeMutableRecipe? recipe=null;int? initialCount=null;int workers=4;bool largeOptions=false;
        DevelopmentLogLevel? requestedLog=null;
        for(int i=0;i<args.Length;i++)switch(args[i])
        {case "--development-runner":break;case "--output":output=args[++i];break;case "--shaders":shaders=args[++i];break;case "--snapshot":snapshot=args[++i];break;case "--restore-mode":mode=args[++i];break;case "--game-profile":gameProfile=args[++i];break;case "--cpu":cpu=true;break;
         case "--large-recipe":largeOptions=true;recipe=args[++i] switch{"Burst"=>PhysicsLargeMutableRecipe.Burst,"NaturalSleep"=>PhysicsLargeMutableRecipe.NaturalSleep,_=>throw new ArgumentException("Unknown large recipe.")};break;
         case "--large-initial-count":largeOptions=true;initialCount=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;
         case "--workers":largeOptions=true;workers=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;
         case "--log-level":largeOptions=true;requestedLog=DevelopmentLogging.Parse(args[++i]);break;
         default:throw new ArgumentException("Unknown development option "+args[i]);}
        bool large=gameProfile is "large1000" or "large4000";
        if(output is null||mode is not("exact" or "code-change")||gameProfile is not("bodies" or "joints" or "authoring" or "large1000" or "large4000")||!cpu&&shaders is null
            ||largeOptions&&!large||large&&(workers is <1 or >32))throw new ArgumentException("Development runner requires --output and --shaders or --cpu; large profiles support workers 1..32 and log play|test|detailed.");
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new ArgumentException("Output must be new.");Directory.CreateDirectory(output);
        ForwardRenderer? renderer=null;PhysicsMutableCapture? authoringCapture=null;PhysicsLargeMutableCapture? largeCapture=null;JobScheduler? jobs=null;IDevelopmentCode? code=null;string? failure=null;
        string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        var products=Directory.GetFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal);
        string build=DevelopmentFormat.Hash(string.Join('\n',products.Select(p=>Path.GetFileName(p)+":"+DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        try
        {
            string source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Content","PhysicsMutableLogic.cs"),DevelopmentFormat.Utf8);
            if(DevelopmentFormat.Hash(source)!=DevelopmentCompiledIdentity.LogicSha256)throw new DevelopmentException("MUTGAME_COMPILED_LOGIC_IDENTITY");
            if(large&&snapshot is not null&&new FileInfo(snapshot).Length>DevelopmentFormat.MaximumCheckpointBytes)throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_LENGTH");
            byte[]? saved=snapshot is null?null:File.ReadAllBytes(snapshot);
#if NATIVE_AOT_PHYSICS_DEVELOPMENT
            if(saved is not null&&mode=="exact"&&DevelopmentOwner.SourceOf(saved)!=source)throw new DevelopmentException("MUTGAME_NATIVE_RESTORE_CODE");
            code=new DevelopmentNativeCode(source);
#else
            if(saved is not null&&mode=="exact")source=DevelopmentOwner.SourceOf(saved);
            code=new DevelopmentCoreCode(source,output);
#endif
            IDevelopmentGame game;
            if(large)
            {
                var selectedProfile=gameProfile=="large1000"?PhysicsLargeMutableProfile.Large1000:PhysicsLargeMutableProfile.Large4000;
                var typed=saved is null?new PhysicsLargeMutableGame(selectedProfile,recipe??PhysicsLargeMutableRecipe.Burst,initialCount):SavedLargeFactory(saved,selectedProfile,recipe);
                jobs=new(workers);typed.UseJobs(jobs);game=typed;
            }
            else
            {
                var selectedProfile=gameProfile switch{"bodies"=>PhysicsMutableProfile.LegacyBodies,"joints"=>PhysicsMutableProfile.Joints,_=>PhysicsMutableProfile.Authoring};
                game=new PhysicsMutableGame(selectedProfile);
            }
            var owner=saved is null?new DevelopmentOwner(game,source):DevelopmentOwner.Load(saved,game,code.Step,mode=="exact");
            if(saved is not null&&mode=="code-change")owner=owner.PrepareCode(source);
            PhysicsMutablePresentation? presentation=null;
            if(!cpu)
            {
                var paths=new ForwardShaderPaths(Path.Combine(shaders!,"forward.vert.spv"),Path.Combine(shaders!,"forward.frag.spv"),Path.Combine(shaders!,"shadow.vert.spv"),Path.Combine(shaders!,"ui.vert.spv"),Path.Combine(shaders!,"ui.frag.spv"),Path.Combine(shaders!,"forward.frag.spv.reflection.json"));
                if(large)largeCapture=new(paths,build);
                else if(((PhysicsMutableGame)owner.Game).AuthoringEditingEnabled)authoringCapture=new(paths,build);
                else{renderer=new(paths);presentation=new(build);}
            }
            var logLevel=large?requestedLog??DevelopmentLogLevel.Test:DevelopmentLogLevel.Detailed;
            IDevelopmentCapture? staged=(IDevelopmentCapture?)largeCapture??authoringCapture;
            var runner=staged is not null?new DevelopmentRunner(owner,code,staged,output,build,runtime,logLevel):new DevelopmentRunner(owner,code,(current,canonical,epoch)=>
            {
                if(renderer is null)return [];
                var typed=(PhysicsMutableGame)current;var frame=presentation!.Frame(typed);
                frame=frame with{Binding=frame.Binding with{CanonicalState=canonical,StateSha256=DevelopmentFormat.Hash(canonical),SimEpoch=checked((uint)epoch)},Ui=[..frame.Ui,new UiQuad(.03f,.03f,.01f+.002f*(typed.Score%100),.02f,new(0.2f,0.8f,0.3f,1))]};
                return renderer.CaptureDevelopment(frame).ColorRgba;
            },output,build,runtime,logLevel);
            runner.Run(Console.OpenStandardInput(),Console.OpenStandardOutput());
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            try{largeCapture?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{authoringCapture?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{renderer?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{code?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            try{jobs?.Dispose();}catch(Exception e){failure??=e.ToString();Console.Error.WriteLine(e);}
            File.WriteAllText(Path.Combine(output,"exit.json"),JsonSerializer.Serialize(new DevelopmentExit(failure is null?"passed":"failed",Environment.ProcessId,runtime,build,failure,largeCapture?.Resources()??authoringCapture?.Resources()??renderer?.Resources(),authoringCapture?.Observations,largeCapture?.Observations),DevelopmentReportJson.Default.DevelopmentExit));
        }
        return failure is null?0:1;
    }
    private static PhysicsLargeMutableGame SavedLargeFactory(byte[] checkpoint,PhysicsLargeMutableProfile profile,PhysicsLargeMutableRecipe? recipe)
    {
        // The public host parser authenticates and bounds this envelope. The
        // embedded Game is fully decoded by DevelopmentOwner.Load, exactly once
        // per required host current/branch validation, rather than here too.
        var control=DevelopmentOwner.ControlOf(checkpoint);
        var bytes=control.Branches[^1].InitialGame.AsSpan();
        if(bytes.Length<228||!bytes[..8].SequenceEqual("LMUTGM01"u8)||BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])!=1)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_SAVE_FORMAT");
        var savedProfile=(PhysicsLargeMutableProfile)BinaryPrimitives.ReadUInt32LittleEndian(bytes[44..]);
        var savedRecipe=(PhysicsLargeMutableRecipe)BinaryPrimitives.ReadUInt32LittleEndian(bytes[48..]);
        if(savedProfile!=profile||recipe is {} specified&&specified!=savedRecipe)
            throw new DevelopmentException("LARGE_MUTABLE_GAME_RESTORE_PROFILE");
        var result=new PhysicsLargeMutableGame(savedProfile,savedRecipe,1,BinaryPrimitives.ReadUInt64LittleEndian(bytes[68..]));
        if(control.Profile!=result.Profile)throw new DevelopmentException("LARGE_MUTABLE_GAME_RESTORE_PROFILE");
        return result;
    }
}
