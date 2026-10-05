using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsWalk;

internal sealed record WalkCheck(string Name,bool Passed,string Detail);
internal sealed record WalkBuildFile(string Path,string Sha256);
internal sealed record WalkReport(string Status,string Runtime,int ProcessId,string BuildHash,WalkBuildFile[] BuildFiles,WalkCheck[] Checks,
    string GpuStatus,WalkWindowReport? Window,string? Failure,string Scope);
internal sealed record WalkReady(int SchemaVersion,string Status,int ProcessId,string Runtime,string Output);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(WalkReport))]
[JsonSerializable(typeof(WalkReady))]
internal partial class WalkJson : JsonSerializerContext;

internal static partial class Program
{
    private static readonly List<WalkCheck> Checks=[];
    private static readonly List<string> States=[];
    internal static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Check(string name,bool passed,string detail)
    {Checks.Add(new(name,passed,detail));if(!passed)throw new InvalidOperationException(name);}
    private static string Value(string[] args,ref int i)=>++i<args.Length?args[i]:throw new ArgumentException("Missing option value.");
    public static int Main(string[] args)
    {
#if ENABLE_PHYSICS_DEVELOPMENT
        if(args.Contains("--development-verify",StringComparer.Ordinal)||args.Contains("--development-resume",StringComparer.Ordinal))return DevelopmentChecks.Run(args);
        if(args.Contains("--development-runner",StringComparer.Ordinal))return DevelopmentProgram.Run(args);
#endif
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
        string? output=null,shaders=null,resume=null,ready=null,load=null;string domain="normal";bool verify=false,gpu=false,show=false;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i])
            {case "--output":output=Value(args,ref i);break;case "--shaders":shaders=Value(args,ref i);break;case "--resume":resume=Value(args,ref i);break;case "--domain":domain=Value(args,ref i);break;case "--ready-file":ready=Value(args,ref i);break;case "--load":load=Value(args,ref i);break;case "--verify":verify=true;break;case "--gpu":gpu=true;break;case "--show":show=true;gpu=true;break;default:throw new ArgumentException("Unknown option: "+args[i]);}
            if(output is null||verify==show&&resume is null||resume is not null&&(verify||gpu||show)||domain is not("normal" or "stage"))throw new ArgumentException("Use --verify [--gpu --shaders <a>] --output <new>, --show --shaders <a> --output <new>, or --resume <phywalk> --domain normal|stage --output <new>.");
            if(load is not null&&!show)throw new ArgumentException("--load is only supported with --show.");
            output=Path.GetFullPath(output);if(Directory.Exists(output)||File.Exists(output))throw new ArgumentException("Output must be a new directory.");Directory.CreateDirectory(output);
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        var files=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").OrderBy(Path.GetFileName,StringComparer.Ordinal)
            .Select(p=>new WalkBuildFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();
        string build=Hash(System.Text.Encoding.UTF8.GetBytes(string.Join('\n',files.Select(f=>f.Path+":"+f.Sha256))));string? failure=null;WalkWindowReport? observation=null;string gpuStatus="unverified";
        try
        {
            if(verify)Verify(build,output!);else if(resume is not null)Resume(resume,domain,output!);
            if(gpu)
            {
                if(!OperatingSystem.IsWindows()||shaders is null)throw new ArgumentException("Windows Vulkan requires --shaders.");
                var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
                PhysicsWalkGame? initial=null;if(load is not null){var info=new FileInfo(load);if(!info.Exists||info.Length>PhysicsWalkGame.MaximumSaveBytes)throw new InvalidDataException("WALK_SAVE_SIZE");initial=PhysicsWalkGame.Load(File.ReadAllBytes(load));}
                using var window=new PhysicsWalkWindow(paths,build,output!,initial);
                if(ready is not null){File.WriteAllText(ready+".pending",JsonSerializer.Serialize(new WalkReady(1,"started",Environment.ProcessId,runtime,output!),WalkJson.Default.WalkReady));File.Move(ready+".pending",ready,true);}
                if(show){window.Run();window.Dispose();gpuStatus="closed";}else{window.Smoke();gpuStatus="passed";}
                observation=window.Report();
                Check("gpu-visible-controls",observation.Visible&&observation.Handle!=0&&(show||observation.Events.Count(e=>e.Applied&&e.Action=="step")>=80)&&observation.Paints>0,"Actual visible HWND, buttons and keyboard route.");
                Check("gpu-save-replay-images",File.Exists(Path.Combine(output!,"goal-window.png"))||show,"Actual Vulkan images, pending Save/Load and full Replay.");
                Check("gpu-normal-close",observation.Resources.Live==0&&observation.Resources.AllocationBytes==0&&observation.Failure is null,"Normal WM_CLOSE and native completed-fence disposal.");
            }
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            File.WriteAllText(Path.Combine(output!,"report.json"),JsonSerializer.Serialize(new WalkReport(failure is null?"passed":"failed",runtime,Environment.ProcessId,build,files,Checks.ToArray(),gpuStatus,observation,failure,
                "Fixed six-root 64Hz game and SDK v3, public PhysicsSession / RenderSceneBuilder, complete accepted-input tape and pending save. Vulkan readback -> Win32. General ECS/Console/Reload/G5/other Targets/long-term performance/fresh clone/CI not certified."),WalkJson.Default.WalkReport)+"\n");
            File.WriteAllLines(Path.Combine(output!,"states.tsv"),States);
        }
        return failure is null?0:1;
    }
}
