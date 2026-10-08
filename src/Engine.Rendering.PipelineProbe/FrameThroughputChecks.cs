using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int FrameThroughputRun(string[] args)
    {
        var options=new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--payload" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=2)return 2;
        string output=Path.GetFullPath(options["--output"]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new TransientReuseReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        string[] variables=["ENGINE_RENDER_LEGACY_FRAME_METADATA","ENGINE_RENDER_LEGACY_TRANSIENT_SCAN","ENGINE_RENDER_LEGACY_DEFERRED_SUBMISSIONS"];
        var previous=variables.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            foreach(string mode in new[]{"legacy","metadata","finite-scan","source-batch","present-2","present-3"})
            {
                Environment.SetEnvironmentVariable(variables[0],mode=="legacy"?"1":null);
                Environment.SetEnvironmentVariable(variables[1],mode is "legacy" or "metadata"?"1":null);
                Environment.SetEnvironmentVariable(variables[2],mode is "legacy" or "metadata" or "finite-scan"?"1":null);
                var scene=new DeferredGuideFixture(Hash("throughput-fixture"u8),true).Frame(4,.62f);
                var measured=GpuSharingProbe.Performance(options["--payload"],Path.Combine(output,mode),()=>scene.ToForwardFrameInput(),0,"screen",3,mode.StartsWith("present-",StringComparison.Ordinal),mode=="present-2"?2:3);
                report.ScreenPerformance.Add(measured);report.Teardowns.Add(measured.ProducerResources!);
                Check("normal-transfer-zero-"+mode,measured.Present is {ImageReadbackBytes:0,CpuImageTransferBytes:0},"Actual 1920x1080 Present, profiling enabled in both cases.");
            }
            Check("metadata-present-rgba-identical",report.ScreenPerformance.All(p=>p.DiagnosticSha256==report.ScreenPerformance[0].DiagnosticSha256),"Same owned program, same input, requested full RGBA after timed window.");
            Check("metadata-allocation-decreased",report.ScreenPerformance[1].Frames.Average(f=>f.ProducerAllocatedBytes)<report.ScreenPerformance[0].Frames.Average(f=>f.ProducerAllocatedBytes),"DrawSharedGpuFrame allocation only; input preparation and IPC excluded.");
            Check("metadata-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0&&r.Created==r.Destroyed),"All producer allocations released; Performance also checks consumer/NT/process recovery.");
            report.Status="passed";
        }
        catch(Exception e){report.Failure=e.ToString();Console.Error.WriteLine(e);}
        finally{for(int i=0;i<variables.Length;i++)Environment.SetEnvironmentVariable(variables[i],previous[i]);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,TransientReuseJson.Default.TransientReuseReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
