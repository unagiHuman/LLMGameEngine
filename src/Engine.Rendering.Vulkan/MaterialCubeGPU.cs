using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;
namespace Engine.Rendering.Vulkan;
public sealed unsafe partial class ForwardRenderer
{
    private void ValidateMaterialProgramCube(TextureCubeAsset cube)
    {
        _vk.GetPhysicalDeviceProperties(_physical,out var device);
        _vk.GetPhysicalDeviceFormatProperties(_physical,Format.R32G32B32A32Sfloat,out var format);
        var features=FormatFeatureFlags.SampledImageBit|FormatFeatureFlags.SampledImageFilterLinearBit|FormatFeatureFlags.TransferDstBit;
        if(device.Limits.MaxImageDimensionCube<cube.Size||(format.OptimalTilingFeatures&features)!=features)throw new RenderContractException("MATERIAL_CUBE_DEVICE_UNSUPPORTED");
    }
    private NativeImage UploadMaterialProgramCube(TextureCubeAsset cube,PipelineStageFlags consumer=PipelineStageFlags.FragmentShaderBit)
    {
        ValidateMaterialProgramCube(cube);
        var image=Image((uint)cube.Size,(uint)cube.Size,Format.R32G32B32A32Sfloat,ImageUsageFlags.SampledBit|ImageUsageFlags.TransferDstBit,ImageAspectFlags.ColorBit,(uint)cube.MipCount,true);
        var bytes=new byte[cube.LogicalBytes];var copies=new BufferImageCopy[cube.MipCount*6];int offset=0;
        for(int mip=0;mip<cube.MipCount;mip++)for(int face=0;face<6;face++)
        {
            var pixels=cube.CopyFace(face,mip);var data=MemoryMarshal.AsBytes(pixels.AsSpan());data.CopyTo(bytes.AsSpan(offset));int extent=cube.Extent(mip);
            copies[mip*6+face]=new(){BufferOffset=(ulong)offset,ImageSubresource=new(ImageAspectFlags.ColorBit,(uint)mip,(uint)face,1),ImageExtent=new((uint)extent,(uint)extent,1)};offset+=data.Length;
        }
        NativeBuffer? staging=null;
        try
        {
            staging=Buffer((ulong)bytes.Length,BufferUsageFlags.TransferSrcBit);Write(staging,bytes);Begin();
            Transition(image,ImageLayout.Undefined,ImageLayout.TransferDstOptimal,PipelineStageFlags.TopOfPipeBit,PipelineStageFlags.TransferBit,0,AccessFlags.TransferWriteBit);
            fixed(BufferImageCopy* copy=copies)_vk.CmdCopyBufferToImage(_command,staging.Handle,image.Handle,ImageLayout.TransferDstOptimal,(uint)copies.Length,copy);
            Transition(image,ImageLayout.TransferDstOptimal,ImageLayout.ShaderReadOnlyOptimal,PipelineStageFlags.TransferBit,consumer,AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit);Submit();Free(staging);return image;
        }
        catch{if(!_poisoned){if(staging is not null)Free(staging);Free(image);}throw;}
    }
}
