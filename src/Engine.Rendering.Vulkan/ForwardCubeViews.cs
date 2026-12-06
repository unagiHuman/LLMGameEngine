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
        RenderCubePrefilter? Prefilter);

    private sealed class ForwardCubeTarget(ForwardCubeKey key)
    {
        public ForwardCubeKey Key { get; } = key;
        public List<RenderViewTarget> Faces { get; } = [];
        public List<ImageView> FilterViews { get; } = [];
        public List<CubeFilterJob> FilterJobs { get; } = [];
        public DescriptorPool FilterPool;
        public NativeImage? Source;
        public NativeImage? Diffuse;
        public NativeImage? Specular;
        public SceneEnvironmentTarget? Environment;
        public long Generation;
        public bool Update;
        public long NativeBytes => Faces.Sum(face => face.NativeBytes) +
            checked((long)((Source?.Allocation ?? 0) + (Diffuse?.Allocation ?? 0) + (Specular?.Allocation ?? 0)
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
        if (!capture.Update && !capture.CaptureIfMissing && !HasCompletedCube(capture))
            throw new RenderContractException("RENDER_CUBE_UPDATE_REQUIRED",
                $"{capture.Id}: set Update for the first capture, or enable CaptureIfMissing.");
    }

    private static bool IsCompletedCube(ForwardCubeTarget? target, RenderCubeCapture capture)
        => target is { Generation: > 0 } && target.Key.Id == capture.Id &&
            target.Key.Size == capture.FaceSize && target.Key.Prefilter == capture.Prefilter;

    private ForwardCubeTarget? RetainedResizeCube(RenderCubeCapture capture)
    {
        var prior = _resizeCandidate && !capture.Update ? _developmentDonor?._forwardCube : null;
        return IsCompletedCube(prior, capture) ? prior : null;
    }

    private bool HasCompletedCube(RenderCubeCapture capture)
        => IsCompletedCube(_forwardCube, capture) || RetainedResizeCube(capture) is not null;

    private bool WillCaptureCube(RenderCubeCapture capture)
        => capture.Update || capture.CaptureIfMissing && !HasCompletedCube(capture);

    private ForwardCubeTarget CreateForwardCubeTarget(ForwardCubeKey key, RenderCubeCapture capture, ShadowTarget shadow,
        ForwardCubeTarget? retained)
    {
        var target = new ForwardCubeTarget(key);
        try
        {
            uint size = (uint)key.Size;
            var usage = ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit;
            if (capture.Prefilter is not null) usage |= ImageUsageFlags.StorageBit;
            NativeImage CubeImage(uint dimension, uint mips)
                => Image(dimension, dimension, Format.R32G32B32A32Sfloat, usage, ImageAspectFlags.ColorBit, mips, cube: true);

            target.Source = BorrowResizeImage(retained?.Source) ?? CubeImage(size, (uint)capture.SourceMips);
            target.Generation = retained?.Generation ?? 0;
            for (int face = 0; face < 6; face++)
                target.Faces.Add(CreateRenderViewTarget(new(capture.Id, key.Size, key.Size, RenderViewColorFormat.Rgba32Float,
                    false, key.Instances, key.ShadowSize, key.Shadowless), shadow,
                    discardUnusedAttachments: Msaa != RenderMsaaSamples.Disabled, fullColorCube: CubeUsesFullColorPass,
                    retained: retained?.Faces[face]));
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

    private void PrepareForwardCube(ForwardFrameInput input, ShadowTarget shadow, uint shadowSize, float[] displacementBounds,
        InstancePackingSnapshot? packed)
    {
        if (input.Scene.Views?.CubeCapture is not { } capture)
        {
            DestroyForwardCube();
            return;
        }
        var views = input.Scene.Views;
        var previous = _forwardCube;
        bool update = WillCaptureCube(capture);
        // An updating cube needs private storage until its trial frame passes. A captured
        // cube whose update was skipped can keep its finished images and generation.
        var retained = !update ? RetainedResizeCube(capture) : null;
        int count = Math.Max(previous?.Key.Instances ?? 0, input.Scene.Instances.Length);
        var key = new ForwardCubeKey(capture.Id, capture.FaceSize, count, shadowSize, _needsShadowlessFrame, capture.Prefilter);
        var target = previous is not null && (!update || previous.Key == key)
            ? previous : CreateForwardCubeTarget(key, capture, shadow, retained);
        try
        {
            if (!update && target.Generation == 0)
                throw new RenderContractException("RENDER_CUBE_UPDATE_REQUIRED", capture.Id);
            target.Update = update;
            if (update)
            {
                var instances = input.Scene.Instances.Where(instance =>
                    views.IncludesCube(capture, input.Scene.Materials[instance.MaterialIndex].Id, instance)).ToArray();
                for (int index = 0; index < 6; index++)
                {
                    var camera = capture.Camera(input.Scene.Camera, (CubeFace)index);
                    var face = new RenderView2D(capture.Id, camera, RenderViewExtent.Fixed(capture.FaceSize, capture.FaceSize));
                    PrepareRenderView(input, target.Faces[index], views, face, shadowSize, displacementBounds, instances, packed);
                    target.Faces[index].ReverseWinding = true;
                }
            }
            PrepareCubeEnvironment(target, input.Scene.Environment);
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
            WriteRenderViewProgramImage(binding.Set, binding.Slot, binding.View);
        }
    }

    private void CollectCubeProgramBindings(RenderViews views, ForwardCubeTarget target, List<RenderViewImageBinding> bindings)
    {
        foreach (var input in views.CubeMaterialInputs)
        {
            var material = _materials[input.MaterialId];
            var program = material.Program!.Package.Fragment;
            int index = Array.FindIndex(MaterialShaderAuthoring.TextureResources(program), resource => resource.Name == input.SampleName);
            uint slot = (uint)MaterialShaderAuthoring.TextureBinding(program, index);
            var original = material.ProgramImages[input.SampleName];
            bindings.Add(new(material.ProgramSet, slot, original, target.Source!));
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

    private DescriptorSet EffectiveSceneEnvironmentSet(SceneEnvironmentTarget fallback)
        => !_recordingCubeFace && _forwardCube?.Environment is { } live ? live.Set : fallback.Set;

    private void RecordForwardCube(ref int draws, ref int instanceDraws)
    {
        if (_forwardCube is not { Update: true } target) return;
        var cube = target.Source!;
        CubeMipBarrier(cube, 0, ImageLayout.Undefined, ImageLayout.TransferDstOptimal,
            PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit, 0, AccessFlags.TransferWriteBit);
        if (CubeUsesFullColorPass && target.Faces[0].Input?.Scene.EnvironmentBackground is not null &&
            _fullColorCubeBackgroundPipeline.Handle == 0)
            _fullColorCubeBackgroundPipeline = Pipeline(ReadSceneEnvironmentShader("scene-environment-background.vert.spv", 0),
                ReadSceneEnvironmentShader("scene-environment-background.frag.spv", 4), OffscreenViewPass(false, Format.R32G32B32A32Sfloat),
                _sceneEnvironmentLayout, false, false, true, sceneBackground: true);
        _recordingCubeFace = true;
        try
        {
            for (int face = 0; face < 6; face++)
            {
                var record = target.Faces[face];
                RecordRenderViewRaster(record, ref draws, ref instanceDraws);
                var raster = record.Raster!;
                Transition(raster, ImageLayout.ColorAttachmentOptimal, ImageLayout.TransferSrcOptimal,
                    PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
                    AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
                var copy = new ImageCopy { SrcSubresource = new(ImageAspectFlags.ColorBit, 0, 0, 1),
                    DstSubresource = new(ImageAspectFlags.ColorBit, 0, (uint)face, 1), Extent = new(cube.Width, cube.Height, 1) };
                _vk.CmdCopyImage(_command, raster.Handle, ImageLayout.TransferSrcOptimal, cube.Handle,
                    ImageLayout.TransferDstOptimal, 1, in copy);
            }
        }
        finally { _recordingCubeFace = false; }

        CubeMipBarrier(cube, 0, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
            PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit | PipelineStageFlags.ComputeShaderBit,
            AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        RecordCubeFilter(target);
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
            ForwardCubePlane.Captured => target.Source,
            ForwardCubePlane.Diffuse => target.Diffuse,
            ForwardCubePlane.Specular => target.Specular,
            _ => null
        };
        if (image is null || mip < 0 || mip >= image.MipLevels)
            throw new RenderContractException("RENDER_CUBE_READBACK");
        uint size = Math.Max(1, image.Width >> mip);
        int scalars = checked((int)(size * size * 4));
        ulong bytes = (ulong)(6 * scalars * sizeof(float));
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
        var buffer = MemoryMarshal.Cast<byte, float>(ReadPipelineBuffer(staging, checked((int)bytes)));
        var faces = new float[6][];
        for (int face = 0; face < 6; face++) faces[face] = buffer.Slice(face * scalars, scalars).ToArray();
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
