using System.Security.Cryptography;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Engine.Rendering.Live")]

namespace Engine.Rendering.Vulkan;

/// <summary>Initial RGBA32F texels and sampler settings for an authored CPU data texture.</summary>
public sealed record RenderDataTextureSource(int Width, int Height, float[] Values,
    TextureFilter Filter = TextureFilter.Linear, TextureAddress Address = TextureAddress.Clamp)
{
    public RenderBufferFormat Format { get; init; } = RenderBufferFormat.Rgba32Float;
    public TextureMipFilter MipFilter { get; init; }
}

internal sealed class RenderDataTextureDefinition
{
    private readonly float[]? initial;
    private readonly bool half;
    internal TextureFilter Filter { get; }
    internal TextureAddress Address { get; }
    internal bool ManualMips { get; }
    internal int ValueCount { get; }
    internal float[] Initial => initial ?? throw new InvalidOperationException("Extended data textures hold encoded storage.");
    internal byte[]? Encoded { get; }
    internal ReadOnlySpan<byte> Payload => half ? Encoded.AsSpan(0, ValueCount * 2) :
        Encoded is not null ? Encoded.AsSpan(0, ValueCount * 4) : MemoryMarshal.AsBytes(initial.AsSpan());
    internal string ContentSha256 { get; }
    internal string? ConstructionInputs { get; init; }

    internal RenderDataTextureDefinition(TextureFilter filter, TextureAddress address, float[] values,
        int width, int height, RenderBufferFormat format, TextureMipFilter mipFilter, bool manualMips)
    {
        ManualMips = manualMips;
        Filter = filter;
        Address = address;
        ValueCount = values.Length;
        half = format == RenderBufferFormat.Rgba16Float;
        if (NumericTextureStorage.Layout(format,mipFilter).IsExtended)
            Encoded = NumericTextureStorage.Encode(width,height,format,mipFilter,values,manualMips);
        else
            initial = (float[])values.Clone();
        ContentSha256 = Convert.ToHexString(SHA256.HashData(Payload)).ToLowerInvariant();
    }

    internal void RequireSampler(TextureFilter filter, TextureAddress address)
    {
        if (filter != Filter || address != Address)
            throw new RenderContractException("DATA_TEXTURE_SAMPLER", "Bind the data texture with its declared filter and address. Use TryApply to change the declaration.");
    }

