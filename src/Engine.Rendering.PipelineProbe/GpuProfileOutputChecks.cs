using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GpuProfileOutputRun(string[] args)
    {
        if(args.Length!=2||args[0]!="--output")return 2;
        string output=Path.GetFullPath(args[1]);if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        var report=new GpuProfileOutputReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId};
        try
        {
            const string profileVariable="ENGINE_GPU_PROFILE_DIRECTORY";
            string? previousProfile=Environment.GetEnvironmentVariable(profileVariable);
            try
            {
                foreach(string? configured in new string?[]{null,""," \t\r\n"})
                {
                    Environment.SetEnvironmentVariable(profileVariable,configured);
                    Check("profile-disabled-blank-"+(configured is null?"unset":configured.Length==0?"empty":"whitespace"),
                        GpuProfileOutput.DirectoryPath is null,"Absent or blank options disable queries and metadata output; they never target the working directory.");
                }
                Environment.SetEnvironmentVariable(profileVariable,output);
                Check("profile-explicit-directory",GpuProfileOutput.DirectoryPath==output,"A real explicit output directory retains opt-in profiling.");
            }
            finally{Environment.SetEnvironmentVariable(profileVariable,previousProfile);}
            var producer=ProfileOutputReceipt();
            var consumer=new GpuConsumerFrameProfile(Environment.ProcessId,producer.ConnectionId,1,.5,[new("present-照明",.5)]);
            byte[] Expected<T>(T record,System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)=>Encoding.UTF8.GetBytes(JsonSerializer.Serialize(record,type)+"\n");
            byte[] Live(string path)
            {
                // A persistent writer owns a write handle. Explicit sharing is required on Windows.
                using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                using var bytes=new MemoryStream();input.CopyTo(bytes);return bytes.ToArray();
            }
            void Unlocked(string path)
            {using var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}

            string producerFile=Path.Combine(output,"receipts","producer.ndjson"),consumerFile=Path.Combine(output,"receipts","consumer.ndjson");
            using(var writer=new GpuProfileOutputWriter("producer.ndjson"))
            {
                writer.Append(Path.GetDirectoryName(producerFile),producer,GpuFrameProfileJson.Default.GpuProducerFrameProfile);
                Check("profile-producer-full-json-lf",Live(producerFile).AsSpan().SequenceEqual(Expected(producer,GpuFrameProfileJson.Default.GpuProducerFrameProfile)),"All producer fields, raw uint64 timestamps, Unicode, memory entries and the LF match the previous serializer bytes while the writer is alive.");
                long before=new FileInfo(producerFile).Length;bool rejected=false;
                try{writer.Append(Path.GetDirectoryName(producerFile),producer with{TotalMilliseconds=double.NaN},GpuFrameProfileJson.Default.GpuProducerFrameProfile);}
                catch(Exception error)when(error is ArgumentException or JsonException){rejected=true;}
                Check("profile-invalid-before-append",rejected&&new FileInfo(producerFile).Length==before,"Serialization failure propagates without changing the previously accepted file.");
                writer.Append(Path.GetDirectoryName(producerFile),producer with{Sequence=2},GpuFrameProfileJson.Default.GpuProducerFrameProfile);
                Check("profile-retry-after-serialization",Live(producerFile).AsSpan().SequenceEqual(Expected(producer,GpuFrameProfileJson.Default.GpuProducerFrameProfile).Concat(Expected(producer with{Sequence=2},GpuFrameProfileJson.Default.GpuProducerFrameProfile)).ToArray()),"The reusable JSON writer recovers after rejection and preserves both accepted records.");
            }
            Unlocked(producerFile);Check("profile-producer-handle-close",File.ReadLines(producerFile).Count()==2,"Last owner disposal closes the handle; ordinary File.ReadLines and exclusive access work again.");
            using(var writer=new GpuProfileOutputWriter("consumer.ndjson"))
            {
                writer.Append(Path.GetDirectoryName(consumerFile),consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                Check("profile-consumer-full-json-lf",Live(consumerFile).AsSpan().SequenceEqual(Expected(consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile)),"Consumer receipt bytes also match while live.");
            }
            Unlocked(consumerFile);

            string sharedDirectory=Path.Combine(output,"shared"),sharedFile=Path.Combine(sharedDirectory,"same.ndjson");
            using(var first=new GpuProfileOutputWriter("same.ndjson"))
            using(var second=new GpuProfileOutputWriter("same.ndjson"))
            {
                first.Append(sharedDirectory,consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                second.Append(sharedDirectory,consumer with{Sequence=2},GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                first.Dispose();first.Dispose();
                second.Append(sharedDirectory,consumer with{Sequence=3},GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                Check("profile-shared-owner-order",Encoding.UTF8.GetString(Live(sharedFile)).Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>JsonSerializer.Deserialize(line,GpuFrameProfileJson.Default.GpuConsumerFrameProfile)!.Sequence).SequenceEqual(new long[]{1,2,3}),"Two renderer owners share one append position; disposing one retains the other, and each complete receipt stays ordered.");
            }
            Unlocked(sharedFile);
            using(var append=new GpuProfileOutputWriter("same.ndjson"))append.Append(sharedDirectory,consumer with{Sequence=4},GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
            Check("profile-reopen-retains-old-rows",File.ReadLines(sharedFile).Count()==4,"A new owner appends to previously closed receipts without truncation.");

            string failedDirectory=Path.Combine(output,"io"),failedFile=Path.Combine(failedDirectory,"blocked.ndjson");Directory.CreateDirectory(failedDirectory);
            using(var retry=new GpuProfileOutputWriter("blocked.ndjson"))
            {
                bool rejected=false;
                using(var block=new FileStream(failedFile,FileMode.Create,FileAccess.Write,FileShare.None))
                {try{retry.Append(failedDirectory,consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);}catch(IOException){rejected=true;}}
                Check("profile-io-error-propagated",rejected,"A blocked append handle reports the I/O error rather than dropping a receipt.");
                retry.Append(failedDirectory,consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                Check("profile-io-retry-no-leaked-lease",Live(failedFile).AsSpan().SequenceEqual(Expected(consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile)),"Failed stream acquisition publishes no registry owner and a later retry succeeds.");
            }
            Unlocked(failedFile);

            string switchedA=Path.Combine(output,"switch-a"),switchedB=Path.Combine(output,"switch-b");
            using(var switcher=new GpuProfileOutputWriter("rows.ndjson"))
            {
                switcher.Append(switchedA,consumer,GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                switcher.Append(switchedB,consumer with{Sequence=2},GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                Unlocked(Path.Combine(switchedA,"rows.ndjson"));
                switcher.Append(null,consumer with{Sequence=3},GpuFrameProfileJson.Default.GpuConsumerFrameProfile);
                Unlocked(Path.Combine(switchedB,"rows.ndjson"));
                Check("profile-directory-switch-and-disable",File.ReadLines(Path.Combine(switchedA,"rows.ndjson")).Count()==1&&File.ReadLines(Path.Combine(switchedB,"rows.ndjson")).Count()==1,"An environment directory change releases the previous handle; a disabled output emits no receipt and releases the current handle.");
            }

            // Same complete receipts and filesystem, component-only measurements after preparation.
            const int warm=8,frames=256;
            var records=Enumerable.Range(0,warm+frames).Select(i=>producer with{Sequence=i+1}).ToArray();
            string legacyDirectory=Path.Combine(output,"legacy"),retainedDirectory=Path.Combine(output,"retained");Directory.CreateDirectory(legacyDirectory);
            string legacyFile=Path.Combine(legacyDirectory,"producer.ndjson"),retainedFile=Path.Combine(retainedDirectory,"producer.ndjson");
            void Legacy(GpuProducerFrameProfile record)=>File.AppendAllText(legacyFile,JsonSerializer.Serialize(record,GpuFrameProfileJson.Default.GpuProducerFrameProfile)+"\n",new UTF8Encoding(false));
            foreach(var record in records.Take(warm))Legacy(record);
            long allocated=GC.GetAllocatedBytesForCurrentThread();long started=Stopwatch.GetTimestamp();
            for(int i=warm;i<records.Length;i++)Legacy(records[i]);
            double legacyMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;long legacyAllocation=GC.GetAllocatedBytesForCurrentThread()-allocated;
            long retainedAllocation;double retainedMs;
            using(var retained=new GpuProfileOutputWriter("producer.ndjson"))
            {
                foreach(var record in records.Take(warm))retained.Append(retainedDirectory,record,GpuFrameProfileJson.Default.GpuProducerFrameProfile);
                allocated=GC.GetAllocatedBytesForCurrentThread();started=Stopwatch.GetTimestamp();
                for(int i=warm;i<records.Length;i++)retained.Append(retainedDirectory,records[i],GpuFrameProfileJson.Default.GpuProducerFrameProfile);
                retainedMs=Stopwatch.GetElapsedTime(started).TotalMilliseconds;retainedAllocation=GC.GetAllocatedBytesForCurrentThread()-allocated;
                Check("profile-benchmark-immediate-complete-rows",Live(retainedFile).AsSpan().SequenceEqual(File.ReadAllBytes(legacyFile)),"All warm and measured full receipts are available before disposal and have exactly the same bytes as legacy output.");
            }
            Unlocked(retainedFile);Check("profile-benchmark-after-close",File.ReadAllBytes(retainedFile).AsSpan().SequenceEqual(File.ReadAllBytes(legacyFile)),"Disposal neither loses nor duplicates receipts.");
            report.Measurement=new(frames,new FileInfo(retainedFile).Length,legacyAllocation,retainedAllocation,legacyMs,retainedMs);
            Check("profile-warm-allocation-reduced",retainedAllocation<legacyAllocation,"Measurements include serialization and append after warm storage setup; wall-time values are observations without an FPS claim.");
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,GpuProfileOutputProbeJson.Default.GpuProfileOutputReport)+"\n",new UTF8Encoding(false));
        Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }

    private static GpuProducerFrameProfile ProfileOutputReceipt()
    {
        var phases=Enumerable.Range(0,12).Select(i=>new GpuProfilePhase("phase-照明-"+i,i*.1)).ToArray();
        var passes=Enumerable.Range(0,34).Select(i=>new ForwardPassTiming("pass-"+i,i*.03,i*.02,null)).ToArray();
        var timestamps=Enumerable.Range(0,34).Select(i=>new ForwardGpuTimestamp("pass-"+i,ulong.MaxValue-1,(uint)i*2,(uint)i*2+1,ulong.MaxValue-20000+(ulong)i*100,ulong.MaxValue-19999+(ulong)i*100,1,64,0)).ToArray();
        var memory=Enumerable.Range(0,39).Select(i=>new GpuProfileMemory("user-resource-照明-"+i,33177600,33177600,1,0,"DeviceLocalBit","DeviceLocalBit",12884901888)).ToArray();
        return new(Environment.ProcessId,new("91000000-0000-4000-8000-000000000001"),1,"pipeline",1920,1080,14.5,phases,phases.Take(4).ToArray(),passes,timestamps,memory)
        {AllocationMode="optimized",AllocationBytes=944303688,GpuStageMilliseconds=11,GpuFrameSpanMilliseconds=13,
            DeferredStages=[new("geometry","geometry-pass",21,.4,null,timestamps[0]){SourceDrawRevision=17}],DiagnosticStagingMode="private-retained-pool",
            TransientBufferReuse=new("equal-size-nonoverlapping-single-queue",2,1,33177600,new string('a',64),
                [new("user-buffer-first",0,2,3,33177600,17),new("user-buffer-second",0,4,5,33177600,17)])};
    }
}

internal sealed record GpuProfileOutputMeasurement(int Frames,long FileBytes,long LegacyAllocatedBytes,long RetainedAllocatedBytes,double LegacyMilliseconds,double RetainedMilliseconds);
internal sealed class GpuProfileOutputReport
{
    public int SchemaVersion{get;set;}=1;
    public string Runtime{get;set;}="";
    public int ProcessId{get;set;}
    public string Status{get;set;}="running";
    public string? Failure{get;set;}
    public PipelineCheck[] Checks{get;set;}=[];
    public GpuProfileOutputMeasurement? Measurement{get;set;}
    public string Scope{get;set;}="CPU profile JSON+LF component only; full receipts and synchronous OS-visible flush retained. Live readers use FileShare.ReadWrite while handles are open. No GPU/Present throughput claim.";
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(GpuProfileOutputReport))]
internal partial class GpuProfileOutputProbeJson:JsonSerializerContext;
