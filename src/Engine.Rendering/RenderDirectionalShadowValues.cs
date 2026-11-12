using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderDirectionalShadow
{
    /// <summary>Whether values can reuse the existing producer images, descriptors and sampling ABI.
    /// Identity, Light direction, mode, filter, ordered map IDs and map sizes are immutable for a value update.</summary>
    public bool HasSameLayout(RenderDirectionalShadow? other)
    {
        if(other is null||Id!=other.Id||SceneId!=other.SceneId||LightId!=other.LightId||DirectionToLight!=other.DirectionToLight
            ||IsCascaded!=other.IsCascaded||Filter!=other.Filter||cascades.Length!=other.cascades.Length)return false;
        for(int i=0;i<cascades.Length;i++)if(cascades[i].Id!=other.cascades[i].Id||cascades[i].Size!=other.cascades[i].Size)return false;
        return true;
    }

    // Only the explicit Sun transaction may use this shape comparison. Ordinary value
    // setters continue to require HasSameLayout, including its exact direction check.
    internal bool HasSameSunResourceShape(RenderDirectionalShadow? other)
    {
        if(other is null||Id!=other.Id||SceneId!=other.SceneId||LightId!=other.LightId
            ||IsCascaded!=other.IsCascaded||Filter!=other.Filter||cascades.Length!=other.cascades.Length)return false;
        for(int i=0;i<cascades.Length;i++)if(cascades[i].Id!=other.cascades[i].Id||cascades[i].Size!=other.cascades[i].Size)return false;
        return true;
    }

    /// <summary>Create validated single-map values, preserving producer identity and image size.
    /// This creates an immutable CPU declaration; apply it through SetDirectionalShadowValues to update a live renderer.</summary>
    public RenderDirectionalShadow WithProjection(Matrix4x4 viewProjection,float? depthBias=null,int? pcfRadius=null)
    {
        if(IsCascaded)throw new RenderContractException("RENDER_SHADOW_VALUES_MODE");
        return new(Id,SceneId,LightId,DirectionToLight,viewProjection,Size,depthBias??DepthBias,pcfRadius??PcfRadius,Filter);
    }

    /// <summary>Create a declaration with an explicit comparison filter. A changed filter requires candidate Cook and replacement; it is not a live value update.</summary>
    public RenderDirectionalShadow WithFilter(RenderShadowFilter filter)
        =>IsCascaded?new(Id,SceneId,LightId,DirectionToLight,SelectionView,cascades,BlendFraction,filter)
            :new(Id,SceneId,LightId,DirectionToLight,ViewProjection,Size,DepthBias,PcfRadius,filter);

    /// <summary>Create validated Cascade projection, selection, split and sampling values without changing the ordered map layout.</summary>
    public RenderDirectionalShadow WithCascades(Matrix4x4 selectionView,IReadOnlyList<RenderShadowCascade> maps,float? blendFraction=null)
    {
        if(!IsCascaded)throw new RenderContractException("RENDER_SHADOW_VALUES_MODE");
        var next=new RenderDirectionalShadow(Id,SceneId,LightId,DirectionToLight,selectionView,maps,blendFraction??BlendFraction,Filter);
        if(!HasSameLayout(next))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        return next;
    }

    public RenderDirectionalShadow WithCascades(ForwardCamera camera,IReadOnlyList<RenderShadowCascade> maps,float? blendFraction=null)
        =>WithCascades(SelectionViewFor(camera),maps,blendFraction);

    /// <summary>Explicitly fit the current Cascade intervals to a new Camera, preserving every map ID, size, Bias, PCF, filter and blend.
    /// Projection/FOV/jitter changes require this call too; selection-view matching alone does not check receiver coverage.
    /// Caster padding is a caller-supplied coverage budget, not stored by the declaration.</summary>
    public RenderDirectionalShadow Refit(ForwardCamera camera,float casterDepthPadding=10)
    {
        if(!IsCascaded)throw new RenderContractException("RENDER_SHADOW_VALUES_MODE");
        var light=RenderLight.Restore(LightId,RenderLightType.Directional,Vector3.Zero,DirectionToLight,Vector3.One,1,0,0,0,true);
        var fit=RenderShadowCascadeFitting.Fit(Id,SceneId,light,camera,cascades[0].NearDepth,cascades.Select(c=>c.FarDepth).ToArray(),
            cascades.Select(c=>c.Size).ToArray(),casterDepthPadding,BlendFraction);
        var maps=fit.Cascades;
        for(int i=0;i<maps.Length;i++)maps[i]=maps[i] with{Id=cascades[i].Id,DepthBias=cascades[i].DepthBias,PcfRadius=cascades[i].PcfRadius};
        return WithCascades(fit.SelectionView,maps);
    }
}
