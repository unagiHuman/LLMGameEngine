using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AttributeOffsets(uint Vertex, uint Instance, uint Color);

    private sealed record ForwardAttributeLayout(MaterialAttribute[] Vertex, MaterialAttribute[] Instance, bool Color);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MaterialShaderPackage, ForwardAttributeLayout> _attributeLayouts = new();
    private static readonly ForwardAttributeLayout StandardColorLayout = new([], [], true);
    private readonly record struct RetainedAttributeValidation(ForwardScene Scene, ForwardAttributeLayout?[] Layouts, int Bytes);
    private readonly record struct RetainedAttributeUpload(ForwardScene Scene, ForwardAttributeLayout?[] Layouts,
        AttributeOffsets[] Offsets, Vector4[] Values);

    private DescriptorSetLayout _attributeFrameLayout;
    private DescriptorPool _attributeFramePool;
    private readonly Dictionary<ulong, DescriptorSet> _attributeFrameSets = [];
    private readonly Dictionary<ulong, DescriptorSet> _localShadowAttributeSets = [];
    private NativeBuffer? _attributeStorage;
    // Only the first _uploadedAttributeCount entries are uploaded values; the array may be longer.
    private Vector4[] _uploadedAttributeStorage = [];
    private int _uploadedAttributeCount;
    // Kept between frames: with many vertex attributes a new list every frame is megabytes of garbage.
    private readonly List<Vector4> _attributeValues = [];
    private AttributeOffsets[] _activeAttributeOffsets = [];
    private RetainedAttributeValidation? _retainedViewAttributeValidation;
    private RetainedAttributeUpload? _retainedViewAttributeUpload;
    private (object Order, AttributeOffsets[] Source)? _sharedAttributeOrder;
#if SHADER_DEVELOPMENT_WORKER
    private uint[] _developmentAttributePackingOrder = [];
