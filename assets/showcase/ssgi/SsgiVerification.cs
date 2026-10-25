using System.Numerics;
using Engine.Rendering;

namespace Samples.BrowserSurface;

public static class SsgiVerification
{
    public static void Run(RenderAuthoringPlan plan,Action<bool,string> check)
    {
        check(RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256==plan.Sha256,"SSGI complete plan roundtrip");
        var demo=new SceneDemo();var camera=demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0).ToForwardFrameInput().Scene.Camera;var view=RenderViewInputs.Create(camera);
        check(view.Project(camera.Eye-camera.ViewDirection*3).Valid,"SSGI camera ViewDirection follows the surface-to-eye convention");
        check(plan.InspectPasses().Select(p=>p.Id).SequenceEqual(new[]{"lighting","donor","gi-trace","gi-spatial","gi-composite","tone"}),"SSGI explicit donor trace spatial composite before tone map");
        check(plan.InspectBuffers().Length==2&&plan.InspectBuffers().All(b=>b.Extent==RenderAuthoringBufferExtent.RenderLevel(1)),"SSGI two ceil-half RGBA32 signals");
        check(plan.InspectHistories().Length==0&&!plan.UsesMotion,"SSGI current-frame fallback has no stale camera object or LOD history");
        check(RenderTargetSupport.Check(plan,"windows").CanExecute&&RenderTargetSupport.Check(plan,"webgpu",RenderTargetSupport.RenderAuthoringWebGpuProfile).CanExecute,"SSGI portable Windows and WebGPU declarations");
        var trace=plan.InspectPasses().Single(p=>p.Id=="gi-trace").Program!;
        check(trace.Nodes.Length<ShaderGraphBuilder.MaximumNodes&&trace.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&trace.UsesFoldRanges,"SSGI bounded ray loop fits existing IR budgets");
        var b=new RenderAuthoringBuilder();var surface=b.GBuffer("test",RenderGBufferLayout.StandardHalf);var g=new ShaderGraphBuilder();g.GBufferSurface();
        var direct=b.GBufferLighting("direct",surface,g.Build("constantLight",g.Constant(Vector4.One,ShaderSemantic.LinearColor)));
        var disabled=ScreenSpaceGlobalIllumination.Compose(b,"disabled",surface,direct,direct,new(){Enabled=false});var disabledPlan=b.Build(b.ToneMap("tone",disabled.Color));
        check(ReferenceEquals(disabled.Color,direct)&&disabled.Raw is null&&disabled.Filtered is null&&disabledPlan.InspectBuffers().Length==0&&disabledPlan.InspectHistories().Length==0&&disabledPlan.InspectPasses().Length==2&&SurfaceRecipe.Plan(false).InspectPasses().Length==2,"SSGI disabled adds no pass buffer or history");
        bool Rejected(ScreenGlobalIlluminationOptions options)
        {try{var graph=new ShaderGraphBuilder();ScreenSpaceGlobalIllumination.Trace(graph,graph.ColorBuffer("c"),graph.Depth2D("d"),graph.NormalBuffer("n"),options);return false;}catch(RenderContractException){return true;}}
        check(Rejected(new(){Rays=0})&&Rejected(new(){Rays=33})&&Rejected(new(){Steps=7})&&Rejected(new(){Steps=33}),"SSGI ray and step capacity rejected before mutation");
        check(Rejected(new(){MaxDistance=float.NaN})&&Rejected(new(){Thickness=8})&&Rejected(new(){Thickness=0})&&Rejected(new(){Strength=float.PositiveInfinity}),"SSGI nonfinite and invalid world-space settings rejected");
        check(Rejected(new(){SpatialDepthTolerance=0})&&Rejected(new(){SpatialNormalCosine=1.1f})&&Rejected(new(){Strength=-1}),"SSGI invalid denoise and receiver response rejected");
    }
}
