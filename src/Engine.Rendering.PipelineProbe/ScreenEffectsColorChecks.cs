using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>The public example's direct Color path must agree with independently composed Compute outputs.</summary>
    private static void SfxInlineColorGpu(RenderAuthoringJob job,PipelineDevelopmentSession session,
        RenderPipelineSettings settings,RenderPipelineShaderPaths effects,RenderSceneFrame scene,
        PipelineReport report,float[] expectedFloatPixels)
    {
        var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
        {
            c.Material("plane",SfxMaterial(true));c.Material("target",SfxMaterial(target:true));
            var geometry=c.Forward("scene","world","view");
            var shader=new RenderShaderBuilder(RenderShaderKind.Color);var graph=shader.Graph;
            var depth=shader.Depth("depth",geometry.Depth);var normal=shader.Normal("normal",geometry.Normal);
            var roughness=shader.Roughness("roughness",geometry.Roughness);var sceneColor=shader.Color("sceneColor",geometry.Color);
            var color=graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
            var visibility=ScreenSpaceAmbientOcclusion.Visibility(graph,depth,normal,
                shader.Uniform("radius",.8f).Expression,shader.Uniform("bias",.02f).Expression,16);
            var reflection=ScreenSpaceReflection.Trace(graph,sceneColor,depth,normal,roughness,
                shader.Uniform("maxDistance",2.4f).Expression,shader.Uniform("thickness",.08f).Expression,
                shader.Uniform("maxRoughness",.5f).Expression,32);
            var shaded=ScreenSpaceAmbientOcclusion.Apply(graph,color,visibility,shader.Uniform("aoStrength",0f).Expression);
            var output=ScreenSpaceReflection.Add(graph,shaded,reflection,shader.Uniform("reflectionStrength",.6f).Expression);
            return c.Color("inline",geometry.Color,shader.Build("inlineScreenEffects",output));
        },RenderTargetProfile.WindowsLight);
        Check("screen-effects-inline-color-apply",result.Applied,result.Diagnostics.FirstOrDefault()?.Code??"Applied");
        if(result.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
        var plan=session.ExportColorPipeline();var package=plan.ShaderPackage("user-inline");
        Check("screen-effects-inline-color-coordinate-abi",package.Program.IrSchemaVersion==9&&package.Manifest.BindingAbi==ColorShaderAuthoring.SurfaceCoordinateBindingAbi
            &&plan.Inspect().Single(p=>p.Id=="user-inline").ViewUniformFloats==44,
            "The actual direct Color product uses the versioned current-view and same-frame Surface ABI.");
        var frame=session.Capture(scene.ToForwardFrameInput());var actual=session.ReadPipelineTensor("user-color-inline");
        Close("screen-effects-inline-color-compute-equivalence",expectedFloatPixels,actual);
        var owned=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
        using(var restored=owned.CreateRenderer())
        {
            var restoredFrame=restored.CaptureComposition(SfxScene(report.BuildHash,true,owned:true),"world");
            Check("screen-effects-inline-color-owned-restore",restoredFrame.ColorRgba.SequenceEqual(frame.ColorRgba),
                "Direct Color owns its schema9 declaration and products; a new Renderer restores the same pixels without authoring bindings or Cook.");
            Close("screen-effects-inline-color-restored-values",actual,restored.ReadPipelineTensor("user-color-inline"));
            restored.Dispose();report.Teardowns.Add(restored.Resources());
        }
    }
}
