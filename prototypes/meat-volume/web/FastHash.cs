namespace Engine.Gameplay;

/// <summary>
/// Stands in for the system's hash where AudioClip.cs names a sound by its content. In the page that name only tells two sounds apart,
/// and SHA-256 over all the sounds cost a tenth of the start. This name is as long, but no protection against a forger.
/// </summary>
internal sealed class IncrementalHash : IDisposable
{
    private ulong a = 0x9E3779B97F4A7C15, b = 0xC2B2AE3D27D4EB4F; private long length;
    internal static IncrementalHash CreateHash(System.Security.Cryptography.HashAlgorithmName _) => new();
    internal void AppendData(ReadOnlySpan<byte> data)
    {
        length += data.Length;
        for (; data.Length >= 8; data = data[8..]) Add(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(data));
        foreach (byte one in data) Add(one);
    }
    private void Add(ulong word) { a = ulong.RotateLeft(a ^ word, 27) * 0x9FB21C651E98DF25; b = (b + word ^ a >> 32) * 0xD6E8FEB86659FD93; }
    internal byte[] GetHashAndReset()
    {
        Add((ulong)length); var all = new byte[32];
        for (int n = 0; n < 4; n++) { Add((ulong)n); BitConverter.TryWriteBytes(all.AsSpan(n * 8), a ^ b >> 29); }
        a = 0x9E3779B97F4A7C15; b = 0xC2B2AE3D27D4EB4F; length = 0; return all;
    }
    public void Dispose() { }
}
