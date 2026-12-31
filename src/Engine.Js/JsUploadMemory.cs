#nullable enable
using System.Buffers;
using System.Runtime.InteropServices;

namespace Engine.Js;

/// <summary>Memory for what a page sends to the GPU, outside the GC heap. A load may send hundreds of MiB in one frame: in the GC
/// heap that leaves gaps between the arrays the page keeps, which the collector cannot move, and iOS gives that heap about 1 GiB of
/// addresses. <see cref="IDisposable.Dispose"/> frees it at once; otherwise the GC does, after the last frame that refers to it.</summary>
internal sealed unsafe class JsUploadMemory<T>(int length, bool zeroed = false) : MemoryManager<T> where T : unmanaged
{
    private T* data = (T*)(zeroed ? NativeMemory.AllocZeroed((nuint)Math.Max(1, length), (nuint)sizeof(T)) : NativeMemory.Alloc((nuint)Math.Max(1, length), (nuint)sizeof(T)));
    public int Length => length;
    public int Used { get; set; }
    public override Span<T> GetSpan() => data == null ? throw new ObjectDisposedException(nameof(JsUploadMemory<T>)) : new(data, length);
    public override MemoryHandle Pin(int elementIndex = 0) => new(data + elementIndex);
    public override void Unpin() { }
    protected override void Dispose(bool disposing) { NativeMemory.Free(data); data = null; }
    // CA2015: a span does not keep this object alive. The spans are the backend's while it records a frame, and it holds that
    // frame, whose memory refers to this object, until the GPU has finished it.
#pragma warning disable CA2015
    ~JsUploadMemory() => Dispose(false);
#pragma warning restore CA2015
}

/// <summary>The large data of one frame after another, 16-byte aligned. It grows for a load and gives the memory back when
/// <see cref="QuietFrames"/> frames in a row needed at most a quarter of it.</summary>
internal sealed class JsUploadArena
{
    private const int First = 1 << 20, QuietFrames = 120;
    private JsUploadMemory<byte>? memory;
    private bool shared; private int recent, quiet;
    public int Used { get; private set; }
    private int Size => memory?.Length ?? 0;
    /// <summary>Where <paramref name="length"/> more bytes would end.</summary>
    public int End(int length) => checked(Start + length);
    private int Start => (Used + 15) & ~15;
    /// <summary>Copies the data and returns where it starts.</summary>
    public int Add(ReadOnlySpan<byte> data)
    {
        int at = Start, end = End(data.Length);
        if (end > Size)
        {
            var grown = new JsUploadMemory<byte>(Math.Max(end, Size == 0 ? First : Size * 2));
            if (memory != null) { memory.GetSpan()[..Used].CopyTo(grown.GetSpan()); if (!shared) ((IDisposable)memory).Dispose(); }
            memory = grown; shared = false;
        }
        data.CopyTo(memory!.GetSpan()[at..]); Used = end; return at;
    }
    /// <summary>What was added so far, for a frame. Stays valid until <see cref="Reset"/>.</summary>
    public ReadOnlyMemory<byte> Share() { if (Used == 0) return default; shared = true; return memory!.Memory[..Used]; }
    // Between-frame uploads have offsets relative to zero. Hand the whole arena
    // to the next free ring slot, including its high-water and shrink history.
    // Only NextPart may reset a slot that has been shared with the renderer.
    public static void TakePending(ref JsUploadArena slot, ref JsUploadArena pending)
    {
        if (pending.Used == 0)
        {
            pending.Reset(); // let an idle, formerly large arena shrink
            return;
        }
        if (slot.Used != 0 || slot.shared || pending.shared)
            throw new InvalidOperationException("JS_UPLOAD_ARENA_IN_USE");
        (slot, pending) = (pending, slot);
    }
    /// <summary>Starts again. No frame reads the memory any more.</summary>
    public void Reset()
    {
        shared = false;
        if (Size > First)
        {
            if (Used > Size / 4) quiet = recent = 0;
            else
            {
                recent = Math.Max(recent, Used);
                if (++quiet >= QuietFrames)
                {
                    int size = First; while (size < recent * 2L) size *= 2;
                    if (size < Size) { ((IDisposable)memory!).Dispose(); memory = new(size); }
                    quiet = recent = 0;
                }
            }
        }
        Used = 0;
    }
}
