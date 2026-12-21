using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed class ThreeDataImage(NativeImage image, BufferImageCopy[] copies, int uploadBytes)
    {
        internal NativeImage Image = image;
        internal readonly BufferImageCopy[] Copies = copies;
        internal readonly int UploadBytes = uploadBytes;
        internal bool GenerateMips => Image.MipLevels > Copies.Length;
    }

    private static ImageUsageFlags ThreeImageUsage(bool generateMips) =>
        ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit | (generateMips ? ImageUsageFlags.TransferSrcBit : 0);

    private sealed record ThreeDataImageBinding(ThreeDataImage Storage, Sampler Sampler, bool ColorAttachment = false);
    private readonly Dictionary<(string Resource, ThreeImageSampler Layout), ThreeDataImageBinding> _threeDataImages = new();
    private sealed record ThreeTextureBindings((string Resource, ThreeImageSampler Layout)[] Layouts,
        HashSet<string> ImageResources, HashSet<string> BufferResources);

    private static (Format Format, int Stride) ThreeDataImageFormat(ThreeImageStorage storage) => storage switch
    {
        ThreeImageStorage.R8 => (Format.R8Unorm, 1),
        ThreeImageStorage.TargetHalf => (Format.R16G16B16A16Sfloat, 8),
        ThreeImageStorage.R16Float => (Format.R16Sfloat, 2),
        ThreeImageStorage.R32Float => (Format.R32Sfloat, 4),
        ThreeImageStorage.Rgba8 => (Format.R8G8B8A8Unorm, 4),
        ThreeImageStorage.Srgb8 => (Format.R8G8B8A8Srgb, 4),
        _ => (Format.R32G32B32A32Sfloat, 16)
    };

    private static ThreeTextureBindings CollectThreeTextureBindings(ColorPipelinePlan plan,
        MaterialProgramLibrary? programs)
    {
        var layouts = new HashSet<(string Resource, ThreeImageSampler Layout)>();
        var buffers = new HashSet<string>(StringComparer.Ordinal) { plan.OutputResource };
        foreach (var input in plan.GeometryInputs)
        {
            buffers.Add(input.ResourceId);
            if (input.PreviousWorld is { } previous) buffers.Add(previous.ResourceId);
        }
        foreach (var history in plan.Histories) buffers.Add(history.Source);
        foreach (var material in plan.MaterialInputs)
        {
            var package = programs!.Package(material.ProgramId);
            var resource = MaterialShaderAuthoring.FieldResources(package.Fragment, package.Vertex).Single(r => r.Name == material.SampleName);
            if (resource.ThreeSampler is { } sampler) layouts.Add((material.ResourceId, sampler));
            else buffers.Add(material.ResourceId);
        }
        foreach (var pass in plan.Passes)
        {
            buffers.Add(pass.Input);
            if (pass.AuxiliaryInput is { } auxiliary) buffers.Add(auxiliary);
            foreach (var output in pass.OutputResources) buffers.Add(output);
            if (pass.Shader is not { } shader) continue;
            foreach (var resource in shader.Program.ResourceData)
            {
                string id = pass.Samples[resource.Name].Resource;
                if (resource.ThreeSampler is { } sampler) layouts.Add((id, sampler));
                else buffers.Add(id);
            }
        }
        return new(layouts.ToArray(), layouts.Select(item => item.Resource).ToHashSet(StringComparer.Ordinal), buffers);
    }

    private void CreateThreeDataImages(IEnumerable<(string Resource, ThreeImageSampler Layout)> layouts)
    {
        foreach (var (resource, layout) in layouts)
        {
            if (layout.IsTarget)
            {
                EnsureTargetImage(resource, layout);
                continue;
            }
            if (!_dataTexturesByResource.TryGetValue(resource, out var texture))
                throw new RenderContractException("THREE_IMAGE_UPLOAD_REQUIRED", $"'{resource}' needs an owned DataTexture upload.");
            var declaration = texture.Declaration;
            var (format, stride) = ThreeDataImageFormat(layout.Storage);
            if ((declaration.Format == RenderBufferFormat.Rgba16Float) != (layout.Storage == ThreeImageStorage.R16Float))
                throw new RenderContractException("THREE_IMAGE_FORMAT", $"Upload and sample formats disagree for '{resource}'.");
            _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
            int width = declaration.Extent.Width, height = declaration.Extent.Height;
            uint levels = declaration.MipFilter == TextureMipFilter.None ? 1u :
                1u + (uint)System.Numerics.BitOperations.Log2((uint)Math.Max(width, height));
            // WebGL generates each byte mip from the preceding stored level.
            // The numeric buffer's float pyramid has not been rounded to that format.
            bool generateMips = !declaration.DataTexture!.ManualMips && levels > 1 && layout.Storage is ThreeImageStorage.Rgba8 or ThreeImageStorage.Srgb8 or ThreeImageStorage.R8;
            var usage = ThreeImageUsage(generateMips);
            var required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
            if (layout.Sampler.UsesLinear) required |= FormatFeatureFlags.SampledImageFilterLinearBit;
            if (generateMips)
            {
                required |= FormatFeatureFlags.TransferSrcBit | FormatFeatureFlags.BlitSrcBit |
                    FormatFeatureFlags.BlitDstBit | FormatFeatureFlags.SampledImageFilterLinearBit;
                if (_vk.GetPhysicalDeviceImageFormatProperties(_physical, format, ImageType.Type2D, ImageTiling.Optimal,
                        usage, 0, out var limits) != Result.Success || limits.MaxMipLevels < levels ||
                    limits.MaxExtent.Width < width || limits.MaxExtent.Height < height)
                    throw new RenderContractException("THREE_IMAGE_MIP_FORMAT",
                        $"'{resource}' requires linear mip generation for {width}x{height} {format} with {levels} levels.");
            }
            if ((properties.OptimalTilingFeatures & required) != required)
                throw new RenderContractException("THREE_IMAGE_FORMAT", $"'{resource}' requires {format} with {required}.");
            ValidateTextureAnisotropy(layout.Sampler, resource);

            var key = (layout.Storage, layout.FlipRows);
            if (!texture.Images.TryGetValue(key, out var storage))
            {
                var copies = new List<BufferImageCopy>();
                int bytes = 0;
                uint uploadLevels = generateMips ? 1u : levels;
                for (uint level = 0; level < uploadLevels; level++)
                {
                    bytes = checked((bytes + 3) & ~3);
                    copies.Add(new() { BufferOffset = (ulong)bytes, ImageSubresource = new(ImageAspectFlags.ColorBit, level, 0, 1),
                        ImageExtent = new((uint)width, (uint)height, 1) });
                    bytes = checked(bytes + width * height * stride);
                    width = Math.Max(1, width / 2);
                    height = Math.Max(1, height / 2);
                }
                NativeImage? retained = null;
#if SHADER_DEVELOPMENT_WORKER
                if (texture.BorrowedFrom?.Images.GetValueOrDefault(key)?.Image is { } previous &&
                    _developmentBorrowedImages.Add(previous)) retained = previous;
#endif
                var image = retained ?? Image((uint)declaration.Extent.Width, (uint)declaration.Extent.Height, format,
                    usage, ImageAspectFlags.ColorBit, levels, memoryKind: RenderMemoryKind.AuthorTextures);
                texture.Images.Add(key, storage = new(image, copies.ToArray(), bytes));
                if (retained is null) texture.SubmittedGeneration = 0;
            }
            var sampler = CreateImageSampler(layout.Sampler, (int)levels, layout.Sampler.MipFilter != TextureMipFilter.None,
                mipLodBias: ThreeMipBias(DeviceInfo.VendorId, layout.Sampler));
            _threeDataImages.Add((resource, layout), new(storage, sampler));
        }
#if SHADER_DEVELOPMENT_WORKER
        foreach (var texture in _dataTextures) texture.BorrowedFrom = null;
#endif
    }

    // With alternating black/white levels, NVIDIA Vulkan starts its anisotropic
    // transition at integer LOD. ANGLE/D3D11 centers the same ramp at n + 0.5.
    // Move its midpoint, preserving the requested footprint and mip range.
    internal static float ThreeMipBias(uint vendorId, TextureSampler sampler)
    {
        if (vendorId != 0x10de || sampler.MinFilter != TextureFilter.Linear || sampler.MagFilter != TextureFilter.Linear ||
            sampler.MipFilter != TextureMipFilter.Linear || sampler.Anisotropy <= 1)
            return 0;
        float slope = sampler.Anisotropy switch { < 4 => 1.5f, < 8 => 1.75f, _ => 2f };
        return 0.5f / slope - 0.5f;
    }

    private DescriptorImageInfo ThreeImageDescriptor(string resource, ThreeImageSampler layout)
    {
        if (_bounceSources.TryGetValue(resource, out var source)) resource = source;
        if (!_threeDataImages.TryGetValue((resource, layout), out var image))
            throw new RenderContractException("THREE_IMAGE_UPLOAD_REQUIRED", $"'{resource}' needs the cooked image and sampler owned by this renderer.");
        return new() { ImageView = image.Storage.Image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal, Sampler = image.Sampler };
    }

    private bool HasThreeDataImage(string resource, ThreeImageSampler sampler, int width, int height, TextureMipFilter mip)
    {
        if (!_threeDataImages.TryGetValue((resource, sampler), out var binding)) return false;
        var image = binding.Storage.Image;
        uint levels = mip == TextureMipFilter.None ? 1u : (uint)System.Numerics.BitOperations.Log2((uint)Math.Max(width, height)) + 1;
        return image.Handle.Handle != 0 && image.Width == (uint)width && image.Height == (uint)height &&
            image.Format == ThreeDataImageFormat(sampler.Storage).Format && image.MipLevels == levels;
    }
    private void RecordThreeImageCopies(DataTextureGpu texture, NativeBuffer? staging, ReadOnlySpan<byte> pixels)
    {
        foreach (var ((format, flipRows), image) in texture.Images)
        {
            var upload = flipRows || format != ThreeImageStorage.Rgba32Float
                ? StageDataTexture(PackThreeImage(format, flipRows, image, pixels))
                : staging ??= StageDataTexture(pixels);
            bool first = texture.SubmittedGeneration == 0;
            Transition(image.Image, first ? ImageLayout.Undefined : ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferDstOptimal,
                first ? PipelineStageFlags.TopOfPipeBit : PipelineStageFlags.AllCommandsBit,
                PipelineStageFlags.TransferBit, first ? 0 : AccessFlags.ShaderReadBit, AccessFlags.TransferWriteBit);
            fixed (BufferImageCopy* copies = image.Copies)
                _vk.CmdCopyBufferToImage(_command, upload.Handle, image.Image.Handle, ImageLayout.TransferDstOptimal, (uint)image.Copies.Length, copies);
            if (image.GenerateMips) RecordLinearMips(image.Image);
            Transition(image.Image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        }
    }

    private static byte[] PackThreeImage(ThreeImageStorage format, bool flipRows, ThreeDataImage image, ReadOnlySpan<byte> source)
    {
        byte[] packed = new byte[image.UploadBytes];
        int sourceOffset = 0;
        foreach (var copy in image.Copies)
        {
            int width = checked((int)copy.ImageExtent.Width), height = checked((int)copy.ImageExtent.Height);
            int count = checked(width * height);
            var destination = packed.AsSpan((int)copy.BufferOffset);
            if (format == ThreeImageStorage.Rgba32Float)
            {
                int rowBytes = width * 16;
                for (int y = 0; y < height; y++)
                    source.Slice(sourceOffset + (height - 1 - y) * rowBytes, rowBytes).CopyTo(destination[(y * rowBytes)..]);
                sourceOffset += count * 16;
                continue;
            }
            if (format == ThreeImageStorage.R16Float)
            {
                for (int i = 0; i < count; i++) source.Slice(sourceOffset + Pixel(i) * 8, 2).CopyTo(destination[(i * 2)..]);
                sourceOffset += count * 8;
                continue;
            }
            var values = MemoryMarshal.Cast<byte, float>(source.Slice(sourceOffset, count * 16));
            sourceOffset += count * 16;
            if (format == ThreeImageStorage.R32Float)
            {
                var red = MemoryMarshal.Cast<byte, float>(destination[..(count * 4)]);
                for (int i = 0; i < count; i++) red[i] = values[Pixel(i) * 4];
                continue;
            }
            int channels = format == ThreeImageStorage.R8 ? 1 : 4;
            for (int i = 0; i < count; i++)
            {
                int pixel = Pixel(i);
                for (int channel = 0; channel < channels; channel++)
                {
                    float value = values[4 * pixel + channel];
                    if (format == ThreeImageStorage.Srgb8 && channel != 3)
                        value = value <= .0031308f ? 12.92f * value : 1.055f * MathF.Pow(value, 1f / 2.4f) - .055f;
                    destination[i * channels + channel] = (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
                }
            }
            int Pixel(int i) => flipRows ? (height - 1 - i / width) * width + i % width : i;
        }
        return packed;
    }

    private void DestroyThreeDataImages()
    {
        RetireDataTextureUploads();
        _targetCopies.Clear();
        _currentTargetImages.Clear();
        foreach (var (key, image) in _threeDataImages)
        {
            if (key.Layout.IsTarget)
            {
                FreeTargetImage(image);
                continue;
            }
            _vk.DestroySampler(_device, image.Sampler, null);
            Destroyed();
        }
        _threeDataImages.Clear();
        foreach (var texture in _dataTextures)
            foreach (var image in texture.Images.Values) Free(image.Image);
    }
}