    internal static void ValidateValues(int width, int height, ReadOnlySpan<float> values,
        RenderBufferFormat format = RenderBufferFormat.Rgba32Float, bool manualMips = false)
    {
        long count = manualMips ? NumericTextureStorage.Bytes(width, height, RenderBufferFormat.Rgba32Float, TextureMipFilter.Linear) / sizeof(float)
            : checked((long)width * height * 4);
        if (values.Length != count)
            throw new RenderContractException("DATA_TEXTURE_LENGTH", $"Expected {count} RGBA32F elements for {width}x{height}, received {values.Length}. First missing or extra element {Position(Math.Min(values.Length, count))}. Use TryApply to change the extent.");
        for (int i = 0; i < values.Length; i++)
        {
            if (!float.IsFinite(values[i]))
                throw new RenderContractException("DATA_TEXTURE_NONFINITE", $"Nonfinite element {Position(i)}.");
            if (format == RenderBufferFormat.Rgba16Float && MathF.Abs(values[i]) > 65504f)
                throw new RenderContractException("DATA_TEXTURE_HALF_RANGE", $"RGBA16F value {values[i]} exceeds ±65504 {Position(i)}.");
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
    internal ColorPipelinePlan? PreviousStaticDataTextures { get; set; }
    internal Func<string, Func<float[]>, bool, bool>? ApproveStaticTextureReuse { get; set; }
    internal Func<StaticDataTextureRequest, Func<float[]>, float[]>? LoadStaticDataTexture { get; set; }
    internal int StaticDataTextureHits { get; private set; }
    internal int DataTexturePayloadHits { get; private set; }
    internal double DataTextureValidationMilliseconds { get; private set; }
    internal double DataTexturePayloadMilliseconds { get; private set; }

    /// <summary>Declare a fixed retained numerical texture initialized by the CPU. The values are copied into the composition.</summary>
    public RenderStorageBuffer DataTexture(string id, int width, int height, float[] values,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp,
        RenderBufferFormat format = RenderBufferFormat.Rgba32Float)
        => DataTexture(id,width,height,values,TextureMipFilter.None,filter,address,format);

    /// <summary>Declare a numerical data texture with a full mip chain.</summary>
    public RenderStorageBuffer DataTexture(string id, int width, int height, float[] values, TextureMipFilter mipFilter,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp,
        RenderBufferFormat format = RenderBufferFormat.Rgba32Float)
    {
        ArgumentNullException.ThrowIfNull(values);
        return DeclareDataTexture(id, width, height, mipFilter, filter, address, format, values, null, null);
    }

    /// <summary>Declare immutable procedural texels. The ordinal input key must cover every value and algorithm version used by the factory.
    /// A development update can reuse the previous accepted texels when the ID, input key and full declaration match.</summary>
    public RenderStorageBuffer StaticDataTexture(string id, int width, int height, string constructionInputs, Func<float[]> build,
        TextureMipFilter mipFilter = TextureMipFilter.None, TextureFilter filter = TextureFilter.Linear,
        TextureAddress address = TextureAddress.Clamp, RenderBufferFormat format = RenderBufferFormat.Rgba32Float)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(constructionInputs);
        ArgumentNullException.ThrowIfNull(build);
        if (constructionInputs.Length > 1024) throw new RenderContractException("DATA_TEXTURE_CONSTRUCTION_INPUTS");
        return DeclareDataTexture(id, width, height, mipFilter, filter, address, format, null, constructionInputs, build);
    }

    internal RenderStorageBuffer ThreeDataTexture(string id, int width, int height, float[] values, TextureMipFilter mipFilter,
        TextureFilter filter, TextureAddress address, RenderBufferFormat format, bool manualMips)
    {
        if (manualMips && mipFilter == TextureMipFilter.None) throw new RenderContractException("THREE_MANUAL_MIPS");
        return DeclareDataTexture(id, width, height, mipFilter, filter, address, format, values, null, null, manualMips);
    }

    private RenderStorageBuffer DeclareDataTexture(string id, int width, int height, TextureMipFilter mipFilter,
        TextureFilter filter, TextureAddress address, RenderBufferFormat format, float[]? values,
        string? constructionInputs, Func<float[]>? build, bool manualMips = false)
    {
        if (format is not (RenderBufferFormat.Rgba32Float or RenderBufferFormat.Rgba16Float))
            throw new RenderContractException("DATA_TEXTURE_FORMAT", "CPU data textures use RGBA32F or RGBA16F.");
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address) || !Enum.IsDefined(mipFilter)) throw new RenderContractException("DATA_TEXTURE_SAMPLER");
        if (width < 1 || height < 1) throw new RenderContractException("RENDER_BUFFER_EXTENT");
        var extent = new RenderBufferExtent(width, height)
        {
            DeviceBudget = ResourceProfile == RenderResourceProfile.DeviceBudget && (width > 512 || height > 512) ? deviceBudget : null,
            StorageTexelBytes = format == RenderBufferFormat.Rgba16Float ? 8 : 0
        };
        extent.Validate();
        var previous = PreviousStaticDataTextures?.Buffers.FirstOrDefault(buffer =>
            buffer.Id == id && buffer.Extent.Width == width && buffer.Extent.Height == height && buffer.Format == format &&
            buffer.MipFilter == mipFilter && buffer.DataTexture is { } data &&
            data.ManualMips == manualMips && data.ConstructionInputs == constructionInputs && data.Filter == filter && data.Address == address)?.DataTexture;
        var accepted = build is null ? null : previous;
        if (build is not null && ApproveStaticTextureReuse?.Invoke(id, build, accepted is not null) == false)
            accepted = null;
        if (accepted is null)
        {
            if (build is not null && LoadStaticDataTexture is { } load)
            {
                var request = new StaticDataTextureRequest(id, width, height, constructionInputs!, mipFilter, filter, address, format);
                values = load(request, build);
            }
            values ??= build!() ?? throw new RenderContractException("DATA_TEXTURE_CONSTRUCTION_INPUTS", "The factory must supply texels.");
            long validationStart = PreviousStaticDataTextures is not null ? Stopwatch.GetTimestamp() : 0;
            RenderDataTextureDefinition.ValidateValues(width, height, values, format, manualMips);
            if (validationStart != 0)
                DataTextureValidationMilliseconds += Stopwatch.GetElapsedTime(validationStart).TotalMilliseconds;
        }
        long bytes = NumericTextureStorage.Bytes(width,height,format,mipFilter);
        ChargeDeclaration(id, bytes);
        if (buffers.Count >= BufferCapacity) throw new RenderContractException("RENDER_BUFFER_CAPACITY");
        if (!ValidId(id) || buffers.ContainsKey(id)) throw new RenderContractException("RENDER_BUFFER_ID");
        long payloadStart = PreviousStaticDataTextures is not null ? Stopwatch.GetTimestamp() : 0;
        // The author still produces and validates all eager values. Matching the full
        // RGBA32F base level proves the owned payload and its deterministic mip chain.
        if (build is null && format == RenderBufferFormat.Rgba32Float && previous is not null &&
            previous.Payload.SequenceEqual(MemoryMarshal.AsBytes(values.AsSpan())))
        {
            accepted = previous;
            DataTexturePayloadHits++;
        }
        var texture = new RenderStorageBuffer(this, id, extent, RenderBufferUsage.StorageRead | RenderBufferUsage.TransferRead,
            RenderResourceLifetime.Retained, format)
        {
            MipFilter = mipFilter,
            DataTexture = accepted ?? new RenderDataTextureDefinition(filter, address, values!, width, height, format, mipFilter, manualMips)
                { ConstructionInputs = constructionInputs }
        };
        if (payloadStart != 0)
            DataTexturePayloadMilliseconds += Stopwatch.GetElapsedTime(payloadStart).TotalMilliseconds;
        buffers.Add(id, texture);
        if (build is not null && accepted is not null) StaticDataTextureHits++;
        return texture;
    }
}

internal readonly record struct StaticDataTextureRequest(string Id, int Width, int Height, string ConstructionInputs,
    TextureMipFilter MipFilter, TextureFilter Filter, TextureAddress Address, RenderBufferFormat Format);
