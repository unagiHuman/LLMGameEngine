using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private RenderDirectionalShadow[] GenericShadowDefinitions()
    {
        var groups=(_pipelinePaths?.ColorPipeline?.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).Select(s=>s.ShadowProducer!)??[]).GroupBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        if(groups.Length>1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        foreach(var group in groups)if(group.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1)throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        return groups.Select(g=>CurrentDirectionalShadow(g.First(),code:"COLOR_SHADOW_PRODUCER_REQUIRED")).ToArray();
    }
    private NativeImage[] GenericShadowImages(ColorSampleBinding binding)
        => GenericShadowMaps(binding).Select(m=>m.Depth.Image).ToArray();
    // The validated producer's maps without copying them; descriptor writes read them every frame.
    private DirectionalShadowMapTarget[] GenericShadowMaps(ColorSampleBinding binding)
    {
        var shadow=CurrentDirectionalShadow(binding.ShadowProducer??throw new RenderContractException("COLOR_SHADOW_BINDING"),code:"COLOR_SHADOW_PRODUCER_REQUIRED");
        if(IsDeferred)
        {
            var target=GBufferLighting(_deferredLighting!);
            if(!target.Binding.Shadows.Values.Any(s=>s.Id==shadow.Id&&s.SceneId==shadow.SceneId&&s.ContentSha256==shadow.ContentSha256))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
            return target.ShadowMaps;
        }
        if(!_directionalShadows.TryGetValue(shadow.Id,out var declared)||declared.Definition.ContentSha256!=shadow.ContentSha256||declared.Definition.SceneId!=shadow.SceneId)throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        return declared.Maps;
    }
    internal static string[] GenericShadowResources(ColorSampleBinding binding,ColorPipelinePlan plan)
    {
        var shadow=binding.ShadowProducer??throw new RenderContractException("COLOR_SHADOW_BINDING");
        string root=plan.Deferred is {} deferred?"gbuffer-lighting-"+deferred.Id+"-shadow":"directional-shadow-"+shadow.Id;
        return Enumerable.Range(0,shadow.CascadeCount).Select(i=>root+(shadow.IsCascaded?"-cascade-"+shadow.Cascades[i].Id:"")).ToArray();
    }
    private void AddGenericShadowGraph(List<GraphResource> resources,List<GraphPass> passes)
    {
        var plan=_pipelinePaths!.ColorPipeline!;
        foreach(var shadow in GenericShadowDefinitions())
        {
            var binding=ColorSampleBinding.Shadow(shadow);var ids=GenericShadowResources(binding,plan);
            for(int i=0;i<ids.Length;i++)
            {
                resources.Add(new(ids[i],"depth",_depthFormat==Format.D32Sfloat?"D32_SFLOAT":"D16_UNORM",IsDeferred,null){InitialAccess=IsDeferred?"compute-sampled-read":"undefined"});
                if(!IsDeferred)passes.Insert(passes.FindIndex(p=>p.Id=="forward-pass"),new(ShadowPass(shadow,i),"Public directional shadow for authored Compute",[new(ids[i],"depth-write")],["shadow-pass"],"ForwardRenderer.RecordDirectionalShadow",_shadow.Sha256));
            }
        }
    }
}
