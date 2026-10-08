using System.Globalization;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static OceanCascadeDefinition PriorityCascade()
    {
        var grid=new OceanGridDefinition(33,33,new(6,5),Vector3.Zero);
        var swell=OceanFftAuthoring.Build(new(){Resolution=64,Size=new(12,10),MaximumAmplitude=.25f,MinimumWavelength=2,Choppiness=.3f,Seed=7});
        var detail=OceanFftAuthoring.Build(new(){Resolution=64,Size=new(6,5),MaximumAmplitude=.05f,MinimumWavelength=.375f,MaximumWavelength=2,Choppiness=.2f,Seed=17});
        return OceanCascadeAuthoring.Build(grid,[new(swell),new(detail,LodStartDistance:1.5f,LodEndDistance:3)],8*1024*1024);
    }
    private static void OceanCascadeGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(OceanWidth,OceanHeight,OceanWidth,OceanHeight);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var recipe=PriorityCascade();var scene=WaterScene(report.BuildHash,PriorityFft(n:32,chop:0));var input=scene.ToForwardFrameInput();var job=new RenderAuthoringJob(cooker);
        Reject("ocean-cascade-explicit-budget",()=>OceanCascadeAuthoring.Build(recipe.Grid,recipe.Bands,1));
        Reject("ocean-cascade-alias-rejected",()=>OceanCascadeAuthoring.Build(new(9,9,recipe.Grid.Size,recipe.Grid.Origin),recipe.Bands,8*1024*1024));
        using var session=job.CreateSession(paths,settings,effects);OceanCascadeComposition? waves=null;WaterFoamComposition? foam=null;
        try
        {
            var result=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);waves=recipe.Compose(c,"cascade","water");
                foam=WaterFoamAuthoring.Build(c,"foam",(b,uv,world)=>b.Graph.Constant(.2f),new(){Resolution=16,Size=recipe.Grid.Size,Origin=new(-3,0,-2.5f)});
                var view=c.Deferred("waterGeometry","world","view",WaterBaseLighting("waterSceneColour",layout:RenderGBufferLayout.StandardHalf),
                    memoryBudget:RenderDeferredPipelineDefinition.MaximumMemoryBudget,guideStorage:RenderDeferredGuideStorage.GBufferImage,
                    layers:[new("background",RenderSceneSelection.Exclude(1),WaterBaseLighting("waterOpaqueColour",layout:RenderGBufferLayout.StandardHalf))]);
                return WaterSurfaceAuthoring.Build(c,view,view.Layers["background"],"water",accumulatedFoam:foam,options:new(){FoamStrength=0}).Color;
            },RenderTargetProfile.WindowsDeferred);
            AtmosphereTeardowns(result,report);Check("ocean-cascade-public-apply",result.Applied,string.Join(';',result.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            double maximum=0;long generation=0;
            foreach(float time in new[]{0f,.1f})
            {
                foreach(var update in waves!.WithTime(time))job.SetParameters(session,session.Revision,update.Key,update.Value);
                job.SetParameters(session,session.Revision,foam!.PassId,foam.WithTime(time));session.Draw(input);
                var vertices=session.ReadPipelineTensor(waves.Vertices.ResourceId);var metrics=session.ReadPipelineTensor(waves.Metrics.ResourceId);
                foreach(var point in new[]{(0,0),(32,32),(16,16),(7,11),(26,29)})
                {
                    var expected=recipe.EvaluateVertex(point.Item1,point.Item2,time);var v=expected.Vertex;
                    float[] ev=[v.Position.X,v.Position.Y,v.Position.Z,v.Normal.X,v.Normal.Y,v.Normal.Z,v.Uv.X,v.Uv.Y];
                    int offset=(point.Item2*recipe.Grid.Width+point.Item1)*8;
                    for(int i=0;i<8;i++)maximum=Math.Max(maximum,Math.Abs((double)vertices[offset+i]-ev[i]));
                    if(point.Item1<32&&point.Item2<32)
                    {float[] em=[expected.Metrics.X,expected.Metrics.Y,expected.Metrics.Z,expected.Metrics.W];int mo=(point.Item2*32+point.Item1)*4;for(int i=0;i<4;i++)maximum=Math.Max(maximum,Math.Abs((double)metrics[mo+i]-em[i]));}
                }
                Check("ocean-cascade-dft-"+time.ToString(CultureInfo.InvariantCulture),maximum<.001&&vertices.All(float.IsFinite)&&metrics.All(float.IsFinite),"Independent DFT knot reconstruction, combined tangents/Jacobian and radial fade; maximum="+maximum.ToString("R",CultureInfo.InvariantCulture));
                long current=session.InspectColorHistory().Single().Generation;if(time==0)generation=current;else Check("ocean-cascade-clock-warm",current==generation,"Two clock producers advance together without clearing world foam.");
            }
            var beforeEye=session.ReadPipelineTensor(waves!.Vertices.ResourceId);
            foreach(var update in waves.WithLodEye(new(8,0,0)))job.SetParameters(session,session.Revision,update.Key,update.Value);
            session.Draw(input);Check("ocean-cascade-explicit-lod",!beforeEye.SequenceEqual(session.ReadPipelineTensor(waves.Vertices.ResourceId))&&session.InspectColorHistory().Single().Generation>generation,"Explicit LOD Eye fades detail; ordinary appearance changes conservatively clear History.");
            var capture=session.Capture(input);var owned=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"cascade.dpv"),owned);PngCapture.Write(Path.Combine(output,"cascade.png"),capture.ColorRgba,OceanWidth,OceanHeight);
            using(var cold=DevelopmentPipelinePackage.Load(owned).CreateRenderer())
            {try{Check("ocean-cascade-owned-cold",cold.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(capture.ColorRgba),"Complete windowed bands and explicit LOD restore compiler-free.");}finally{cold.Dispose();report.Teardowns.Add(cold.Resources());}}
            int cooked=cooker.CookCount;long created=session.Resources().Created;
            foreach(var update in waves.WithTime(.2f))job.SetParameters(session,session.Revision,update.Key,update.Value);
            job.SetParameters(session,session.Revision,foam!.PassId,foam.WithTime(.2f));var ordinary=session.Draw(input);
            Check("ocean-cascade-ordinary",ordinary.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0}&&cooker.CookCount==cooked&&session.Resources().Created==created,"Public two-band animation has no normal image transfer, new Cook or native allocation.");
            Check("ocean-cascade-capacity",recipe.ComputePassCount==16&&recipe.LogicalBufferBytes<recipe.MaximumLogicalBufferBytes,"Two N64 bands omit unused per-band metrics; Extended existing capacity is explicit, no limits increased.");
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
