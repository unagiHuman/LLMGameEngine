using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private sealed record ThreeDataImage(NativeImage Image, Sampler Sampler, BufferImageCopy[] Copies, int UploadBytes);
    private readonly Dictionary<(string Resource, ThreeImageSampler Layout), ThreeDataImage> _threeDataImages = new();

    private static (string Resource, ThreeImageSampler Layout)[] ThreeDataImageLayouts(ColorPipelinePlan plan,
        MaterialProgramLibrary? programs)
    {
        var layouts = new HashSet<(string Resource, ThreeImageSampler Layout)>();
        foreach (var material in plan.MaterialInputs)
        {
            var package = programs!.Package(material.ProgramId);
            var resource = MaterialShaderAuthoring.FieldResources(package.Fragment, package.Vertex).Single(r => r.Name == material.SampleName);
            if (resource.ThreeSampler is { } sampler) layouts.Add((material.ResourceId, sampler));
        }
        foreach (var pass in plan.Passes)
            if (pass.Shader is { } shader)
                foreach (var resource in shader.Program.ResourceData)
                    if (resource.ThreeSampler is { } sampler) layouts.Add((pass.Samples[resource.Name].Resource, sampler));
        return layouts.ToArray();
    }

    private void CreateThreeDataImages(IEnumerable<(string Resource, ThreeImageSampler Layout)> layouts)
    {
        foreach (var (resource, layout) in layouts)
        {
            if (!_dataTexturesByResource.TryGetValue(resource, out var texture))
                throw new RenderContractException("THREE_IMAGE_UPLOAD_REQUIRED", $"'{resource}' needs an owned DataTexture upload.");
            var declaration = texture.Declaration;
            var (format, stride) = layout.Storage switch
            {
                ThreeImageStorage.R8 => (Format.R8Unorm, 1),
                ThreeImageStorage.R16Float => (Format.R16Sfloat, 2),
                ThreeImageStorage.R32Float => (Format.R32Sfloat, 4),
                ThreeImageStorage.Rgba8 => (Format.R8G8B8A8Unorm, 4),
                ThreeImageStorage.Srgb8 => (Format.R8G8B8A8Srgb, 4),
                _ => (Format.R32G32B32A32Sfloat, 16)
            };
            if ((declaration.Format == RenderBufferFormat.Rgba16Float) != (layout.Storage == ThreeImageStorage.R16Float))
                throw new RenderContractException("THREE_IMAGE_FORMAT", $"Upload and sample formats disagree for '{resource}'.");
            _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
            var required = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferDstBit;
            if (layout.Sampler.UsesLinear) required |= FormatFeatureFlags.SampledImageFilterLinearBit;
            if ((properties.OptimalTilingFeatures & required) != required)
                throw new RenderContractException("THREE_IMAGE_FORMAT", $"'{resource}' requires {format} with {required}.");
            ValidateTextureAnisotropy(layout.Sampler, resource);

            var copies = new List<BufferImageCopy>();
            int width = declaration.Extent.Width, height = declaration.Extent.Height;
            int bytes = 0;
            for (int level = 0; ; level++)
            {
                bytes = checked((bytes + 3) & ~3);
                copies.Add(new() { BufferOffset = (ulong)bytes, ImageSubresource = new(ImageAspectFlags.ColorBit, (uint)level, 0, 1),
                    ImageExtent = new((uint)width, (uint)height, 1) });
                bytes = checked(bytes + width * height * stride);
                if (declaration.MipFilter == TextureMipFilter.None || width == 1 && height == 1) break;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
            NativeImage? retained = null;
#if SHADER_DEVELOPMENT_WORKER
            if (_developmentBorrowedBuffers.Contains(texture.Destination) &&
                _developmentDonor?._threeDataImages.GetValueOrDefault((resource, layout))?.Image is { } previous &&
                _developmentBorrowedImages.Add(previous)) retained = previous;
#endif
            var image = retained ?? Image((uint)declaration.Extent.Width, (uint)declaration.Extent.Height, format,
                ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit, ImageAspectFlags.ColorBit, (uint)copies.Count);
            Sampler nativeSampler = default;
            try
            {
                nativeSampler = CreateImageSampler(layout.Sampler, copies.Count, layout.Sampler.MipFilter != TextureMipFilter.None);
                var uploaded = new ThreeDataImage(image, nativeSampler, copies.ToArray(), bytes);
                _threeDataImages.Add((resource, layout), uploaded);
                texture.Images.Add((layout, uploaded));
                if (retained is null) texture.SubmittedGeneration = 0;
            }
            catch
            {
                if (nativeSampler.Handle != 0) { _vk.DestroySampler(_device, nativeSampler, null); Destroyed(); }
                Free(image);
                throw;
            }
        }
    }

    private DescriptorImageInfo ThreeImageDescriptor(string resource, ThreeImageSampler layout)
    {
        if (!_threeDataImages.TryGetValue((resource, layout), out var image))
            throw new RenderContractException("THREE_IMAGE_UPLOAD_REQUIRED", $"'{resource}' needs the cooked image and sampler owned by this renderer.");
        return new() { ImageView = image.Image.View, ImageLayout = ImageLayout.ShaderReadOnlyOptimal, Sampler = image.Sampler };
    }

    private void RecordThreeImageCopies(DataTextureGpu texture, NativeBuffer staging, ReadOnlySpan<byte> pixels)
    {
        foreach (var (layout, image) in texture.Images)
        {
            var upload = staging;
            bool packed = layout.FlipRows || layout.Storage != ThreeImageStorage.Rgba32Float;
            if (packed)
            {
                var bytes = PackThreeImage(layout, image, pixels);
                upload = Buffer((ulong)bytes.Length, BufferUsageFlags.TransferSrcBit, recoverable: HasLocalSlots);
                if (_recordingGpuFrame is { } slot) slot.RetainedUploads.Add(upload);
                else texture.ImageStaging.Add(upload);
                WriteImmediate(upload, bytes);
            }
            bool first = texture.SubmittedGeneration == 0;
            Transition(image.Image, first ? ImageLayout.Undefined : ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferDstOptimal,
                first ? PipelineStageFlags.TopOfPipeBit : PipelineStageFlags.AllCommandsBit,
                PipelineStageFlags.TransferBit, first ? 0 : AccessFlags.ShaderReadBit, AccessFlags.TransferWriteBit);
            fixed (BufferImageCopy* copies = image.Copies)
                _vk.CmdCopyBufferToImage(_command, upload.Handle, image.Image.Handle, ImageLayout.TransferDstOptimal, (uint)image.Copies.Length, copies);
            Transition(image.Image, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal,
                PipelineStageFlags.TransferBit, PipelineStageFlags.AllCommandsBit, AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
        }
    }

    private static byte[] PackThreeImage(ThreeImageSampler layout, ThreeDataImage image, ReadOnlySpan<byte> source)
    {
        byte[] packed = new byte[image.UploadBytes];
        int sourceOffset = 0;
        foreach (var copy in image.Copies)
        {
            int width = checked((int)copy.ImageExtent.Width), height = checked((int)copy.ImageExtent.Height);
            int count = checked(width * height);
            var destination = packed.AsSpan((int)copy.BufferOffset);
            if (layout.Storage == ThreeImageStorage.Rgba32Float)
            {
                int rowBytes = width * 16;
                for (int y = 0; y < height; y++)
                    source.Slice(sourceOffset + (height - 1 - y) * rowBytes, rowBytes).CopyTo(destination[(y * rowBytes)..]);
                sourceOffset += count * 16;
                continue;
            }
            if (layout.Storage == ThreeImageStorage.R16Float)
            {
                for (int i = 0; i < count; i++) source.Slice(sourceOffset + Pixel(i) * 8, 2).CopyTo(destination[(i * 2)..]);
                sourceOffset += count * 8;
                continue;
            }
            var values = MemoryMarshal.Cast<byte, float>(source.Slice(sourceOffset, count * 16));
            sourceOffset += count * 16;
            if (layout.Storage == ThreeImageStorage.R32Float)
            {
                var red = MemoryMarshal.Cast<byte, float>(destination[..(count * 4)]);
                for (int i = 0; i < count; i++) red[i] = values[Pixel(i) * 4];
                continue;
            }
            int channels = layout.Storage == ThreeImageStorage.R8 ? 1 : 4;
            for (int i = 0; i < count; i++)
            {
                int pixel = Pixel(i);
                for (int channel = 0; channel < channels; channel++)
                {
                    float value = values[4 * pixel + channel];
                    if (layout.Storage == ThreeImageStorage.Srgb8 && channel != 3)
                        value = value <= .0031308f ? 12.92f * value : 1.055f * MathF.Pow(value, 1f / 2.4f) - .055f;
                    destination[i * channels + channel] = (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
                }
            }
            int Pixel(int i) => layout.FlipRows ? (height - 1 - i / width) * width + i % width : i;
        }
        return packed;
    }

    private void DestroyThreeDataImages()
    {
        foreach (var texture in _dataTextures)
        {
            foreach (var staging in texture.ImageStaging) Free(staging);
            texture.ImageStaging.Clear();
        }
        foreach (var image in _threeDataImages.Values)
        {
            _vk.DestroySampler(_device, image.Sampler, null);
            Destroyed();
            Free(image.Image);
        }
        _threeDataImages.Clear();
    }
}
