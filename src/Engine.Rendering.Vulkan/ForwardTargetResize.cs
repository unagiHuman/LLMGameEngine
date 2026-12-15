using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private RenderTargetExtent[]? _selectedTargetExtents;
    private Dictionary<string, (int Width, int Height)>? _resizedTargets;

    private (int Width, int Height) TargetSize(RenderStorageBufferDefinition buffer,
        Dictionary<string, (int Width, int Height)>? overrides)
        => overrides is not null && overrides.TryGetValue(buffer.Resource, out var size)
            ? size : buffer.Extent.Resolve((int)_renderWidth, (int)_renderHeight);

    private ulong TargetBytes(RenderStorageBufferDefinition buffer, Dictionary<string, (int Width, int Height)>? overrides)
    {
        var size = TargetSize(buffer, overrides);
        return checked((ulong)NumericTextureStorage.Bytes(size.Width, size.Height, buffer.Format, buffer.MipFilter));
    }

    // The schedule is immutable, and replaces the complete set of overrides. A cache hit
    // can return to the original size. Never reuse held texels from another extent, even
    // if swapping the axes happens to produce the same byte count.
    private void ResizeColorTargets(RenderColorSchedule? schedule)
    {
        var requested = schedule?.TargetExtents;
        if (requested.AsSpan().SequenceEqual(_selectedTargetExtents))
        {
            _selectedTargetExtents = requested;
            return;
        }
        var plan = _pipelinePaths!.ColorPipeline!;
        var next = requested is { Length: > 0 }
            ? requested.ToDictionary(item => item.Resource, item => (item.Width, item.Height), StringComparer.Ordinal) : null;
        var changed = new Dictionary<string, ulong>(StringComparer.Ordinal);
        long budget = plan.StorageBufferBudget;
        int matched = 0;
        foreach (var definition in plan.Buffers)
        {
            string key = definition.Resource;
            if (next?.ContainsKey(key) == true) ++matched;
            var size = TargetSize(definition, next);
            ulong bytes = TargetBytes(definition, next);
            budget -= checked((long)bytes);
            if (budget < 0)
                throw new RenderContractException("RENDER_BUFFER_MEMORY_BUDGET", $"Resizing {key} exceeds the {plan.StorageBufferBudget} byte buffer budget.");
            if (size == TargetSize(definition, _resizedTargets)) continue;
            var writer = _effectSteps.SingleOrDefault(step => step.Custom?.OutputResources.Contains(key) == true);
            if (definition.DataTexture is not null || _transientBufferIds.Contains(key) ||
                writer?.Custom is not { Kind: "compute" } ||
                schedule?.HeldPasses.Any(held => "user-" + held.Id == writer.Id) == true ||
                plan.Histories.Any(history => history.Source == key))
                throw new RenderContractException("THREE_TARGET_RESIZE_HISTORY", $"{key}: redraw all resized attachments before using their contents.");
            ValidateEffectBufferDeviceLimits(size, bytes);
            changed.Add(key, bytes);
        }
        if (matched != (next?.Count ?? 0))
            throw new RenderContractException("THREE_TARGET_RESIZE_LAYOUT", "Resize only the cooked numerical attachments.");
        if (changed.Count != 0)
        {
            if (_recordingGpuFrame is not null)
                throw new RenderContractException("THREE_TARGET_RESIZE_LAYOUT", "Finish pending frame submissions before resizing.");
            DrainGpuFrames("target-resize");
            var prior = _resizedTargets;
            var old = changed.Keys.ToDictionary(key => key, key => _pipelineBuffers[key]);
            var images = new Dictionary<(string Resource, ThreeImageSampler Layout), ThreeDataImageBinding>();
            var oldImages = _threeDataImages.Where(p => p.Key.Layout.IsTarget && changed.ContainsKey(p.Key.Resource))
                .ToDictionary();
            var staged = new Dictionary<string, NativeBuffer>(changed.Count, StringComparer.Ordinal);
            try
            {
                foreach (var (key, bytes) in changed)
                    staged.Add(key, Buffer(bytes, BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferSrcBit |
                        BufferUsageFlags.TransferDstBit | BufferUsageFlags.VertexBufferBit,
                        BufferMemoryRole.GpuStorage, memoryKind: RenderMemoryKind.AuthorTargets));
                foreach (var key in oldImages.Keys)
                {
                    var definition = plan.Buffers.Single(b => b.Resource == key.Resource);
                    images.Add(key, NewTargetImage(key.Resource, key.Layout, TargetSize(definition, next), false));
                }
                foreach (var (key, image) in images) _threeDataImages[key] = image;
                foreach (var (key, buffer) in staged) _pipelineBuffers[key] = buffer;
                _resizedTargets = next;
                RebindTargets(changed.Keys);
            }
            catch
            {
                try
                {
                    if (staged.Count == changed.Count)
                    {
                        foreach (var (key, image) in oldImages) _threeDataImages[key] = image;
                        foreach (var (key, buffer) in old) _pipelineBuffers[key] = buffer;
                        _resizedTargets = prior;
                        RebindTargets(changed.Keys);
                    }
                }
                finally
                {
                    foreach (var image in images.Values) FreeTargetImage(image);
                    foreach (var buffer in staged.Values) Free(buffer);
                }
                throw;
            }
            _preparedColorSchedules.Clear();
            _activeColorSchedule = null;
            foreach (var image in oldImages.Values) FreeTargetImage(image);
            foreach (var buffer in old.Values) Free(buffer);
        }
        _selectedTargetExtents = requested;
    }

    private void RebindTargets(ICollection<string> changed)
    {
        RefreshSceneBufferDescriptors();
        // Only patch the dimensions. Author parameters, view metadata and history clocks
        // can already have values for this frame in other parts of the same buffer.
        float* dims = stackalloc float[2];
        foreach (var step in _effectSteps)
        {
            step.ResizedExtent = _resizedTargets is not null && _resizedTargets.TryGetValue(step.Output, out var outputSize)
                ? outputSize : null;
            if (step.Custom is not { Shader: { } shader } pass) continue;
            int offset = pass.UniformValues.Length;
            foreach (var resource in shader.Program.Resources)
            {
                if (pass.Samples[resource.Name].BufferProducer is { } producer && changed.Contains(producer.ResourceId))
                {
                    var size = _resizedTargets is not null && _resizedTargets.TryGetValue(producer.ResourceId, out var extent)
                        ? extent : producer.Extent.Resolve((int)_renderWidth, (int)_renderHeight);
                    dims[0] = size.Width;
                    dims[1] = size.Height;
                    WriteImmediate(_pipelineBuffers[ColorUniformId(step.Id)], new ReadOnlySpan<byte>(dims, 8), (ulong)offset * 4);
                }
                offset += 16;
            }
        }
        foreach (var material in _materials.Values)
            if (material.Binding is { Fields.Count: > 0 } binding && material.Program is { } program)
                RebindResizedFields(material, binding, program, changed, true);
    }

    private void RebindResizedFields(MaterialTarget target, MaterialProgramBinding binding, ProgramTarget program,
        ICollection<string> changed, bool descriptors)
    {
        var fragment = program.Package.Fragment;
        var vertex = program.Package.Vertex;
        var resources = MaterialShaderAuthoring.FieldResources(fragment, vertex);
        float* dims = stackalloc float[2];
        for (int index = 0; index < resources.Length; ++index)
        {
            var field = binding.Fields[resources[index].Name];
            if (!changed.Contains(field.ResourceId)) continue;
            int offset = (MaterialShaderAuthoring.FieldMetadataSlot(fragment, vertex) + index) * 16;
            if (_resizedTargets is not null && _resizedTargets.TryGetValue(field.ResourceId, out var extent))
            {
                dims[0] = (target.SamplerMetadataOverrides ??= [])[offset] = (uint)extent.Width;
                dims[1] = target.SamplerMetadataOverrides[offset + 4] = (uint)extent.Height;
            }
            else
            {
                target.SamplerMetadataOverrides?.Remove(offset);
                target.SamplerMetadataOverrides?.Remove(offset + 4);
                dims[0] = field.Width;
                dims[1] = field.Height;
            }
            WriteImmediate(target.ProgramUniform!, new ReadOnlySpan<byte>(dims, 8), (ulong)offset);
            if (!descriptors) continue;
            if (resources[index].ThreeSampler is { IsTarget: true } layout)
            {
                WriteTargetDescriptor(target.ProgramSet, (uint)MaterialShaderAuthoring.FieldBinding(fragment, index), field.ResourceId, layout);
                continue;
            }
            var buffer = _pipelineBuffers[field.ResourceId];
            var info = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
            var write = new WriteDescriptorSet { SType = StructureType.WriteDescriptorSet, DstSet = target.ProgramSet,
                DstBinding = (uint)MaterialShaderAuthoring.FieldBinding(fragment, index), DescriptorCount = 1,
                DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &info };
            _vk.UpdateDescriptorSets(_device, 1, in write, 0, null);
        }
    }
}
