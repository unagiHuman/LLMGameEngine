using System.Buffers;
using System.Text.Json;

namespace Engine.Diagnostics;

/// <summary>Fixed process identity; the writer privately copies the supplied Build file array.</summary>
public sealed record DiagnosticReplyIdentity(string RunId,string BuildHash,string Mode,string RuntimeHostPath,string RuntimeHostSha256,int ProcessId,BuildFile[] BuildFiles)
{
    public string RuntimeVersion {get;init;}=Environment.Version.ToString();
    public string Architecture {get;init;}=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString();
    public string RuntimeIdentifier {get;init;}=System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
}
public readonly record struct DiagnosticReplyValue(int Sequence,string Status,string? ErrorCode,string CanonicalState,string StateSha256,
    DiagnosticFrame? Frame,CourseCheckpoint? Checkpoint,string? FrameUnavailableReason);

/// <summary>Single-owner reusable staging for the existing RunnerReply JSON contract.
/// The full UTF-8 payload passes the original bound before any output bytes are published.</summary>
public sealed class DiagnosticReplyWriter:IDisposable
{
    // Utf8JsonWriter may reserve six times the source text length before applying escaping.
    // The actual IPC JSON remains <=ReplyBytes; this separately bounded capacity is reused for GPU replies too.
    public const int MaximumRetainedBytes=DiagnosticIpc.ReplyBytes*6+4096;
    private readonly DiagnosticReplyIdentity identity;
    private readonly ReplyBuffer buffer=new();
    private readonly Utf8JsonWriter writer;
    private bool disposed;
    public int RetainedCapacity=>buffer.Capacity;
    public DiagnosticReplyWriter(DiagnosticReplyIdentity identity)
    {ArgumentNullException.ThrowIfNull(identity);this.identity=identity with{BuildFiles=identity.BuildFiles.ToArray()};writer=new(buffer);}
    public void Write(Stream output,in DiagnosticReplyValue value,TelemetryRecorder telemetry)
    {
        ObjectDisposedException.ThrowIf(disposed,this);ArgumentNullException.ThrowIfNull(output);ArgumentNullException.ThrowIfNull(telemetry);
        try
        {
            writer.WriteStartObject();writer.WriteNumber("protocolVersion",1);writer.WriteNumber("sequence",value.Sequence);writer.WriteString("runId",identity.RunId);
            writer.WriteString("status",value.Status);writer.WriteString("errorCode",value.ErrorCode);writer.WriteString("buildHash",identity.BuildHash);writer.WriteString("mode",identity.Mode);
            writer.WriteString("runtimeHostPath",identity.RuntimeHostPath);writer.WriteString("runtimeHostSha256",identity.RuntimeHostSha256);writer.WriteNumber("processId",identity.ProcessId);
            writer.WritePropertyName("buildFiles");JsonSerializer.Serialize(writer,identity.BuildFiles,DiagnosticJsonContext.Default.BuildFileArray);
            writer.WriteString("canonicalState",value.CanonicalState);writer.WriteString("stateSha256",value.StateSha256);
            if(value.Frame is { } frame){writer.WritePropertyName("frame");JsonSerializer.Serialize(writer,frame,DiagnosticJsonContext.Default.DiagnosticFrame);}else writer.WriteNull("frame");
            if(value.Checkpoint is { } checkpoint){writer.WritePropertyName("checkpoint");JsonSerializer.Serialize(writer,checkpoint,DiagnosticJsonContext.Default.CourseCheckpoint);}else writer.WriteNull("checkpoint");
            writer.WritePropertyName("telemetry");telemetry.WriteTo(writer);writer.WriteString("frameUnavailableReason",value.FrameUnavailableReason);
            writer.WriteString("runtimeVersion",identity.RuntimeVersion);writer.WriteString("architecture",identity.Architecture);writer.WriteString("runtimeIdentifier",identity.RuntimeIdentifier);
            writer.WriteEndObject();writer.Flush();
            output.Write(buffer.WrittenSpan);output.WriteByte(10);output.Flush();
        }
        finally
        {
            // Reset before clearing: release the previous span even after serialization/bounds/I/O failure.
            writer.Reset(buffer);buffer.Clear();
        }
    }
    public void Dispose(){if(!disposed){disposed=true;writer.Dispose();buffer.Clear(release:true);}}
    private sealed class ReplyBuffer:IBufferWriter<byte>
    {
        private byte[] bytes=[];
        private int written;
        internal int Capacity=>bytes.Length;
        internal ReadOnlySpan<byte> WrittenSpan=>bytes.AsSpan(0,written);
        internal void Clear(bool release=false){written=0;if(release)bytes=[];}
        public void Advance(int count)
        {
            if(count<0||count>bytes.Length-written)throw new ArgumentOutOfRangeException(nameof(count));
            if(count>DiagnosticIpc.ReplyBytes-written)throw new DiagnosticException("IPC_SIZE");written+=count;
        }
        public Memory<byte> GetMemory(int sizeHint=0){Ensure(sizeHint);return bytes.AsMemory(written);}
        public Span<byte> GetSpan(int sizeHint=0){Ensure(sizeHint);return bytes.AsSpan(written);}
        private void Ensure(int sizeHint)
        {
            if(sizeHint<0)throw new ArgumentOutOfRangeException(nameof(sizeHint));sizeHint=Math.Max(sizeHint,1);
            if(sizeHint>MaximumRetainedBytes-written)throw new DiagnosticException("IPC_SIZE");
            int required=checked(written+sizeHint);if(required<=bytes.Length)return;
            int capacity=Math.Min(MaximumRetainedBytes,Math.Max(required,Math.Max(4096,bytes.Length*2)));
            var replacement=new byte[capacity];bytes.AsSpan(0,written).CopyTo(replacement);bytes=replacement;
        }
    }
}
