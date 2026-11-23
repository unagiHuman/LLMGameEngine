using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Owned linear RGB radiance. Rows run from the north pole to the south pole.</summary>
public sealed class EnvironmentImage
{
    public const int MaximumDimension = 8192;
    private readonly float[] pixels;
    public int Width { get; }
    public int Height { get; }
    public string ContentSha256 { get; }

    private EnvironmentImage(int width, int height, ReadOnlySpan<float> rgb, RenderBudgetPolicy? budget)
    {
        ValidateSize(width, height, budget);
        if (rgb.Length != width * height * 3)
            throw new RenderContractException("ENVIRONMENT_IMAGE_SHAPE", "Expected three linear channels per pixel.");
        foreach (float value in rgb)
            if (!float.IsFinite(value) || value < 0)
                throw new RenderContractException("ENVIRONMENT_IMAGE_NONFINITE", "Radiance channels must be finite and nonnegative.");
        Width = width;
        Height = height;
        pixels = rgb.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, width);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], height);
        hash.AppendData(header);
        hash.AppendData(MemoryMarshal.AsBytes(pixels.AsSpan()));
        ContentSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static EnvironmentImage FromLinearRgb(int width, int height, ReadOnlySpan<float> rgb, RenderBudgetPolicy? budget = null)
        => new(width, height, rgb, budget);

    public static void ValidateSize(int width, int height, RenderBudgetPolicy? budget = null)
    {
        if (width is < 2 or > MaximumDimension || height is < 1 or > MaximumDimension || width != height * 2)
            throw new RenderContractException("ENVIRONMENT_IMAGE_SIZE", $"Expected 2:1 latitude-longitude image up to {MaximumDimension} pixels wide, got {width}x{height}.");
        long bytes = (long)width * height * 3 * sizeof(float);
        if (bytes > (budget ?? RenderBudgetPolicy.Compatibility).InputBytes)
            throw new RenderContractException("ENVIRONMENT_IMAGE_SIZE", $"Decoded image needs {bytes} bytes; increase the explicit input budget.");
    }

    /// <summary>Convert +X at u=.5 and +Y at v=0 to Vulkan cube-face order.</summary>
    public TextureCubeAsset ToCube(int size = 64, RenderBudgetPolicy? budget = null)
    {
        EnvironmentLighting.ValidateFilteredSize(size, budget);
        return EnvironmentLighting.MakeFilteredCube(size, 1, (_, direction) => Sample(direction), budget);
    }

    private Vector4 Sample(Vector3 direction)
    {
        float u = MathF.Atan2(direction.Z, direction.X) / (2 * MathF.PI) + .5f;
        float v = MathF.Acos(Math.Clamp(direction.Y, -1, 1)) / MathF.PI;
        float px = u * Width - .5f, py = v * Height - .5f;
        int x = (int)MathF.Floor(px), y = (int)MathF.Floor(py);
        Vector3 Read(int sx, int sy)
        {
            int index = (Math.Clamp(sy, 0, Height - 1) * Width + (sx + Width) % Width) * 3;
            return new(pixels[index], pixels[index + 1], pixels[index + 2]);
        }
        var top = Vector3.Lerp(Read(x, y), Read(x + 1, y), px - x);
        var bottom = Vector3.Lerp(Read(x, y + 1), Read(x + 1, y + 1), px - x);
        return new(Vector3.Lerp(top, bottom, py - y), 1);
    }
}
