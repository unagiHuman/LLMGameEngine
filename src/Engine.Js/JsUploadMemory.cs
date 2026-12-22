#nullable enable
using System.Buffers;
using System.Runtime.InteropServices;

namespace Engine.Js;

/// <summary>One large upload, outside the GC heap: iOS gives that heap about 1 GiB of addresses, and the first frame of a
/// game may upload hundreds of MiB. <see cref="IDisposable.Dispose"/> frees it at once; otherwise the GC does, after the
/// last frame that refers to it.</summary>
internal sealed unsafe class JsUploadMemory(int length) : MemoryManager<byte>
{
    private byte* data = (byte*)NativeMemory.Alloc((nuint)Math.Max(1, length));
    public int Length => length;
    public int Used { get; set; }
    public override Span<byte> GetSpan() => data == null ? throw new ObjectDisposedException(nameof(JsUploadMemory)) : new(data, length);
    public override MemoryHandle Pin(int elementIndex = 0) => new(data + elementIndex);
    public override void Unpin() { }
    protected override void Dispose(bool disposing) { NativeMemory.Free(data); data = null; }
    // CA2015: a span does not keep this object alive. The spans are the backend's while it records a frame, and it holds that
    // frame, whose memory refers to this object, until the GPU has finished it.
#pragma warning disable CA2015
    ~JsUploadMemory() => Dispose(false);
#pragma warning restore CA2015
}
