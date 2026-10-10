using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Rendering.Vulkan;

namespace Engine.DebugConsole;

internal sealed record DevelopmentGpuReplacementTiming(Guid PreviousConnection,Guid Connection,
    double PrepareMilliseconds,double ImportMilliseconds,double CommitMilliseconds,double RetireMilliseconds,double TotalMilliseconds,
    long ConsumerCreatedBefore,long ConsumerCreatedAfter,long ConsumerPeakAllocationBytes,double RejectionProbeMilliseconds);

internal sealed partial class DevelopmentGameViewHost
{
    private readonly List<DevelopmentGpuReplacementTiming> gpuReplacementTimings=[];
    private Guid? pendingGpuReplacement, retiringGpuReplacement;
    internal bool ProbeGpuReplacementRejection { get; set; }
    internal int GpuReplacementRejectedChecks { get; private set; }
    internal IReadOnlyList<DevelopmentGpuReplacementTiming> GpuReplacementTimings=>gpuReplacementTimings;
    internal long GpuConnectionReplacements=>gpuPresenter?.ConnectionReplacements??0;
    private bool TryReuseGpuConnection(DevelopmentClient client)
    {
        if(!config.ReuseGpuConnection||gpuPresenter is not{} presenter||gpuClient!=client||gpuConnection is not{} previous
            ||client.Accepted.Capabilities.GpuConnectionReplacement!=true)return false;
        DrainGpuPresents(); long start=Stopwatch.GetTimestamp(); var resources=presenter.Resources();
        Engine.Gameplay.Development.DevGpuReply prepared;
        try{prepared=client.GpuCommand("gpuReplacePrepare",connect:new(Environment.ProcessId)).GetAwaiter().GetResult();}
        catch(GameException error)when(error.Code=="DEV_GPU_REPLACEMENT_NOT_READY"){return false;}
        double prepareMs=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var connection=JsonSerializer.Deserialize(prepared.ConnectionJson!,DevelopmentGpuViewJson.Default.SharedGpuConnection)
            ??throw new GameException("DEV_GPU_CONNECTION_JSON");
        pendingGpuReplacement=connection.Id;
        bool producerCommitted=false;
        double importMs=0,commitMs=0,retireMs=0,rejectionMs=0;
        try
        {
            if(connection.ProducerProcessId!=client.ProcessId||connection.ConsumerProcessId!=Environment.ProcessId
                ||connection.DeviceUuid!=previous.DeviceUuid||connection.DriverUuid!=previous.DriverUuid
                ||connection.Width!=previous.Width||connection.Height!=previous.Height)throw new GameException("DEV_GPU_CONNECTION_PID");
            client.GpuCommand("gpuImported",token:connection.Id.ToString("D")).GetAwaiter().GetResult();
            long began=Stopwatch.GetTimestamp();presenter.PrepareConnection(connection);
            importMs=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if(ProbeGpuReplacementRejection)
            {
                ProbeGpuReplacementRejection=false;
                var before=presenter.Resources();var view=client.CurrentView;bool rejected=false;
                began=Stopwatch.GetTimestamp();
                try{client.GpuCommand("gpuReplaceCommit",token:connection.Id.ToString("D"),retiredConnection:Guid.NewGuid().ToString("D")).GetAwaiter().GetResult();}
                catch(GameException error)when(error.Code=="DEV_GPU_REPLACEMENT_ID"){rejected=true;}
                rejectionMs=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                if(!rejected||client.CurrentView!=view||presenter.Resources()!=before||gpuConnection?.Id!=previous.Id)
                    throw new GameException("DEV_GPU_REPLACEMENT_REJECTION_STATE");
                GpuReplacementRejectedChecks++;
            }
            began=Stopwatch.GetTimestamp();
            client.GpuCommand("gpuReplaceCommit",token:connection.Id.ToString("D"),retiredConnection:previous.Id.ToString("D")).GetAwaiter().GetResult();
            producerCommitted=true;pendingGpuReplacement=null;retiringGpuReplacement=previous.Id;
            presenter.CommitPreparedConnection();
            gpuConnection=connection;gpuRenderEpoch=client.CurrentView.RenderEpoch;lastPresentedGpu=0;
            commitMs=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            began=Stopwatch.GetTimestamp();
            client.GpuCommand("gpuReplaceRetire",retiredConnection:previous.Id.ToString("D")).GetAwaiter().GetResult();
            retiringGpuReplacement=null;
            retireMs=Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }
        catch
        {
            if(!producerCommitted)
            {
                presenter.CancelPreparedConnection();

                if(!client.Exited)client.GpuCommand("gpuReplaceCancel",token:connection.Id.ToString("D")).GetAwaiter().GetResult();
                pendingGpuReplacement=null;
            }
            // After producer adoption a transport/device failure is uncertain, never reported as rollback.
            throw;
        }
        if(gpuReplacementTimings.Count==16)gpuReplacementTimings.RemoveAt(0);
        gpuReplacementTimings.Add(new(previous.Id,connection.Id,prepareMs,importMs,commitMs,retireMs,
            Stopwatch.GetElapsedTime(start).TotalMilliseconds,resources.Created,presenter.Resources().Created,presenter.Resources().PeakAllocationBytes,rejectionMs));
        Directory.CreateDirectory(config.Output);
        File.WriteAllText(Path.Combine(config.Output,"gpu-connection-replacements.json"),JsonSerializer.Serialize(gpuReplacementTimings.ToArray(),
            DevelopmentGpuReplacementJson.Default.DevelopmentGpuReplacementTimingArray),Engine.Gameplay.Development.DevelopmentFormat.Utf8);
        return true;
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentGpuReplacementTiming[]))]
internal partial class DevelopmentGpuReplacementJson:JsonSerializerContext;
