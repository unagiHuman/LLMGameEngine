using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Initial RGBA32F texels and sampler settings for an authored CPU data texture.</summary>
public sealed record RenderDataTextureSource(int Width, int Height, float[] Values,
    TextureFilter Filter = TextureFilter.Linear, TextureAddress Address = TextureAddress.Clamp);

internal sealed class RenderDataTextureDefinition(TextureFilter filter, TextureAddress address, float[] initial)
{
    internal TextureFilter Filter { get; } = filter;
    internal TextureAddress Address { get; } = address;
    internal float[] Initial { get; } = initial;
    internal string ContentSha256 { get; } = Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(initial.AsSpan()))).ToLowerInvariant();

    internal void RequireSampler(TextureFilter filter, TextureAddress address)
    {
        if (filter != Filter || address != Address)
            throw new RenderContractException("DATA_TEXTURE_SAMPLER", "Bind the data texture with its declared filter and address. Use TryApply to change the declaration.");
    }

    internal static void ValidateValues(int width, int height, ReadOnlySpan<float> values)
    {
        long count = checked((long)width * height * 4);
        if (values.Length != count)
            throw new RenderContractException("DATA_TEXTURE_LENGTH", $"Expected {count} RGBA32F elements for {width}x{height}, received {values.Length}. First missing or extra element {Position(Math.Min(values.Length, count))}. Use TryApply to change the extent.");
        for (int i = 0; i < values.Length; i++)
        {
            if (float.IsFinite(values[i])) continue;
            throw new RenderContractException("DATA_TEXTURE_NONFINITE", $"Nonfinite element {Position(i)}.");
        }
        string Position(long index)
        {
            long pixel=index/4;
            return $"at x={pixel % width}, y={pixel / width}, component={"RGBA"[(int)(index % 4)]} (index {index})";
        }
    }
}

public sealed partial class ColorPipelineBuilder
{
    /// <summary>Declare a fixed retained RGBA32F buffer initialized by the CPU. The values are copied into the composition.</summary>
    public RenderStorageBuffer DataTexture(string id, int width, int height, float[] values,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp,
        RenderBufferFormat format = RenderBufferFormat.Rgba32Float)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (format != RenderBufferFormat.Rgba32Float) throw new RenderContractException("DATA_TEXTURE_FORMAT", "CPU data textures require RGBA32F.");
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address)) throw new RenderContractException("DATA_TEXTURE_SAMPLER");
        if (width < 1 || height < 1) throw new RenderContractException("RENDER_BUFFER_EXTENT");
        var extent = new RenderBufferExtent(width, height)
        {
            DeviceBudget = ResourceProfile == RenderResourceProfile.DeviceBudget && (width > 512 || height > 512) ? deviceBudget : null
        };
        extent.Validate();
        RenderDataTextureDefinition.ValidateValues(width, height, values);
        ChargeDeclaration(id, checked((long)values.Length * sizeof(float)));
        if (buffers.Count >= BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if (!ValidId(id) || buffers.ContainsKey(id)) throw new RenderContractException("RENDER_BUFFER_ID");
        var texture = new RenderStorageBuffer(this, id, extent, RenderBufferUsage.StorageRead | RenderBufferUsage.TransferRead,
            RenderResourceLifetime.Retained, format) { DataTexture = new(filter, address, (float[])values.Clone()) };
        buffers.Add(id, texture);
        return texture;
    }
}
