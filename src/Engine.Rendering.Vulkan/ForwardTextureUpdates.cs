using System.Diagnostics;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Cost of one synchronous RGBA8 upload. CPU time includes the submission and fence wait.</summary>
public readonly record struct ForwardTextureUpload(int Bytes, long ImageAllocationBytes,
    long StagingAllocationBytes, double CpuMilliseconds, double? GpuMilliseconds);

public sealed unsafe partial class ForwardRenderer
{
    private NativeBuffer? _textureUpdateStaging;
    private QueryPool _textureUpdateQueries;

    /// <summary>Replace all pixels of an active material's single-level RGBA8 base map or named GLSL sampler.</summary>
    public ForwardTextureUpload UploadTextureRgba8(string materialId, ReadOnlySpan<byte> rgba, string? sampler = null)
        => UploadTextureRgba8(materialId, rgba, sampler, null);

    /// <summary>Replace a mip-zero rectangle. Rows are tightly packed in the same order as Texture2DAsset.</summary>
    public ForwardTextureUpload UploadTextureRgba8(string materialId, int x, int y, int width, int height,
        ReadOnlySpan<byte> rgba, string? sampler = null)
        => UploadTextureRgba8(materialId, rgba, sampler, (x, y, width, height));

    private ForwardTextureUpload UploadTextureRgba8(string materialId, ReadOnlySpan<byte> rgba,
        string? sampler, (int X, int Y, int Width, int Height)? region)
    {
        long start = Stopwatch.GetTimestamp();
        Own();
        if (IsDeferred || _recordingGpuFrame is not null || _splitSharedRecording)
            throw new RenderContractException("TEXTURE_UPDATE_FORWARD_REQUIRED");
        Wait();
        if (string.IsNullOrEmpty(materialId) || !_activeMaterialIds.Contains(materialId, StringComparer.Ordinal))
            throw new RenderContractException("TEXTURE_UPDATE_MATERIAL", $"Material '{materialId}' must belong to a completed frame.");
        var target = _materials[materialId];
        var image = sampler is null
            ? target.HasBaseTexture ? target.Image : null
            : target.ProgramImages.GetValueOrDefault(sampler);
        if (image is null)
            throw new RenderContractException("TEXTURE_UPDATE_BINDING", $"Material '{materialId}' has no binding '{sampler ?? "base map"}'.");
        if (image.MipLevels != 1 || image.Layers != 1 || image.Format is not (Format.R8G8B8A8Srgb or Format.R8G8B8A8Unorm))
            throw new RenderContractException("TEXTURE_UPDATE_FORMAT", "The binding must be a single-level RGBA8 2D image.");
        var (x, y, width, height) = region ?? (0, 0, (int)image.Width, (int)image.Height);
        if (x < 0 || y < 0 || width <= 0 || height <= 0 || (long)x + width > image.Width || (long)y + height > image.Height)
            throw new RenderContractException("TEXTURE_UPDATE_REGION");
        if (rgba.Length != (long)width * height * 4)
            throw new RenderContractException("TEXTURE_UPDATE_BYTES", "Supply exactly width × height × 4 tightly packed bytes.");
        if (sampler is null && target.BaseTextureOpaque)
            for (int alpha = 3; alpha < rgba.Length; alpha += 4)
                if (rgba[alpha] != 255)
                    throw new RenderContractException("TEXTURE_UPDATE_ALPHA", "The base map was declared opaque.");
        ActiveDeviceBudget?.ValidateInput(rgba.Length);

        if (_timestampBits > 0 && _textureUpdateQueries.Handle == 0)
        {
            var info = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = 2 };
            CandidateCheck(_vk.CreateQueryPool(_device, in info, null, out var queries), "CreateTextureUpdateQueries");
            _textureUpdateQueries = queries;
            Created();
        }
        if (_textureUpdateStaging is null || _textureUpdateStaging.Bytes < (ulong)rgba.Length)
        {
            // Keep the previous staging allocation until its replacement has passed the device budget.
            var staging = Buffer((ulong)rgba.Length, BufferUsageFlags.TransferSrcBit, recoverable: true);
            if (_textureUpdateStaging is not null) Free(_textureUpdateStaging);
            _textureUpdateStaging = staging;
        }
        Write(_textureUpdateStaging, rgba);
        Begin();
        if (_textureUpdateQueries.Handle != 0)
        {
            _vk.CmdResetQueryPool(_command, _textureUpdateQueries, 0, 2);
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TopOfPipeBit, _textureUpdateQueries, 0);
        }
        const PipelineStageFlags shaders = PipelineStageFlags.AllGraphicsBit;
        Transition(image, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferDstOptimal,
            shaders, PipelineStageFlags.TransferBit, AccessFlags.ShaderReadBit, AccessFlags.TransferWriteBit);
        var rectangle = new BufferImageCopy
        {
            ImageSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
            ImageOffset = new(x, y, 0),
            ImageExtent = new((uint)width, (uint)height, 1)
        };
        _vk.CmdCopyBufferToImage(_command, _textureUpdateStaging.Handle, image.Handle,
            ImageLayout.TransferDstOptimal, 1, in rectangle);
        Transition(image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, shaders, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        if (_textureUpdateQueries.Handle != 0)
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _textureUpdateQueries, 1);
        Submit();
        _preparedPreview = null;
        var elapsedGpu = ReadTextureUploadTiming();
        return new(rgba.Length, (long)image.Allocation, (long)_textureUpdateStaging.Allocation,
            Stopwatch.GetElapsedTime(start).TotalMilliseconds, elapsedGpu);
    }

    private double? ReadTextureUploadTiming()
    {
        if (_textureUpdateQueries.Handle == 0) return null;
        ulong* ticks = stackalloc ulong[2];
        var result = _vk.GetQueryPoolResults(_device, _textureUpdateQueries, 0, 2, 16, ticks, 8, QueryResultFlags.Result64Bit);
        if (result == Result.ErrorDeviceLost) Check(result, "TextureUpdateTiming");
        if (result != Result.Success) return null;
        ulong mask = _timestampBits == 64 ? ulong.MaxValue : (1UL << (int)_timestampBits) - 1;
        return ((ticks[1] - ticks[0]) & mask) * _timestampPeriod / 1_000_000.0;
    }
}
