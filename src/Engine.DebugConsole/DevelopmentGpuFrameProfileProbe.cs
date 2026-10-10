using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed record DevelopmentGpuProfileSample(string Case,Guid ConnectionId,long FrameSequence,long Tick,double RoundTripMilliseconds,double ServerMilliseconds,double PublishMilliseconds,double TotalMilliseconds);
internal sealed record DevelopmentGpuProfileRun(string Case,int WarmupSeconds,int MeasuredSeconds,double ActualSeconds,int Samples,double FramesPerSecond,double MeanTotalMilliseconds,double P95TotalMilliseconds,long ImageReadbackBytes,long CpuImageTransferBytes,long DiagnosticBytes);
internal sealed record DevelopmentGpuProfileReport(int SchemaVersion,string Scope,int ConsoleProcessId,int RunnerProcessId,DevelopmentGpuProfileRun[] Runs,DevelopmentGpuProfileSample[] Samples);
internal static class DevelopmentGpuFrameProfileProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,string? pipeline)
    {
        if(pipeline is null)throw new GameException("DEV_GPU_PROFILE_PIPELINE_REQUIRED");
        var samples=new List<DevelopmentGpuProfileSample>();var runs=new List<DevelopmentGpuProfileRun>();
        using(var host=new DevelopmentGameViewHost(config,controller,false))
        {
            controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();
            Measure("forward-1080p");
            var reply=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(DevelopmentPipelineProbe.ReadPayload(pipeline),controller.Client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
            if(reply.Status!="ok")throw new GameException(reply.Code??"DEV_GPU_PROFILE_PIPELINE_APPLY");
            host.RefreshGpuForProbe();
            Measure("pipeline-bloom-fxaa-1080p");
            checks.Add(new("profile-real-1080p-present-zero-images",host.GpuObservation is{Width:1920,Height:1080,ImageReadbackBytes:0,CpuImageTransferBytes:0,PendingPresentCount:0},"Opt-in CPU/GPU timing metadata only; successful QueuePresent plus maintenance1 resource-retirement Fence receipts. Draw release stays synchronous; final drain is timed. No 64 Hz scheduling or physical presentation/scanout completion claim."));
            void Measure(string name)
            {
                Console.WriteLine("Profiling "+name);var warmup=Stopwatch.StartNew();while(warmup.Elapsed.TotalSeconds<2)Frame(name,false);
                host.DrainGpuPresentsForProbe();long initialPresents=host.GpuObservation!.PresentCount;
                int initial=samples.Count;var clock=Stopwatch.StartNew();while(clock.Elapsed.TotalSeconds<6)Frame(name,true);
                host.DrainGpuPresentsForProbe();double seconds=clock.Elapsed.TotalSeconds;
                var measured=samples.Skip(initial).ToArray();double[] total=measured.Select(r=>r.TotalMilliseconds).Order().ToArray();var obs=host.GpuObservation!;
                long retired=obs.PresentCount-initialPresents;if(retired!=measured.Length||obs.PendingPresentCount!=0)throw new GameException("DEV_GPU_PROFILE_PRESENT_RECEIPTS");
                runs.Add(new(name,2,6,seconds,measured.Length,retired/seconds,total.Average(),total[(int)Math.Ceiling(total.Length*.95)-1],obs.ImageReadbackBytes,obs.CpuImageTransferBytes,host.GpuDiagnostics!.ReadbackBytes));
                Console.WriteLine(name+" mean frame "+total.Average().ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" ms");
            }
            void Frame(string name,bool save)
            {
                long start=Stopwatch.GetTimestamp();var reply=controller.Client.GpuCommand("gpuAdvance",1).GetAwaiter().GetResult();long received=Stopwatch.GetTimestamp();host.RefreshGpuForProbe();long end=Stopwatch.GetTimestamp();
                if(reply.Frame is null||reply.Frame.ImageReadbackBytes!=0||reply.Frame.CpuImageTransferBytes!=0||reply.Timings[0].ActualAdvancedTicks!=1)throw new GameException("DEV_GPU_PROFILE_FRAME");
                if(save)samples.Add(new(name,host.GpuConnectionId!.Value,reply.Frame.Key.FrameSequence,reply.Frame.Key.Tick,Ms(start,received),reply.Timings[0].Milliseconds,Ms(received,end),Ms(start,end)));
            }
        }
        var report=new DevelopmentGpuProfileReport(1,"Windows x64 CoreCLR representative profiling, same idle input and 1920x1080 extent. GPU pass times are successive completion deltas, including intervening dependencies; raw top/bottom timestamps are retained and their overlapping spans must not be summed. Draw release stays synchronous; optional bounded Present contexts defer resource-retirement waits, with final drain included in receipt throughput. Profiling file I/O is included in RPC wall time but excluded from inner renderer/presenter total. No 60 FPS acceptance, NativeAOT/SDK/other GPU or physical presentation/scanout completion validation.",Environment.ProcessId,controller.Client.ProcessId,runs.ToArray(),samples.ToArray());
        File.WriteAllText(Path.Combine(config.Output,"gpu-frame-profile.json"),JsonSerializer.Serialize(report,DevelopmentGpuProfileReportJson.Default.DevelopmentGpuProfileReport),DevelopmentFormat.Utf8);
    }
    private static double Ms(long start,long end)=>(end-start)*1000.0/Stopwatch.Frequency;
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentGpuProfileReport))]
internal partial class DevelopmentGpuProfileReportJson:JsonSerializerContext;
