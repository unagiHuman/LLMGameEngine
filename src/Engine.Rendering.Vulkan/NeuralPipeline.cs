using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NeuralParameters
    {
        public uint Width,Height,Mode,Kernel,InputChannels,OutputChannels,WeightOffset,BiasOffset;
        public uint AlphaOffset,OutputBiasOffset,OutWidth,OutHeight,Pad0,Pad1,Pad2,Pad3;
    }
    private void DispatchNeural(EffectStep step)
    {
        var s=_pipelineSettings!;var layer=step.Layer;var p=new NeuralParameters{Width=(uint)s.RenderWidth,Height=(uint)s.RenderHeight,Mode=step.Mode==10?0u:step.Mode==11?1u:2u,Kernel=(uint)(layer?.KernelSize??0),InputChannels=(uint)(layer?.InputChannels??0),OutputChannels=(uint)(layer?.OutputChannels??0),WeightOffset=(uint)(layer?.WeightOffset??0),BiasOffset=unchecked((uint)(layer?.BiasOffset??-1)),AlphaOffset=unchecked((uint)(layer?.AlphaOffset??-1)),OutputBiasOffset=(uint)_neuralModel!.OutputBiasOffset,OutWidth=(uint)(step.Mode==12?s.OutputWidth:s.RenderWidth),OutHeight=(uint)(step.Mode==12?s.OutputHeight:s.RenderHeight)};DescriptorSet set=FrameEffectSet(step.Id);_vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_neuralPipeline);_vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_effectLayout,0,1,in set,0,null);_vk.CmdPushConstants(_command,_effectLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(NeuralParameters),&p);uint total=p.OutWidth*p.OutHeight*(p.Mode==1?p.OutputChannels:1);_vk.CmdDispatch(_command,(total+63)/64,1,1);
    }
}
