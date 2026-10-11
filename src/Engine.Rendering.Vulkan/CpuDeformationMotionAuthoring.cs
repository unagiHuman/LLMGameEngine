using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Merge an explicitly declared prior-world raster attachment into an existing Motion producer.
/// Current triangle interpolation, not material UV, identifies the corresponding previous surface point.</summary>
public static class CpuDeformationMotionAuthoring
{
    public static ShaderExpr<ShaderFloat4> Merge(RenderShaderBuilder shader,RenderDeferredOutputs view,
        ShaderExpr<ShaderFloat2> uv,ShaderSampled2D camera,ShaderExpr<ShaderFloat4> fallback)
    {
        ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(view);
        if(!view.Layout.UsesDeformationMotion)return fallback;
        var declaration=view.Layout.Attachments.Single(a=>a.Channels.Contains(RenderGBufferChannel.PreviousWorldX));
        if(declaration.StorageFormat!=RenderGBufferAttachmentFormat.Rgba32Float||declaration.Channel(0)!=RenderGBufferChannel.PreviousWorldX
            ||declaration.Channel(1)!=RenderGBufferChannel.PreviousWorldY||declaration.Channel(2)!=RenderGBufferChannel.PreviousWorldZ
            ||declaration.Channel(3)!=RenderGBufferChannel.DeformationValid)throw new RenderContractException("CPU_DEFORMATION_MOTION_ATTACHMENT_LAYOUT");
        var g=shader.Graph;
        var previous=g.Divide(g.Sample(shader.Image("cpuPreviousWorld",view.Attachment(declaration.Id)),uv,g.Constant(0f)),g.Constant(Vector4.One));
        g.RegisterNative(new("cpuDeformationPreviousWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [new("v",ShaderValueType.Float4)],"v.xyz",[ShaderStage.Compute],["float32"]));
        var position=g.Call<ShaderFloat3>("cpuDeformationPreviousWorld",null,ShaderValue.From(previous));
        var projected=RenderPreviousViewShader.Project(g,camera,position);
        g.RegisterNative(new("cpuDeformationMotionMerge",ShaderValueType.Float4,ShaderSemantic.None,
            [new("previous",ShaderValueType.Float4),new("uv",ShaderValueType.Float2),new("depth",ShaderValueType.Float),
                new("valid",ShaderValueType.Bool),new("fallback",ShaderValueType.Float4)],
            "previous.w==0.0?fallback:(previous.w==1.0?float4(uv,depth,valid?1.0:0.0):float4(0.0))",[ShaderStage.Compute],["float32"]));
        return g.Call<ShaderFloat4>("cpuDeformationMotionMerge",null,ShaderValue.From(previous),ShaderValue.From(projected.Uv),
            ShaderValue.From(projected.DeviceDepth),ShaderValue.From(projected.Valid),ShaderValue.From(fallback));
    }
}
