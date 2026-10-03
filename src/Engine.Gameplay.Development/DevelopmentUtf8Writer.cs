using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

[assembly: InternalsVisibleTo("Samples.GravityGate")]
[assembly: InternalsVisibleTo("Engine.DebugConsole")]

namespace Engine.Gameplay.Development;

/// <summary>Single-owner staging: validate the complete bounded payload before publishing any bytes.</summary>
internal sealed class DevelopmentUtf8Writer
{
    internal const int MaximumRetainedBytes = DevelopmentPreviewWire.MaximumMetadataBytes;
    private const int MaximumObservationBytes = DevelopmentFormat.MaximumBytes * 6 + DevelopmentPreviewWire.MaximumMetadataBytes;
    private readonly BoundedBuffer buffer = new();
    private readonly Utf8JsonWriter writer;
    private readonly int observationStagingBytes;
    private bool staged;
    internal int RetainedCapacity => buffer.Capacity;

    internal DevelopmentUtf8Writer(int observationStagingBytes = MaximumObservationBytes)
    {
        if (observationStagingBytes is < 1 or > MaximumObservationBytes) throw new ArgumentOutOfRangeException(nameof(observationStagingBytes));
        this.observationStagingBytes = observationStagingBytes; writer = new(buffer);
    }

    internal void WriteJson<T>(Stream stream, T value, JsonTypeInfo<T> type, int maximumBytes, string boundsCode)
    {
        RequireIdle();
        try
        {
            Serialize(value, type, maximumBytes, boundsCode);
            stream.Write(buffer.WrittenSpan); stream.WriteByte(10); stream.Flush();
        }
        finally { Reset(); }
    }

    internal void WriteJsonFile<T>(string path, T value, JsonTypeInfo<T> type)
    {
        RequireIdle();
        try
        {
            try { Serialize(value, type, observationStagingBytes, "DEV_OBSERVATION_BOUNDS"); }
            catch (GameException error) when (error.Code == "DEV_OBSERVATION_BOUNDS")
            {
                // A bounded input can grow when typed defaults and escaping are written back.
                // Evidence has no wire limit: stream exceptional large rows instead of rejecting
                // an otherwise valid request rejection. Normal rows retain the reusable staging path.
                Reset();
                using var fallbackStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
                JsonSerializer.Serialize(fallbackStream, value, type); fallbackStream.WriteByte(10);
                return;
            }
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            stream.Write(buffer.WrittenSpan); stream.WriteByte(10);
        }
        finally { Reset(); }
    }

    internal void AppendJson<T>(DevelopmentLogJournal journal, T value, JsonTypeInfo<T> type)
    {
        RequireIdle();
        try
        {
            try { Serialize(value, type, observationStagingBytes, "DEV_OBSERVATION_BOUNDS"); }
            catch (GameException error) when (error.Code == "DEV_OBSERVATION_BOUNDS")
            { Reset(); journal.AppendExpanded(value, type); return; }
            journal.Append(buffer.WrittenSpan);
        }
        finally { Reset(); }
    }

    internal void WriteBinaryPreview(Stream stream, DevPreviewReply reply)
    {
        RequireIdle();
        byte[] color = reply.Frame?.ColorRgbaBytes ?? (reply.Frame is { } frame
            ? DevelopmentSession.Decode(frame.ColorRgbaBase64, DevelopmentPreviewWire.MaximumColorBytes) : []);
        if (color.Length > DevelopmentPreviewWire.MaximumColorBytes) throw new GameException("DEV_BINARY_BOUNDS");
        var metadata = reply with { Frame = reply.Frame is { } value
            ? value with { ColorRgbaBase64 = "", ColorRgbaBytes = null } : null };
        try
        {
            Serialize(metadata, DevelopmentJson.Default.DevPreviewReply, DevelopmentPreviewWire.MaximumMetadataBytes, "DEV_BINARY_BOUNDS");
            Span<byte> header = stackalloc byte[DevelopmentPreviewWire.HeaderBytes];
            DevelopmentPreviewWire.Magic.CopyTo(header);
            BinaryPrimitives.WriteInt32LittleEndian(header[8..], buffer.WrittenCount);
            BinaryPrimitives.WriteInt32LittleEndian(header[12..], color.Length);
            stream.Write(header); stream.Write(buffer.WrittenSpan); stream.Write(color); stream.Flush();
        }
        finally { Reset(); }
    }