#endif

    private static bool SameVertexStreams(ForwardMesh mesh, MeshTarget target)
        => target.VertexStreams is { } older ? older.SameVertexStreams(mesh) : !mesh.HasVertexStreams;

    // A program cooked on another device can use more interface locations than this one has.
    private void CheckVaryingLimits()
    {
        if (_materialProgramLibrary is null) return;
        foreach (var package in _materialProgramLibrary.Packages)
        {
            int needed = ShaderGlslVaryings.FirstLocation + package.Fragment.GlslVaryings.Length + 1;
            if (package.Fragment.GlslVaryings.Length > ShaderGlslVaryings.MaximumCount && needed > _deviceLimits.MaxVaryingVectors)
                throw new RenderContractException("MATERIAL_GLSL_VARYING_CAPACITY",
                    $"Program '{package.Fragment.EntryPoint}' needs {needed} interface locations; this device has {_deviceLimits.MaxVaryingVectors}.");
        }
    }

    private bool StandardVertexColors(ForwardMaterial material)
        => material.VertexColors && HasStandardEnvironmentSurface(material);

    private static bool UsesForwardVertexAttributes(MaterialShaderPackage package)
        => package.UsesVertexAttributes;

    private ForwardAttributeLayout?[] SceneAttributeLayouts(ForwardScene scene)
    {
        if (_materialProgramLibrary?.Packages.Any(UsesForwardVertexAttributes) != true &&
            !scene.Materials.Any(material => material.VertexColors))
            return [];
        var layouts = new ForwardAttributeLayout?[scene.Materials.Length];
        for (int i = 0; i < layouts.Length; i++)
        {
            var material = scene.Materials[i];
            if (StandardVertexColors(material))
            {
                layouts[i] = StandardColorLayout;
                continue;
            }
            var binding = DeclaredMaterialBinding(material);
            var package = binding is null ? _defaultMaterialPackage : _materialProgramLibrary?.FindPackage(binding.ProgramId);
            if (package is null || !UsesForwardVertexAttributes(package))
            {
                if (material.VertexColors)
                    throw new RenderContractException("MATERIAL_VERTEX_COLOR_PROGRAM",
                        $"Material '{material.Id}' enables vertex colors but its authored program does not read color or vColor.");
                continue;
            }
            _attributeLayouts.TryGetValue(package, out var layout);
            bool color = layout?.Color ?? (MaterialAttributeInputs.ReadVertexColor(package.Vertex) ||
                MaterialAttributeInputs.ReadFragmentColor(package.Fragment));
            if (material.VertexColors && !color)
                throw new RenderContractException("MATERIAL_VERTEX_COLOR_PROGRAM",
                    $"Material '{material.Id}' enables vertex colors but its authored program does not read color or vColor.");
            if (layout is null)
            {
                var inputs = MaterialAttributeInputs.For(package.Vertex);
                if (inputs.Length > _deviceLimits.MaxVertexInputAttributes)
                    throw new RenderContractException("MATERIAL_ATTRIBUTE_CAPACITY",
                        $"Material '{material.Id}' needs {inputs.Length} named attributes, maxVertexInputAttributes={_deviceLimits.MaxVertexInputAttributes}.");
                layout = new(inputs.Where(attribute => !attribute.PerInstance).ToArray(),
                    inputs.Where(attribute => attribute.PerInstance).ToArray(), color);
                _attributeLayouts.Add(package, layout);
            }
            layouts[i] = layout;
        }
        return layouts;
    }

    private int ValidateForwardAttributeInputs(ForwardScene scene, ForwardAttributeLayout?[] layouts)
    {
        bool materialAttributes = layouts.Any(layout => layout is not null);
        if (IsDeferred || UsesForwardSurfaceData || UsesOpaqueDepthPhase || HasGeneratedGeometry || scene.LodCrossfadeEnabled)
        {
            if (scene.Instances.Any(instance => instance.HasInstanceValues))
                throw new RenderContractException("TARGET_INSTANCE_STREAMS_FORWARD", "Instance collections, tints and named attributes require standard Windows Forward.");
            if (materialAttributes)
                throw new RenderContractException("MATERIAL_ATTRIBUTES_FORWARD_REQUIRED", "Vertex colors and named attributes require standard Windows Forward.");
        }
        if (!materialAttributes) return 0;
        ValidateVertexAttributeLocation();
        var retained = CanReuseRetainedViewAttributes(scene) ? scene.RetainedVersion : null;
        if (retained is not null && _retainedViewAttributeValidation is { } previous &&
            ReusableAttributeLayout(previous.Scene, previous.Layouts, scene, layouts) &&
            ChangedAttributeRows(previous.Scene, scene) is { } changedRows)
        {
            foreach (int index in changedRows)
            {
                var instance = scene.Instances[index];
                if (layouts[instance.MaterialIndex] is not { } layout) continue;
                foreach (var input in layout.Instance)
                    _ = ResolveInstanceAttribute(scene, instance, scene.Meshes[instance.MeshIndex],
                        scene.Materials[instance.MaterialIndex], input, scene.Views);
            }
            ValidateAttributeInputBudget(scene, previous.Bytes);
            _retainedViewAttributeValidation = new(scene, layouts, previous.Bytes);
            return previous.Bytes;
        }
        return ValidateAllAttributeInputs(scene, layouts, retained);
    }

    private int ValidateAllAttributeInputs(ForwardScene scene, ForwardAttributeLayout?[] layouts, RetainedSceneVersion? retained)
    {
        long elements = 0;
        var checkedPairs = new HashSet<(int Mesh, int Material)>();
        var layoutUsers = !_fullFrameValidation && scene.RetainedVersion is { } version &&
            ReferenceEquals(scene.Instances, version.LayoutRows) &&
            layouts.All(layout => layout is null || layout.Instance.Length == 0)
            ? version.Layout.MeshMaterialUsers.Select(index => scene.Instances[index])
            : scene.Instances.AsEnumerable();
        foreach (var instance in layoutUsers)
        {
            var layout = layouts[instance.MaterialIndex];
            if (layout is null) continue;
            var mesh = scene.Meshes[instance.MeshIndex];
            var material = scene.Materials[instance.MaterialIndex];
            foreach (var input in layout.Instance) _ = ResolveInstanceAttribute(scene, instance, mesh, material, input, scene.Views);
            elements = checked(elements + layout.Instance.Length);
            if (!checkedPairs.Add((instance.MeshIndex, instance.MaterialIndex))) continue;
            foreach (var input in layout.Vertex)
            {
                var stream = mesh.CustomVertexData.FirstOrDefault(x => x.Name == input.Name);
                if (stream is null || stream.Type != input.Type)
                    throw AttributeBindingError("MATERIAL_VERTEX_ATTRIBUTE_BINDING", scene.Views, instance, mesh,
                        material, input, stream?.Type.ToString() ?? "missing");
            }
            elements = checked(elements + (long)mesh.Vertices.Length * (layout.Vertex.Length + (layout.Color && !mesh.VertexColorData.IsEmpty ? 1 : 0)));
        }
        long bytes = checked(Math.Max(1, elements) * 16);
        if (bytes > _deviceLimits.MaxStorageBufferRange || bytes > Array.MaxLength)
            throw new RenderContractException("MATERIAL_ATTRIBUTE_DEVICE_RANGE", $"Attribute storage requests {bytes} bytes. maxStorageBufferRange={_deviceLimits.MaxStorageBufferRange}.");
        ValidateAttributeInputBudget(scene, bytes);
        _retainedViewAttributeValidation = retained is null ? null : new(scene, layouts, (int)bytes);
        return (int)bytes;
    }

    private bool CanReuseRetainedViewAttributes(ForwardScene scene)
        => !_fullFrameValidation && HasAdditionalViews(scene.Views) && scene.RetainedVersion is { } retained &&
            ReferenceEquals(scene.Instances, retained.LayoutRows);

    private static bool ReusableAttributeLayout(ForwardScene previous, ForwardAttributeLayout?[] previousLayouts,
        ForwardScene scene, ForwardAttributeLayout?[] layouts)
    {
        if (!ReferenceEquals(previous.Meshes, scene.Meshes) || previousLayouts.Length != layouts.Length) return false;
        for (int i = 0; i < layouts.Length; i++)
        {
            var before = previousLayouts[i];
            var after = layouts[i];
            if (before is null || after is null)
            {
                if (before != after) return false;
            }
            else if (before.Color != after.Color || !before.Vertex.AsSpan().SequenceEqual(after.Vertex) ||
                !before.Instance.AsSpan().SequenceEqual(after.Instance)) return false;
        }
        return true;
    }

    private static ArraySegment<int>? ChangedAttributeRows(ForwardScene previous, ForwardScene scene)
        => ReferenceEquals(previous.Instances, scene.Instances) &&
            ReferenceEquals(previous.RetainedVersion?.AttributeRows, scene.RetainedVersion?.AttributeRows) ? ArraySegment<int>.Empty :
            ConsecutiveRetainedDelta(previous, scene) is { } delta && ReferenceEquals(previous.RetainedVersion?.Layout, delta.Layout)
                ? new ArraySegment<int>(delta.RowStorage, 0, delta.RowChanges.Length) : (ArraySegment<int>?)null;

    private void ValidateAttributeInputBudget(ForwardScene scene, long bytes)
    {
        (scene.DeviceBudget ?? RenderBudgetPolicy.Compatibility).ValidateInput(bytes);
        ActiveDeviceBudget?.ValidateInput(bytes);
    }

    private void ValidateVertexAttributeLocation()
    {
        if (_deviceLimits.MaxVertexInputAttributes <= MaterialAttributeInputs.Location)
            throw new RenderContractException("MATERIAL_ATTRIBUTE_DEVICE_LOCATION",
                $"Forward attributes use vertex location {MaterialAttributeInputs.Location}; maxVertexInputAttributes={_deviceLimits.MaxVertexInputAttributes}.");
        if (_deviceLimits.MaxPerStageDescriptorStorageBuffers < 1)
            throw new RenderContractException("MATERIAL_ATTRIBUTE_DEVICE_STORAGE", "Forward vertex attributes need a vertex-stage storage buffer.");
    }

    private void CreateAttributeFrameLayout()
    {
        if (_attributeFrameLayout.Handle != 0) return;
        ValidateVertexAttributeLocation();
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[4];
        bindings[0] = new(0, DescriptorType.UniformBuffer, 1, ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit);
        bindings[1] = new(1, DescriptorType.SampledImage, 1, ShaderStageFlags.FragmentBit);
        bindings[2] = new(2, DescriptorType.Sampler, 1, ShaderStageFlags.FragmentBit);
        bindings[3] = new(MaterialAttributeInputs.Binding, DescriptorType.StorageBuffer, 1, ShaderStageFlags.VertexBit);
        var info = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = bindings
        };
        CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in info, null, out _attributeFrameLayout), "CreateAttributeFrameLayout");
        Created();
    }

    private bool _attributeStorageDeviceLocal;

    private void EnsureAttributeStorage(int bytes)
    {
        if (bytes == 0 || _attributeStorage is { } storage && storage.Bytes >= (ulong)bytes) return;
        DrainGpuFrames("attribute-buffer-growth");
        CreateAttributeFrameLayout();
        // Every view fetches these rows again. Keep the coherent CPU mapping for
        // incremental writes, but prefer device-local memory for vertex reads.
        bool profileHost = GpuProfileOutput.DirectoryPath is not null &&
            Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_HOST_ATTRIBUTES") == "1";
        var next = Allocate();
        try
        {
            if (_attributeFramePool.Handle == 0)
            {
                uint count = (uint)_shadows.Count;
                DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[4]
                {
                    new(DescriptorType.UniformBuffer, count), new(DescriptorType.SampledImage, count),
                    new(DescriptorType.Sampler, count), new(DescriptorType.StorageBuffer, count)
                };
                var pool = new DescriptorPoolCreateInfo
                {
                    SType = StructureType.DescriptorPoolCreateInfo, MaxSets = count, PoolSizeCount = 4, PPoolSizes = sizes
                };
                CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out _attributeFramePool), "CreateAttributeFramePool");
                Created();
                WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[3];
                foreach (var target in _shadows.Values)
                {
                    var layout = _attributeFrameLayout;
                    var allocation = new DescriptorSetAllocateInfo
                    {
                        SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = _attributeFramePool, DescriptorSetCount = 1, PSetLayouts = &layout
                    };
                    CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out var set), "AllocateAttributeFrameSet");
                    Created();
                    _attributeFrameSets.Add(target.Set.Handle, set);
                    var uniform = new DescriptorBufferInfo(_uniform.Handle, 0, ColorFrameBytes);
                    var image = new DescriptorImageInfo { ImageView = target.Image.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
                    var sampler = new DescriptorImageInfo { Sampler = _sampler };
                    writes[0] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.UniformBuffer, PBufferInfo = &uniform };
                    writes[1] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &image };
                    writes[2] = new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &sampler };
                    _vk.UpdateDescriptorSets(_device, 3, writes, 0, null);
                }
            }
            foreach (var set in _attributeFrameSets.Values)
                WriteAttributeStorageBinding(set, next);
            foreach (var set in _localShadowAttributeSets.Values)
                WriteAttributeStorageBinding(set, next);
        }
        catch
        {
            if (!_poisoned) Free(next);
            if (_attributeStorage is null) DestroyAttributeFramePool();
            throw;
        }
        if (_attributeStorage is not null) Free(_attributeStorage);
        _attributeStorage = next;
        _vk.GetPhysicalDeviceMemoryProperties(_physical, out var properties);
        _attributeStorageDeviceLocal = IsDeviceLocal(next, properties);
        _profileAttributeMemory = null;
        _uploadedAttributeStorage = [];
        _uploadedAttributeCount = 0;

        NativeBuffer Allocate()
        {
            const BufferUsageFlags usage = BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit;
            var role = profileHost ? BufferMemoryRole.CpuMapped : BufferMemoryRole.PreferLocalMapped;
            // Every growth waits for the frames in flight. Geometry that grew once usually keeps growing by a little.
            if (_attributeStorage is not null && (ulong)bytes * 3 / 2 + 16 <= _deviceLimits.MaxStorageBufferRange)
                try
                {
                    return Buffer(((ulong)bytes + (ulong)bytes / 2 + 15) & ~15ul, usage, role, recoverable: true,
                        memoryKind: RenderMemoryKind.GeometryAndInstances);
                }
                catch (RenderContractException error) when (!_poisoned && ShadowOptionalAllocationUnavailable(error)) { }
            return Buffer((ulong)bytes, usage, role, memoryKind: RenderMemoryKind.GeometryAndInstances);
        }
    }

    private void WriteAttributeStorageBinding(DescriptorSet set, NativeBuffer storage)
    {
        var buffer = new DescriptorBufferInfo(storage.Handle, 0, storage.Bytes);
        var write = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = MaterialAttributeInputs.Binding,
            DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &buffer
        };
        _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
    }

    private void PrepareAttributeUploads(ForwardScene scene, List<ForwardInstance> instances, bool shareWithViews,
        PipelineInstanceSelection? selection, ForwardAttributeLayout?[] layouts)
    {
        var previousOrder = _sharedAttributeOrder;
        _sharedAttributeOrder = null;
        int bytes = ValidateForwardAttributeInputs(scene, layouts);
        if (bytes == 0)
        {
            if (_activeAttributeOffsets.Length != 0) _instancePackingSnapshots.Clear();
            _activeAttributeOffsets = [];
            _retainedViewAttributeUpload = null;
#if SHADER_DEVELOPMENT_WORKER
            ClearDevelopmentAttributePackingOrder();
#endif
            return;
        }
        EnsureAttributeStorage(bytes);
        var retained = shareWithViews && CanReuseRetainedViewAttributes(scene) ? scene.RetainedVersion : null;
        if (retained is not null && _retainedViewAttributeUpload is { } previous &&
            ReferenceEquals(previous.Values, _uploadedAttributeStorage) &&
            ReusableAttributeLayout(previous.Scene, previous.Layouts, scene, layouts) &&
            ChangedAttributeRows(previous.Scene, scene) is { } changedRows)
        {
            // Offsets refer to source order, independent of the order selected by a camera.
            UpdateRetainedAttributeRows(scene, layouts, previous.Offsets, changedRows);
            _retainedViewAttributeUpload = previous with { Scene = scene, Layouts = layouts };
            if (previousOrder is not { } order || !ReferenceEquals(order.Order, selection?.Order) ||
                !ReferenceEquals(order.Source, previous.Offsets))
                ApplySharedAttributeOffsets(instances, retained.Layout, previous.Offsets);
            if (selection is not null) _sharedAttributeOrder = (selection.Order, previous.Offsets);
            return;
        }

        IReadOnlyList<ForwardInstance> source = retained is null ? instances : scene.Instances;
        var offsets = new AttributeOffsets[source.Count];
        var pairs = new Dictionary<(int Mesh, int Material), AttributeOffsets>();
        var values = _attributeValues;
        values.Clear();
        if (values.Capacity < bytes / 16) values.Capacity = bytes / 16 * 5 / 4;
#if SHADER_DEVELOPMENT_WORKER
        int[]? storageOrder = MatchDevelopmentAttributePackingOrder(source);
#endif
        for (int i = 0; i < source.Count; i++)
        {
#if SHADER_DEVELOPMENT_WORKER
            int rowIndex = storageOrder?[i] ?? i;
#else
            int rowIndex = i;
#endif
            var instance = source[rowIndex];
            var layout = layouts[instance.MaterialIndex];
            if (layout is null) continue;
            var key = (instance.MeshIndex, instance.MaterialIndex);
            if (!pairs.TryGetValue(key, out var row))
            {
                var mesh = scene.Meshes[instance.MeshIndex];
                uint vertex = (uint)values.Count;
                if (layout.Vertex.Length != 0)
                {
                    var streams = layout.Vertex.Select(input => mesh.CustomVertexData.Single(stream => stream.Name == input.Name)).ToArray();
                    for (int v = 0; v < mesh.Vertices.Length; v++)
                        foreach (var stream in streams) values.Add(stream[v]);
                }
                uint color = uint.MaxValue;
                if (layout.Color && !mesh.VertexColorData.IsEmpty)
                {
                    color = (uint)values.Count;
                    foreach (var value in mesh.VertexColorData) values.Add(value);
                }
                row = new(vertex, 0, color);
                pairs.Add(key, row);
            }
            uint first = (uint)values.Count;
            foreach (var input in layout.Instance)
                values.Add(ResolveInstanceAttribute(scene, instance, scene.Meshes[instance.MeshIndex], scene.Materials[instance.MaterialIndex], input));
            offsets[rowIndex] = row with { Instance = layout.Instance.Length == 0 ? 0u : first };
        }
        if (values.Count == 0) values.Add(Vector4.One);
        UploadAttributeValues(CollectionsMarshal.AsSpan(values), layouts);
#if SHADER_DEVELOPMENT_WORKER
        RememberDevelopmentAttributePackingOrder(source, storageOrder);
#endif
        _retainedViewAttributeUpload = retained is null ? null : new(scene, layouts, offsets, _uploadedAttributeStorage);
        if (retained is not null)
        {
            ApplySharedAttributeOffsets(instances, retained.Layout, offsets);
            if (selection is not null) _sharedAttributeOrder = (selection.Order, offsets);
            return;
        }
        if (!_activeAttributeOffsets.AsSpan().SequenceEqual(offsets)) _instancePackingSnapshots.Clear();
        _activeAttributeOffsets = offsets;
    }

