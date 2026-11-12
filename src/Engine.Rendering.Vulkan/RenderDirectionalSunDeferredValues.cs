namespace Engine.Rendering.Vulkan;

/// <summary>Complete same-program values for Deferred lighting consumers of a Sun transaction.
/// For cloud ground shadows, produce each definition with CloudGroundShadowComposition.WithSource
/// using the same Sun, medium and shadow; independently authored dependencies remain explicit.</summary>
public sealed class RenderDirectionalSunDeferredValues
{
    public RenderGBufferLightingDefinition? Main { get; }
    public IReadOnlyDictionary<string,RenderGBufferLightingDefinition> Outputs { get; }
    public IReadOnlyDictionary<string,RenderGBufferLightingDefinition> Layers { get; }
    public RenderDirectionalSunDeferredValues(RenderGBufferLightingDefinition? main,
        IReadOnlyDictionary<string,RenderGBufferLightingDefinition>? outputs=null,
        IReadOnlyDictionary<string,RenderGBufferLightingDefinition>? layers=null)
    {
        Main=main;
        Outputs=new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderGBufferLightingDefinition>(
            (outputs??new Dictionary<string,RenderGBufferLightingDefinition>()).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal));
        Layers=new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderGBufferLightingDefinition>(
            (layers??new Dictionary<string,RenderGBufferLightingDefinition>()).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal));
    }
}
