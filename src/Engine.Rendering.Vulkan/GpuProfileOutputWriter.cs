using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

[assembly: InternalsVisibleTo("Engine.Rendering.PipelineProbe")]

namespace Engine.Rendering.Vulkan;

// An opt-in profile owner keeps serialization storage and an append handle, but not records.
// Each complete JSON+LF is written and flushed before Append returns. Live readers must
// allow an existing writer (FileShare.ReadWrite); ordinary ReadLines works after disposal.
internal sealed class GpuProfileOutputWriter(string name) : IDisposable
{
    private static readonly object RegistryGate = new();
    private static readonly Dictionary<string, Sink> Sinks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private ArrayBufferWriter<byte>? _buffer;
    private Utf8JsonWriter? _json;
    private JsonSerializerOptions? _options;
    private Sink? _sink;
    private string? _directory;
    private bool _disposed;

    internal void Append<T>(string? directory, T record, JsonTypeInfo<T> type)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (directory is null) { ReleaseSink(); return; }
        _buffer ??= new(4096);
        _buffer.ResetWrittenCount();
        if (!ReferenceEquals(_options, type.Options))
        {
            _json?.Dispose();
            _json = new(_buffer, new() { Indented = type.Options.WriteIndented, Encoder = type.Options.Encoder });
            _options = type.Options;
        }
        else _json!.Reset(_buffer);
        // Finish serialization before touching the file: rejection cannot append a partial JSON.
        JsonSerializer.Serialize(_json!, record, type);
        _json!.Flush();
        _buffer.GetSpan(1)[0] = (byte)'\n';
        _buffer.Advance(1);
        if (_sink is null || !string.Equals(_directory, directory, StringComparison.Ordinal))
        {
            ReleaseSink();
            string path = Path.GetFullPath(Path.Combine(directory, name));
            lock (RegistryGate)
            {
                if (!Sinks.TryGetValue(path, out var sink))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    sink = new(path);
                    Sinks.Add(path, sink);
                }
                sink.Owners++;
                _sink = sink;
                _directory = directory;
            }
        }
        _sink!.Append(_buffer.WrittenSpan);
    }

    private void ReleaseSink()
    {
        if (_sink is not {} sink) return;
        _sink = null;
        _directory = null;
        lock (RegistryGate)
        {
            if (--sink.Owners != 0) return;
            Sinks.Remove(sink.Path);
            sink.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { ReleaseSink(); }
        finally { _json?.Dispose(); _json = null; _buffer = null; _options = null; }
    }

    private sealed class Sink : IDisposable
    {
        private readonly object _gate = new();
        private readonly FileStream _stream;
        internal string Path { get; }
        internal int Owners;
        internal Sink(string path)
        {
            Path = path;
            // No deferred managed buffer. Flush preserves immediate OS-visible receipts;
            // it deliberately does not request fsync, matching the previous AppendAllText.
            _stream = new(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 1);
        }
        internal void Append(ReadOnlySpan<byte> bytes)
        {
            lock (_gate) { _stream.Write(bytes); _stream.Flush(); }
        }
        public void Dispose() { lock (_gate) _stream.Dispose(); }
    }
}
