using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ShadowProjectionStandaloneGpu(ShaderDevelopmentCooker cooker,string shaders,PipelineReport report)
    {
        var surface=DeferredSurface();var material=cooker.CookMaterial(surface).Package;
        var geometry=cooker.CookGBuffer(surface,RenderGBufferLayout.Standard).Package;
        var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var settings=new RenderPipelineSettings(FogWidth,FogHeight,FogWidth,FogHeight);
        var first=new RenderDirectionalShadow("standaloneMap","world",FogSun,ShadowFogProjection(),65,.001f,0);
        var projection=ShadowFogProjection();projection.M31=-.25f;projection.M41=.12f;projection.M43=.78f;
        var second=first.WithProjection(projection);
        RenderGBufferLightingDefinition Visibility(RenderDirectionalShadow shadow)
        {
            var b=new RenderGBufferLightingBuilder(geometry.Layout);var map=b.Shadow("sunDepth",shadow);
            return b.BuildRadiance("standaloneProjectionVisibility",b.Graph.Scale(b.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),b.Graph.ShadowVisibility(map,b.Pixel.WorldPosition)),false);
        }
        var firstDefinition=Visibility(first);var secondDefinition=Visibility(second);var product=cooker.CookGBufferLighting(firstDefinition).Package;
        using(var renderer=new ForwardRenderer(paths,settings,effects))
        {
            var source=renderer.CreateGBufferProducer("standaloneGeometry","world","view",geometry,null,FogWidth,FogHeight);
            var a=renderer.CreateGBufferLightingProducer("standaloneA",source,product,firstDefinition.Binding);
            var b=renderer.CreateGBufferLightingProducer("standaloneB",source,product,secondDefinition.Binding);
            var scene=ShadowFogScene(report.BuildHash);_=renderer.DrawGBuffer(source,scene,"world");
            _=renderer.DrawGBufferLighting(a);var oldHdr=renderer.ReadGBufferLighting(a).Values;var depthA=renderer.ReadGBufferLightingShadow(a);
            _=renderer.DrawGBufferLighting(b);var hdrB=renderer.ReadGBufferLighting(b).Values;var depthB=renderer.ReadGBufferLightingShadow(b);
            ShadowProjectionDepthOracle("projection-standalone-depth-a",depthA,first.Cascades[0]);
            ShadowProjectionDepthOracle("projection-standalone-depth-b",depthB,second.Cascades[0]);
            var sourceDepth=renderer.ReadGBuffer(source,"depth").Values;Matrix4x4.Invert(ShadowFogCamera.ViewProjection,out var inverse);
            void HdrOracle(string name,float[] hdr,RenderDirectionalShadow shadow,float[] map)
            {
                float maximum=0;int covered=0;var maps=new[]{map};
                for(int y=0;y<FogHeight;y++)for(int x=0;x<FogWidth;x++)
                {
                    int pixel=y*FogWidth+x;bool visible=sourceDepth[pixel]<1;float expected=visible?ShadowFogVisibility(shadow,maps,VolumeFogUnproject(inverse,x,y,sourceDepth[pixel])):0;if(visible)covered++;
                    for(int channel=0;channel<3;channel++)maximum=MathF.Max(maximum,MathF.Abs(hdr[pixel*4+channel]-expected));
                    maximum=MathF.Max(maximum,MathF.Abs(hdr[pixel*4+3]-1));
                }
                Check(name,covered>100&&maximum<1e-4,"Independent source-depth/world-position/nearest-map visibility reference; max="+maximum);
            }
            HdrOracle("projection-standalone-hdr-a",oldHdr,first,depthA);HdrOracle("projection-standalone-hdr-b",hdrB,second,depthB);
            var mapsA=renderer.InspectGBufferLightingShadows(a);var mapsB=renderer.InspectGBufferLightingShadows(b);
            Check("projection-standalone-independent-same-id",mapsA[0].Id==mapsB[0].Id&&mapsA[0].Image!=mapsB[0].Image&&mapsA[0].FrameUniform!=mapsB[0].FrameUniform&&mapsA[0].ContentSha256==first.ContentSha256&&mapsB[0].ContentSha256==second.ContentSha256&&!depthA.SequenceEqual(depthB)&&!oldHdr.SequenceEqual(hdrB),"Same-ID declarations with different projections retain independent owned maps, uniforms and results.");
            var beforeA=renderer.InspectGBufferLighting(a);var beforeB=renderer.InspectGBufferLighting(b);var resources=renderer.Resources();
            VolumeFogReject("projection-standalone-setter-not-configured",()=>renderer.SetDirectionalShadowValues(first.WithProjection(ShadowFogProjection(1.2f))),"RENDER_SHADOW_ID");
            Check("projection-standalone-old-hdr-retained",renderer.InspectGBufferLighting(a)==beforeA&&renderer.InspectGBufferLighting(b)==beforeB&&renderer.ReadGBufferLighting(a).Values.SequenceEqual(oldHdr)&&renderer.ReadGBufferLighting(b).Values.SequenceEqual(hdrB)&&renderer.InspectGBufferLightingShadows(a)[0].ValuesRevision==1&&renderer.InspectGBufferLightingShadows(b)[0].ValuesRevision==1&&renderer.Resources().Created==resources.Created,"A standalone-only setter rejection preserves both prior HDR/revisions and target-local map value revisions.");
            _=renderer.DrawGBufferLighting(a);Check("projection-standalone-redraw-original",renderer.ReadGBufferLighting(a).Values.SequenceEqual(oldHdr),"An independent producer keeps its original target-local binding after another same-ID producer draws.");
            renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        // A pipeline-owned producer and a standalone producer can coexist, but the ID-only
        // value setter must reject that ambiguous ownership before changing either target.
        using(var discovery=new ForwardRenderer(paths,settings,effects))
        {
            var job=new RenderAuthoringJob(cooker);RenderDirectionalShadow? declared=null;
            var build=job.Build(c=>
            {
                declared=c.DirectionalShadow(first.Id,first.SceneId,FogSun,first.ViewProjection,first.Size,first.DepthBias,first.PcfRadius);
                var output=c.Forward("configuredGeometry","world","view");var b=new RenderShaderBuilder();var map=b.Shadow("sunDepth",declared);
                return c.Color("configuredVisibility",output.Color,b.Build("configuredStandaloneCollision",b.Graph.Scale(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.ShadowVisibility(map,b.Graph.Constant(new Vector3(.3f,0,.55f),ShaderSemantic.WorldPosition)))));
            },RenderTargetProfile.WindowsLight,discovery.Capabilities);
            var plan=build.RequirePlan();discovery.Dispose();report.Teardowns.Add(discovery.Resources());
            using var configured=new ForwardRenderer(paths,settings,effects with{ColorPipeline=plan});
            var source=configured.CreateGBufferProducer("collisionGeometry","world","view",geometry,null,FogWidth,FogHeight);
            var standalone=configured.CreateGBufferLightingProducer("collisionLight",source,product,secondDefinition.Binding);
            var before=configured.InspectDirectionalShadows().Single();var resources=configured.Resources();
            VolumeFogReject("projection-configured-standalone-ambiguous",()=>configured.SetDirectionalShadowValues(declared!.WithProjection(ShadowFogProjection(1.2f))),"RENDER_SHADOW_VALUES_AMBIGUOUS");
            Check("projection-ambiguous-retains-both-authorities",configured.InspectDirectionalShadows().Single().ContentSha256==before.ContentSha256&&configured.InspectGBufferLightingShadows(standalone).Single().ContentSha256==second.ContentSha256&&configured.Resources().Created==resources.Created&&configured.Resources().AllocationBytes==resources.AllocationBytes,"Ambiguous update leaves configured and independent declarations and allocations unchanged.");
            configured.Dispose();report.Teardowns.Add(configured.Resources());
        }
        Check("projection-standalone-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"Independent, discovery and configured owners reclaim all map/descriptor/UBO/output resources.");
    }
}
