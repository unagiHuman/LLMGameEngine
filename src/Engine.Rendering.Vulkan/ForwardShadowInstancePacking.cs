using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // A selection carries these spans across in-place updates only while every
    // batched caster stays in the same slot with the same row. The first row
    // still passes the normal tests. Resume the scan at the old end since a
    // neighbouring draw may now join the batch.
    private sealed class ShadowBatchRanges
    {
        private readonly record struct Range(int Count, ForwardMesh Mesh, ForwardRasterState Raster,
            bool Displaced, MaterialShaderPackage? Package);
        private readonly Dictionary<int, Range> ranges = [];
        private System.Numerics.Matrix4x4? projection;

        internal void SelectProjection(System.Numerics.Matrix4x4? next)
        {
            if (projection is not { } a || next is not { } b || !PreparedRenderWorld.SameProjection(a, b))
                ranges.Clear();
            projection = next;
        }

        internal int Count(int first, ForwardMesh mesh, ForwardMaterial material, MaterialShaderPackage? package)
            => ranges.TryGetValue(first, out var range) && ReferenceEquals(mesh, range.Mesh) &&
                range.Raster == material.RasterState && range.Displaced == material.CullWithVertexDisplacement &&
                ReferenceEquals(package, range.Package) ? range.Count : 1;

        internal void Remember(int first, int count, ForwardMesh mesh, ForwardMaterial material, MaterialShaderPackage? package)
            => ranges[first] = new(count, mesh, material.RasterState, material.CullWithVertexDisplacement, package);
    }

    private readonly record struct ShadowDrawRange(int First, int Count, bool Mirrored, string Program,
        BoundRetainedShadowCaster? RetainedShadow, int PackedFirst = -1);
    private readonly bool _profileMergeShadowInstances = GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_SHADOW_MERGE") == "1";

    private byte[] _shadowInstanceScratch = [];
    private readonly List<ShadowDrawRange> _packedShadowDraws = [];
    private int _profileShadowPackReuses;

    private sealed record ShadowPackingReceipt(WeakReference<byte[]> Source, ShadowDrawRange[] Selection, ShadowDrawRange[] Packed)
    {
        internal bool Matches(byte[] source, List<ShadowDrawRange> selection) =>
            Source.TryGetTarget(out var payload) && ReferenceEquals(payload, source) &&
            Selection.AsSpan().SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(selection));
    }

    private readonly record struct ShadowProgramBinding(Pipeline Pipeline, PipelineLayout Layout, uint SetCount,
        DescriptorSet Frame, DescriptorSet BaseTexture, DescriptorSet Program);

    private ShadowProgramBinding ResolveShadowProgramBinding(MaterialTarget material, DescriptorSet frame, ForwardRasterState raster, bool mirrored)
    {
        var program = material.Program;
        if (program is not null && UsesForwardVertexAttributes(program.Package)) frame = AttributeFrame(frame);
        bool masked = program?.Package.Manifest.MaskedShadowVersion == 1 ||
            program is null && _defaultMaterialPackage is { } package && MaterialShaderAuthoring.IsGlslDiscard(package.Fragment);
        uint count = program?.Bound == true ? 3u : masked ? 2u : 1u;
        return new(RasterPipeline(program?.Shadow ?? _shadowPipeline, raster, shadow: true, mirrored: mirrored),
            program?.Layout ?? _pipelineLayout, count, frame, count >= 2 ? material.Set : default,
            count == 3 ? material.ProgramSet : default);
    }

    private void BindShadowProgram(ShadowProgramBinding binding)
    {
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Graphics, binding.Pipeline);
        DescriptorSet* sets = stackalloc DescriptorSet[3] { binding.Frame, binding.BaseTexture, binding.Program };
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Graphics, binding.Layout, 0, binding.SetCount, sets, 0, null);
    }

    private IReadOnlyList<ShadowDrawRange> CompactShadowDrawRanges(ShadowTarget target, List<ForwardInstance> instances,
        List<ShadowDrawRange> draws, bool retained)
    {
        // A changed visibility result or source upload invalidates these spans. The cached
        // layout carries no material or instance references and never owns the source bytes.
        byte[]? source = retained && !_fullFrameValidation ? _uploadedInstancePayload : null;
        if (source is not null && target.MergedInstances is not null &&
            target.PackedRanges is { } previous && previous.Matches(source, draws))
        {
            if (_gpuProfileFramePreparation) _profileShadowPackReuses++;
            return previous.Packed;
        }
        target.PackedRanges = null;
        if (draws.Count < 2) return draws;
        _packedShadowDraws.Clear();
        try
        {
            if (!PackShadowDrawRanges(target, instances, draws)) return draws;
            if (source is null) return _packedShadowDraws;
            PinPackingPayload(source);
            var receipt = new ShadowPackingReceipt(new(source), draws.ToArray(), _packedShadowDraws.ToArray());
            target.PackedRanges = receipt;
            return receipt.Packed;
        }
        catch (RenderContractException error) when (ShadowOptionalAllocationUnavailable(error)) { return draws; }
    }

    private static bool ShadowOptionalAllocationUnavailable(RenderContractException error) =>
        error.Code is "DEVICE_BUDGET_MEMORY" or "DEVICE_BUDGET_HEAP" or "DEVICE_MEMORY_ALLOCATION_COUNT" or "DEVICE_BUDGET_HOST_STAGING" ||
        error.Code.StartsWith("RELOAD_PIPELINE_CREATE:", StringComparison.Ordinal) &&
        (error.Code.EndsWith(":ErrorOutOfDeviceMemory", StringComparison.Ordinal) ||
         error.Code.EndsWith(":ErrorOutOfHostMemory", StringComparison.Ordinal) ||
         error.Code.EndsWith(":ErrorTooManyObjects", StringComparison.Ordinal));

    private bool PackShadowDrawRanges(ShadowTarget target, List<ForwardInstance> instances, List<ShadowDrawRange> draws)
    {
        const int stride = 160;
        byte[] source = _uploadedInstancePayload ?? _instanceBytes;
        int packedRows = 0;
        for (int first = 0; first < draws.Count;)
        {
            ShadowDrawRange draw = draws[first];
            var instance = instances[draw.First];
            int end = first + 1, count = draw.Count;
            while (end < draws.Count)
            {
                ShadowDrawRange next = draws[end];
                var other = instances[next.First];
                if (other.MeshIndex != instance.MeshIndex || other.MaterialIndex != instance.MaterialIndex ||
                    other.RetainedShadow != instance.RetainedShadow || next.Mirrored != draw.Mirrored) break;
                count += next.Count;
                end++;
            }

            // A single existing draw can continue to use the original vertex input.
            if (end > first + 1)
            {
                int required = checked((packedRows + count) * stride);
                if (required > _shadowInstanceScratch.Length)
                {
                    int bytes = checked(instances.Count * stride);
                    var replacement = new byte[bytes];
                    _shadowInstanceScratch.AsSpan(0, packedRows * stride).CopyTo(replacement);
                    BudgetHostStagingDelta(bytes - _shadowInstanceScratch.Length);
                    _shadowInstanceScratch = replacement;
                }
                draw = draw with { Count = count, PackedFirst = packedRows };
                for (int i = first; i < end; i++)
                {
                    ShadowDrawRange range = draws[i];
                    source.AsSpan(range.First * stride, range.Count * stride).CopyTo(_shadowInstanceScratch.AsSpan(packedRows * stride));
                    packedRows += range.Count;
                }
            }
            _packedShadowDraws.Add(draw);
            first = end;
        }
        if (packedRows == 0) return false;

        // Shadow maps in the same submission need distinct buffers. The Forward GPU1
        // path has completed the previous fence before recording or replacing a buffer.
        int uploadBytes = checked(packedRows * stride);
        var buffer = target.MergedInstances;
        if (buffer is null || buffer.Bytes < (ulong)uploadBytes)
        {
            var replacement = Buffer((ulong)uploadBytes, BufferUsageFlags.VertexBufferBit, BufferMemoryRole.PreferLocalMapped, recoverable: true);
            if (buffer is not null)
            {
                if (RecordingLocalFrame) DrainBeforeSceneSnapshotChange();
                Free(buffer);
            }
            target.MergedInstances = buffer = replacement;
        }
        Write(buffer, _shadowInstanceScratch.AsSpan(0, uploadBytes));
        return true;
    }
}
