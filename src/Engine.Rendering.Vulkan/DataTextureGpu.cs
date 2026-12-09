using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class DataTextureGpu(RenderStorageBufferDefinition declaration, NativeBuffer destination)
    {
        internal readonly RenderStorageBufferDefinition Declaration = declaration;
        internal NativeBuffer Destination = destination;
        internal NativeBuffer? Staging;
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
    private bool _initialTextureUploadsPending;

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
#if SHADER_DEVELOPMENT_WORKER
        if (_developmentBorrowedBuffers.Contains(texture.Destination))
        {
            var encoded = texture.Encoded is null ? null : NumericTextureStorage.Encode(declaration.Extent.Width,
                declaration.Extent.Height, declaration.Format, declaration.MipFilter, values);
            bool equal = encoded is null ? MemoryMarshal.AsBytes(values).SequenceEqual(MemoryMarshal.AsBytes(texture.Values.AsSpan()))
                : encoded.AsSpan().SequenceEqual(texture.Encoded);
            if (equal) return;
            DetachDevelopmentDataTexture(texture);
        }
#endif
        if (texture.Encoded is not null)
            texture.Encoded = NumericTextureStorage.Encode(declaration.Extent.Width, declaration.Extent.Height, declaration.Format, declaration.MipFilter, values);
        else
            values.CopyTo(texture.Values);
        texture.Generation++;
    }

    private void CreateDataTextures(ColorPipelinePlan plan, (string Resource, ThreeImageSampler Layout)[] layouts)
    {
        if (!plan.UsesDataTextures) return;
        foreach (var declaration in plan.Buffers)
        {
            if (declaration.DataTexture is null) continue;
            NativeBuffer? retained = null;
#if SHADER_DEVELOPMENT_WORKER
            retained = BorrowDevelopmentDataTexture(declaration, layouts);
#endif
            if (retained is null) AllocateEffectBuffer(declaration.Resource, 6, 4, declaration);
            else _pipelineBuffers.Add(declaration.Resource, retained);
            var destination = _pipelineBuffers[declaration.Resource];
            var texture = new DataTextureGpu(declaration, destination) { SubmittedGeneration = retained is null ? 0 : 1 };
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
            bool initial = texture.Generation == 1;
            NativeBuffer staging;
            if (_recordingGpuFrame is { } frame)
            {
                if (initial && frame.DataTextureStaging[i] is null)
                {
                    staging = Buffer(texture.Destination.Bytes, BufferUsageFlags.TransferSrcBit, recoverable: true,
                        memoryKind: RenderMemoryKind.FrameCopies);
                    frame.RetainedUploads.Add(staging);
                }
                else staging = frame.DataTextureStaging[i] ??= Buffer(texture.Destination.Bytes, BufferUsageFlags.TransferSrcBit, recoverable: true,
                    memoryKind: RenderMemoryKind.FrameCopies);
            }
            else
            {
                staging = texture.Staging ??= Buffer(texture.Destination.Bytes, BufferUsageFlags.TransferSrcBit);
                _initialTextureUploadsPending |= initial;
            }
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

    private void RetireInitialDataTextureStaging()
    {
        if (!_initialTextureUploadsPending) return;
        _initialTextureUploadsPending = false;
        foreach (var texture in _dataTextures)
        {
            if (texture.SubmittedGeneration != 1 || texture.Staging is not { } staging) continue;
            Free(staging);
            texture.Staging = null;
            foreach (var packed in texture.ImageStaging) Free(packed);
            texture.ImageStaging.Clear();
        }
    }
}