    /// <summary>Borrowed JSON + LF. Keep staged until every asynchronous consumer completes.</summary>
    internal ReadOnlyMemory<byte> StageJsonLine<T>(T value, JsonTypeInfo<T> type, int maximumBytes, string boundsCode)
    {
        RequireIdle(); staged = true;
        try
        {
            Serialize(value, type, maximumBytes, boundsCode); buffer.AppendLineFeed();
            return buffer.WrittenMemory;
        }
        catch { ReleaseStagedJson(); throw; }
    }

    internal void ReleaseStagedJson()
    {
        if (!staged) throw new InvalidOperationException("No staged JSON payload.");
        try { Reset(); } finally { staged = false; }
    }

    private void RequireIdle()
    {
        if (staged) throw new GameException("DEV_WRITER_BUSY");
    }

    private void Serialize<T>(T value, JsonTypeInfo<T> type, int maximumBytes, string boundsCode)
    {
        buffer.Begin(maximumBytes, boundsCode);
        JsonSerializer.Serialize(writer, value, type);
        writer.Flush();
        if (buffer.WrittenCount < 1) throw new GameException(boundsCode);
    }

    private void Reset()
    {
        // Reset first: the writer must release its old span before the oversized backing array is dropped.
        writer.Reset(buffer); buffer.End();
    }

    private sealed class BoundedBuffer : IBufferWriter<byte>
    {
        private byte[] bytes = [];
        private int maximumBytes, reservationLimit;
        private string boundsCode = "DEV_IPC_BOUNDS";
        internal int WrittenCount { get; private set; }
        internal int Capacity => bytes.Length;
        internal ReadOnlySpan<byte> WrittenSpan => bytes.AsSpan(0, WrittenCount);
        internal ReadOnlyMemory<byte> WrittenMemory => bytes.AsMemory(0, WrittenCount);

        internal void AppendLineFeed()
        {
            // LF is framing and is excluded from the JSON payload limit.
            Ensure(1); bytes[WrittenCount++] = 10;
        }

        internal void Begin(int maximum, string code)
        {
            if (maximum is < 1 or > MaximumObservationBytes) throw new ArgumentOutOfRangeException(nameof(maximum));
            WrittenCount = 0; maximumBytes = maximum; boundsCode = code;
            // Utf8JsonWriter reserves worst-case escape space before it knows the actual byte length.
            // Limit emitted bytes exactly, and separately bound this temporary reservation slack.
            reservationLimit = checked(maximum * 6 + 4096);
        }

        internal void End()
        {
            WrittenCount = 0;
            if (bytes.Length > MaximumRetainedBytes) bytes = [];
        }

        public void Advance(int count)
        {
            if (count < 0 || count > bytes.Length - WrittenCount) throw new ArgumentOutOfRangeException(nameof(count));
            if (count > maximumBytes - WrittenCount) throw new GameException(boundsCode);
            WrittenCount += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return bytes.AsMemory(WrittenCount); }
        public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return bytes.AsSpan(WrittenCount); }

        private void Ensure(int sizeHint)
        {
            if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
            sizeHint = Math.Max(sizeHint, 1);
            if (sizeHint > reservationLimit - WrittenCount) throw new GameException(boundsCode);
            int required = checked(WrittenCount + sizeHint);
            if (required <= bytes.Length) return;
            int capacity = Math.Min(reservationLimit, Math.Max(required, Math.Max(4096, bytes.Length * 2)));
            var next = new byte[capacity]; bytes.AsSpan(0, WrittenCount).CopyTo(next); bytes = next;
        }
    }
}
