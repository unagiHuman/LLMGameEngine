using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Engine.Gameplay.Development;

internal readonly record struct DevelopmentLogSlice(long Offset, int Length);

/// <summary>Single execution owner. Copies borrowed bytes before return; never buffers IPC or Replay.</summary>
internal sealed class DevelopmentLogJournal : IDisposable
{
    internal const int MaximumBufferBytes = 65536;
    private readonly Stream stream;
    private readonly byte[] buffer = new byte[MaximumBufferBytes];
    private readonly Func<long> timestamp;
    private readonly bool ownsStream;
    private long lastFlush, length;
    private int count;
    private bool disposed;
    private bool faulted;
    internal long Records { get; private set; }
    internal long Flushes { get; private set; }
    internal int BufferedBytes => count;

    internal DevelopmentLogJournal(string path) : this(new FileStream(path, FileMode.CreateNew,
        FileAccess.Write, FileShare.Read, 1, FileOptions.SequentialScan), true) { }

    internal DevelopmentLogJournal(Stream stream, bool ownsStream = false, Func<long>? timestamp = null)
    {
        this.stream = stream; this.ownsStream = ownsStream;
        this.timestamp = timestamp ?? Stopwatch.GetTimestamp; lastFlush = this.timestamp();
    }

    internal DevelopmentLogSlice Append(ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (faulted) throw new GameException("DEV_LOG_WRITE_FAILED");
        if (bytes.IsEmpty) throw new GameException("DEV_LOG_EMPTY_RECORD");
        var slice = new DevelopmentLogSlice(length, bytes.Length);
        try
        {
            if (bytes.Length >= buffer.Length)
            {
                Flush(); stream.Write(bytes); stream.WriteByte(10); stream.Flush(); Flushes++;
                lastFlush = timestamp();
            }
            else
            {
                if (buffer.Length - count <= bytes.Length) Flush();
                bytes.CopyTo(buffer.AsSpan(count)); count += bytes.Length; buffer[count++] = 10;
                if (timestamp() - lastFlush >= Stopwatch.Frequency / 4) Flush();
            }
            length = checked(length + bytes.Length + 1); Records++; return slice;
        }
        catch { faulted = true; throw; }
    }

    // Rare typed-default expansion can exceed staging. Evidence remains streamable and has no wire cap.
    internal void AppendExpanded<T>(T value, JsonTypeInfo<T> type)
    {
        ObjectDisposedException.ThrowIf(disposed, this); Flush();
        try
        {
            using var counter = new CountingForwardStream(stream);
            JsonSerializer.Serialize(counter, value, type); counter.WriteByte(10); stream.Flush();
            length = checked(length + counter.Bytes); Records++; Flushes++; lastFlush = timestamp();
        }
        catch { faulted = true; throw; }
    }

    internal void Flush()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (faulted) throw new GameException("DEV_LOG_WRITE_FAILED");
        try { if (count > 0) { stream.Write(buffer.AsSpan(0, count)); stream.Flush(); count = 0; Flushes++; } }
        catch { faulted = true; throw; }
        lastFlush = timestamp();
    }

    internal static byte[] ReadRecord(string path, long offset, int length)
    {
        if (offset < 0 || length is < 1 or > DevelopmentFormat.MaximumBytes) throw new GameException("DEV_LOG_LOCATOR");
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (offset > input.Length - length - 1) throw new GameException("DEV_LOG_INCOMPLETE_RECORD");
        if (offset > 0) { input.Position = offset - 1; if (input.ReadByte() != 10) throw new GameException("DEV_LOG_LOCATOR"); }
        input.Position = offset; var bytes = new byte[length]; input.ReadExactly(bytes);
        if (input.ReadByte() != 10) throw new GameException("DEV_LOG_INCOMPLETE_RECORD");
        return bytes;
    }

    internal static IEnumerable<string> ReadLines(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if(input.Length>0)
        {
            input.Position=input.Length-1;
            if(input.ReadByte()!=10)throw new GameException("DEV_LOG_INCOMPLETE_RECORD");
            input.Position=0;
        }
        using var reader=new StreamReader(input,DevelopmentFormat.Utf8,detectEncodingFromByteOrderMarks:false);
        while(reader.ReadLine() is{} line)yield return line;
    }

    public void Dispose()
    {
        if (disposed) return;
        try { if (!faulted) Flush(); }
        finally { disposed = true; if (ownsStream) stream.Dispose(); }
    }

    private sealed class CountingForwardStream(Stream target) : Stream
    {
        internal long Bytes { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => target.Flush();
        public override void Write(byte[] bytes, int offset, int count) => Write(bytes.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes) { target.Write(bytes); Bytes += bytes.Length; }
        public override void WriteByte(byte value) { target.WriteByte(value); Bytes++; }
        public override int Read(byte[] bytes, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
