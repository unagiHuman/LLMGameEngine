using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private const uint ForwardLocalShadowSetIndex = 5;
    private const int LocalShadowBytesPerLight = 96;
    private static int LocalShadowBaseBytes(ForwardSceneLighting lighting) =>
        checked(Math.Max(ForwardSceneLighting.MaximumLocalShadows, lighting.LocalShadows.Count) * LocalShadowBytesPerLight);
    internal const string LocalShadowResource = "forward-local-shadow-depth";
    private static readonly (Vector3 Forward, Vector3 Right, Vector3 Down)[] PointShadowFaces =
    [
        (Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitY), (-Vector3.UnitX, -Vector3.UnitZ, -Vector3.UnitY),
        (Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ), (-Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitZ),
        (Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY), (-Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY)
    ];

    private sealed class LocalShadowTarget
    {
        public NativeImage? Image;
        public NativeBuffer? Values;
        public DescriptorPool Pool;
        public DescriptorSet Set;
        public required DirectionalShadowMapTarget[] Layers;
        public required ImageView[] Views;
        public bool HasAttributeFrames;
        /// <summary>What each layer holds, for cascades that may reuse their map. Committed after submission.</summary>
        public LocalShadowLayerState?[]? States;
        /// <summary>Copies of the values with every cascade radius replaced. The depth array and samplers are shared.</summary>
        public Dictionary<int, (NativeBuffer Values, DescriptorPool Pool, DescriptorSet Set)>? RadiusSets;
        public uint ActiveRadii;
        public int? ColorRadiusLimit;
        public (NativeBuffer Values, DescriptorPool Pool, DescriptorSet Set)? LimitedRadiusSet;
    }

    private readonly Dictionary<object, LocalShadowTarget> _localShadowTargets = [];
    private readonly Dictionary<(object Slot, uint CameraMap, bool Attributes), DirectionalShadowMapTarget> _shadowlessFrames = [];
    private readonly Dictionary<ulong, PipelineLayout> _localShadowLayouts = [];
    private DescriptorSetLayout _localShadowLayout;
    private Sampler _localShadowCompareSampler;
    private LocalShadowTarget? _activeLocalShadows;
    private DirectionalShadowMapTarget? _activeShadowlessFrame;
    private bool _needsShadowlessFrame;
    private bool _shadowlessAoAttributes;
    private RenderingAuthoringDiagnostic[] _localShadowWarnings = [];

    /// <summary>CPU diagnostics for directional lights in the last prepared Forward scene.</summary>
    public RenderingAuthoringDiagnostic[] InspectLocalShadowWarnings()
    {
        Own();
        return (RenderingAuthoringDiagnostic[])_localShadowWarnings.Clone();
    }

    private object CurrentShadowSlot => RecordingLocalFrame
        ? _synchronousLightTarget : (object?)_recordingGpuFrame ?? _synchronousLightTarget;

    private ForwardInstance? FindShadowlessViewReader(ForwardScene scene)
    {
        bool ReadsView(int materialIndex) =>
            _materials.TryGetValue(scene.Materials[materialIndex].Id, out var prepared) &&
            prepared.Program?.Package.Fragment is { } fragment && MaterialShaderAuthoring.ReadsRenderView(fragment);

        if (_frameRows.Prepare(scene, _fullFrameValidation))
        {
            // Bindings can change without a row edit. Check the current programs once per
            // material, and recover the original first offending row only on rejection.
            _needsShadowlessFrame = _frameRows.ShadowlessByMaterial.Count != 0;
            bool found = false;
            foreach (int index in _frameRows.ShadowlessByMaterial.Keys)
                if (ReadsView(index)) { found = true; break; }
            if (!found) return null;
        }

        _needsShadowlessFrame = false;
        HashSet<int>? checkedMaterials = null;
        foreach (var row in scene.Instances)
        {
            if (row.ReceiveShadow) continue;
            _needsShadowlessFrame = true;
            if ((checkedMaterials ??= []).Add(row.MaterialIndex) && ReadsView(row.MaterialIndex)) return row;
        }
        return null;
    }

    private void PrepareForwardLocalShadows(ForwardScene scene)
    {
        ValidateForwardPostShadows(scene);
        _activeShadowlessFrame = null;
        _activeLocalShadows = null;
        _shadowlessAoAttributes = false;
        if (FindShadowlessViewReader(scene) is { } viewInstance)
            throw new RenderContractException("MATERIAL_RENDER_VIEW_RECEIVE_SHADOW", $"Instance {viewInstance.ObjectId} has ReceiveShadow=false and a material that reads the render view values.")
                { Hint = "Draw it with ReceiveShadow=true, or remove uRenderView from its material." };
        if (_needsShadowlessFrame)
        {
            if (IsDeferred || _directionalShadows.Count > 0 || UsesOpaqueDepthPhase ||
                _mayReadOpaqueColor || _mayReadOpaqueViewDepth ||
                scene.Materials.Any(StandardVertexColors) || _materialProgramLibrary?.Packages.Any(package =>
                    UsesForwardVertexAttributes(package) && !MaterialShaderAuthoring.IsThreeAoVertex(package.Vertex)) == true)
            {
                if (scene.Instances.Any(instance => instance.TransparentBatch is not null))
                    throw new RenderContractException("THREE_INSTANCE_TRANSPARENT_RECEIVE_SHADOW",
                        "This scene's active shadows and Forward shader inputs cannot share the shadowless frame binding. Enable receiveShadow on the affected meshes or disable shadow casting on the lights.");
                throw new RenderContractException("FORWARD_RECEIVE_SHADOW_PIPELINE", "ReceiveShadow=false requires Forward without authored directional shadow resources, opaque snapshots, or explicit vertex streams. " +
                    "This frame uses " + string.Join(", ", new[] { IsDeferred ? "Deferred" : null, _directionalShadows.Count > 0 ? "directional shadows" : null,
                        UsesOpaqueDepthPhase || _mayReadOpaqueColor || _mayReadOpaqueViewDepth ? "an opaque snapshot" : null,
                        scene.Materials.Any(StandardVertexColors) || _materialProgramLibrary?.Packages.Any(UsesForwardVertexAttributes) == true ? "custom vertex attributes (for example InstancedBufferAttribute)" : null }.OfType<string>()) +
                    ". Shadowless instances: " + string.Join(", ", scene.Instances.Where(instance => !instance.ReceiveShadow).Select(instance => instance.SourceEntityId.Split('/')[0]).Distinct().Take(4)) + ".")
                    { Hint = "Set receiveShadow = true on these meshes (in Engine.Three: mesh.receiveShadow = true). A ShaderMaterial that does not read shadows is not affected by it." };
            }
            _shadowlessAoAttributes = _materialProgramLibrary?.Packages.Any(package =>
                MaterialShaderAuthoring.IsThreeAoVertex(package.Vertex)) == true;
        }
        object slot = CurrentShadowSlot;
        if (scene.Lighting is not { LocalShadows.Count: > 0 } lighting)
        {
            if (_localShadowTargets.TryGetValue(slot, out var retired))
            {
                if (RecordingLocalFrame) DrainBeforeSceneSnapshotChange();
                _localShadowTargets.Remove(slot);
                FreeLocalShadowTarget(retired);
            }
            _localShadowWarnings = [];
            return;
        }
        if (IsDeferred || UsesForwardSurfaceData)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_PIPELINE", "Forward light shadow arrays require the Windows Forward color and object ID attachments.");
        if (!Capabilities.DepthAttachmentSampled)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_DEPTH_UNSUPPORTED");
        if (_deviceLimits.MaxBoundDescriptorSets <= ForwardLocalShadowSetIndex)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_DESCRIPTOR_SETS", $"Local shadows require {ForwardLocalShadowSetIndex + 1} descriptor sets. This device supports {_deviceLimits.MaxBoundDescriptorSets}.");
        if (lighting.LocalShadows.Values.Any(shadow => shadow.ExplicitCascades?.ComparisonSampler == true))
        {
            _vk.GetPhysicalDeviceFormatProperties(_physical, _depthFormat, out var depthFeatures);
            if ((depthFeatures.OptimalTilingFeatures & FormatFeatureFlags.SampledImageFilterLinearBit) == 0)
                throw new RenderContractException("FORWARD_SHADOW_COMPARISON_UNSUPPORTED", $"This device cannot filter {_depthFormat} linearly, which the comparison sampler needs.")
                    { Hint = "Remove WithComparisonSampler; the Interpolated filter gives the same result with depth reads." };
        }
        uint width = (uint)lighting.ShadowWidth, height = (uint)lighting.ShadowHeight;
        int layers = 0;
        foreach (var light in lighting.DirectLights.Lights)
            if (lighting.LocalShadows.TryGetValue(light.Id, out var definition))
                layers = checked(layers + LocalShadowLayerCount(light, definition));
        int valueBytes = checked(LocalShadowBaseBytes(lighting) + lighting.LocalShadows.Values.Count(shadow => shadow.CascadeCount != 0 || shadow.PostCompatiblePcf) * RenderDirectionalShadow.CascadeParameterBytes);
        bool attributeFrames = scene.Materials.Any(material => material.AlphaCutoff is not null && StandardVertexColors(material)) ||
            _materialProgramLibrary?.Packages.Any(UsesForwardVertexAttributes) == true;
        if (Math.Max(width, height) > _deviceLimits.MaxImageDimension2D || layers > _deviceLimits.MaxImageArrayLayers)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_DEVICE_EXTENT", $"Local shadow array needs {width}x{height} and {layers} layers, maxImageDimension2D={_deviceLimits.MaxImageDimension2D}, maxImageArrayLayers={_deviceLimits.MaxImageArrayLayers}.");
        _localShadowTargets.TryGetValue(slot, out var previous);
        if (previous?.Image is { } image && image.Width == width && image.Height == height && image.Layers == layers &&
            previous.Values!.Bytes >= (ulong)valueBytes && (previous.HasAttributeFrames || !attributeFrames))
        {
            _activeLocalShadows = previous;
            WarnIfDirectionalShadowIsEmpty(scene, lighting);
            return;
        }
        var candidate = new LocalShadowTarget
        {
            Layers = Enumerable.Range(0, layers).Select(_ => new DirectionalShadowMapTarget()).ToArray(),
            Views = new ImageView[layers],
            HasAttributeFrames = attributeFrames
        };
        if (previous is not null && RecordingLocalFrame) DrainBeforeSceneSnapshotChange();
        try
        {
            var oldImage = _resizeCandidate && _developmentDonor is { } donor
                ? donor._localShadowTargets.GetValueOrDefault(donor._synchronousLightTarget)?.Image : null;
            var retained = oldImage is not null && oldImage.Width == width && oldImage.Height == height && oldImage.Layers == layers
                ? BorrowResizeImage(oldImage) : null;
            CreateLocalShadowTarget(candidate, width, height, valueBytes, retained);
        }
        catch
        {
            if (!_poisoned) FreeLocalShadowTarget(candidate);
            throw;
        }
        _localShadowTargets[slot] = candidate;
        _activeLocalShadows = candidate;
        if (previous is not null) FreeLocalShadowTarget(previous);
        WarnIfDirectionalShadowIsEmpty(scene, lighting);
    }

    private void WarnIfDirectionalShadowIsEmpty(ForwardScene scene, ForwardSceneLighting lighting)
    {
        List<RenderingAuthoringDiagnostic>? warnings = null;
        foreach (var light in lighting.DirectLights.Lights)
        {
            if (!lighting.LocalShadows.TryGetValue(light.Id, out var shadow) || shadow.DirectionalProjection is not { } projection)
                continue;
            if (scene.Instances.Any(instance => MayCastIntoDirectionalShadow(scene, instance, projection))) continue;

            var warning = RenderingAuthoringDiagnostics.Create("FORWARD_DIRECTIONAL_SHADOW_EMPTY",
                $"No castShadow mesh bounds overlap the shadow clip volume for light '{light.Id}'.", subject: light.Id,
                expected: "Clip X/Y in [-w,+w], depth in [0,w], Vulkan Y flipped",
                hint: "Check castShadow and the light's center, radius and direction. Use ForwardLightShadow.Directional, or flip Y in the orthographic lens and use a [0,1] depth projection.") with { Severity = "warning" };
            (warnings ??= []).Add(warning);
            if (!_localShadowWarnings.Any(previous => previous.Subject == light.Id))
                Console.Error.WriteLine($"[render warning] {warning.Code}: {warning.Message} {warning.Hint}");
        }
        _localShadowWarnings = warnings?.ToArray() ?? [];
    }

    private bool MayCastIntoDirectionalShadow(ForwardScene scene, ForwardInstance instance, Matrix4x4 projection)
    {
        var material = scene.Materials[instance.MaterialIndex];
        if (!instance.CastShadow || material.PbrMaps?.UsesTransmission == true) return false;
        var mesh = scene.Meshes[instance.MeshIndex];
        if (mesh.UsesGpuDeformation || instance.GpuGrassWind || HasGeneratedGeometry) return true;
        var vertex = (_materials[material.Id].Program?.Package ?? _defaultMaterialPackage)?.Vertex;
        if (vertex is not null && vertex.DisplacementBound is null && !RenderGrassPopulation.IsIdentityVertex(vertex))
            return true; // Without a displacement bound the CPU cannot prove the caster is outside.

        var target = _meshes[mesh.Id];
        if (target.LocalShadowBounds is not { } bounds || bounds.Hash != target.Hash)
        {
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (var item in mesh.Vertices)
            {
                min = Vector3.Min(min, item.Position);
                max = Vector3.Max(max, item.Position);
            }
            target.LocalShadowBounds = bounds = (target.Hash, min, max);
        }

        var padding = new Vector3(vertex?.DisplacementBound ?? 0);
        var low = bounds.Min - padding;
        var high = bounds.Max + padding;
        var worldToClip = instance.World * projection;
        Span<bool> outside = stackalloc bool[6];
        outside.Fill(true);
        for (int i = 0; i < 8; i++)
        {
            var clip = Vector4.Transform(new Vector4((i & 1) == 0 ? low.X : high.X, (i & 2) == 0 ? low.Y : high.Y,
                (i & 4) == 0 ? low.Z : high.Z, 1), worldToClip);
            if (!RenderMath.Finite(clip)) return true;
            float tolerance = 1e-5f * MathF.Max(1, MathF.Abs(clip.W));
            outside[0] &= clip.X < -clip.W - tolerance;
            outside[1] &= clip.X > clip.W + tolerance;
            outside[2] &= clip.Y < -clip.W - tolerance;
            outside[3] &= clip.Y > clip.W + tolerance;
            outside[4] &= clip.Z < -tolerance;
            outside[5] &= clip.Z > clip.W + tolerance;
        }
        return !outside.Contains(true);
    }

    private static int LocalShadowLayerCount(RenderLight light, ForwardLightShadow shadow)
        => shadow.CascadeCount != 0 ? shadow.CascadeCount : light.Type == RenderLightType.Point ? 6 : 1;

    private void CreateLocalShadowTarget(LocalShadowTarget target, uint width, uint height, int valueBytes, NativeImage? retained)
    {
        EnsureLocalShadowLayout();
        var usage = ImageUsageFlags.DepthStencilAttachmentBit | ImageUsageFlags.SampledBit;
        if (_localShadowReadbackEnabled) usage |= ImageUsageFlags.TransferSrcBit;
        var image = target.Image = retained ?? Image(width, height, _depthFormat, usage,
            ImageAspectFlags.DepthBit, arrayLayers: (uint)target.Layers.Length, arrayView: true);
        for (uint layer = 0; layer < target.Layers.Length; layer++)
        {
            var slice = target.Layers[layer];
            slice.Depth.Image = image;
            var createView = new ImageViewCreateInfo { SType = StructureType.ImageViewCreateInfo, Image = image.Handle, ViewType = ImageViewType.Type2D,
                Format = image.Format, SubresourceRange = new(ImageAspectFlags.DepthBit, 0, 1, layer, 1) };
            CandidateCheck(_vk.CreateImageView(_device, in createView, null, out target.Views[layer]), "CreateLocalShadowSliceView");
            Created();
            var view = target.Views[layer];
            var createFramebuffer = new FramebufferCreateInfo { SType = StructureType.FramebufferCreateInfo, RenderPass = _shadowPass,
                AttachmentCount = 1, PAttachments = &view, Width = width, Height = height, Layers = 1 };
            CandidateCheck(_vk.CreateFramebuffer(_device, in createFramebuffer, null, out slice.Depth.Framebuffer), "CreateLocalShadowFramebuffer");
            Created();
            CreateShadowFrameBindings(slice, view, target.HasAttributeFrames);
        }
        target.Values = Buffer((ulong)valueBytes, BufferUsageFlags.StorageBufferBit);
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
            { new(DescriptorType.SampledImage, 1), new(DescriptorType.StorageBuffer, 1), new(DescriptorType.Sampler, 2) };
        var pool = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 3, PPoolSizes = sizes };
        CandidateCheck(CreateBudgetDescriptorPool(_device, in pool, null, out target.Pool), "CreateLocalShadowPool");
        Created();
        var layout = _localShadowLayout;
        var allocation = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = target.Pool, DescriptorSetCount = 1, PSetLayouts = &layout };
        CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out target.Set), "AllocateLocalShadowSet");
        Created();
        var depth = new DescriptorImageInfo { ImageView = image.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
        var values = new DescriptorBufferInfo(target.Values.Handle, 0, target.Values.Bytes);
        // Shadow lookups use Gather with the renderer's nearest clamp-to-edge sampler. Products cooked before the
        // sampler existed do not declare binding 2 and keep their per-texel Loads.
        var gather = new DescriptorImageInfo { Sampler = _sampler };
        var compare = new DescriptorImageInfo { Sampler = _localShadowCompareSampler };
        WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[4]
        {
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 0, DescriptorCount = 1,
                DescriptorType = DescriptorType.SampledImage, PImageInfo = &depth },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 1, DescriptorCount = 1,
                DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &values },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 2, DescriptorCount = 1,
                DescriptorType = DescriptorType.Sampler, PImageInfo = &gather },
            new() { SType = StructureType.WriteDescriptorSet, DstSet = target.Set, DstBinding = 3, DescriptorCount = 1,
                DescriptorType = DescriptorType.Sampler, PImageInfo = &compare }
        };
        _vk.UpdateDescriptorSets(_device, 4, writes, 0, null);
    }

    private void EnsureLocalShadowLayout()
    {
        if (_localShadowLayout.Handle != 0) return;
        if (_localShadowCompareSampler.Handle == 0)
        {
            // Bilinear LESS_OR_EQUAL comparison for RenderDirectionalShadow.WithComparisonSampler. Always bound, so the
            // layout does not depend on the scene; only lights that select it read it.
            var sampler = new SamplerCreateInfo { SType = StructureType.SamplerCreateInfo, MagFilter = Filter.Linear, MinFilter = Filter.Linear,
                MipmapMode = SamplerMipmapMode.Nearest, AddressModeU = SamplerAddressMode.ClampToEdge, AddressModeV = SamplerAddressMode.ClampToEdge,
                AddressModeW = SamplerAddressMode.ClampToEdge, CompareEnable = true, CompareOp = CompareOp.LessOrEqual };
            CandidateCheck(_vk.CreateSampler(_device, in sampler, null, out _localShadowCompareSampler), "CreateLocalShadowCompareSampler");
            Created();
        }
        DescriptorSetLayoutBinding* bindings = stackalloc DescriptorSetLayoutBinding[4]
        {
            new(0, DescriptorType.SampledImage, 1, ShaderStageFlags.FragmentBit),
            new(1, DescriptorType.StorageBuffer, 1, ShaderStageFlags.FragmentBit),
            new(2, DescriptorType.Sampler, 1, ShaderStageFlags.FragmentBit),
            new(3, DescriptorType.Sampler, 1, ShaderStageFlags.FragmentBit)
        };
        var create = new DescriptorSetLayoutCreateInfo { SType = StructureType.DescriptorSetLayoutCreateInfo, BindingCount = 4, PBindings = bindings };
        CandidateCheck(CreateBudgetDescriptorSetLayout(_device, in create, null, out _localShadowLayout), "CreateLocalShadowLayout");
        Created();
    }

    private void WriteLocalShadowUniforms(ForwardFrameInput input, ShadowTarget cameraShadow)
    {
        if (_activeLocalShadows is null && !_needsShadowlessFrame) return;
        Span<byte> uniform = stackalloc byte[ForwardLayout.FrameBytes];
        Span<float> threeUniform = stackalloc float[ForwardLayout.FrameBytes / sizeof(float)];
        _uniformBytes.AsSpan(0, ForwardLayout.FrameBytes).CopyTo(uniform);
        var frame = MemoryMarshal.Cast<byte, float>(uniform);
        if (_needsShadowlessFrame)
        {
            var key = (CurrentShadowSlot, cameraShadow.Image.Width, _shadowlessAoAttributes);
            if (!_shadowlessFrames.TryGetValue(key, out var withoutShadow))
            {
                withoutShadow = new();
                try { CreateShadowFrameBindings(withoutShadow, cameraShadow.Image.View, _shadowlessAoAttributes, ShadowlessColorFrameBytes); }
                catch { DestroyDirectionalShadowMap(withoutShadow, true); throw; }
                _shadowlessFrames.Add(key, withoutShadow);
            }
            frame[48] = 0;
            if (ShadowlessColorFrameBytes == ForwardLayout.FrameBytes) Write(withoutShadow.Uniform!, uniform);
            else
            {
                Span<byte> colorUniform = stackalloc byte[_uniformBytes.Length];
                _uniformBytes.CopyTo(colorUniform);
                MemoryMarshal.Cast<byte, float>(colorUniform)[48] = 0;
                Write(withoutShadow.Uniform!, colorUniform);
            }
            _activeShadowlessFrame = withoutShadow;
        }
        if (_activeLocalShadows is not { } target || input.Scene.Lighting is not { } lighting) return;
        int floats = checked((int)target.Values!.Bytes) / sizeof(float);
        Span<float> values = floats <= 1024 ? stackalloc float[floats] : new float[floats];
        values.Clear();
        int layer = 0, offset = 0, cascadeOffset = LocalShadowBaseBytes(lighting) / sizeof(float);
        List<int>? cascadeRadii = null;
        foreach (var light in lighting.DirectLights.Lights)
        {
            if (!lighting.LocalShadows.TryGetValue(light.Id, out var shadow)) continue;
            if (shadow.CascadeCount != 0)
            {
                var camera = input.Scene.DirectionalShadowSelectionCamera ?? input.Scene.Camera;
                var fitted = shadow.ExplicitCascades ?? shadow.Cascades!.Fit(light, camera);
                // Filter 2 selects the comparison sampler in forwardCascadeVisibility.
                Vector(values, offset, new(-fitted.CascadeCount, fitted.ComparisonSampler ? 2 : (float)fitted.Filter, cascadeOffset / 4, layer));
                var metadata = MaterialShaderAuthoring.CascadeShadowData(fitted, 0);
                if (UsesForwardPostShadows) SaveForwardPostShadow(light.Id, layer, fitted.CascadeCount, metadata);
                MemoryMarshal.Cast<byte, float>(metadata.AsSpan()).CopyTo(values[cascadeOffset..]);
                // Each cascade row block is 20 floats: matrix, light ordinal, depth bias, PCF radius, size.
                for (int cascade = 0; cascade < fitted.CascadeCount; cascade++) (cascadeRadii ??= []).Add(cascadeOffset + cascade * 20 + 18);
                cascadeOffset += metadata.Length / sizeof(float);
                foreach (var cascade in fitted.Cascades)
                {
                    Matrix(frame, 16, cascade.ViewProjection);
                    var layerTarget = target.Layers[layer++];
                    layerTarget.Depth.CullingProjection = cascade.ViewProjection;
                    Write(layerTarget.Uniform!, uniform);
                }
                offset += LocalShadowBytesPerLight / sizeof(float);
                continue;
            }
            float near = shadow.Near, far = shadow.Far;
            // A positive near*far retains the square layout. Rectangular receivers reconstruct
            // that product and use the negative slot for height without another buffer read.
            Vector(values, offset, new(near, far, shadow.HeightOverride is int h ? -h : near * far, layer));
            // The sign of map size selects disk PCF without changing the legacy descriptor layout.
            float encodedSize = shadow.Filter == ForwardLocalShadowFilter.Legacy ? shadow.MapSize : -shadow.MapSize;
            Vector(values, offset + 4, new(shadow.Bias, shadow.NormalBias, shadow.Radius, encodedSize));
            if (light.Type == RenderLightType.Point)
            {
                foreach (var axes in PointShadowFaces)
                {
                    var projection = PointShadowProjection(light.Position, axes, near, far);
                    Matrix(frame, 16, projection);
                    var layerTarget = target.Layers[layer++];
                    layerTarget.Depth.CullingProjection = projection;
                    Write(layerTarget.Uniform!, uniform);
                }
            }
            else if (shadow.DirectionalProjection is { } directional)
            {
                if (UsesForwardPostShadows || shadow.PostCompatiblePcf)
                {
                    var metadata = SingleForwardShadowMetadata(directional, shadow);
                    if (UsesForwardPostShadows) SaveForwardPostShadow(light.Id, layer, 1, metadata);
                    if (shadow.PostCompatiblePcf)
                    {
                        // Reuse the cascade sampler with a constant selection plane and one map.
                        Vector(values, offset, new(-1, (float)RenderShadowFilter.Interpolated, cascadeOffset / 4, layer));
                        MemoryMarshal.Cast<byte, float>(metadata.AsSpan()).CopyTo(values[cascadeOffset..]);
                        cascadeOffset += metadata.Length / sizeof(float);
                    }
                }
                Matrix(frame, 16, directional);
                Matrix(values, offset + 8, Matrix4x4.Transpose(directional));
                var layerTarget = target.Layers[layer++];
                layerTarget.Depth.CullingProjection = directional;
                if (shadow.ThreeCamera is { OrthographicOffset: { } lensOffset } camera)
                {
                    // Three's shadow wrappers use these color-only slots for their
                    // light camera. lightRows still contains the exact raster transform
                    // and eyeExposure still carries the explicit surfaceObserver.
                    frame.CopyTo(threeUniform);
                    Matrix(threeUniform, 0, camera.View);
                    threeUniform[3] = lensOffset.X;
                    threeUniform[7] = lensOffset.Y;
                    Vector(threeUniform, 44, camera.Projection);
                    Write(layerTarget.Uniform!, MemoryMarshal.AsBytes(threeUniform));
                }
                else Write(layerTarget.Uniform!, uniform);
            }
            else
            {
                var matrix = ForwardLightShadow.SpotProjection(light, near, far, shadow.Aspect);
                Matrix(frame, 16, matrix);
                Matrix(values, offset + 8, Matrix4x4.Transpose(matrix));
                var layerTarget = target.Layers[layer++];
                layerTarget.Depth.CullingProjection = matrix;
                Write(layerTarget.Uniform!, uniform);
            }
            offset += LocalShadowBytesPerLight / sizeof(float);
        }
        Write(target.Values!, MemoryMarshal.AsBytes(values));
        WriteLocalShadowRadiusSets(target, input.Scene, values, cascadeRadii, input.ColorShadowPcfRadiusLimit);
    }

    private void WriteLocalShadowRadiusSets(LocalShadowTarget target, ForwardScene scene, Span<float> values,
        List<int>? cascadeRadii, int? limit)
    {
        target.ActiveRadii = 0;
        target.ColorRadiusLimit = null;
        if (cascadeRadii is null) return;
        uint radii = 0;
        int maximumRadius = limit ?? RenderDirectionalShadow.MaximumCascadePcfRadius;
        if (scene.Views is { } views)
            foreach (var view in views.Views)
                if (view.ShadowPcfRadius is int radius) radii |= 1u << Math.Min(radius, maximumRadius);
        foreach (var material in scene.Materials)
            if (material.ShadowPcfRadius is int radius) radii |= 1u << Math.Min(radius, maximumRadius);
        if (radii == 0 && limit is null) return;

        Span<float> copy = stackalloc float[values.Length];
        if (limit is int cap)
        {
            target.LimitedRadiusSet ??= CreateLocalShadowRadiusSet(target);
            values.CopyTo(copy);
            foreach (int index in cascadeRadii) copy[index] = Math.Min(values[index], cap);
            Write(target.LimitedRadiusSet.Value.Values, MemoryMarshal.AsBytes(copy));
            target.ColorRadiusLimit = cap;
        }
        if (radii == 0) return;
        target.RadiusSets ??= [];
        while (radii != 0)
        {
            int radius = BitOperations.TrailingZeroCount(radii);
            radii &= radii - 1;
            if (!target.RadiusSets.TryGetValue(radius, out var radiusSet))
                target.RadiusSets[radius] = radiusSet = CreateLocalShadowRadiusSet(target);
            values.CopyTo(copy);
            foreach (int index in cascadeRadii) copy[index] = radius;
            Write(radiusSet.Values, MemoryMarshal.AsBytes(copy));
            target.ActiveRadii |= 1u << radius;
        }
    }

    private (NativeBuffer Values, DescriptorPool Pool, DescriptorSet Set) CreateLocalShadowRadiusSet(LocalShadowTarget target)
    {
        NativeBuffer? buffer = null;
        DescriptorPool pool = default;
        try
        {
            buffer = Buffer(target.Values!.Bytes, BufferUsageFlags.StorageBufferBit);
            DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[3]
                { new(DescriptorType.SampledImage, 1), new(DescriptorType.StorageBuffer, 1), new(DescriptorType.Sampler, 2) };
            var create = new DescriptorPoolCreateInfo { SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 1, PoolSizeCount = 3, PPoolSizes = sizes };
            CandidateCheck(CreateBudgetDescriptorPool(_device, in create, null, out pool), "CreateLocalShadowRadiusPool");
            Created();
            var layout = _localShadowLayout;
            var allocation = new DescriptorSetAllocateInfo { SType = StructureType.DescriptorSetAllocateInfo, DescriptorPool = pool, DescriptorSetCount = 1, PSetLayouts = &layout };
            CandidateCheck(_vk.AllocateDescriptorSets(_device, in allocation, out var set), "AllocateLocalShadowRadiusSet");
            Created();
            var depth = new DescriptorImageInfo { ImageView = target.Image!.View, ImageLayout = ImageLayout.DepthStencilReadOnlyOptimal };
            var values = new DescriptorBufferInfo(buffer.Handle, 0, buffer.Bytes);
            var gather = new DescriptorImageInfo { Sampler = _sampler };
            var compare = new DescriptorImageInfo { Sampler = _localShadowCompareSampler };
            WriteDescriptorSet* writes = stackalloc WriteDescriptorSet[4]
            {
                new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = DescriptorType.SampledImage, PImageInfo = &depth },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = DescriptorType.StorageBuffer, PBufferInfo = &values },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &gather },
                new() { SType = StructureType.WriteDescriptorSet, DstSet = set, DstBinding = 3, DescriptorCount = 1, DescriptorType = DescriptorType.Sampler, PImageInfo = &compare }
            };
            _vk.UpdateDescriptorSets(_device, 4, writes, 0, null);
            return (buffer, pool, set);
        }
        catch
        {
            if (!_poisoned)
            {
                if (pool.Handle != 0) { _vk.DestroyDescriptorPool(_device, pool, null); Destroyed(); }
                if (buffer is not null) Free(buffer);
            }
            throw;
        }
    }

    private static Matrix4x4 PointShadowProjection(Vector3 origin, (Vector3 Forward, Vector3 Right, Vector3 Down) axes, float near, float far)
    {
        var (forward, right, down) = axes;
        var translation = new Vector3(-Vector3.Dot(origin, right), -Vector3.Dot(origin, down), -Vector3.Dot(origin, forward));
        float depth = far / (far - near);
        return new(right.X, down.X, forward.X * depth, forward.X, right.Y, down.Y, forward.Y * depth, forward.Y,
            right.Z, down.Z, forward.Z * depth, forward.Z, translation.X, translation.Y, translation.Z * depth - near * depth, translation.Z);
    }

    private void RecordLocalShadows(ForwardFrameInput input, List<ForwardInstance> instances)
    {
        if (_activeLocalShadows is not { } target || input.Scene.Lighting is not { } lighting) return;
        int layer = 0;
        foreach (var light in lighting.DirectLights.Lights)
        {
            if (!lighting.LocalShadows.TryGetValue(light.Id, out var shadow)) continue;
            int faces = LocalShadowLayerCount(light, shadow);
            var explicitMaps = shadow.ExplicitCascades;
            var maps = explicitMaps?.Cascades;
            for (int face = 0; face < faces; face++, layer++)
            {
                uint size = (uint)(maps?[face].Size ?? shadow.MapSize);
                string? update = LocalShadowUpdateReason(layer);
                if (ReusesLocalShadowLayer(layer))
                {
                    if (RecordShadowWork) _gpuProfileShadows.Add(new(light.Id, face, size, 0, 0) { Update = update });
                    continue;
                }
                uint height = (uint)(maps?[face].Size ?? shadow.MapHeight);
                RecordShadow(input, target.Layers[layer].Depth, instances, size, light.Id, face,
                    explicitMaps, maps?[face].Layers ?? uint.MaxValue, update, height);
                if (_localShadowReadbackEnabled) target.Layers[layer].Depth.LastDrawnSize = new(size, height);
            }
        }
        PrepareLocalShadowCommit();
    }

    private (CompiledRenderGraph Basis, bool Preserved, RenderPipelineShaderPaths Paths,
        CompiledRenderGraph Graph)? _presentationShadows;

    // Only the private GPU graph is reusable. A diagnostic graph escapes to
    // the caller, and a retained shadow changes the initial image layout.
    private CompiledRenderGraph PresentationShadows(CompiledRenderGraph graph)
    {
        if (_activeLocalShadows is null || UsesForwardPostShadows) return graph;
        bool preserve = PreservesLocalShadows;
        if (_presentationShadows is { } cache && ReferenceEquals(graph, cache.Basis) &&
            ReferenceEquals(_pipelinePaths, cache.Paths) && preserve == cache.Preserved)
            return cache.Graph;
        var result = AddLocalShadowGraph(graph, PipelineGraphCapacity);
        _presentationShadows = (graph, preserve, _pipelinePaths!, result);
        return result;
    }

    private CompiledRenderGraph AddLocalShadowGraph(CompiledRenderGraph graph, RenderGraphCapacity capacity)
    {
        if (_activeLocalShadows is null) return graph;
        if (UsesForwardPostShadows) return graph;
        if (graph.Resources.Any(resource => resource.Id == LocalShadowResource))
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_RESOURCE_ID", $"'{LocalShadowResource}' is reserved by Forward.");
        string format = _depthFormat == Format.D32Sfloat ? "D32_SFLOAT" : "D16_UNORM";
        // A frame that keeps a previous cascade map imports the array in the layout the last frame left it in.
        var resource = PreservesLocalShadows
            ? new GraphResource(LocalShadowResource, "depth", format, true, null) { InitialAccess = "sampled-read" }
            : new GraphResource(LocalShadowResource, "depth", format, false, null);
        var resources = graph.Resources.Append(resource);
        var passes = graph.Passes.Select(AddLocalShadowAccess);
        return RenderGraphCompiler.Compile(new(resources.ToArray(), passes.ToArray()), capacity,
            _pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes) with { Scope = graph.Scope };
    }

    private static GraphPass AddLocalShadowAccess(GraphPass pass) => pass.Id switch
    {
        "shadow-pass" => pass with { Label = "Camera directional / Forward light depth array", Accesses = [..pass.Accesses, new(LocalShadowResource, "depth-write")] },
        "forward-pass" or "transparent-pass" => pass with { Accesses = [..pass.Accesses, new(LocalShadowResource, "sampled-read")] },
        _ => pass
    };

    private void FreeLocalShadowTarget(LocalShadowTarget target)
    {
        if (target.Pool.Handle != 0) { _vk.DestroyDescriptorPool(_device, target.Pool, null); Destroyed(); }
        if (target.Set.Handle != 0) Destroyed();
        foreach (var layer in target.Layers)
        {
            if (layer.Depth.MergedInstances is { } merged) Free(merged);
            var buffer = layer.Uniform;
            DestroyDirectionalShadowMap(layer, false);
            if (buffer is not null) Free(buffer);
        }
        foreach (var view in target.Views)
            if (view.Handle != 0) { _vk.DestroyImageView(_device, view, null); Destroyed(); }
        if (target.RadiusSets is not null)
            foreach (var viewSet in target.RadiusSets.Values)
                FreeRadiusSet(viewSet);
        if (target.LimitedRadiusSet is { } limited) FreeRadiusSet(limited);
        if (target.Values is not null) Free(target.Values);
        if (target.Image is not null) Free(target.Image);
    }

    private void FreeRadiusSet((NativeBuffer Values, DescriptorPool Pool, DescriptorSet Set) radiusSet)
    {
        _vk.DestroyDescriptorPool(_device, radiusSet.Pool, null);
        Destroyed();
        Destroyed(); // the set allocated from the pool
        Free(radiusSet.Values);
    }

    private void DestroyForwardLocalShadows()
    {
        foreach (var target in _localShadowTargets.Values) FreeLocalShadowTarget(target);
        foreach (var target in _shadowlessFrames.Values) DestroyDirectionalShadowMap(target, true);
        foreach (var layout in _localShadowLayouts.Values) { _vk.DestroyPipelineLayout(_device, layout, null); Destroyed(); }
        if (_localShadowLayout.Handle != 0) { _vk.DestroyDescriptorSetLayout(_device, _localShadowLayout, null); Destroyed(); }
        if (_localShadowCompareSampler.Handle != 0) { _vk.DestroySampler(_device, _localShadowCompareSampler, null); Destroyed(); }
    }
}
