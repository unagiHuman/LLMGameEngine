using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Retained GPU cube and the update scheduled by the last completed frame.</summary>
public sealed record ForwardCubeInspection(string Id, int FaceSize, bool Updated, long Generation, int SpecularMips,
    int DiffuseSize, long NativeBytes);
public enum ForwardCubePlane { Captured, Diffuse, Specular }

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ForwardCubeKey(string Id, int Size, int Instances, uint ShadowSize, bool Shadowless,
        RenderCubePrefilter? Prefilter, RenderViewColorFormat? SampleFormat, bool Mipmaps);

    private sealed class ForwardCubeTarget(ForwardCubeKey key)
    {
        public ForwardCubeKey Key = key;
        public List<RenderViewTarget> Faces { get; } = [];
        public List<ImageView> FilterViews { get; } = [];
        public List<CubeFilterJob> FilterJobs { get; } = [];
        public DescriptorPool FilterPool;
        public NativeImage? Source;
        public NativeImage? Samples;
        public NativeImage SampleImage => Samples ?? Source!;
        public NativeImage? Diffuse;
        public NativeImage? Specular;
        public SceneEnvironmentTarget? Environment;
        public long Generation;
        public bool Update;
        public int? AfterViews;
        public long NativeBytes => Faces.Sum(face => face.NativeBytes) +
            checked((long)((Source?.Allocation ?? 0) + (Samples?.Allocation ?? 0) + (Diffuse?.Allocation ?? 0) + (Specular?.Allocation ?? 0)
                + (Environment?.Parameters?.Allocation ?? 0)));
    }

    private ForwardCubeTarget? _forwardCube;
    private bool _recordingCubeFace;
    private bool CubeUsesFullColorPass => HdrAttachmentFormat != Format.R32G32B32A32Sfloat;
    private ForwardCubeInspection? _cubeInspection;

    public ForwardCubeInspection? InspectRenderCube()
    {
        Own();
        return _cubeInspection;
    }

    private void ValidateRenderCube(ForwardScene scene)
    {
        if (scene.Views?.CubeCapture is not { } capture) return;
        if (capture.FaceSize > _deviceLimits.MaxImageDimensionCube)
            throw new RenderContractException("TARGET_RENDER_CUBE_DEVICE_SIZE", capture.Id);
        RequireViewFormat(Format.R32G32B32A32Sfloat, FormatFeatureFlags.SampledImageBit
            | FormatFeatureFlags.SampledImageFilterLinearBit
            | (capture.Prefilter is null ? 0 : FormatFeatureFlags.StorageImageBit));
        var format = CubeSampleFormat(capture.SampleColorFormat);
        if (format != Format.R32G32B32A32Sfloat || capture.GenerateMipmaps && capture.Prefilter is null)
        {
            RequireViewFormat(Format.R32G32B32A32Sfloat, FormatFeatureFlags.BlitSrcBit);
            RequireViewFormat(format, FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit |
                FormatFeatureFlags.BlitDstBit | (capture.GenerateMipmaps && capture.Prefilter is null ? FormatFeatureFlags.BlitSrcBit : 0));
        }
        if (!capture.Update && !capture.CaptureIfMissing && !HasCompletedCube(capture))
            throw new RenderContractException("RENDER_CUBE_UPDATE_REQUIRED",
                $"{capture.Id}: set Update for the first capture, or enable CaptureIfMissing.");
    }

    private static bool IsCompletedCube(ForwardCubeTarget? target, RenderCubeCapture capture)
        => target is { Generation: > 0 } && target.Key.Id == capture.Id &&
            target.Key.Size == capture.FaceSize && target.Key.Prefilter == capture.Prefilter &&
            target.Key.SampleFormat == capture.SampleColorFormat && target.Key.Mipmaps == capture.GenerateMipmaps;

    private ForwardCubeTarget? RetainedResizeCube(RenderCubeCapture capture)
    {
        var prior = _resizeCandidate && !capture.Update ? _developmentDonor?._forwardCube : null;
        return IsCompletedCube(prior, capture) ? prior : null;
    }

    private bool HasCompletedCube(RenderCubeCapture capture)
        => IsCompletedCube(_forwardCube, capture) || RetainedResizeCube(capture) is not null;

    private bool WillCaptureCube(RenderCubeCapture capture)
        => capture.Update || capture.CaptureIfMissing && !HasCompletedCube(capture);

    private static Format CubeSampleFormat(RenderViewColorFormat? format) => format switch
    {
        RenderViewColorFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
        RenderViewColorFormat.Rgba16Float => Format.R16G16B16A16Sfloat,
        _ => Format.R32G32B32A32Sfloat
    };

    private ForwardCubeTarget CreateForwardCubeTarget(ForwardCubeKey key, RenderCubeCapture capture, ShadowTarget shadow,
        ForwardCubeTarget? retained)
    {
        var target = new ForwardCubeTarget(key);
        try
        {
            uint size = (uint)key.Size;
            var usage = ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit;
            if (capture.Prefilter is not null) usage |= ImageUsageFlags.StorageBit;
            NativeImage CubeImage(uint dimension, uint mips, Format format = Format.R32G32B32A32Sfloat)
                => Image(dimension, dimension, format, usage, ImageAspectFlags.ColorBit, mips, cube: true);

            var sampleFormat = CubeSampleFormat(capture.SampleColorFormat);
            target.Source = BorrowResizeImage(retained?.Source) ?? CubeImage(size, (uint)capture.SourceMips,
                capture.Prefilter is null ? sampleFormat : Format.R32G32B32A32Sfloat);
            if (capture.SeparateSampleImage)
                target.Samples = BorrowResizeImage(retained?.Samples) ?? Image(size, size, sampleFormat,
                    usage & ~ImageUsageFlags.StorageBit, ImageAspectFlags.ColorBit, (uint)capture.SampleMips, cube: true);
            target.Generation = retained?.Generation ?? 0;
            AllocateCubeFaces(target, key, shadow, retained);
            if (capture.Prefilter is { } options)
            {
                target.Diffuse = BorrowResizeImage(retained?.Diffuse) ?? CubeImage((uint)options.DiffuseSize, 1);
                target.Specular = BorrowResizeImage(retained?.Specular) ?? CubeImage(size, (uint)capture.SpecularMips);
                CreateSceneEnvironmentLayout();
                EnsureCubeFilterPipelines();
                CreateCubeFilterJobs(target, capture);
            }
            return target;
        }
        catch
        {
            DestroyForwardCubeTarget(target);
            throw;
        }
    }

    // Instance growth can replace the face framebuffers without losing the
    // sampled generation. Stage all six before releasing the old framebuffers.
    private void AllocateCubeFaces(ForwardCubeTarget target, ForwardCubeKey key, ShadowTarget shadow, ForwardCubeTarget? retained)
    {
        var faces = new List<RenderViewTarget>(6);
        try
        {
            for (int face = 0; face < 6; face++)
                faces.Add(CreateRenderViewTarget(new(key.Id, key.Size, key.Size, RenderViewColorFormat.Rgba32Float,
                    false, key.Instances, key.ShadowSize, key.Shadowless), shadow,
                    discardUnusedAttachments: Msaa != RenderMsaaSamples.Disabled, fullColorCube: CubeUsesFullColorPass,
                    retained: retained?.Faces[face]));
        }
        catch
        {
            foreach (var face in faces) DestroyRenderViewTarget(face);
            throw;
        }
        foreach (var face in target.Faces) DestroyRenderViewTarget(face);
        target.Faces.Clear();
        target.Faces.AddRange(faces);
        target.Key = key;
    }

    private void PrepareForwardCube(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        InstancePackingSnapshot? packed)
    {
        if (input.Scene.Views?.CubeCapture is not { } capture)
        {
            DestroyForwardCube();
            return;
        }
        PrepareCubeCapture(input, shadow, shadowSize, displacementBounds, packed, capture);
    }

    private void PrepareCubeCapture(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        InstancePackingSnapshot? packed, RenderCubeCapture capture)
    {
        var views = input.Scene.Views!;
        var previous = _forwardCube;
        bool update = WillCaptureCube(capture);
        // An updating cube needs private storage until its trial frame passes. A captured
        // cube whose update was skipped can keep its finished images and generation.
        var retained = !update ? RetainedResizeCube(capture) : null;
        int count = Math.Max(previous?.Key.Instances ?? 0, input.Scene.Instances.Length);
        var key = new ForwardCubeKey(capture.Id, capture.FaceSize, count, shadowSize, _needsShadowlessFrame,
            capture.Prefilter, capture.SampleColorFormat, capture.GenerateMipmaps);
        if (update && capture.AfterViews is not null && previous is not null &&
            previous.Key != key && IsCompletedCube(previous, capture))
            AllocateCubeFaces(previous, key, shadow, null);
        var target = previous is not null && (!update || previous.Key == key)
            ? previous : CreateForwardCubeTarget(key, capture, shadow, retained);
        try
        {
            if (!update && target.Generation == 0)
                throw new RenderContractException("RENDER_CUBE_UPDATE_REQUIRED", capture.Id);
            target.Update = update;
            target.AfterViews = capture.AfterViews;
            if (update)
            {
                var instances = input.Scene.Instances.Where(instance =>
                    views.IncludesCube(capture, input.Scene.Materials[instance.MaterialIndex].Id, instance)).ToArray();
                // A cube's explicit clear is its background, independent of the main view's sky.
                var faceInput = capture.ClearColor is null ? input : input with { Scene = input.Scene with { EnvironmentBackground = null } };
                for (int index = 0; index < 6; index++)
                {
                    var camera = capture.Camera(input.Scene.Camera, (CubeFace)index);
                    var face = new RenderView2D(capture.Id, camera, RenderViewExtent.Fixed(capture.FaceSize, capture.FaceSize));
                    PrepareRenderView(faceInput, target.Faces[index], views, face, shadowSize, displacementBounds, instances, packed);
                    target.Faces[index].ReverseWinding = true;
                }
            }
            var lighting = input.Scene.Environment;
            PrepareCubeEnvironment(target, lighting?.ViewCaptureId is not null ? lighting : _sceneEnvironment?.MaterialCube);
        }
        catch
        {
            if (target != previous) DestroyForwardCubeTarget(target);
            throw;
        }
        _forwardCube = target;
        if (target != previous && previous is not null) DestroyForwardCubeTarget(previous);
        BindCubePrograms(views, target);
    }


    private void BindCubePrograms(RenderViews views, ForwardCubeTarget target)
    {
        if (RecordingLocalFrame) return; // The completed cube is included in the 2D view binding check.
        int first = _renderViewImageBindings.Count;
        CollectCubeProgramBindings(views, target, _renderViewImageBindings);
        for (int i = first; i < _renderViewImageBindings.Count; i++)
        {
            var binding = _renderViewImageBindings[i];
            WriteRenderViewProgramImage(binding);
        }
    }

    private void CollectCubeProgramBindings(RenderViews views, ForwardCubeTarget target, List<RenderViewImageBinding> bindings)
    {
        foreach (var input in views.CubeMaterialInputs)
        {
            var material = _materials[input.MaterialId];
            var package = material.Program!.Package;
            var program = package.Fragment;
            int index = TextureResourceIndex(program, input.SampleName);
            uint slot = (uint)MaterialShaderAuthoring.TextureBinding(program, index);
            var original = material.ProgramImages[input.SampleName];
            int metadata = material.Program.TextureMetadataSlot ??= MaterialShaderAuthoring.TextureMetadataSlot(program, package.Vertex);
            int mipOffset = checked(16 * (metadata + index));
            bindings.Add(new(material.ProgramSet, slot, original, target.SampleImage, material, mipOffset));
        }
    }

    private void PrepareCubeEnvironment(ForwardCubeTarget target, ForwardEnvironment? lighting)
    {
        var previous = target.Environment;
        if (lighting?.ViewCaptureId is null)
        {
            target.Environment = null;
            if (previous is not null) DestroySceneEnvironmentTarget(previous);
            return;
        }
        var fallback = _sceneEnvironment!;
        if (previous is not null && previous.Lighting == lighting && previous.Dfg == fallback.Dfg &&
            previous.Background == fallback.Background && previous.Cubes.Values.SequenceEqual(fallback.Cubes.Values)) return;
        var next = new SceneEnvironmentTarget(lighting, fallback.Background, false) { BorrowImages = true, Dfg = fallback.Dfg };
        foreach (var (hash, image) in fallback.Cubes) next.Cubes.Add(hash, image);
        try { CreateSceneEnvironmentSet(next, target.Diffuse, target.Specular); }
        catch
        {
            DestroySceneEnvironmentTarget(next);
            throw;
        }
        target.Environment = next;
        if (previous is not null) DestroySceneEnvironmentTarget(previous);
    }

    private DescriptorSet EffectiveMaterialEnvironmentSet(SceneEnvironmentTarget fallback, ForwardEnvironment? material)
    {
        if ((!_recordingCubeFace || _forwardCube?.AfterViews is not null) &&
            (material ?? fallback.Lighting)?.ViewCaptureId is not null && _forwardCube?.Environment is { } live)
            return live.Set;
        if (material is { ViewCaptureId: null } && fallback.MaterialSets?.TryGetValue(material, out var owned) == true)
            return owned.Set;
        return fallback.Set;
    }

    // Before the first ordered capture even the preceding views and the cube
    // itself can sample every level of the public cube or its convolution.
    private void InitializeCubeReaders(RenderCubeCapture? capture)
    {
        if (_forwardCube is not { Update: true, Generation: 0, AfterViews: not null } target) return;
        var prior = _resizeCandidate ? _developmentDonor?._forwardCube : null;
        if (!IsCompletedCube(prior, capture!)) prior = null;
        Initialize(target.SampleImage, prior?.SampleImage);
        if (target.Diffuse is { } diffuse) Initialize(diffuse, prior?.Diffuse);
        if (target.Specular is { } specular) Initialize(specular, prior?.Specular);

        void Initialize(NativeImage image, NativeImage? source)
        {
            if (source is not null)
            {
                for (uint mip = 0; mip < image.MipLevels; mip++)
                    BlitCubeMip(source, mip, image, mip, Filter.Nearest);
                return;
            }
            var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, image.MipLevels, 0, 6);
            var barrier = CubeMipTransition(image, 0, ImageLayout.Undefined, ImageLayout.TransferDstOptimal, 0, AccessFlags.TransferWriteBit);
            barrier.SubresourceRange = range;
            _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, 0, null, 0, null, 1, in barrier);
            ClearColorValue black = default;
            _vk.CmdClearColorImage(_command, image.Handle, ImageLayout.TransferDstOptimal, &black, 1, &range);
            barrier = CubeMipTransition(image, 0, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            barrier.SubresourceRange = range;
            _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, CubeReaders, 0, 0, null, 0, null, 1, in barrier);
        }
    }

    private const PipelineStageFlags CubeReaders = PipelineStageFlags.VertexShaderBit | PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;

    private void RecordCubeAt(int boundary, ref int draws, ref int instanceDraws)
    {
        if (_forwardCube is not { Update: true } target || (target.AfterViews ?? 0) != boundary) return;
        int work = BeginGpuWork("forward-cube");
        RecordForwardCube(target, ref draws, ref instanceDraws);
        EndGpuWork("forward-cube", work);
    }

    private void RecordForwardCube(ForwardCubeTarget target, ref int draws, ref int instanceDraws)
    {
        var cube = target.Source!;
        if (CubeUsesFullColorPass && target.Faces[0].Input?.Scene.EnvironmentBackground is not null &&
            _fullColorCubeBackgroundPipeline.Handle == 0)
            _fullColorCubeBackgroundPipeline = Pipeline(ReadSceneEnvironmentShader("scene-environment-background.vert.spv", 0),
                ReadSceneEnvironmentShader("scene-environment-background.frag.spv", 4), OffscreenViewPass(false, Format.R32G32B32A32Sfloat),
                _sceneEnvironmentLayout, false, false, true, sceneBackground: true);
        _recordingCubeFace = true;
        try
        {
            foreach (var record in target.Faces)
                RecordRenderViewRaster(record, ref draws, ref instanceDraws);
        }
        finally { _recordingCubeFace = false; }

        // Six independent attachments let every face sample the same completed
        // generation. Only now may copies, blits and convolution overwrite it.
        CubeMipBarrier(cube, 0, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            CubeReaders | PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit, AccessFlags.TransferWriteBit);
        for (int face = 0; face < 6; face++)
        {
            var raster = target.Faces[face].Raster!;
            Transition(raster, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
                PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
                AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
            CopyCubeLevels(raster, 0, cube, 0, (uint)face, 1, Filter.Nearest);
        }
        CubeMipBarrier(cube, 0, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, CubeReaders,
            AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        RecordCubeFilter(target);
        if (target.Key.Prefilter is null && target.Key.Mipmaps)
            for (uint mip = 1; mip < cube.MipLevels; mip++)
                BlitCubeMip(cube, mip - 1, cube, mip, Filter.Linear);
        if (target.Samples is { } samples)
            for (uint mip = 0; mip < samples.MipLevels; mip++)
                BlitCubeMip(cube, mip, samples, mip, Filter.Nearest);
    }

    private void BlitCubeMip(NativeImage source, uint from, NativeImage destination, uint to, Filter filter)
    {
        const PipelineStageFlags readers = CubeReaders;
        CubeMipBarrier(source, from, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
            readers, PipelineStageFlags.TransferBit, AccessFlags.ShaderReadBit, AccessFlags.TransferReadBit);
        CubeMipBarrier(destination, to, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            readers | PipelineStageFlags.TransferBit, PipelineStageFlags.TransferBit, AccessFlags.TransferWriteBit, AccessFlags.TransferWriteBit);
        CopyCubeLevels(source, from, destination, to, 0, 6, filter);
        CubeMipBarrier(source, from, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
        CubeMipBarrier(destination, to, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, readers, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
    }

    private void CopyCubeLevels(NativeImage source, uint from, NativeImage destination, uint to,
        uint destinationLayer, uint layers, Filter filter)
    {
        var src = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, from, 0, layers);
        var dst = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, to, destinationLayer, layers);
        uint size = Math.Max(1, destination.Width >> (int)to);
        uint sourceSize = Math.Max(1, source.Width >> (int)from);
        if (source.Format == destination.Format && size == sourceSize)
        {
            var copy = new ImageCopy { SrcSubresource = src, DstSubresource = dst, Extent = new(size, size, 1) };
            _vk.CmdCopyImage(_command, source.Handle, ImageLayout.TransferSrcOptimal, destination.Handle,
                ImageLayout.TransferDstOptimal, 1, in copy);
            return;
        }
        var blit = new ImageBlit { SrcSubresource = src, DstSubresource = dst };
        blit.SrcOffsets[1] = new((int)sourceSize, (int)sourceSize, 1);
        blit.DstOffsets[1] = new((int)size, (int)size, 1);
        _vk.CmdBlitImage(_command, source.Handle, ImageLayout.TransferSrcOptimal, destination.Handle,
            ImageLayout.TransferDstOptimal, 1, &blit, filter);
    }

    private void CommitForwardCubeInspection()
    {
        if (_forwardCube is not { } target) return;
        if (target.Update) target.Generation++;
        _cubeInspection = new(target.Key.Id, target.Key.Size, target.Update, target.Generation,
            (int)(target.Specular?.MipLevels ?? 0), (int)(target.Diffuse?.Width ?? 0), target.NativeBytes);
    }

    /// <summary>Explicit diagnostic readback of the six faces of one mip, in Vulkan cube order.</summary>
    public float[][] ReadRenderCube(ForwardCubePlane plane = ForwardCubePlane.Captured, int mip = 0)
    {
        Own();
        if (_forwardCube is not { Generation: > 0 } target)
            throw new RenderContractException("RENDER_CUBE_READBACK");
        var image = plane switch
        {
            ForwardCubePlane.Captured => target.SampleImage,
            ForwardCubePlane.Diffuse => target.Diffuse,
            ForwardCubePlane.Specular => target.Specular,
            _ => null
        };
        if (image is null || mip < 0 || mip >= image.MipLevels)
            throw new RenderContractException("RENDER_CUBE_READBACK");
        uint size = Math.Max(1, image.Width >> mip);
        int scalars = checked((int)(size * size * 4));
        int scalarBytes = image.Format switch { Format.R8G8B8A8Unorm => 1, Format.R16G16B16A16Sfloat => 2, _ => sizeof(float) };
        ulong bytes = (ulong)(6 * scalars * scalarBytes);
        Wait();
        var staging = EnsureTensorReadback(bytes);
        Begin();
        const PipelineStageFlags readers = PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit;
        CubeMipBarrier(image, (uint)mip, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal,
            readers, PipelineStageFlags.TransferBit, AccessFlags.ShaderReadBit, AccessFlags.TransferReadBit);
        var copy = new BufferImageCopy { ImageSubresource = new(ImageAspectFlags.ColorBit, (uint)mip, 0, 6), ImageExtent = new(size, size, 1) };
        _vk.CmdCopyImageToBuffer(_command, image.Handle, ImageLayout.TransferSrcOptimal, staging.Handle, 1, in copy);
        CubeMipBarrier(image, (uint)mip, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, readers, AccessFlags.TransferReadBit, AccessFlags.ShaderReadBit);
        var host = new BufferMemoryBarrier { SType = StructureType.BufferMemoryBarrier, Buffer = staging.Handle, Size = bytes,
            SrcAccessMask = AccessFlags.TransferWriteBit, DstAccessMask = AccessFlags.HostReadBit,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored, DstQueueFamilyIndex = Vk.QueueFamilyIgnored };
        _vk.CmdPipelineBarrier(_command, PipelineStageFlags.TransferBit, PipelineStageFlags.HostBit, 0, 0, null, 1, in host, 0, null);
        Submit();
        var buffer = ReadPipelineBuffer(staging, checked((int)bytes));
        var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            var row = buffer.AsSpan(face * scalars * scalarBytes, scalars * scalarBytes);
            if (scalarBytes == sizeof(float))
            {
                faces[face] = MemoryMarshal.Cast<byte, float>(row).ToArray();
                continue;
            }
            var values = faces[face] = new float[scalars];
            if (scalarBytes == 1)
                for (int i = 0; i < values.Length; i++) values[i] = row[i] / 255f;
            else
            {
                var halves = MemoryMarshal.Cast<byte, Half>(row);
                for (int i = 0; i < values.Length; i++) values[i] = (float)halves[i];
            }
        }
        return faces;
    }

    private void DestroyForwardCubeTarget(ForwardCubeTarget target)
    {
        if (target.Environment is { } environment) DestroySceneEnvironmentTarget(environment);
        DestroyViewPool(target.FilterPool, target.FilterJobs.Count);
        foreach (var view in target.FilterViews)
        {
            _vk.DestroyImageView(_device, view, null);
            Destroyed();
        }
        foreach (var face in target.Faces) DestroyRenderViewTarget(face);
        if (target.Samples is not null) Free(target.Samples);
        if (target.Source is not null) Free(target.Source);
        if (target.Specular is not null) Free(target.Specular);
        if (target.Diffuse is not null) Free(target.Diffuse);
    }

    private void DestroyForwardCube()
    {
        if (_forwardCube is { } target) DestroyForwardCubeTarget(target);
        _forwardCube = null;
        _cubeInspection = null;
    }
}
