using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Derived presentation data for the last completed single-view draw. Not simulation state.</summary>
public sealed record RenderViewObservation(int Width,int Height,bool Orthographic,float[] InverseViewProjection,float[] Eye,float[] Forward)
{[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public float[]? ViewProjection {get;init;}}

public sealed unsafe partial class ForwardRenderer
{
    private RenderViewObservation? _renderView;
    private bool UsesColorView=>_pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is not null&&RenderViewInputs.RequiresView(p.Shader.Program))==true;
    private RenderViewInputs? ValidateColorView(ForwardCamera camera)=>UsesColorView?RenderViewInputs.Create(camera):null;
    private void WriteColorView(RenderViewInputs? view)
    {
        if(view is null)return;
        Span<float> data=stackalloc float[RenderViewInputs.CoordinateUniformFloatCount];
        foreach(var pass in _pipelinePaths!.ColorPipeline!.Passes)
            if(pass.Shader is not null&&RenderViewInputs.RequiresView(pass.Shader.Program))
            {
                int count=RenderViewInputs.RequiredUniformFloatCount(pass.Shader.Program);
                if(RenderViewShader.RequiresCoordinates(pass.Shader.Program))view.WriteCoordinates(data,(int)_renderWidth,(int)_renderHeight);else view.WriteUniforms(data);
                Write(_pipelineBuffers[ColorUniformId(pass.Id)],MemoryMarshal.AsBytes(data[..count]),checked((ulong)(pass.UniformValues.Length+pass.Samples.Count*16)*4));
            }
    }
    private static RenderViewObservation CopyRenderView(RenderViewObservation value)=>value with{InverseViewProjection=value.InverseViewProjection.ToArray(),Eye=value.Eye.ToArray(),Forward=value.Forward.ToArray(),ViewProjection=value.ViewProjection?.ToArray()};
    private void CommitColorView(RenderViewInputs? view,ForwardCamera camera)
    {
        if(view is null){_renderView=null;return;}
        var data=view.ExportUniforms();_renderView=new(_pipelineSettings!.RenderWidth,_pipelineSettings.RenderHeight,camera.Orthographic,data[..16],data[16..19],data[20..23]);
        if(_pipelinePaths?.ColorPipeline?.Passes.Any(p=>p.Shader is not null&&RenderViewShader.RequiresCoordinates(p.Shader.Program))==true)
        {var coordinates=new float[RenderViewInputs.CoordinateUniformFloatCount];view.WriteCoordinates(coordinates,(int)_renderWidth,(int)_renderHeight);_renderView=_renderView with{ViewProjection=coordinates[24..40]};}
    }
    public RenderViewObservation? InspectRenderView(){Own();return _renderView is null?null:CopyRenderView(_renderView);}
}
