using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.Live;

// Startup reads checked texels. Pending files stay in the session until the
// supervisor has seen successful C#, shader and first-frame validation.
internal sealed class StaticTextureStartupCache(string root, string pending, string sdkId)
{
    private const int MaxTextureBytes = 32 * 1024 * 1024;
    private const long MaxPendingBytes = 256 * 1024 * 1024;
    private long pendingBytes;
    internal int Hits { get; private set; }
    internal int Generated { get; private set; }
    internal double FactoryMilliseconds { get; private set; }

    internal float[] Restore(StaticDataTextureRequest request, Func<float[]> build, string? dependency)
    {
        long length = (long)request.Width * request.Height * 16;
        if (dependency is null || length > MaxTextureBytes) return Generate(build);
        string key = Key(request, dependency);
        if (Read(key, (int)length) is { } cached)
        {
            Hits++;
            return cached;
        }
        float[] values = Generate(build);
        RenderDataTextureDefinition.ValidateValues(request.Width, request.Height, values, request.Format);
        Stage(key, MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    private float[] Generate(Func<float[]> build)
    {
        long time = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            Generated++;
            return build() ?? throw new RenderContractException("DATA_TEXTURE_CONSTRUCTION_INPUTS", "The factory must supply texels.");
        }
        finally { FactoryMilliseconds += System.Diagnostics.Stopwatch.GetElapsedTime(time).TotalMilliseconds; }
    }

    private string Key(StaticDataTextureRequest request, string dependency)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true);
        writer.Write("dev-static-texture-v1");
        writer.Write(sdkId);
        writer.Write(dependency);
        writer.Write(request.Id);
        writer.Write(request.ConstructionInputs);
        writer.Write(request.Width);
        writer.Write(request.Height);
        writer.Write((int)request.MipFilter);
        writer.Write((int)request.Filter);
        writer.Write((int)request.Address);
        writer.Write((int)request.Format);
        writer.Flush();
        return Convert.ToHexStringLower(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length))));
    }

    private float[]? Read(string key, int length)
    {
        try
        {
            string path = Path.Combine(root, key + ".bin");
            NoLinks(path);
            using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length != 64L + length) return null;
            Span<byte> header = stackalloc byte[64];
            input.ReadExactly(header);
            if (!header[..32].SequenceEqual(Convert.FromHexString(key))) return null;
            var result = new float[length / sizeof(float)];
            Span<byte> bytes = MemoryMarshal.AsBytes(result.AsSpan());
            input.ReadExactly(bytes);
            return header[32..].SequenceEqual(SHA256.HashData(bytes)) ? result : null;
        }
        catch (Exception e) when (Unavailable(e)) { return null; }
    }

    private void Stage(string key, ReadOnlySpan<byte> values)
    {
        if (pendingBytes + values.Length + 64 > MaxPendingBytes) return;
        try
        {
            NoLinks(pending);
            Directory.CreateDirectory(pending);
            string target = Path.Combine(pending, key + ".bin");
            string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(Convert.FromHexString(key));
                    output.Write(SHA256.HashData(values));
                    output.Write(values);
                }
                File.Move(temporary, target, overwrite: false);
                pendingBytes += values.Length + 64;
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception e) when (Unavailable(e)) { }
    }

    private static void NoLinks(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("GAME_DEV_DATA_TEXTURE_CACHE_LINK");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private static bool Unavailable(Exception error) => error is IOException or UnauthorizedAccessException;
}
