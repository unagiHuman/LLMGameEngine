#if ENGINE_ANDROID
using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Core;

// linux-bionic's .NET crypto PAL expects OpenSSL. Android apps have a public SHA-256 provider in
// java.security instead. Android builds use these aliases across the asset and rendering assemblies.
public static unsafe class AndroidSha256
{
    public const int HashSizeInBytes = 32;

    public static byte[] HashData(ReadOnlySpan<byte> data)
    {
        byte[] hash = new byte[HashSizeInBytes];
        HashData(data, hash);
        return hash;
    }

    public static int HashData(ReadOnlySpan<byte> data, Span<byte> hash)
    {
        if (hash.Length < HashSizeInBytes) throw new ArgumentException(nameof(hash));
        if (data.Length > AndroidIncrementalHash.Chunk)
        {
            using var state = AndroidIncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            state.AppendData(data);
            return state.GetHashAndReset(hash);
        }
        fixed (byte* p = data, q = hash)
            if (android_sha256(p, data.Length, q) != 0) throw new InvalidOperationException("ANDROID_SHA256");
        return HashSizeInBytes;
    }

    public static byte[] HashData(Stream stream)
    {
        using var state = AndroidIncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] temp = ArrayPool<byte>.Shared.Rent(AndroidIncrementalHash.Chunk);
        try
        {
            int count;
            while ((count = stream.Read(temp)) > 0) state.AppendData(temp.AsSpan(0, count));
            return state.GetHashAndReset();
        }
        finally { ArrayPool<byte>.Shared.Return(temp); }
    }

    [DllImport("__Internal")] private static extern int android_sha256(byte* data, int size, byte* digest);
}

public sealed unsafe class AndroidIncrementalHash : IDisposable
{
    // Keep Java arrays bounded when hashing large assets. A stream of individual uniform values
    // and object IDs takes a single JNI call per full buffer instead of one per primitive.
    internal const int Chunk = 64 * 1024;
    private const int BufferSize = 4096;
    private byte[]? buffer;
    private int used;
    private nint handle;

    private AndroidIncrementalHash()
    {
        handle = android_sha_open();
        if (handle == 0) throw new InvalidOperationException("ANDROID_SHA_OPEN");
    }

    public static AndroidIncrementalHash CreateHash(HashAlgorithmName name)
        => name == HashAlgorithmName.SHA256 ? new() : throw new NotSupportedException(name.Name);

    public void AppendData(ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (data.Length > BufferSize - used) Flush();
        while (data.Length >= BufferSize)
        {
            int n = Math.Min(data.Length, Chunk);
            Write(data[..n]);
            data = data[n..];
        }
        if (data.IsEmpty) return;
        buffer ??= ArrayPool<byte>.Shared.Rent(BufferSize);
        data.CopyTo(buffer.AsSpan(used));
        used += data.Length;
    }

    private void Write(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data)
            if (android_sha_update(handle, p, data.Length) != 0) throw new InvalidOperationException("ANDROID_SHA_UPDATE");
        GC.KeepAlive(this);
    }

    private void Flush()
    {
        if (used == 0) return;
        Write(buffer.AsSpan(0, used));
        used = 0;
    }

    public int GetHashAndReset(Span<byte> hash)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (hash.Length < AndroidSha256.HashSizeInBytes) throw new ArgumentException(nameof(hash));
        Flush();
        fixed (byte* p = hash)
            if (android_sha_finish(handle, p) != 0) throw new InvalidOperationException("ANDROID_SHA_FINISH");
        GC.KeepAlive(this);
        return AndroidSha256.HashSizeInBytes;
    }

    public byte[] GetHashAndReset()
    {
        byte[] hash = new byte[AndroidSha256.HashSizeInBytes];
        GetHashAndReset(hash);
        return hash;
    }

    public void Dispose()
    {
        if (handle == 0) return;
        android_sha_close(handle);
        handle = 0;
        if (buffer is { } bytes) ArrayPool<byte>.Shared.Return(bytes);
        buffer = null;
        GC.SuppressFinalize(this);
    }

    ~AndroidIncrementalHash()
    {
        if (handle != 0) android_sha_close(handle);
    }

    [DllImport("__Internal")] private static extern nint android_sha_open();
    [DllImport("__Internal")] private static extern int android_sha_update(nint hash, byte* data, int size);
    [DllImport("__Internal")] private static extern int android_sha_finish(nint hash, byte* digest);
    [DllImport("__Internal")] private static extern void android_sha_close(nint hash);
}
#endif
