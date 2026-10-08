using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentDeferredPerformanceReport(int SchemaVersion,string Allocation,int ConsoleProcessId,int RunnerProcessId,
    string PayloadSha256,int PayloadBytes,int HistoryCount,string[] ExpectedPostPassIds,DevelopmentDeferredSourceStage[] ExpectedSourceStages,long FixedComparisonTick,string FixedComparisonColorSha256,
    DevelopmentGpuProfileRun Measurement,DevelopmentGpuProfileSample[] Samples,string Scope);
internal sealed record DevelopmentDeferredSourceStage(string Name,string PassId);

// Uses the real Console, game Runner, owned Asset and shared presenter. No authoring/Cook work
// enters the measurement. A separate process is required for each allocation policy.
internal static class DevelopmentDeferredPerformanceProbe
{
    internal static void Run(DevelopmentController controller,DevelopmentConfiguration config,List<GameCheck> checks,List<string> captures,string? pipeline)
    {
        void Check(string name,bool passed,string detail="")
        {checks.Add(new(name,passed,detail));if(!passed)throw new GameException("DEV_DEFERRED_PERFORMANCE_"+name);}
        if(config.Cpu||!config.GpuDisplay||pipeline is null)throw new GameException("DEV_DEFERRED_PERFORMANCE_INPUT");
        byte[] payload=DevelopmentPipelineProbe.ReadPayload(pipeline);
        var package=DevelopmentPipelinePackage.Load(payload);
        Check("owned-dpv5-guide-four-history",payload.AsSpan(0,4).SequenceEqual("DPV5"u8)&&package.Deferred is{Guides:not null}
            &&package.ColorPipeline?.InspectHistory().Length==4,"The existing owned declaration/products are loaded unchanged; no Cook.");
        string allocation=Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION")=="1"
            &&Environment.GetEnvironmentVariable("ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING")=="1"?"baseline":"optimized";
        var samples=new List<DevelopmentGpuProfileSample>();
        using(var host=new DevelopmentGameViewHost(config,controller,false))
        {
            // Play may rebuild stale products, so bind the payload after the active Runner is final.
            controller.Play().GetAwaiter().GetResult();host.RefreshGpuForProbe();
            var applied=controller.Client.Request("asset",asset:DevelopmentPipelineProbe.Candidate(payload,controller.Client.CurrentView.RenderEpoch)).GetAwaiter().GetResult();
            Check("owned-real-asset-applied",applied.Status=="ok"&&applied.AssetUpdate is{Applied:true},applied.Code??"Applied");
            host.RefreshGpuForProbe();
            for(int i=0;i<4;i++)Frame(false);
            long fixedTick=host.CurrentGameState.Tick;
            string imageDirectory=Path.Combine(config.Output,"fixed-four-tick-display");
            string fixedColor=host.CaptureGpuDiagnostic(imageDirectory);captures.Add(imageDirectory);
            Check("fixed-four-tick-1080p",fixedTick==4&&host.GpuObservation is{Width:1920,Height:1080,PresentCount:>0,ImageReadbackBytes:0,CpuImageTransferBytes:0}
                &&host.GpuDiagnostics is{Captures:1,ReadbackBytes:8294400},"The explicit same-Tick diagnostic redraw advances GPU History identically in both policies; compare equal cold sequences.");
            long diagnosticBytes=host.GpuDiagnostics!.ReadbackBytes;
            var warm=Stopwatch.StartNew();while(warm.Elapsed.TotalSeconds<2)Frame(false);
            host.DrainGpuPresentsForProbe();long initialPresents=host.GpuObservation!.PresentCount;
            var watch=Stopwatch.StartNew();while(watch.Elapsed.TotalSeconds<6)Frame(true);
            host.StopAutomaticForProbe();
            double seconds=watch.Elapsed.TotalSeconds;double[] durations=samples.Select(s=>s.TotalMilliseconds).Order().ToArray();
            var observation=host.GpuObservation!;
            long retiredPresents=observation.PresentCount-initialPresents;
            Check("measured-final-retirement-drain",retiredPresents==samples.Count&&observation.PendingPresentCount==0,"Warmup and measurement end drain only existing Presents; no additional frame or History advance.");
            long measuredDiagnosticBytes=host.GpuDiagnostics!.ReadbackBytes-diagnosticBytes;
            var run=new DevelopmentGpuProfileRun("deferred-1080p-"+allocation,2,6,seconds,samples.Count,retiredPresents/seconds,
                durations.Average(),durations[(int)Math.Ceiling(durations.Length*.95)-1],observation.ImageReadbackBytes,observation.CpuImageTransferBytes,measuredDiagnosticBytes);
            Check("measured-real-present-zero-images",seconds>=6&&samples.Count>0&&run.ImageReadbackBytes==0&&run.CpuImageTransferBytes==0&&run.DiagnosticBytes==0
                &&observation.Width==1920&&observation.Height==1080&&host.GdiScanlines==0,"Manual idle gpuAdvance(1), synchronous draw release and bounded optional Present contexts; successful QueuePresent plus maintenance1 resource-retirement Fence observations, with final drain timed. Profiling I/O remains in RPC wall time.");
            var report=new DevelopmentDeferredPerformanceReport(1,allocation,Environment.ProcessId,controller.Client.ProcessId,
                package.PayloadSha256,payload.Length,4,package.ColorPipeline!.Inspect().Select(p=>p.Id)
                    .Concat(package.ColorPipeline.InspectHistory().Select(h=>"history-store-"+h.Id))
                    .Concat(["deferred-guide-copy","scale-pass","ui-pack-pass","output-copy-pass"]).ToArray(),SourceStages(package.Deferred!),fixedTick,fixedColor,run,samples.ToArray(),
                "Windows x64 real Console/Gravity Gate Runner, same owned DPV5 and four Histories. 2s warmup + 6s representative measurement and final drain; one idle fixed Tick per successful QueuePresent plus observed maintenance1 resource-retirement Fence receipt. Normal image readback/CPU transfer zero. Fixed four-Tick comparison and required diagnostic are outside timing. GPU raw stage/pass timestamps and allocation evidence are saved separately. These fences do not prove physical presentation/scanout completion. No 64Hz scheduling, sustained-60, general quality, SDK/other Target or whole-regression certification.");
            File.WriteAllText(Path.Combine(config.Output,"deferred-performance.json"),JsonSerializer.Serialize(report,DevelopmentDeferredPerformanceJson.Default.DevelopmentDeferredPerformanceReport)+"\n",DevelopmentFormat.Utf8);
            Console.WriteLine(FormattableString.Invariant($"Deferred {allocation}: {run.FramesPerSecond:F3} Present/s, frame mean {run.MeanTotalMilliseconds:F3} ms"));
            host.Click(DevelopmentGameViewHost.PauseId);

            void Frame(bool measured)
            {
                long begin=Stopwatch.GetTimestamp();var reply=controller.Client.GpuCommand("gpuAdvance",1).GetAwaiter().GetResult();long received=Stopwatch.GetTimestamp();
                host.RefreshGpuForProbe();long end=Stopwatch.GetTimestamp();
                if(reply.Frame is null||reply.Frame.ImageReadbackBytes!=0||reply.Frame.CpuImageTransferBytes!=0||reply.Timings.Length==0||reply.Timings[0].ActualAdvancedTicks!=1)
                    throw new GameException("DEV_DEFERRED_PERFORMANCE_FRAME");
                if(measured)samples.Add(new("deferred-1080p-"+allocation,host.GpuConnectionId!.Value,reply.Frame.Key.FrameSequence,reply.Frame.Key.Tick,
                    Ms(begin,received),reply.Timings[0].Milliseconds,Ms(received,end),Ms(begin,end)));
            }
        }
        Check("consumer-normal-recovery",JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(config.Output,"gpu-consumer-retirements.json")),DevelopmentGpuViewJson.Default.DevelopmentGpuConsumerRetirementArray) is{}retired
            &&retired.Length>=1&&retired.All(r=>r.Resources is{Live:0,AllocationBytes:0,DeviceDestroyed:true,IdleResult:0}
                &&r.Resources.Created==r.Resources.Destroyed&&r.Resources.NtHandlesOpened==r.Resources.NtHandlesClosed));
    }
    private static double Ms(long begin,long end)=>(end-begin)*1000.0/Stopwatch.Frequency;
    private static DevelopmentDeferredSourceStage[] SourceStages(RenderDeferredPipelineDefinition definition)
    {
        var stages=new List<DevelopmentDeferredSourceStage>{new("geometry","gbuffer-"+definition.Id+"-raster")};
        string lighting="gbuffer-lighting-"+definition.Id;
        foreach(var shadow in definition.Binding.Shadows.Values)
        {
            if(shadow.IsCascaded)foreach(var map in shadow.Cascades)stages.Add(new("shadow",lighting+"-shadow-producer-cascade-"+map.Id));
            else stages.Add(new("shadow",lighting+"-shadow-producer"));
        }
        stages.Add(new("lighting",lighting+"-compute"));
        if(definition.Guides is not null)stages.Add(new("guides","gbuffer-lighting-"+definition.GuidesProducerId+"-compute"));
        return stages.ToArray();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentDeferredPerformanceReport))]
internal partial class DevelopmentDeferredPerformanceJson:JsonSerializerContext;
