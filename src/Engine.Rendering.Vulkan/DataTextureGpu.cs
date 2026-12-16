using System.Diagnostics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class DataTextureGpu(RenderStorageBufferDefinition declaration, NativeBuffer? destination)
    {
        internal readonly RenderStorageBufferDefinition Declaration = declaration;
        internal NativeBuffer? Destination = destination;
        internal float[] Values = declaration.DataTexture!.Encoded is null
            ? MemoryMarshal.Cast<byte,float>(declaration.DataTexture.Payload).ToArray() : [];
        internal byte[]? Encoded = declaration.DataTexture!.Encoded;
        internal float[]? SubmittedValues;
        internal byte[]? SubmittedEncoded;
        internal readonly Dictionary<(ThreeImageStorage Storage, bool FlipRows), ThreeDataImage> Images = [];
#if SHADER_DEVELOPMENT_WORKER
        internal DataTextureGpu? BorrowedFrom;
#endif
        internal long Generation = 1;
        internal long SubmittedGeneration;

        internal void Commit()
        {
            SubmittedGeneration = Generation;
            if (Destination is not null) return;
            SubmittedValues = Values;
            SubmittedEncoded = Encoded;
        }
    }

    private readonly Dictionary<string, DataTextureGpu> _dataTexturesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DataTextureGpu> _dataTexturesByResource = new(StringComparer.Ordinal);
    private DataTextureGpu[] _dataTextures = [];
    private uint? _dataTextureUploadQuery;
    private double? _dataTextureUploadRecordMilliseconds;
    private readonly List<NativeBuffer> _dataTextureUploads = [];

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
        RenderDataTextureDefinition.ValidateValues(declaration.Extent.Width, declaration.Extent.Height, values, declaration.Format, data.ManualMips);
#if SHADER_DEVELOPMENT_WORKER
        if (BorrowsDataTexture(texture))
        {
            var encoded = texture.Encoded is null ? null : NumericTextureStorage.Encode(declaration.Extent.Width,
                declaration.Extent.Height, declaration.Format, declaration.MipFilter, values, data.ManualMips);
            bool equal = encoded is null ? MemoryMarshal.AsBytes(values).SequenceEqual(MemoryMarshal.AsBytes(texture.Values.AsSpan()))
                : encoded.AsSpan().SequenceEqual(texture.Encoded);
            if (equal) return;
            DetachDevelopmentDataTexture(texture);
        }
#endif
        if (texture.Encoded is not null)
            texture.Encoded = NumericTextureStorage.Encode(declaration.Extent.Width, declaration.Extent.Height, declaration.Format, declaration.MipFilter, values, data.ManualMips);
        else if (ReferenceEquals(texture.Values, texture.SubmittedValues))
            texture.Values = values.ToArray();
        else
            values.CopyTo(texture.Values);
        texture.Generation++;
    }

    private void CreateDataTextures(ColorPipelinePlan plan, ThreeTextureBindings bindings)
    {
        if (!plan.UsesDataTextures) return;
        foreach (var declaration in plan.Buffers)
        {
            if (declaration.DataTexture is null) continue;
            bool needsBuffer = bindings.BufferResources.Contains(declaration.Resource) || !bindings.ImageResources.Contains(declaration.Resource);
            if (!needsBuffer)
            {
                var settings = _pipelineSettings!;
                var extent = declaration.Extent.Resolve(settings.RenderWidth, settings.RenderHeight);
                ValidateEffectBufferDeviceLimits(extent, checked((ulong)declaration.Bytes(settings.RenderWidth, settings.RenderHeight)));
            }
            DataTextureGpu? retained = null;
#if SHADER_DEVELOPMENT_WORKER
            retained = BorrowDevelopmentDataTexture(declaration, needsBuffer, bindings.Layouts);
#endif
            NativeBuffer? destination = retained?.Destination;
            if (destination is not null) _pipelineBuffers.Add(declaration.Resource, destination);
            else if (needsBuffer)
            {
                AllocateEffectBuffer(declaration.Resource, 6, 4, declaration);
                destination = _pipelineBuffers[declaration.Resource];
            }
            var texture = new DataTextureGpu(declaration, destination);
#if SHADER_DEVELOPMENT_WORKER
            texture.BorrowedFrom = retained;
#endif
            if (retained is not null) texture.Commit();
            if (_resizeCandidate && _developmentDonor?._dataTexturesById.GetValueOrDefault(declaration.Id) is { } previous)
            {
                previous.Values.CopyTo(texture.Values, 0);
                texture.Encoded = previous.Encoded;
                texture.Generation = previous.Generation;
                if (destination is not null && ReferenceEquals(previous.Destination, destination))
                    texture.SubmittedGeneration = previous.SubmittedGeneration;
            }
            _dataTexturesById.Add(declaration.Id, texture);
            _dataTexturesByResource.Add(declaration.Resource, texture);
        }
        _dataTextures = _dataTexturesById.Values.ToArray();
    }

    private NativeBuffer StageDataTexture(ReadOnlySpan<byte> pixels)
    {
        var frame = _recordingGpuFrame;
        var upload = Buffer((ulong)pixels.Length, BufferUsageFlags.TransferSrcBit, recoverable: frame is not null);
        (frame?.RetainedUploads ?? _dataTextureUploads).Add(upload);
        WriteImmediate(upload, pixels);
        return upload;
    }

    private void RecordDataTextureCopies(QueryPool queries)
    {
        _dataTextureUploadRecordMilliseconds = null;
        uint? profileQuery = _gpuProfileActive ? _dataTextureUploadQuery : null;
        long? profileStart = null;
        bool intervalStarted = false;
        foreach (var texture in _dataTextures)
        {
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
            ReadOnlySpan<byte> pixels = texture.Encoded is { } encoded ? encoded : MemoryMarshal.AsBytes(texture.Values.AsSpan());
            NativeBuffer? staging = null;
            if (texture.Destination is { } destination)
            {
                staging = StageDataTexture(pixels);
                FiniteValidationBarrier(destination, PipelineStageFlags.AllCommandsBit, PipelineStageFlags.TransferBit,
                    AccessFlags.MemoryReadBit | AccessFlags.MemoryWriteBit, AccessFlags.TransferWriteBit);
                var copy = new BufferCopy(0, 0, staging.Bytes);
                _vk.CmdCopyBuffer(_command, staging.Handle, destination.Handle, 1, in copy);
                FiniteValidationBarrier(destination, PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit,
                    AccessFlags.TransferWriteBit, AccessFlags.MemoryReadBit);
            }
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
        foreach (var texture in _dataTextures) texture.Commit();
    }

    private void RetireDataTextureUploads()
    {
        foreach (var upload in _dataTextureUploads) Free(upload);
        _dataTextureUploads.Clear();
    }
}
