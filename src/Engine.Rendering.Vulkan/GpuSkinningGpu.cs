using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record GpuSkinningObservation(int Meshes, int PreviousPoses, long PaletteUploadBytes, double? GpuMilliseconds)
{
    public int MorphMeshes { get; init; }
    public long MorphWeightUploadBytes { get; init; }
}

public sealed unsafe partial class ForwardRenderer
{
    private sealed class GpuSkinTarget(ForwardMesh source, MeshTarget mesh)
    {
        internal RenderGpuSkinning? Binding { get; } = source.GpuSkinning;
        internal RenderGpuMorph? MorphBinding { get; } = source.GpuMorph;
        internal int VertexCount { get; } = source.Vertices.Length;
        internal bool SameBinding(ForwardMesh input) =>
            (Binding is null ? input.GpuSkinning is null : input.GpuSkinning is { } skin && Binding.SameBinding(skin)) &&
            (MorphBinding is null ? input.GpuMorph is null : input.GpuMorph is { } morph && MorphBinding.SameBinding(morph));
        internal MeshTarget Mesh { get; } = mesh;
        internal string MeshHash { get; } = mesh.Hash;
        internal NativeBuffer? BindPose, Influences, Palettes, Vertices, Tangents, Previous;
        internal DescriptorPool Pool;
        internal DescriptorSet Set;
        internal RenderGpuSkinning? Current, Completed;
        internal RenderGpuMorph? CurrentMorph, CompletedMorph;
        internal bool PreviousValid;
    }

    private readonly Dictionary<string, GpuSkinTarget> _gpuSkins = new(StringComparer.Ordinal);
    private readonly List<GpuSkinTarget> _gpuSkinQuarantine = [];
    private DescriptorSetLayout _gpuSkinDescriptorLayout;
    private PipelineLayout _gpuSkinLayout;
    private Pipeline _gpuSkinPipeline;
    private QueryPool _gpuSkinQueries;
    private NativeBuffer? _gpuSkinInvalid;
    private GpuSkinningObservation? _gpuSkinObservation;
    private bool _gpuSkinOutputsValid;

    public GpuSkinningObservation? InspectGpuSkinning() { Own(); return _gpuSkinObservation; }

