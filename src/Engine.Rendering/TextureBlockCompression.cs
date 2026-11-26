using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Engine.Rendering;

/// <summary>Storage of the owned mip payload before format-aware GPU sampling.</summary>
public enum TextureStorageFormat { Rgba8, Bc1Rgb, Bc1Rgba, Bc3, Bc4, Bc5, Bc7 }

public sealed partial class Texture2DAsset
{
    public TextureStorageFormat StorageFormat { get; }
    public bool IsBlockCompressed => StorageFormat != TextureStorageFormat.Rgba8;

    /// <summary>Copy the actual payload for one mip, including block bytes for compressed textures.</summary>
    public byte[] CopyEncodedMip(int level)
    {
        Level(level);
        return mips[level].ToArray();
    }

    /// <summary>Own supplied BC blocks with a complete or partial mip chain. Alpha may be declared opaque by the author.</summary>
    public static Texture2DAsset FromBlockCompressed(int width, int height, TextureStorageFormat format,
        TextureColorSpace colorSpace, TextureSampler sampler, IReadOnlyList<byte[]> mipBlocks,
        bool opaque = false, RenderBudgetPolicy? deviceBudget = null)
        => new(width, height, format, colorSpace, sampler, mipBlocks, opaque, deviceBudget);

    private Texture2DAsset(int width, int height, TextureStorageFormat format, TextureColorSpace colorSpace,
        TextureSampler sampler, IReadOnlyList<byte[]> mipBlocks, bool opaque, RenderBudgetPolicy? deviceBudget)
    {
        ArgumentNullException.ThrowIfNull(mipBlocks);
        int limit = deviceBudget is null ? 1024 : 4096;
        if (width < 1 || width > limit || height < 1 || height > limit)
            throw new RenderContractException("TEXTURE_BLOCK_EXTENT", $"Expected 1..{limit} per axis.");
        int maxMip = 1 + System.Numerics.BitOperations.Log2((uint)Math.Max(width, height));
        if (mipBlocks.Count < 1 || mipBlocks.Count > maxMip)
            throw new RenderContractException("TEXTURE_BLOCK_MIPS");
        if (!Enum.IsDefined(colorSpace) || colorSpace == TextureColorSpace.Srgb && format is TextureStorageFormat.Bc4 or TextureStorageFormat.Bc5)
            throw new RenderContractException("TEXTURE_BLOCK_COLOR_SPACE", "BC4/BC5 require linear data.");
        sampler.Validate();
        if ((sampler.MipFilter == TextureMipFilter.None) != (mipBlocks.Count == 1))
            throw new RenderContractException("TEXTURE_BLOCK_MIP_FILTER", "Supply a mip filter for a chain with at least two levels, or one level with no mip filter.");

        Width = width; Height = height; StorageFormat = format; ColorSpace = colorSpace; Sampler = sampler;
        Opaque = opaque || format is TextureStorageFormat.Bc1Rgb or TextureStorageFormat.Bc4 or TextureStorageFormat.Bc5;
        int byteCount = 0;
        for (int level = 0; level < mipBlocks.Count; level++)
        {
            int required = BlockMipBytes(format, Math.Max(1, width >> level), Math.Max(1, height >> level));
            if (mipBlocks[level] is not { } payload || payload.Length != required)
                throw new RenderContractException("TEXTURE_BLOCK_MIP_SIZE", $"Mip {level} requires {required} bytes.");
            byteCount = checked(byteCount + required);
        }
        deviceBudget?.ValidateInput(byteCount);
        LogicalBytes = byteCount;
        mips = mipBlocks.Select(level => level.ToArray()).ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("texture2d-bc-v1"u8);
        Span<int> settings = [width, height, (int)format, (int)colorSpace, (int)sampler.MinFilter,
            (int)sampler.MagFilter, (int)sampler.MipFilter, (int)sampler.WrapU, (int)sampler.WrapV, sampler.Anisotropy,
            mips.Length, Opaque ? 1 : 0];
        Span<byte> header = stackalloc byte[settings.Length * sizeof(int)];
        for (int i = 0; i < settings.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(header[(i * sizeof(int))..], settings[i]);
        hash.AppendData(header);
        foreach (var level in mips) hash.AppendData(level);
        ContentSha256 = Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Storage size of one tightly packed BC mip.</summary>
    public static int BlockMipBytes(TextureStorageFormat format, int width, int height)
    {
        if (width < 1 || width > 4096 || height < 1 || height > 4096)
            throw new RenderContractException("TEXTURE_BLOCK_EXTENT");
        int blockBytes = format switch
        {
            TextureStorageFormat.Bc1Rgb or TextureStorageFormat.Bc1Rgba or TextureStorageFormat.Bc4 => 8,
            TextureStorageFormat.Bc3 or TextureStorageFormat.Bc5 or TextureStorageFormat.Bc7 => 16,
            _ => throw new RenderContractException("TEXTURE_BLOCK_FORMAT")
        };
        return ((width + 3) / 4) * ((height + 3) / 4) * blockBytes;
    }

    private void RequireRgba()
    {
        if (IsBlockCompressed)
            throw new RenderContractException("TEXTURE_BLOCK_CPU_UNSUPPORTED", "Use hardware sampling or CopyEncodedMip for the BC blocks.");
    }
}