#if SHADER_DEVELOPMENT_WORKER
    // A trial can pack attributes from a different traversal than the accepted
    // retained scene. Keep the accepted order of attribute storage by stable ID.
    // Offsets still index the trial's rows, and instance borrowing still checks
    // every packed byte after the trial's own attributes have been prepared.
    private int[]? MatchDevelopmentAttributePackingOrder(IReadOnlyList<ForwardInstance> source)
    {
        if (_resizeCandidate || _developmentDonor?._developmentAttributePackingOrder is not { } prior ||
            prior.Length != source.Count || prior.Length == 0)
            return null;
        var indices = new Dictionary<uint, int>(source.Count);
        for (int i = 0; i < source.Count; i++)
            if (!indices.TryAdd(source[i].ObjectId, i)) return null;
        var order = new int[source.Count];
        for (int i = 0; i < prior.Length; i++)
            if (!indices.TryGetValue(prior[i], out order[i])) return null;
        return order;
    }

    private void RememberDevelopmentAttributePackingOrder(IReadOnlyList<ForwardInstance> source, int[]? storageOrder)
    {
        if (!_gpuPresentation || HasLocalSlots || _legacyCpuPreparation)
        {
            ClearDevelopmentAttributePackingOrder();
            return;
        }
        if (_developmentAttributePackingOrder.Length != source.Count)
        {
            var next = new uint[source.Count];
            BudgetManagedFrameScratchDelta((next.LongLength - _developmentAttributePackingOrder.LongLength) * sizeof(uint));
            _developmentAttributePackingOrder = next;
        }
        for (int i = 0; i < source.Count; i++)
            _developmentAttributePackingOrder[i] = source[storageOrder?[i] ?? i].ObjectId;
    }

    private void ClearDevelopmentAttributePackingOrder()
    {
        if (_developmentAttributePackingOrder.Length == 0) return;
        BudgetManagedFrameScratchDelta(-_developmentAttributePackingOrder.LongLength * sizeof(uint));
        _developmentAttributePackingOrder = [];
    }
