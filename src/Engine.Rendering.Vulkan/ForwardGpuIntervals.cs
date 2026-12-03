using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ForwardGpuIntervalFrameRecord))]
internal partial class ForwardGpuIntervalJson : JsonSerializerContext;

internal sealed record ForwardGpuIntervalFrameRecord(Guid ConnectionId, long Sequence, int FramesInFlight,
    float TimestampPeriodNanoseconds, uint TimestampValidBits, long QpcFrequency,
    ForwardGpuIntervalSubmissionRecord[] Submissions);

internal sealed record ForwardGpuIntervalSubmissionRecord(long SubmitQpc, long FenceQpc, int? QueryResult,
    string[] Markers, ulong[] Ticks)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForwardGpuWorkRecord[]? Work { get; init; }
}

public sealed unsafe partial class ForwardRenderer
{
    private const string GpuIntervalDirectoryVariable = "ENGINE_GPU_PROFILE_INTERVAL_DIRECTORY";
    private const int GpuIntervalQueryCount = 64;
    private readonly string? _gpuIntervalDirectory = Environment.GetEnvironmentVariable(GpuIntervalDirectoryVariable);
    private GpuProfileOutputWriter? _gpuIntervalOutput;
    private bool _gpuIntervalOutputFailed;
    private GpuIntervalCommand? _synchronousIntervalCommands, _recordingIntervalCommand;
    private GpuIntervalFrame? _synchronousIntervalFrame;
    private (GpuIntervalCommand Command, GpuIntervalFrame Frame)? _intervalAwaitingFence;

    private sealed class GpuIntervalFrame(Guid connectionId, long sequence)
    {
        internal readonly Guid ConnectionId = connectionId;
        internal readonly long Sequence = sequence;
        internal readonly List<ForwardGpuIntervalSubmissionRecord> Submissions = [];
    }

    private sealed class GpuIntervalCommand(int capacity)
    {
        internal QueryPool Pool;
        internal readonly string[] Markers = new string[capacity];
        internal QueryPool WorkPool;
        internal List<(string Pass, int Draws)>? WorkPasses;
        internal int WorkDraws;
        internal int Count;
        internal bool Overflow, HasPassStart;
        internal long SubmitQpc;
    }

    private GpuIntervalFrame? BeginSynchronousGpuInterval(long sequence)
    {
        if (string.IsNullOrWhiteSpace(_gpuIntervalDirectory) || _gpuIntervalOutputFailed || _timestampBits == 0 ||
            _sharedConnection is not { } connection || connection.ConsumerProcessId != Environment.ProcessId || IsDeferred)
            return null;
        return _synchronousIntervalFrame = new(connection.Id, sequence);
    }

