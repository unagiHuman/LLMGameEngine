using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class VulkanRenderAuthoring
{
    // Use the existing Deferred executor and its explicit extra lighting producers. No effect-specific pass list.
    private static RenderDeferredPipelineDefinition? CookDeferred(RenderAuthoringPlan plan,ShaderDevelopmentCooker cooker,CancellationToken cancellation)
    {
        var surface=plan.InspectGBuffer();if(surface is null)return null;
        if(plan.InspectLayers().Length!=0)throw new RenderContractException("AUTHORING_DEFERRED_LAYER_UNSUPPORTED");
        var passes=plan.InspectPasses().Where(p=>p.Kind=="gbuffer-lighting").ToArray();
        if(passes.Length==0)throw new RenderContractException("AUTHORING_GBUFFER_LIGHTING_REQUIRED");
        var shadows=plan.InspectShadows();
        string scene=shadows.FirstOrDefault()?.Definition.SceneId??"scene";
        var materials=plan.InspectMaterialPrograms();
        var geometry=materials.Where(p=>!MaterialShaderAuthoring.IsPremultiplied(p.Fragment)&&!MaterialShaderAuthoring.IsStraightAlpha(p.Fragment))
            .ToDictionary(p=>p.Id,p=>cooker.CookGBuffer(p.Fragment,surface.Layout,p.Vertex,cancellation).Package,StringComparer.Ordinal);
        RenderGBufferLightingBinding Binding(RenderAuthoringPass pass)=>new(pass.Uniforms,
            plan.InspectLightingBindings().FirstOrDefault(b=>b.PassId==pass.Id)?.Lighting,
            cubes:plan.InspectCubeBindings().Where(b=>b.PassId==pass.Id).ToDictionary(b=>b.Name,b=>plan.InspectCubes().Single(c=>c.ResourceId==b.ResourceId).Asset,StringComparer.Ordinal),
            shadows:plan.InspectShadowBindings().Where(b=>b.PassId==pass.Id).ToDictionary(b=>b.Name,b=>shadows.Single(s=>s.ResourceId==b.ResourceId).Definition,StringComparer.Ordinal));
        var extra=passes.Skip(1).ToDictionary(p=>p.Id,p=>new RenderDeferredLightingOutput(p.Id,cooker.CookGBufferLighting(p.Program!,surface.Layout,cancellation).Package,Binding(p)),StringComparer.Ordinal);
        var definition=new RenderDeferredPipelineDefinition("scene",scene,"main",
            cooker.CookGBuffer(MaterialShaderAuthoring.SurfaceFragment(),surface.Layout,cancellation:cancellation).Package,
            cooker.CookGBufferLighting(passes[0].Program!,surface.Layout,cancellation).Package,Binding(passes[0]),geometry,
            guides:cooker.CookGBufferLighting(RenderDeferredGuidesAuthoring.Definition(surface.Layout),cancellation).Package,outputs:extra);
        long directionalBytes=shadows.Sum(s=>Enumerable.Range(0,s.Definition.CascadeCount).Sum(index=>{
            int size=s.Definition.IsCascaded?s.Definition.Cascades[index].Size:s.Definition.Size;return checked((long)size*size*4+208);
        }));
        // Same explicit 1080p product envelope used by the SDK Cook host. Reject above the existing 256 MiB limit.
        bool surfaceGuides=plan.InspectPasses().Any(p=>p.Program?.Resources.Any(r=>RenderSurfaceSampling.IsSurfaceResource(r.Kind))==true);
        bool guideImage=plan.InspectPasses().Any(p=>p.Program is{} program&&RenderSurfaceSampling.RequiresImage(program));
        return definition.WithMemoryBudget(Math.Max(RenderDeferredPipelineDefinition.DefaultMemoryBudget,checked(definition.LogicalBytes(1920,1080,includeSurfaceGuides:surfaceGuides,includeGuideImage:guideImage)+directionalBytes)));
    }
}
