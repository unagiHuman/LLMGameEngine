using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _hardwareSrgbTextures;
    private bool _blockCompressionEnabled, _astcEnabled;
    private static string TextureHash(ForwardMaterial material)=>material.BaseTexture?.ContentSha256??ForwardReloadPayload.Hash(material.BaseColorSrgbRgba);
    private void ValidateTextureBackend(ForwardMaterial material)
    {
        if (material.BaseTexture is { } texture) ValidateTextureAnisotropy(texture, material.Id);
        if(!_hardwareSrgbTextures&&material.BaseTexture?.Sampler.UsesLinear==true)throw new RenderContractException("TEXTURE_LINEAR_REQUIRES_SRGB_SHADER");
        var binding=DeclaredMaterialBinding(material);
        var package=binding is null?_defaultMaterialPackage:_materialProgramLibrary!.Package(binding.ProgramId);
        if(material.BaseTexture is {HasLegacySampler:false}&&package is not null&&!package.SupportsIndependentBaseSampler)
            throw new RenderContractException("TEXTURE_SAMPLER_SHADER_VERSION");
        Format format = TextureFormat(material.BaseTexture, _hardwareSrgbTextures);
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var properties);
        var required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferDstBit;
        if(material.BaseTexture?.Sampler.UsesLinear==true)required|=FormatFeatureFlags.SampledImageFilterLinearBit;
        if((properties.OptimalTilingFeatures&required)!=required)throw new RenderContractException("TEXTURE_FORMAT_UNAVAILABLE");
    }
    private MaterialTarget CreateTextureMaterial(ForwardMaterial material,bool overlay=false)
    {
#if SHADER_DEVELOPMENT_WORKER
        using var trialTiming = FirstFrameStage(DevelopmentFirstFrameTiming.Stage.TextureUpload);
#endif
        if(!overlay)ValidateTextureBackend(material);
        else if (material.BaseTexture is { } image)
        {
            if (image.IsBlockCompressed) throw new RenderContractException("UI_TEXTURE_BLOCK_UNSUPPORTED");
            ValidateTextureAnisotropy(image, material.Id);
        }
        var texture=material.BaseTexture??new Texture2DAsset(1,1,material.BaseColorSrgbRgba);
        var target=new MaterialTarget{Hash=TextureHash(material),LogicalBytes=(ulong)texture.LogicalBytes,HasBaseTexture=material.BaseTexture is not null,BaseTextureOpaque=texture.Opaque};_materialCandidates.Add(target);
        target.Image=Image((uint)texture.Width,(uint)texture.Height,TextureFormat(texture,overlay?texture.ColorSpace==TextureColorSpace.Srgb:_hardwareSrgbTextures),ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit,(uint)texture.MipCount);
        target.Sampler = CreateImageSampler(texture);
        Span<BufferImageCopy> copies = stackalloc BufferImageCopy[texture.MipCount];
        NativeBuffer staging = Buffer((ulong)texture.LogicalBytes, BufferUsageFlags.TransferSrcBit);
        int offset = 0;
        for (int level = 0; level < texture.MipCount; level++)
        {
            var mip = texture.Mip(level);
            Write(staging, mip, (ulong)offset);
            var (w,h) = texture.Extent(level);
            copies[level] = new() { BufferOffset = (ulong)offset, ImageSubresource = new(ImageAspectFlags.ColorBit,(uint)level,0,1),
                ImageExtent = new((uint)w,(uint)h,1) };
            offset += mip.Length;
        }
        Begin();
        Transition(target.Image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);
        fixed(BufferImageCopy* copy=copies)_vk.CmdCopyBufferToImage(_command,staging.Handle,target.Image.Handle,ImageLayout.TransferDstOptimal,(uint)copies.Length,copy);
        Transition(target.Image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);Submit();Free(staging);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,1);sizes[1]=new(DescriptorType.Sampler,1);
        var create=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};Check(CreateBudgetDescriptorPool(_device,in create,null,out target.Pool),"CreateTexturePool");Created();
        DescriptorSetLayout layout=_materialLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=target.Pool,DescriptorSetCount=1,PSetLayouts=&layout};Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Set),"AllocateTextureSet");Created();
        DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2];images[0]=new(){ImageView=target.Image.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};images[1]=new(){Sampler=target.Sampler};
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[2];writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};_vk.UpdateDescriptorSets(_device,2,writes,0,null);return target;
    }

    private Format TextureFormat(Texture2DAsset? texture, bool srgb)
    {
        if (texture is not { IsBlockCompressed: true })
            return srgb ? Format.R8G8B8A8Srgb : Format.R8G8B8A8Unorm;
        if (IsDeferred) throw new RenderContractException("TEXTURE_BLOCK_FORWARD_REQUIRED");
        if (!_blockCompressionEnabled)
            throw new RenderContractException("TEXTURE_BLOCK_DEVICE_UNSUPPORTED", $"Device '{Capabilities.DeviceName}' does not expose Windows BC sampling.");
        return texture.StorageFormat switch
        {
            TextureStorageFormat.Bc1Rgb => srgb ? Format.BC1RgbSrgbBlock : Format.BC1RgbUnormBlock,
            TextureStorageFormat.Bc1Rgba => srgb ? Format.BC1RgbaSrgbBlock : Format.BC1RgbaUnormBlock,
            TextureStorageFormat.Bc3 => srgb ? Format.BC3SrgbBlock : Format.BC3UnormBlock,
            TextureStorageFormat.Bc4 when !srgb => Format.BC4UnormBlock,
            TextureStorageFormat.Bc5 when !srgb => Format.BC5UnormBlock,
            TextureStorageFormat.Bc7 => srgb ? Format.BC7SrgbBlock : Format.BC7UnormBlock,
            _ => throw new RenderContractException("TEXTURE_BLOCK_FORMAT", $"Unsupported {texture.StorageFormat} and color space combination.")
        };
    }
    private void ValidateTextureAnisotropy(Texture2DAsset texture, string name)
        => ValidateTextureAnisotropy(texture.Sampler, name);

    private void ValidateTextureAnisotropy(TextureSampler settings, string name)
    {
        int requested = settings.Anisotropy;
        int maximum = Capabilities.MaxTextureAnisotropy;
        if (requested > maximum)
            throw new RenderContractException("TEXTURE_ANISOTROPY_DEVICE_LIMIT", $"Texture '{name}' requests anisotropy {requested}. Device '{Capabilities.DeviceName}' supports up to {maximum}.");
        if (requested > 1 && IsDeferred)
            throw new RenderContractException("TEXTURE_ANISOTROPY_TARGET", $"Texture '{name}' requests anisotropic filtering, which requires Windows Forward.");
    }

    private Sampler CreateImageSampler(Texture2DAsset texture, bool compareDepth = false)
        => CreateImageSampler(texture.Sampler, texture.GenerateMips ? texture.MipCount : 1, texture.GenerateMips, compareDepth);

    private Sampler CreateImageSampler(TextureSampler settings, int mipCount, bool? generateMips = null,
        bool compareDepth = false, float mipLodBias = 0)
    {
        static SamplerAddressMode Wrap(TextureWrap mode) => mode switch
        {
            TextureWrap.Clamp => SamplerAddressMode.ClampToEdge,
            TextureWrap.Repeat => SamplerAddressMode.Repeat,
            _ => SamplerAddressMode.MirroredRepeat
        };
        bool useMips = generateMips ?? mipCount > 1;
        var sampler = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = settings.MagFilter == TextureFilter.Linear ? Filter.Linear : Filter.Nearest,
            MinFilter = settings.MinFilter == TextureFilter.Linear ? Filter.Linear : Filter.Nearest,
            MipmapMode = settings.MipFilter == TextureMipFilter.Linear ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest,
            AddressModeU = Wrap(settings.WrapU),
            AddressModeV = Wrap(settings.WrapV),
            AddressModeW = SamplerAddressMode.ClampToEdge,
            CompareEnable = compareDepth,
            CompareOp = compareDepth ? CompareOp.LessOrEqual : default,
            AnisotropyEnable = settings.Anisotropy > 1 && useMips,
            MaxAnisotropy = settings.Anisotropy,
            MipLodBias = mipLodBias,
            // A small positive clamp preserves the min/mag decision for non-mip filters.
            MaxLod = useMips ? mipCount - 1 : .25f
        };
        Check(_vk.CreateSampler(_device, in sampler, null, out var result), "CreateTextureSampler");
        Created();
        return result;
    }
}
