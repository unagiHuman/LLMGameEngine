using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class DataTextureGpu(RenderStorageBufferDefinition declaration, NativeBuffer destination, NativeBuffer staging)
    {
        internal readonly RenderStorageBufferDefinition Declaration = declaration;
        internal readonly NativeBuffer Destination = destination;
        internal readonly NativeBuffer Staging = staging;
        internal readonly float[] Values = declaration.DataTexture!.Encoded is null
            ? MemoryMarshal.Cast<byte,float>(declaration.DataTexture.Payload).ToArray() : [];
        internal byte[]? Encoded = declaration.DataTexture!.Encoded;
        internal readonly List<(ThreeImageSampler Layout, ThreeDataImage Image)> Images = [];
        internal readonly List<NativeBuffer> ImageStaging = [];
        internal long Generation = 1;
        internal long SubmittedGeneration;
    }

    private readonly Dictionary<string, DataTextureGpu> _dataTexturesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DataTextureGpu> _dataTexturesByResource = new(StringComparer.Ordinal);
    private DataTextureGpu[] _dataTextures = [];
    private uint? _dataTextureUploadQuery;
    private double? _dataTextureUploadRecordMilliseconds;

    /// <summary>Replace all texels from the renderer owner's Tick. Multiple updates before a frame use the last accepted values.
    /// The composition, sampler, dimensions and existing History remain unchanged.</summary>
    public void ReplaceDataTexture(string id, ReadOnlySpan<float> values, int? width = null, int? height = null,
        RenderBufferFormat? format = null, TextureFilter? filter = null, TextureAddress? address = null)
    {
        if (HasLocalSlots) CheckOwner();
        else Own();
        if (!_dataTexturesById.TryGetValue(id, out var texture))
            throw new RenderContractException("DATA_TEXTURE_ID", "No CPU data texture named " + id + ".");
        var declaration = texture.Declaration;
        var data = declaration.DataTexture!;
        if ((width ?? declaration.Extent.Width) != declaration.Extent.Width ||
            (height ?? declaration.Extent.Height) != declaration.Extent.Height ||
            (format ?? declaration.Format) != declaration.Format ||
            (filter ?? data.Filter) != data.Filter || (address ?? data.Address) != data.Address)
            throw new RenderContractException("DATA_TEXTURE_REPLACEMENT_LAYOUT", "Replacing texels requires the same extent, format, filter and address. Use TryApply to change the declaration.");
        RenderDataTextureDefinition.ValidateValues(declaration.Extent.Width, declaration.Extent.Height, values, declaration.Format);
        if (texture.Encoded is not null)
            texture.Encoded = NumericTextureStorage.Encode(declaration.Extent.Width, declaration.Extent.Height, declaration.Format, declaration.MipFilter, values);
        else
            values.CopyTo(texture.Values);
        texture.Generation++;
    }

    private void CreateDataTextures(ColorPipelinePlan plan)
    {
        if (!plan.UsesDataTextures) return;
        foreach (var declaration in plan.Buffers)
        {
            if (declaration.DataTexture is null) continue;
            AllocateEffectBuffer(declaration.Resource, 6, 4, declaration);
            var destination = _pipelineBuffers[declaration.Resource];
            var staging = Buffer(destination.Bytes, BufferUsageFlags.TransferSrcBit);
            var texture = new DataTextureGpu(declaration, destination, staging);
            if (_resizeCandidate && _developmentDonor?._dataTexturesById.GetValueOrDefault(declaration.Id) is { } previous)
            {
                previous.Values.CopyTo(texture.Values, 0);
                texture.Encoded = previous.Encoded;
                texture.Generation = previous.Generation;
                if (ReferenceEquals(previous.Destination, destination))
                    texture.SubmittedGeneration = previous.SubmittedGeneration;
            }
            _dataTexturesById.Add(declaration.Id, texture);
            _dataTexturesByResource.Add(declaration.Resource, texture);
        }
        _dataTextures = _dataTexturesById.Values.ToArray();
    }

    private NativeBuffer[] CreateDataTextureStaging()
    {
        if (_dataTextures.Length == 0) return [];
        var buffers = new NativeBuffer[_dataTextures.Length];
        try
        {
            for (int i = 0; i < buffers.Length; i++)
                buffers[i] = Buffer(_dataTextures[i].Destination.Bytes, BufferUsageFlags.TransferSrcBit);
            return buffers;
        }
        catch
        {
            if (!_poisoned)
                foreach (var buffer in buffers)
                    if (buffer is not null) Free(buffer);
            throw;
        }
    }

    private void RecordDataTextureCopies(QueryPool queries)
    {
        _dataTextureUploadRecordMilliseconds = null;
        uint? profileQuery = _gpuProfileActive ? _dataTextureUploadQuery : null;
        long? profileStart = null;
        bool intervalStarted = false;
        for (int i = 0; i < _dataTextures.Length; i++)
        {
            var texture = _dataTextures[i];
            if (texture.Generation == texture.SubmittedGeneration) continue;
            if (!intervalStarted && _recordingIntervalCommand is not null)
            {
                MarkGpuInterval("data-texture-upload-start");
                intervalStarted = true;
            }
            if (profileQuery is { } startQuery && profileStart is null)
            {
                profileStart = Stopwatch.GetTimestamp();
                _vk.CmdResetQueryPool(_command, queries, startQuery, 2);
                _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TopOfPipeBit, queries, startQuery);
            }
            // The synchronous renderer has waited above. An overlapped frame owns its staging slot
            // until its fence completes. The GPU destination is shared and ordered on the same queue.
            var staging = _recordingGpuFrame is { } frame
                ? frame.DataTextureStaging[i] ??= Buffer(texture.Destination.Bytes, BufferUsageFlags.TransferSrcBit, recoverable: true)
                : texture.Staging;
            ReadOnlySpan<byte> pixels = texture.Encoded is { } encoded ? encoded : MemoryMarshal.AsBytes(texture.Values.AsSpan());
            WriteImmediate(staging, pixels);
            FiniteValidationBarrier(texture.Destination, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
                AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, AccessFlags.TransferWriteBit);
            var copy = new BufferCopy(0, 0, staging.Bytes);
            _vk.CmdCopyBuffer(_command, staging.Handle, texture.Destination.Handle, 1, in copy);
            FiniteValidationBarrier(texture.Destination, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
                AccessFlags.TransferWriteBit, AccessFlags.MemoryReadBit);
            foreach (var upload in texture.ImageStaging) Free(upload);
            texture.ImageStaging.Clear();
            RecordThreeImageCopies(texture, staging, pixels);
        }
        if (intervalStarted) MarkGpuInterval("data-texture-upload-end");
        if (profileQuery is { } endQuery && profileStart is { } start)
        {
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, queries, endQuery + 1);
            _dataTextureUploadRecordMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
    }

    private void CommitDataTextureCopies()
    {
        foreach (var texture in _dataTextures) texture.SubmittedGeneration = texture.Generation;
    }
}