    // Local slots may read the same validated vertex buffers concurrently. The retained
    // mesh owns its immutable pose and bind streams. A new pose, replacement or removal
    // must first drain every reader and pass the ordinary synchronous GPU checks.
    private bool CanShareLocalGeometry(ForwardScene scene)
    {
        if (_gpuSkins.Count == 0)
            return !Array.Exists(scene.Meshes, mesh => mesh.UsesGpuDeformation || mesh.FixedTopologyMotion);
        if (!_gpuSkinOutputsValid || scene.RetainedVersion is null || _usesMotion || UsesForwardTaa ||
            scene.GpuGrassWindTick is not null || scene.LodCrossfadeEnabled)
            return false;
        // A split draw still pending at admission is completed by the presenter
        // before local recording. Recheck the accepted pose at that point.
        bool pending = _pendingSharedFrame is { Completed: false };
        int matched = 0;
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.FixedTopologyMotion) return false;
            if (!mesh.UsesGpuDeformation) continue;
            if (!_gpuSkins.TryGetValue(mesh.Id, out var target) ||
                !_meshes.TryGetValue(mesh.Id, out var native) || !ReferenceEquals(target.Mesh, native) ||
                !ReferenceEquals(native.OwnedSource, mesh) || target.MeshHash != native.Hash ||
                !ReferenceEquals(target.Current, mesh.GpuSkinning) ||
                !ReferenceEquals(target.CurrentMorph, mesh.GpuMorph) || target.PreviousValid ||
                !pending && (!ReferenceEquals(target.Completed, target.Current) ||
                    !ReferenceEquals(target.CompletedMorph, target.CurrentMorph)))
                return false;
            matched++;
        }
        return matched == _gpuSkins.Count;
    }

    private void PrepareGpuSkinning(ForwardFrameInput input, RenderMotionFrame? motion = null, RenderMotionTable? table = null)
    {
        var scene = input.Scene;
        _gpuSkinObservation = null;
        if (_gpuSkins.Count == 0 && !Array.Exists(scene.Meshes, mesh => mesh.UsesGpuDeformation)) return;
        PrepareDeformedSkinning(input, motion, table);
    }

    private void PrepareDeformedSkinning(ForwardFrameInput input, RenderMotionFrame? motion, RenderMotionTable? table)
    {
        var scene = input.Scene;
        if (RecordingLocalFrame && motion is null && CanShareLocalGeometry(scene))
        {
            _gpuSkinObservation = new(_gpuSkins.Count, 0, 0, null)
            {
                MorphMeshes = _gpuSkins.Values.Count(target => target.CurrentMorph is not null)
            };
            return;
        }
        var meshes = scene.Meshes.Where(mesh => mesh.UsesGpuDeformation).ToArray();
        if (_recordingGpuFrame is not null || _splitSharedRecording)
            throw new RenderContractException("GPU_SKIN_COMPLETED_OWNER_REQUIRED");
        // A rejected dispatch can overwrite the buffers even though Completed still
        // identifies the previous pose. Only a successful readback restores the proof.
        _gpuSkinOutputsValid = false;
        foreach (string id in _gpuSkins.Keys.Where(id => !meshes.Any(mesh => mesh.Id == id)).ToArray())
        {
            DestroyGpuSkinTarget(_gpuSkins[id]);
            _gpuSkins.Remove(id);
        }
        if (meshes.Length == 0) return;
        if (UsesForwardTaa)
            throw new RenderContractException("GPU_SKIN_MOTION_LAYOUT_REQUIRED",
                $"Forward TAA cannot reproject GPU skinning or morph motion on mesh '{meshes[0].Id}'. " +
                "In game-three keep TemporalAntialiasing unset and use WebGLRenderer antialias (FXAA or MSAA). " +
                "Previous deformed positions require the deferred deformation motion layout.");
        if (_usesMotion &&
            (motion is null || _pipelinePaths?.ColorPipeline?.Deferred?.Layout.UsesDeformationMotion != true))
            throw new RenderContractException("GPU_SKIN_MOTION_LAYOUT_REQUIRED", "Use the deferred deformation motion layout and its previous-world input.");
        foreach (var mesh in meshes)
        {
            if (_geometryStreams.ContainsKey(mesh.Id) || scene.GpuGrassWindTick is not null || scene.LodCrossfadeEnabled)
                throw new RenderContractException("GPU_SKIN_GEOMETRY_CONFLICT", mesh.Id);
            // Only deformation motion constrains the draws. A palette update alone
            // does not need to search the instance table for each skinned mesh.
            if (motion is null) continue;
            int meshIndex = Array.IndexOf(scene.Meshes, mesh);
            var draws = scene.Instances.Where(instance => instance.MeshIndex == meshIndex).ToArray();
            // Every Forward draw reads the deformed vertices at binding 0, so material programs see the moved mesh.
            // The motion route still needs the standard deformation-motion vertex layout.
            if (draws.Any(draw => scene.Materials[draw.MaterialIndex].ProgramBinding is not null))
                throw new RenderContractException("GPU_SKIN_MATERIAL_PROGRAM_UNSUPPORTED", mesh.Id);
            if (draws.Length != 1 || draws[0].World != Matrix4x4.Identity ||
                scene.Materials[draws[0].MaterialIndex].Blend != ForwardMaterialBlend.Opaque)
                throw new RenderContractException("GPU_SKIN_MOTION_INSTANCE", "Motion requires one opaque identity-world instance per skin.");
        }
        EnsureGpuSkinPipeline();
        long uploaded = 0, weightUploaded = 0;
        int morphMeshes = 0;
        int previousPoses = 0;
        foreach (var mesh in meshes)
        {
            var binding = mesh.GpuSkinning;
            var morph = mesh.GpuMorph;
            var native = _meshes[mesh.Id];
            if (!_gpuSkins.TryGetValue(mesh.Id, out var target) || !target.SameBinding(mesh) ||
                !ReferenceEquals(target.Mesh, native) || target.MeshHash != native.Hash)
            {
                var replacement = CreateGpuSkinTarget(mesh, native);
                if (target is not null) DestroyGpuSkinTarget(target);
                _gpuSkins[mesh.Id] = target = replacement;
            }
            target.Current = binding;
            target.CurrentMorph = morph;
            target.PreviousValid = (target.Completed is not null || target.CompletedMorph is not null) &&
                table?.Valid == true && SkinMotionMatches(scene, mesh, motion!);
            int paletteBytes = 0;
            if (binding is not null)
            {
                paletteBytes = binding.PaletteBytes.Length;
                Write(target.Palettes!, binding.PaletteBytes);
                uploaded += paletteBytes;
                if (target.PreviousValid)
                {
                    Write(target.Palettes!, target.Completed!.PaletteBytes, (ulong)paletteBytes);
                    uploaded += paletteBytes;
                }
            }
            if (morph is not null)
            {
                morphMeshes++;
                int weightBytes = morph.WeightBytes.Length;
                ulong weightOffset = (ulong)paletteBytes * 2;
                Write(target.Palettes!, morph.WeightBytes, weightOffset);
                weightUploaded += weightBytes;
                if (target.PreviousValid)
                {
                    Write(target.Palettes!, target.CompletedMorph!.WeightBytes, weightOffset + (ulong)weightBytes);
                    weightUploaded += weightBytes;
                }
            }
            if (target.PreviousValid) previousPoses++;
        }

        Write(_gpuSkinInvalid!, new byte[4]);
        Begin();
        if (_gpuSkinQueries.Handle != 0)
        {
            _vk.CmdResetQueryPool(_command, _gpuSkinQueries, 0, 2);
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.TopOfPipeBit, _gpuSkinQueries, 0);
        }
        _vk.CmdBindPipeline(_command, PipelineBindPoint.Compute, _gpuSkinPipeline);
        foreach (var target in _gpuSkins.Values) RecordGpuSkinning(target);
        FiniteValidationBarrier(_gpuSkinInvalid!, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.HostBit,
            AccessFlags.ShaderWriteBit, AccessFlags.HostReadBit);
        if (_gpuSkinQueries.Handle != 0)
            _vk.CmdWriteTimestamp(_command, PipelineStageFlags.BottomOfPipeBit, _gpuSkinQueries, 1);
        Submit();
        if (BitConverter.ToUInt32(ReadPipelineBuffer(_gpuSkinInvalid!, 4)) != 0)
            throw new RenderContractException("GPU_SKIN_POSE_INVALID", "GPU deformation produced a singular transform, invalid normal or nonfinite vertex.");
        _gpuSkinOutputsValid = true;
        _gpuSkinObservation = new(meshes.Length, previousPoses, uploaded, ReadGpuSkinTiming())
        {
            MorphMeshes = morphMeshes,
            MorphWeightUploadBytes = weightUploaded
        };
    }

    private bool SkinMotionMatches(ForwardScene scene, ForwardMesh mesh, RenderMotionFrame frame)
    {
        var draw = scene.Instances.Single(instance => scene.Meshes[instance.MeshIndex].Id == mesh.Id);
        var current = frame.Objects.Single(value => value.ObjectId == draw.ObjectId);
        var previous = _motionPrevious?.Objects.SingleOrDefault(value => value.ObjectId == draw.ObjectId);
        return previous is not null && current.SourceEntityId == previous.SourceEntityId &&
            current.MotionIdentity == previous.MotionIdentity && current.MeshHash == previous.MeshHash &&
            current.VertexHash == previous.VertexHash && previous.World == Matrix4x4.Identity;
    }

    private void CommitGpuSkinning()
    {
        foreach (var target in _gpuSkins.Values)
        {
            target.Completed = target.Current;
            target.CompletedMorph = target.CurrentMorph;
        }
    }

    private void EnsureGpuSkinPipeline()
    {
        if (_gpuSkinPipeline.Handle != 0) return;
        _vk.GetPhysicalDeviceProperties(_physical, out var properties);
        var limits = properties.Limits;
        if (limits.MaxPerStageDescriptorStorageBuffers < 7 || limits.MaxDescriptorSetStorageBuffers < 7 ||
            limits.MaxComputeWorkGroupInvocations < 64 || limits.MaxComputeWorkGroupSize[0] < 64)
            throw new RenderContractException("GPU_SKIN_DEVICE_LIMIT");
        string path = Path.Combine(_forwardShaderDirectory, "gpu-skinning.comp.spv");
        if (!File.Exists(path)) throw new RenderContractException("GPU_SKIN_SHADER_MISSING", path);
        var shader = SpirvAsset.Read(path, 5);
        try
        {
            var bindings = stackalloc DescriptorSetLayoutBinding[7];
            for (uint i = 0; i < 7; i++) bindings[i] = new(i, DescriptorType.StorageBuffer, 1, ShaderStageFlags.ComputeBit);
            var descriptorInfo = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 7, PBindings = bindings };
            Check(CreateBudgetDescriptorSetLayout(_device, in descriptorInfo, null, out _gpuSkinDescriptorLayout), "CreateGpuSkinDescriptorLayout");
            Created();
            DescriptorSetLayout descriptor = _gpuSkinDescriptorLayout;
            var range = new PushConstantRange(ShaderStageFlags.ComputeBit, 0, 20);
            var layout = new PipelineLayoutCreateInfo { SType = StructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &descriptor, PushConstantRangeCount = 1, PPushConstantRanges = &range };
            Check(CreateBudgetPipelineLayout(_device, in layout, null, out _gpuSkinLayout), "CreateGpuSkinLayout");
            Created();
            _gpuSkinPipeline = ComputePipeline(shader, _gpuSkinLayout);
            _gpuSkinInvalid = Buffer(4, BufferUsageFlags.StorageBufferBit);
            if (_timestampBits == 0) return;
            var query = new QueryPoolCreateInfo { SType = StructureType.QueryPoolCreateInfo, QueryType = QueryType.Timestamp, QueryCount = 2 };
            Check(_vk.CreateQueryPool(_device, in query, null, out _gpuSkinQueries), "CreateGpuSkinQueryPool");
            Created();
        }
        catch
        {
            if (!_poisoned) DestroyGpuSkinning();
            throw;
        }
    }

    private GpuSkinTarget CreateGpuSkinTarget(ForwardMesh mesh, MeshTarget native)
    {
        var target = new GpuSkinTarget(mesh, native);
        var binding = mesh.GpuSkinning;
        var morph = mesh.GpuMorph;
        int influenceBytes = binding is null ? 0 : binding.InfluenceBytes.Length;
        int deltaBytes = morph is null ? 0 : morph.DeltaBytes.Length;
        int paletteBytes = binding is null ? 0 : binding.PaletteBytes.Length;
        int weightBytes = morph is null ? 0 : morph.WeightBytes.Length;
        var vertices = MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());
        var tangents = MemoryMarshal.AsBytes(mesh.TangentData);
        ulong bindBytes = (ulong)vertices.Length + (ulong)tangents.Length;
        ulong inputBytes = (ulong)influenceBytes + (ulong)deltaBytes;
        _vk.GetPhysicalDeviceProperties(_physical, out var properties);
        if (((ulong)target.VertexCount + 63) / 64 > properties.Limits.MaxComputeWorkGroupCount[0] ||
            bindBytes > properties.Limits.MaxStorageBufferRange || inputBytes > properties.Limits.MaxStorageBufferRange ||
            ((ulong)paletteBytes + (ulong)weightBytes) * 2 > properties.Limits.MaxStorageBufferRange)
            throw new RenderContractException("GPU_SKIN_DEVICE_LIMIT",
                $"{mesh.Id}: vertices={target.VertexCount}, groups limit={properties.Limits.MaxComputeWorkGroupCount[0]}, " +
                $"bindPose={bindBytes}, influences+deltas={inputBytes}, double palette+weights={2L * (paletteBytes + (long)weightBytes)}, maxStorageBufferRange={properties.Limits.MaxStorageBufferRange}.");
        var storage = BufferUsageFlags.StorageBufferBit;
        var output = storage | BufferUsageFlags.VertexBufferBit;
        try
        {
            target.BindPose = Buffer(bindBytes, storage);
            Write(target.BindPose, vertices);
            if (!tangents.IsEmpty) Write(target.BindPose, tangents, (ulong)vertices.Length);
            target.Influences = Buffer(inputBytes, storage);
            if (binding is not null) Write(target.Influences, binding.InfluenceBytes);
            if (morph is not null) Write(target.Influences, morph.DeltaBytes, (ulong)influenceBytes);
            target.Palettes = Buffer(((ulong)paletteBytes + (ulong)weightBytes) * 2, storage);
            target.Vertices = Buffer((ulong)vertices.Length, output, BufferMemoryRole.GpuStorage);
            if (!tangents.IsEmpty) target.Tangents = Buffer((ulong)tangents.Length, output, BufferMemoryRole.GpuStorage);
            target.Previous = Buffer((ulong)target.VertexCount * 16, output, BufferMemoryRole.GpuStorage);
            var size = new DescriptorPoolSize(DescriptorType.StorageBuffer, 7);
            var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 1, PPoolSizes = &size };
            Check(CreateBudgetDescriptorPool(_device, in pool, null, out target.Pool), "CreateGpuSkinPool");
            Created();
            var descriptor = _gpuSkinDescriptorLayout;
            var allocation = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &descriptor };
            Check(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocateGpuSkinSet");
            Created();
            NativeBuffer[] buffers = [target.BindPose, target.Influences, target.Palettes, target.Vertices,
                target.Tangents ?? target.Vertices, target.Previous, _gpuSkinInvalid!];
            var infos = stackalloc DescriptorBufferInfo[7];
            var writes = stackalloc WriteDescriptorSet[7];
            for (uint i = 0; i < 7; i++)
            {
                infos[i] = new(buffers[i].Handle, 0, buffers[i].Bytes);
                writes[i] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = i,
                    DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &infos[i] };
            }
            _vk.UpdateDescriptorSets(_device, 7, writes, 0, null);
            return target;
        }
        catch
        {
            if (!_poisoned) DestroyGpuSkinTarget(target);
            else _gpuSkinQuarantine.Add(target);
            throw;
        }
    }

    private void RecordGpuSkinning(GpuSkinTarget target)
    {
        uint count = (uint)target.VertexCount;
        uint* push = stackalloc uint[5] { count, (uint)(target.Current?.JointCount ?? 0),
            target.Tangents is null ? 0u : 1u, target.PreviousValid ? 1u : 0u, (uint)(target.CurrentMorph?.TargetCount ?? 0) };
        var set = target.Set;
        _vk.CmdBindDescriptorSets(_command, PipelineBindPoint.Compute, _gpuSkinLayout, 0, 1, in set, 0, null);
        _vk.CmdPushConstants(_command, _gpuSkinLayout, ShaderStageFlags.ComputeBit, 0, 20, push);
        BudgetDispatch(_command, (count + 63) / 64, 1, 1);
        SkinVertexBarrier(target.Vertices!);
        SkinVertexBarrier(target.Previous!);
        if (target.Tangents is not null) SkinVertexBarrier(target.Tangents);
    }

    private void SkinVertexBarrier(NativeBuffer buffer) =>
        FiniteValidationBarrier(buffer, PipelineStageFlags.ComputeShaderBit, PipelineStageFlags.VertexInputBit,
            AccessFlags.ShaderWriteBit, AccessFlags.VertexAttributeReadBit);

    private double? ReadGpuSkinTiming()
    {
        if (_gpuSkinQueries.Handle == 0) return null;
        ulong* ticks = stackalloc ulong[2];
        var result = _vk.GetQueryPoolResults(_device, _gpuSkinQueries, 0, 2, 16, ticks, 8, QueryResultFlags.Result64Bit);
        if (result == Result.ErrorDeviceLost) Check(result, "GpuSkinTiming");
        if (result != Result.Success) return null;
        ulong mask = _timestampBits == 64 ? ulong.MaxValue : (1UL << (int)_timestampBits) - 1;
        return ((ticks[1] - ticks[0]) & mask) * _timestampPeriod / 1_000_000.0;
    }

    private void DestroyGpuSkinTarget(GpuSkinTarget target)
    {
        if (target.Pool.Handle != 0) { _vk.DestroyDescriptorPool(_device, target.Pool, null); Destroyed(); }
        if (target.Set.Handle != 0) Destroyed();
        foreach (var buffer in new[] { target.BindPose, target.Influences, target.Palettes, target.Vertices, target.Tangents, target.Previous })
            if (buffer is not null) Free(buffer);
    }

    private void DestroyGpuSkinning()
    {
        foreach (var target in _gpuSkins.Values) DestroyGpuSkinTarget(target);
        _gpuSkins.Clear();
        foreach (var target in _gpuSkinQuarantine) DestroyGpuSkinTarget(target);
        _gpuSkinQuarantine.Clear();
        if (_gpuSkinInvalid is not null) { Free(_gpuSkinInvalid); _gpuSkinInvalid = null; }
        if (_gpuSkinQueries.Handle != 0) { _vk.DestroyQueryPool(_device, _gpuSkinQueries, null); Destroyed(); _gpuSkinQueries = default; }
        FreePipeline(_gpuSkinPipeline); _gpuSkinPipeline = default;
        if (_gpuSkinLayout.Handle != 0) { _vk.DestroyPipelineLayout(_device, _gpuSkinLayout, null); Destroyed(); _gpuSkinLayout = default; }
        if (_gpuSkinDescriptorLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _gpuSkinDescriptorLayout, null); Destroyed(); _gpuSkinDescriptorLayout = default; }
    }
}