    private void BeginGpuInterval(CommandBuffer command, GpuFrameSlot? earlySlot = null)
    {
        if (string.IsNullOrWhiteSpace(_gpuIntervalDirectory) || _gpuIntervalOutputFailed || _timestampBits == 0)
            return;
        if (earlySlot is not null && _sharedConnection?.ConsumerProcessId != Environment.ProcessId) return;
        var slot = earlySlot ?? _recordingGpuFrame;
        if (earlySlot is null && slot?.Local != true && _synchronousIntervalFrame is null) return;
        int capacity = _gpuWorkMode is "time" or "statistics" ? GpuWorkQueryCount * 2 : GpuIntervalQueryCount;
        var timing = slot is null
            ? _synchronousIntervalCommands ??= new(capacity)
            : slot.IntervalCommands ??= new(capacity);
        if (timing.Pool.Handle == 0)
        {
            var create = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo,
                QueryType = QueryType.Timestamp, QueryCount = (uint)capacity };
            Check(_vk.CreateQueryPool(_device, in create, null, out timing.Pool), "ForwardGpuIntervalQueryPool");
            Created();
        }
        timing.Count = 0;
        timing.Overflow = timing.HasPassStart = false;
        _vk.CmdResetQueryPool(command, timing.Pool, 0, (uint)capacity);
        ResetGpuWork(command, timing);
        // Same start stage as the o4 local-slot query.
        WriteGpuInterval(timing, command, "submit-start", PipelineStageFlags.AllCommandsBit);
        if (earlySlot is null) _recordingIntervalCommand = timing;
    }

    private void MarkGpuInterval(string marker, PipelineStageFlags stage = PipelineStageFlags.BottomOfPipeBit)
    {
        if (_recordingIntervalCommand is { } timing) WriteGpuInterval(timing, _command, marker, stage);
    }

    private void WriteGpuInterval(GpuIntervalCommand timing, CommandBuffer command, string marker, PipelineStageFlags stage)
    {
        if (timing.Count == timing.Markers.Length) { timing.Overflow = true; return; }
        timing.Markers[timing.Count] = marker;
        _vk.CmdWriteTimestamp(command, stage, timing.Pool, (uint)timing.Count++);
    }

    private void BeginGpuIntervalPasses()
    {
        if (_recordingIntervalCommand is not { HasPassStart: false } timing) return;
        timing.HasPassStart = true;
        MarkGpuInterval("pass-start", PipelineStageFlags.TopOfPipeBit);
        MarkGpuInterval("pass-partition-start");
    }

    private GpuIntervalCommand? EndGpuIntervalSubmission()
    {
        if (_recordingIntervalCommand is not { } timing) return null;
        MarkGpuInterval("submit-end");
        _recordingIntervalCommand = null;
        timing.SubmitQpc = Stopwatch.GetTimestamp();
        return timing;
    }

    private void AcceptGpuIntervalSubmission(GpuIntervalCommand? command)
    {
        if (command is not null && _synchronousIntervalFrame is { } frame)
            _intervalAwaitingFence = (command, frame);
    }

    private void CollectSynchronousGpuInterval()
    {
        if (_intervalAwaitingFence is not { } pending) return;
        _intervalAwaitingFence = null;
        pending.Frame.Submissions.Add(ReadGpuInterval(pending.Command));
    }

    private void CollectLocalGpuInterval(GpuFrameSlot slot)
    {
        if (_gpuIntervalOutputFailed || slot.IntervalCommands is not { } command) return;
        var frame = slot.Publication.Frame;
        var record = new ForwardGpuIntervalFrameRecord(frame.ConnectionId, frame.Sequence, 2,
            _timestampPeriod, _timestampBits, Stopwatch.Frequency, [ReadGpuInterval(command)]);
        WriteGpuIntervalRecord(record);
    }

    private ForwardGpuIntervalSubmissionRecord ReadGpuInterval(GpuIntervalCommand command)
    {
        long fenceQpc = Stopwatch.GetTimestamp();
        if (command.Overflow) return new(command.SubmitQpc, fenceQpc, null, [], []);
        var ticks = new ulong[command.Count];
        Result result;
        fixed (ulong* data = ticks)
            result = _vk.GetQueryPoolResults(_device, command.Pool, 0, (uint)ticks.Length,
                (nuint)ticks.Length * sizeof(ulong), data, sizeof(ulong), QueryResultFlags.Result64Bit);
        if (result == Result.ErrorDeviceLost) Check(result, "ForwardGpuIntervalQuery");
        return new(command.SubmitQpc, fenceQpc, (int)result, command.Markers[..command.Count],
            result == Result.Success ? ticks : []) { Work = ReadGpuWork(command) };
    }

    private void FinishSynchronousGpuInterval(GpuIntervalFrame? frame)
    {
        if (frame is null || frame.Submissions.Count == 0) return;
        WriteGpuIntervalRecord(new(frame.ConnectionId, frame.Sequence, 1,
            _timestampPeriod, _timestampBits, Stopwatch.Frequency, [.. frame.Submissions]));
    }

    private void WriteGpuIntervalRecord(ForwardGpuIntervalFrameRecord record)
    {
        if (_gpuIntervalOutputFailed) return;
        try
        {
            _gpuIntervalOutput ??= new("forward-interval-" + Environment.ProcessId + ".ndjson");
            _gpuIntervalOutput.Append(_gpuIntervalDirectory!, record, ForwardGpuIntervalJson.Default.ForwardGpuIntervalFrameRecord);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            _gpuIntervalOutputFailed = true;
            Console.Error.WriteLine("GPU_INTERVAL_OUTPUT: " + error.Message);
        }
    }

    private void DestroyGpuInterval(GpuIntervalCommand? command)
    {
        if (command is null || command.Pool.Handle == 0) return;
        if (command.WorkPool.Handle != 0)
        {
            _vk.DestroyQueryPool(_device, command.WorkPool, null);
            Destroyed();
        }
        _vk.DestroyQueryPool(_device, command.Pool, null);
        Destroyed();
    }
}
