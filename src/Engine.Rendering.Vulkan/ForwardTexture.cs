using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _hardwareSrgbTextures;
    private static string TextureHash(ForwardMaterial material)=>material.BaseTexture?.ContentSha256??ForwardReloadPayload.Hash(material.BaseColorSrgbRgba);
    private void ValidateTextureBackend(ForwardMaterial material)
    {
        if(!_hardwareSrgbTextures&&material.BaseTexture?.Filter==TextureFilter.Linear)throw new RenderContractException("TEXTURE_LINEAR_REQUIRES_SRGB_SHADER");
        Format format=_hardwareSrgbTextures?Format.R8G8B8A8Srgb:Format.R8G8B8A8Unorm;
        _vk.GetPhysicalDeviceFormatProperties(_physical,format,out var properties);
        var required=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.TransferDstBit;
        if(material.BaseTexture?.Filter==TextureFilter.Linear)required|=FormatFeatureFlags.SampledImageFilterLinearBit;
        if((properties.OptimalTilingFeatures&required)!=required)throw new RenderContractException("TEXTURE_FORMAT_UNAVAILABLE");
    }
    private MaterialTarget CreateTextureMaterial(ForwardMaterial material)
    {
        ValidateTextureBackend(material);
        var texture=material.BaseTexture??new Texture2DAsset(1,1,material.BaseColorSrgbRgba);
        var target=new MaterialTarget{Hash=TextureHash(material),LogicalBytes=(ulong)texture.LogicalBytes};_materialCandidates.Add(target);
        target.Image=Image((uint)texture.Width,(uint)texture.Height,_hardwareSrgbTextures?Format.R8G8B8A8Srgb:Format.R8G8B8A8Unorm,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit,(uint)texture.MipCount);
        var sampler=new SamplerCreateInfo{SType=StructureType.SamplerCreateInfo,MagFilter=texture.Filter==TextureFilter.Linear?Filter.Linear:Filter.Nearest,MinFilter=texture.Filter==TextureFilter.Linear?Filter.Linear:Filter.Nearest,
            MipmapMode=texture.Filter==TextureFilter.Linear?SamplerMipmapMode.Linear:SamplerMipmapMode.Nearest,
            AddressModeU=texture.Address==TextureAddress.Repeat?SamplerAddressMode.Repeat:SamplerAddressMode.ClampToEdge,AddressModeV=texture.Address==TextureAddress.Repeat?SamplerAddressMode.Repeat:SamplerAddressMode.ClampToEdge,AddressModeW=SamplerAddressMode.ClampToEdge,MaxLod=texture.MipCount-1};
        Check(_vk.CreateSampler(_device,in sampler,null,out target.Sampler),"CreateTextureSampler");Created();
        var bytes=new byte[texture.LogicalBytes];var copies=new BufferImageCopy[texture.MipCount];int offset=0;
        for(int level=0;level<texture.MipCount;level++){var mip=texture.Mip(level);mip.CopyTo(bytes.AsSpan(offset));var (w,h)=texture.Extent(level);copies[level]=new(){BufferOffset=(ulong)offset,ImageSubresource=new(ImageAspectFlags.ColorBit,(uint)level,0,1),ImageExtent=new((uint)w,(uint)h,1)};offset+=mip.Length;}
        NativeBuffer staging=Buffer((ulong)bytes.Length,BufferUsageFlags.TransferSrcBit);Write(staging,bytes);Begin();
        Transition(target.Image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);
        fixed(BufferImageCopy* copy=copies)_vk.CmdCopyBufferToImage(_command,staging.Handle,target.Image.Handle,ImageLayout.TransferDstOptimal,(uint)copies.Length,copy);
        Transition(target.Image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,PipelineStageFlags.FragmentShaderBit,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);Submit();Free(staging);
        DescriptorPoolSize* sizes=stackalloc DescriptorPoolSize[2];sizes[0]=new(DescriptorType.SampledImage,1);sizes[1]=new(DescriptorType.Sampler,1);
        var create=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=1,PoolSizeCount=2,PPoolSizes=sizes};Check(_vk.CreateDescriptorPool(_device,in create,null,out target.Pool),"CreateTexturePool");Created();
        DescriptorSetLayout layout=_materialLayout;var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=target.Pool,DescriptorSetCount=1,PSetLayouts=&layout};Check(_vk.AllocateDescriptorSets(_device,in allocate,out target.Set),"AllocateTextureSet");Created();
        DescriptorImageInfo* images=stackalloc DescriptorImageInfo[2];images[0]=new(){ImageView=target.Image.View,ImageLayout=ImageLayout.ShaderReadOnlyOptimal};images[1]=new(){Sampler=target.Sampler};
        WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[2];writes[0]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=0,DescriptorCount=1,DescriptorType=DescriptorType.SampledImage,PImageInfo=&images[0]};writes[1]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.Set,DstBinding=1,DescriptorCount=1,DescriptorType=DescriptorType.Sampler,PImageInfo=&images[1]};_vk.UpdateDescriptorSets(_device,2,writes,0,null);return target;
    }
}