#endif

    private void UploadAttributeValues(ReadOnlySpan<Vector4> next, ForwardAttributeLayout?[] layouts)
    {
        var previousBytes = MemoryMarshal.AsBytes(_uploadedAttributeStorage.AsSpan(0, _uploadedAttributeCount));
        var followingBytes = MemoryMarshal.AsBytes(next);
        if (!followingBytes.SequenceEqual(previousBytes))
        {
            if (followingBytes.Length != previousBytes.Length)
            {
                Write(_attributeStorage!, followingBytes);
                _cpuAttributeUploads++;
                _cpuAttributeUploadBytes += followingBytes.Length;
            }
            else if (layouts.Any(layout => layout?.Instance.Length > 0))
            {
                var uploaded = WriteChangedRows(_attributeStorage!, previousBytes, followingBytes, 16);
                _cpuAttributeUploads += uploaded.Ranges;
                _cpuAttributeUploadBytes += uploaded.Bytes;
            }
            else
            {
                // One contiguous mapped upload for the changed interval. Base matrices stay in their existing buffer.
                int first = 0, last = next.Length;
                while (previousBytes.Slice(first * 16, 16).SequenceEqual(followingBytes.Slice(first * 16, 16))) first++;
                while (previousBytes.Slice((last - 1) * 16, 16).SequenceEqual(followingBytes.Slice((last - 1) * 16, 16))) last--;
                Write(_attributeStorage!, followingBytes.Slice(first * 16, (last - first) * 16), (ulong)first * 16);
                _cpuAttributeUploads++;
                _cpuAttributeUploadBytes += (last - first) * 16;
            }
            // A retained upload is recognised by its array, so that one may not be written again.
            // Room to grow: a mesh that is being cut changes the length every frame.
            if (_retainedViewAttributeUpload is not null || _uploadedAttributeStorage.Length < next.Length)
                _uploadedAttributeStorage = new Vector4[next.Length + next.Length / 8];
            next.CopyTo(_uploadedAttributeStorage);
            _uploadedAttributeCount = next.Length;
        }
    }

    private void UpdateRetainedAttributeRows(ForwardScene scene, ForwardAttributeLayout?[] layouts,
        AttributeOffsets[] offsets, ArraySegment<int> changedRows)
    {
        Span<Vector4> row = stackalloc Vector4[ForwardInstance.MaximumInstanceAttributes];
        foreach (int index in changedRows)
        {
            var instance = scene.Instances[index];
            if (layouts[instance.MaterialIndex] is not { Instance.Length: > 0 } layout) continue;
            if (layout.Instance.Length > row.Length)
                row = new Vector4[layout.Instance.Length];
            var values = row[..layout.Instance.Length];
            for (int i = 0; i < values.Length; i++)
                values[i] = ResolveInstanceAttribute(scene, instance, scene.Meshes[instance.MeshIndex],
                    scene.Materials[instance.MaterialIndex], layout.Instance[i]);
            int offset = checked((int)offsets[index].Instance);
            var current = _uploadedAttributeStorage.AsSpan(offset, values.Length);
            var bytes = MemoryMarshal.AsBytes(values);
            if (bytes.SequenceEqual(MemoryMarshal.AsBytes(current))) continue;
            Write(_attributeStorage!, bytes, checked((ulong)offset * 16));
            values.CopyTo(current);
            _cpuAttributeUploads++;
            _cpuAttributeUploadBytes += bytes.Length;
        }
    }

    private void ApplySharedAttributeOffsets(List<ForwardInstance> instances, RetainedSceneLayout layout, AttributeOffsets[] offsets)
    {
        bool changed = _activeAttributeOffsets.Length != instances.Count;
        if (changed) _activeAttributeOffsets = new AttributeOffsets[instances.Count];
        for (int i = 0; i < instances.Count; i++)
        {
            var offset = offsets[layout.Objects[instances[i].ObjectId]];
            changed |= offset != _activeAttributeOffsets[i];
            _activeAttributeOffsets[i] = offset;
        }
        if (changed) _instancePackingSnapshots.Clear();
    }

    private DescriptorSet AttributeFrame(DescriptorSet frame)
    {
        if (_recordingRenderView is { } view)
            return frame.Handle == view.Frame.Set.Handle ? view.AttributeSet : view.ShadowlessAttributeSet;
        return _localShadowAttributeSets.TryGetValue(frame.Handle, out var local) ? local : _attributeFrameSets[frame.Handle];
    }

    private void PrepareRenderViewAttributeBindings(RenderViewTarget view)
    {
        var storage = _attributeStorage!;
        if (ReferenceEquals(view.SharedAttributeStorage, storage)) return;
        if (view.AttributePool.Handle == 0)
        {
            uint count = view.ShadowlessFrame is null ? 1u : 2u;
            DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[4]
            {
                new(DescriptorType.UniformBuffer, count), new(DescriptorType.SampledImage, count),
                new(DescriptorType.Sampler, count), new(DescriptorType.StorageBuffer, count)
            };
            var pool = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo, MaxSets = count, PoolSizeCount = 4, PPoolSizes = sizes
            };
            CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out view.AttributePool), "CreateRenderViewAttributePool");
            Created();
            try
            {
                view.AttributeSet = CreateRenderViewAttributeSet(view, view.Uniform!, ColorFrameBytes);
                if (view.ShadowlessFrame is { } shadowless)
                    view.ShadowlessAttributeSet = CreateRenderViewAttributeSet(view, shadowless.Uniform!, ShadowlessColorFrameBytes);
            }
            catch
            {
                DestroyViewPool(view.AttributePool, view.AttributeSet.Handle == 0 ? 0 : 1);
                view.AttributePool = default;
                view.AttributeSet = default;
                throw;
            }
        }
        WriteAttributeStorageBinding(view.AttributeSet, storage);
        if (view.ShadowlessAttributeSet.Handle != 0) WriteAttributeStorageBinding(view.ShadowlessAttributeSet, storage);
        view.SharedAttributeStorage = storage;
    }

    private DescriptorSet CreateRenderViewAttributeSet(RenderViewTarget view, NativeBuffer uniform, ulong bytes)
    {
        var layout = _attributeFrameLayout;
        var allocate = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = view.AttributePool,
            DescriptorSetCount = 1, PSetLayouts = &layout
        };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocate, out var set), "AllocateRenderViewAttributeSet");
        Created();
        WriteShadowFrameBindings(set, uniform, view.Frame.Image.View, bytes);
        return set;
    }

    private Vector4 ResolveInstanceAttribute(ForwardScene scene, ForwardInstance instance, ForwardMesh mesh, ForwardMaterial material,
        MaterialAttribute input, RenderViews? views = null)
    {
        string actual = "missing";
        if (scene.AttributesFor(instance) is { } attributes)
            for (int i = 0; i < attributes.Count; i++)
            {
                var attribute = attributes[i];
                if (attribute.Name != input.Name) continue;
                if (attribute.Type == input.Type) return attribute.Value;
                actual = attribute.Type.ToString();
                break;
            }
        throw AttributeBindingError("MATERIAL_INSTANCE_ATTRIBUTE_BINDING", views, instance, mesh, material, input, actual);
    }

    private RenderContractException AttributeBindingError(string code, RenderViews? views, ForwardInstance instance,
        ForwardMesh mesh, ForwardMaterial material, MaterialAttribute input, string actual)
    {
        if (views is not null && SelectedAdditionalView(views, material.Id, instance) is { } view)
            return new(code, $"View '{view.Id}', instance '{instance.SourceEntityId}' (object {instance.ObjectId}), " +
                $"material '{material.Id}', mesh '{mesh.Id}', attribute '{input.Name}': expected {input.Type}, found {actual}. " +
                "Supply the named attribute of the expected type. To omit the instance from this view, change its layer mask.");
        return code == "MATERIAL_VERTEX_ATTRIBUTE_BINDING"
            ? new(code, $"Material '{material.Id}', mesh '{mesh.Id}', attribute '{input.Name}': expected {input.Type}, found {actual}.")
            : new(code, $"Material '{material.Id}', mesh '{mesh.Id}', instance '{instance.SourceEntityId}', attribute '{input.Name}': expected {input.Type}, found {actual}.");
    }

    private void DestroyAttributeFramePool()
    {
        if (_attributeFramePool.Handle == 0) return;
        _vk.DestroyDescriptorPool(_device, _attributeFramePool, null);
        Destroyed();
        foreach (var set in _attributeFrameSets.Values) if (set.Handle != 0) Destroyed();
        _attributeFrameSets.Clear();
        _attributeFramePool = default;
    }

    private void DestroyForwardAttributes()
    {
        DestroyAttributeFramePool();
        if (_attributeFrameLayout.Handle != 0)
        {
            _vk.DestroyDescriptorSetLayout(_device, _attributeFrameLayout, null);
            Destroyed();
        }
        _uploadedAttributeStorage = [];
        _uploadedAttributeCount = 0;
        _activeAttributeOffsets = [];
        _retainedViewAttributeValidation = null;
        _retainedViewAttributeUpload = null;
    }
}
