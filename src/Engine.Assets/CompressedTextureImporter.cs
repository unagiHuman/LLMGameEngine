using System.Buffers.Binary;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Read tightly packed 2D BC mips from DDS or KTX2 for hardware sampling.</summary>
public static class CompressedTextureImporter
{
    private static ReadOnlySpan<byte> Ktx2 => [0xab, 0x4b, 0x54, 0x58, 0x20, 0x32, 0x30, 0xbb, 13, 10, 26, 10];
    private readonly record struct Mip(int Offset, int Bytes);
    private readonly record struct Description(int Width, int Height, TextureStorageFormat Format, TextureColorSpace Space, Mip[] Mips, bool Opaque);

    public static Texture2DAsset ImportFile(string path, TextureSampler? sampler = null, RenderBudgetPolicy? deviceBudget = null,
        TextureColorSpace legacyDdsColorSpace = TextureColorSpace.Data, bool opaque = false)
        => Import(AssetInput.ReadFile(path), sampler, deviceBudget, legacyDdsColorSpace, opaque);

    /// <summary>Read native BC blocks. The optional color space applies to DDS files without DX10 color-space information.</summary>
    public static Texture2DAsset Import(ReadOnlySpan<byte> bytes, TextureSampler? sampler = null, RenderBudgetPolicy? deviceBudget = null,
        TextureColorSpace legacyDdsColorSpace = TextureColorSpace.Data, bool opaque = false)
    {
        if (bytes.Length > AssetInput.MaximumSourceBytes) throw new AssetImportException("TEXTURE_BLOCK_SOURCE_BUDGET", "$");
        try
        {
            var source = bytes.StartsWith(Ktx2) ? ReadKtx2(bytes, deviceBudget)
                : bytes.StartsWith("DDS "u8) ? ReadDds(bytes, deviceBudget, legacyDdsColorSpace)
                : throw new AssetImportException("TEXTURE_BLOCK_CONTAINER", "$", "Expected KTX2 or DDS.");
            deviceBudget?.ValidateInput(source.Mips.Sum(mip => mip.Bytes));
            var blocks = new byte[source.Mips.Length][];
            for (int i = 0; i < blocks.Length; i++)
                blocks[i] = bytes.Slice(source.Mips[i].Offset, source.Mips[i].Bytes).ToArray();
            return Texture2DAsset.FromBlockCompressed(source.Width, source.Height, source.Format, source.Space,
                sampler ?? TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Repeat, blocks.Length > 1),
                blocks, opaque || source.Opaque, deviceBudget);
        }
        catch (RenderContractException error) { throw new AssetImportException(error.Code, "$", error.Message); }
    }

    private static Description ReadKtx2(ReadOnlySpan<byte> data, RenderBudgetPolicy? budget)
    {
        if (data.Length < 80) throw new AssetImportException("KTX2_HEADER", "$");
        uint vk = U32(data, 12);
        uint supercompression = U32(data, 44);
        if (supercompression == 1 || vk == 0 && supercompression == 0)
            throw new AssetImportException("KTX2_BASIS_TRANSCODER_REQUIRED", "$", "ETC1S and UASTC require a Basis Universal transcoder.");
        if (supercompression == 2)
            throw new AssetImportException("KTX2_ZSTD_UNSUPPORTED", "$", "Zstandard supercompression requires a decoder.");
        if (supercompression != 0)
            throw new AssetImportException("KTX2_SUPERCOMPRESSION_UNSUPPORTED", "$", $"Unsupported scheme {supercompression}.");
        if (U32(data, 16) != 1 || U32(data, 28) != 0 || U32(data, 32) != 0 || U32(data, 36) != 1 ||
            U64(data, 64) != 0 || U64(data, 72) != 0)
            throw new AssetImportException("KTX2_TEXTURE_SHAPE", "$", "Expected a single non-array 2D texture.");

        bool srgb = vk is 132 or 134 or 138 or 146;
        var format = vk switch
        {
            131 or 132 => TextureStorageFormat.Bc1Rgb,
            133 or 134 => TextureStorageFormat.Bc1Rgba,
            137 or 138 => TextureStorageFormat.Bc3,
            139 => TextureStorageFormat.Bc4,
            141 => TextureStorageFormat.Bc5,
            145 or 146 => TextureStorageFormat.Bc7,
            _ => throw new AssetImportException("KTX2_BC_FORMAT", "$", $"Unsupported Vulkan format {vk}.")
        };
        var (width, height, levels) = Dimensions(U32(data, 20), U32(data, 24), U32(data, 40), budget);
        int tableEnd = 80 + 24 * levels;
        var occupied = new List<Mip>();
        Mip dfd = Range(data, U32(data, 48), U32(data, 52), tableEnd, 4, "KTX2_DFD");
        if (dfd.Bytes < 28 || U32(data, dfd.Offset) != dfd.Bytes || (data[dfd.Offset + 15] & 1) != 0)
            throw new AssetImportException("KTX2_DFD", "$", "Expected a basic descriptor with straight alpha.");
        occupied.Add(dfd);
        uint metadataLength = U32(data, 60);
        if (metadataLength > 0)
        {
            Mip metadata = Range(data, U32(data, 56), metadataLength, tableEnd, 4, "KTX2_METADATA");
            ValidateMetadata(data.Slice(metadata.Offset, metadata.Bytes));
            occupied.Add(metadata);
        }
        var mips = new Mip[levels];
        for (int i = 0; i < levels; i++)
        {
            int entry = 80 + i * 24;
            if (entry + 24 > data.Length) throw new AssetImportException("KTX2_LEVEL_TABLE", "$");
            int size = Texture2DAsset.BlockMipBytes(format, Math.Max(1, width >> i), Math.Max(1, height >> i));
            if (U64(data, entry + 8) != (ulong)size || U64(data, entry + 16) != (ulong)size)
                throw new AssetImportException("KTX2_MIP_SIZE", $"mips[{i}]");
            Mip mip = Range(data, U64(data, entry), (ulong)size, tableEnd, Texture2DAsset.BlockMipBytes(format, 1, 1), "KTX2_MIP_RANGE");
            mips[i] = mip;
            occupied.Add(mip);
        }
        int end = tableEnd;
        foreach (var region in occupied.OrderBy(region => region.Offset))
        {
            if (region.Offset < end) throw new AssetImportException("KTX2_OVERLAP", "$");
            end = region.Offset + region.Bytes;
        }
        return new(width, height, format, srgb ? TextureColorSpace.Srgb : TextureColorSpace.Data, mips, false);
    }

    private static void ValidateMetadata(ReadOnlySpan<byte> metadata)
    {
        while (!metadata.IsEmpty)
        {
            if (metadata.Length < 4) throw new AssetImportException("KTX2_METADATA", "$");
            uint length = U32(metadata, 0);
            if (length < 2 || length > metadata.Length - 4) throw new AssetImportException("KTX2_METADATA", "$");
            var entry = metadata.Slice(4, (int)length);
            int separator = entry.IndexOf((byte)0);
            if (separator <= 0) throw new AssetImportException("KTX2_METADATA", "$");
            var key = entry[..separator];
            var value = entry[(separator + 1)..].TrimEnd((byte)0);
            if (key.SequenceEqual("KTXorientation"u8) && !value.SequenceEqual("rd"u8))
                throw new AssetImportException("KTX2_ORIENTATION_UNSUPPORTED", "$", "Expected right/down texture coordinates.");
            if (key.SequenceEqual("KTXswizzle"u8) && !value.SequenceEqual("rgba"u8))
                throw new AssetImportException("KTX2_SWIZZLE_UNSUPPORTED", "$");
            int padded = 4 + (((int)length + 3) & ~3);
            if (padded > metadata.Length) throw new AssetImportException("KTX2_METADATA", "$");
            metadata = metadata[padded..];
        }
    }

    private static Description ReadDds(ReadOnlySpan<byte> data, RenderBudgetPolicy? budget, TextureColorSpace legacySpace)
    {
        if (data.Length < 128 || U32(data, 4) != 124 || U32(data, 76) != 32 || (U32(data, 80) & 4) == 0)
            throw new AssetImportException("DDS_HEADER", "$");
        if ((U32(data, 112) & 0x0020fe00) != 0 || U32(data, 24) > 1)
            throw new AssetImportException("DDS_TEXTURE_SHAPE", "$", "Expected a single 2D texture.");
        var (width, height, levels) = Dimensions(U32(data, 16), U32(data, 12), Math.Max(1u, U32(data, 28)), budget);
        var fourCc = data.Slice(84, 4);
        int position = 128;
        var color = legacySpace;
        bool opaque = false;
        TextureStorageFormat format;
        if (fourCc.SequenceEqual("DX10"u8))
        {
            if (data.Length < 148 || U32(data, 132) != 3 || U32(data, 140) != 1 || (U32(data, 136) & 4) != 0)
                throw new AssetImportException("DDS_TEXTURE_SHAPE", "$", "Expected one DX10 TEXTURE2D slice.");
            uint dxgi = U32(data, 128);
            format = dxgi switch
            {
                71 or 72 => TextureStorageFormat.Bc1Rgba,
                77 or 78 => TextureStorageFormat.Bc3,
                80 => TextureStorageFormat.Bc4,
                83 => TextureStorageFormat.Bc5,
                98 or 99 => TextureStorageFormat.Bc7,
                _ => throw new AssetImportException("DDS_BC_FORMAT", "$", $"Unsupported DXGI format {dxgi}.")
            };
            color = dxgi is 72 or 78 or 99 ? TextureColorSpace.Srgb : TextureColorSpace.Data;
            uint alpha = U32(data, 144);
            if (alpha is not (0 or 1 or 3)) throw new AssetImportException("DDS_ALPHA_UNSUPPORTED", "$");
            opaque = alpha == 3;
            position = 148;
        }
        else if (fourCc.SequenceEqual("DXT1"u8))
            format = (U32(data, 80) & 1) != 0 ? TextureStorageFormat.Bc1Rgba : TextureStorageFormat.Bc1Rgb;
        else if (fourCc.SequenceEqual("DXT5"u8)) format = TextureStorageFormat.Bc3;
        else if (fourCc.SequenceEqual("ATI1"u8) || fourCc.SequenceEqual("BC4U"u8)) format = TextureStorageFormat.Bc4;
        else if (fourCc.SequenceEqual("ATI2"u8) || fourCc.SequenceEqual("BC5U"u8)) format = TextureStorageFormat.Bc5;
        else throw new AssetImportException("DDS_BC_FORMAT", "$", "Expected DXT1, DXT5, BC4U, BC5U or supported DX10 BC.");
        var mips = new Mip[levels];
        for (int i = 0; i < levels; i++)
        {
            int size = Texture2DAsset.BlockMipBytes(format, Math.Max(1, width >> i), Math.Max(1, height >> i));
            if (size > data.Length - position) throw new AssetImportException("DDS_MIP_RANGE", $"mips[{i}]");
            mips[i] = new(position, size);
            position += size;
        }
        if (position != data.Length) throw new AssetImportException("DDS_TRAILING_DATA", "$");
        return new(width, height, format, color, mips, opaque);
    }

    private static (int Width, int Height, int Levels) Dimensions(uint width, uint height, uint levels, RenderBudgetPolicy? budget)
    {
        uint limit = budget is null ? 1024u : 4096u;
        if (width < 1 || height < 1 || width > limit || height > limit)
            throw new AssetImportException("TEXTURE_BLOCK_EXTENT", "$", $"Expected 1..{limit} per axis.");
        if (levels < 1 || levels > 1 + BitOperations.Log2(Math.Max(width, height)))
            throw new AssetImportException("TEXTURE_BLOCK_MIPS", "$");
        return ((int)width, (int)height, (int)levels);
    }

    private static Mip Range(ReadOnlySpan<byte> bytes, ulong offset, ulong length, int start, int alignment, string code)
    {
        if (offset < (ulong)start || offset > (ulong)bytes.Length || length > (ulong)bytes.Length - offset || offset % (uint)alignment != 0)
            throw new AssetImportException(code, "$");
        return new((int)offset, (int)length);
    }

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
    private static ulong U64(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);
}
