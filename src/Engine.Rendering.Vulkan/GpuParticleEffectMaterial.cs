using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class GpuParticleEffectAuthoring
{
    /// <summary>Build the effect's premultiplied temporal surface or its additive forward surface.</summary>
    public static RenderShaderDefinition Material(GpuParticleEffectComposition composition)
    {
        ArgumentNullException.ThrowIfNull(composition);
        return Material(composition.Options,composition.Centers,composition.SortedSlots,composition.PreviousShape,composition.Correspondence);
    }
    /// <summary>Build the same material binding before composing the numerical passes. Buffers must have the declared same-owner shared slot domain.</summary>
    public static RenderShaderDefinition Material(GpuParticleEffectOptions options,RenderStorageBuffer centers,RenderStorageBuffer sortedSlots,
        RenderStorageBuffer previousShape,RenderStorageBuffer correspondence)
    {
        ArgumentNullException.ThrowIfNull(options);
        if(centers is null||sortedSlots is null||previousShape is null||correspondence is null
            ||centers.Extent!=options.StateExtent||sortedSlots.Extent!=options.StateExtent||previousShape.Extent!=options.StateExtent||correspondence.Extent!=options.StateExtent)
            throw new RenderContractException("GPU_EFFECT_MATERIAL_INPUT");
        if(centers.Owner!=sortedSlots.Owner||centers.Owner!=previousShape.Owner||centers.Owner!=correspondence.Owner)throw new RenderContractException("GPU_EFFECT_MATERIAL_OWNER");
        var builder=EffectShader(options,RenderShaderKind.Material);var g=builder.Graph;var uv=g.Input<ShaderFloat2>("uv");
        bool additive=options.Blend==ForwardMaterialBlend.Additive;
        bool deviceMaterialAbi=options.Emitters.Count>MaterialProgramBinding.MaximumTextures;
        void Fragment(string name,ShaderValueType type,ShaderNativeParameter[] args,string expression,ShaderSemantic semantic=ShaderSemantic.None)
            =>Native(g,name,type,args,expression,semantic,ShaderStage.Fragment);
        var extent=options.StateExtent;
        ShaderExpr<ShaderFloat2> orderUv;
        if(extent.Height==1)
        {
            Fragment("effectMaterialRankUv",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("width",ShaderValueType.Float)],"float2((floor(uv.x*0.5)+0.5)/width,0.5)");
            orderUv=g.Call<ShaderFloat2>("effectMaterialRankUv",Source,ShaderValue.From(uv),ShaderValue.From(g.Constant((float)extent.Width)));
        }
        else
        {
            Fragment("effectMaterialRank",ShaderValueType.Float,[P("uv",ShaderValueType.Float2)],"floor(uv.x*0.5)");
            orderUv=SlotUv(g,g.Call<ShaderFloat>("effectMaterialRank",Source,ShaderValue.From(uv)),extent,ShaderStage.Fragment);
        }
        var order=g.Sample(builder.Buffer("effectOrder",sortedSlots,TextureFilter.Nearest),orderUv,g.Constant(0f));
        var originalSlot=Lane(g,order,0,ShaderStage.Fragment);
        ShaderExpr<ShaderFloat2> sourceUv;
        if(extent.Height==1)
        {
            Fragment("effectMaterialSourceUv",ShaderValueType.Float2,[P("slot",ShaderValueType.Float),P("width",ShaderValueType.Float)],"float2((slot+0.5)/width,0.5)");
            sourceUv=g.Call<ShaderFloat2>("effectMaterialSourceUv",Source,ShaderValue.From(originalSlot),ShaderValue.From(g.Constant((float)extent.Width)));
        }
        else sourceUv=SlotUv(g,originalSlot,extent,ShaderStage.Fragment);
        var data=g.Sample(builder.Buffer("effectCenters",centers,TextureFilter.Nearest),sourceUv,g.Constant(0f));
        ShaderExpr<ShaderFloat4> oldShape=default,prior=default,localPrior=default;
        ShaderExpr<ShaderFloat> oldAge=default,identity=default;
        var age=Lane(g,data,3,ShaderStage.Fragment);
        if(!additive)
        {
            oldShape=g.Sample(builder.Buffer("effectPreviousShape",previousShape,TextureFilter.Nearest),sourceUv,g.Constant(0f));
            prior=g.Sample(builder.Buffer("effectCorrespondence",correspondence,TextureFilter.Nearest),sourceUv,g.Constant(0f));
            oldAge=Lane(g,prior,2,ShaderStage.Fragment);identity=Lane(g,prior,1,ShaderStage.Fragment);
            var localGeneration=LocalGeneration(g,identity,options.Emitters.Count,ShaderStage.Fragment);
            Fragment("effectMaterialLocalPrior",ShaderValueType.Float4,[P("prior",ShaderValueType.Float4),P("generation",ShaderValueType.Float)],"float4(prior.x,generation,prior.zw)");
            localPrior=g.Call<ShaderFloat4>("effectMaterialLocalPrior",Source,ShaderValue.From(prior),ShaderValue.From(localGeneration));
        }
        Fragment("effectMaterialAtlasUv",ShaderValueType.Float2,[P("uv",ShaderValueType.Float2),P("age",ShaderValueType.Float),P("atlas",ShaderValueType.Float4),P("next",ShaderValueType.Float)],
            "(float2(frac(min(floor(saturate(age)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x)*atlas.x,floor(min(floor(saturate(age)*(atlas.x*atlas.y-1.0))+next,atlas.x*atlas.y-1.0)/atlas.x))+(saturate(float2(uv.x-floor(uv.x*0.5)*2.0,uv.y))*(atlas.zw-1.0)+0.5)/atlas.zw)/atlas.xy");
        Fragment("effectMaterialLifeOpacity",ShaderValueType.Float,[P("age",ShaderValueType.Float),P("curve",ShaderValueType.Float),P("opacity",ShaderValueType.Float),P("fade",ShaderValueType.Float2)],
            "curve*opacity*smoothstep(0.0,fade.x,age)*(1.0-smoothstep(1.0-fade.y,1.0,age))");
        Fragment("effectMaterialCoverage",ShaderValueType.Float,[P("first",ShaderValueType.Float4),P("second",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("order",ShaderValueType.Float4),P("frames",ShaderValueType.Float),P("opacity",ShaderValueType.Float),P("gap",ShaderValueType.Float),P("softness",ShaderValueType.Float)],
            "order.z>0.0?saturate(lerp(first.w,second.w,frac(saturate(age)*(frames-1.0))))*opacity*saturate(gap/softness):0.0");
        Fragment("effectMaterialRadiance",ShaderValueType.Float3,[P("first",ShaderValueType.Float4),P("second",ShaderValueType.Float4),P("age",ShaderValueType.Float),P("frames",ShaderValueType.Float),P("life",ShaderValueType.Float3,ShaderSemantic.LinearColor)],
            "lerp(first.rgb,second.rgb,frac(saturate(age)*(frames-1.0)))*life",ShaderSemantic.LinearColor);
        Fragment("effectMaterialReactive",ShaderValueType.Float,[P("age",ShaderValueType.Float),P("prior",ShaderValueType.Float4),P("frames",ShaderValueType.Float),P("color",ShaderValueType.Float3,ShaderSemantic.LinearColor),P("oldColor",ShaderValueType.Float3,ShaderSemantic.LinearColor),P("opacity",ShaderValueType.Float),P("oldOpacity",ShaderValueType.Float)],
            "prior.x==1.0?saturate(max(abs(age-prior.z)*max(1.0,frames-1.0)*2.0,max(abs(opacity-oldOpacity)*2.0,max(max(abs(color.x-oldColor.x),abs(color.y-oldColor.y)),abs(color.z-oldColor.z))*2.0/max(1.0,max(max(max(color.x,color.y),color.z),max(max(oldColor.x,oldColor.y),oldColor.z)))))):1.0");
        var color=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor);var alpha=g.Constant(0f);var reactive=g.Constant(1f);var point=g.Constant(options.DeadPosition,ShaderSemantic.WorldPosition);
        var gap=additive?g.Constant(1e6f):builder.MaterialOpaqueRayDistanceGap();
        for(int e=0;e<options.Emitters.Count;e++)
        {
            var recipe=options.Emitters[e];var geometry=recipe.Geometry;var appearance=recipe.Appearance;int offset=options.SlotOffset(e),capacity=geometry.Emitter.Capacity;
            var layout=g.Constant(new Vector4(geometry.AtlasColumns,geometry.AtlasRows,recipe.Atlas.Width/geometry.AtlasColumns,recipe.Atlas.Height/geometry.AtlasRows));
            var texture=builder.Texture("effectAtlas"+e,recipe.Atlas);
            ShaderExpr<ShaderFloat4> Sample(float next)=>g.Sample(texture,g.Call<ShaderFloat2>("effectMaterialAtlasUv",Source,ShaderValue.From(uv),ShaderValue.From(age),ShaderValue.From(layout),ShaderValue.From(g.Constant(next))),g.Constant(0f));
            var first=Sample(0);var second=Sample(1);var frames=g.Constant((float)(geometry.AtlasColumns*geometry.AtlasRows));
            ShaderExpr<ShaderFloat> Opacity(ShaderExpr<ShaderFloat> value)=>g.Call<ShaderFloat>("effectMaterialLifeOpacity",Source,
                ShaderValue.From(value),ShaderValue.From(RenderScalarCurveAuthoring.Evaluate(g,value,appearance.OpacityOverLife,ShaderStage.Fragment)),ShaderValue.From(g.Constant(appearance.Opacity)),ShaderValue.From(g.Constant(new Vector2(geometry.FadeInFraction,geometry.FadeOutFraction))));
            ShaderExpr<ShaderFloat3> Radiance(ShaderExpr<ShaderFloat> value)=>g.Scale(RenderColorCurveAuthoring.Evaluate(g,value,appearance.ColorOverLife,ShaderStage.Fragment),
                g.Multiply(RenderScalarCurveAuthoring.Evaluate(g,value,appearance.RadianceOverLife,ShaderStage.Fragment),g.Constant(appearance.RadianceScale)));
            var lifeOpacity=Opacity(age);var lifeRadiance=Radiance(age);
            var coverage=g.Call<ShaderFloat>("effectMaterialCoverage",Source,ShaderValue.From(first),ShaderValue.From(second),ShaderValue.From(age),ShaderValue.From(order),ShaderValue.From(frames),ShaderValue.From(lifeOpacity),ShaderValue.From(gap),ShaderValue.From(g.Constant(appearance.SoftDistanceMetres)));
            var radiance=g.Call<ShaderFloat3>("effectMaterialRadiance",Source,ShaderValue.From(first),ShaderValue.From(second),ShaderValue.From(age),ShaderValue.From(frames),ShaderValue.From(lifeRadiance));
            color=Pick(g,originalSlot,offset,capacity,radiance,color,ShaderValueType.Float3,ShaderSemantic.LinearColor,ShaderStage.Fragment);
            alpha=Pick(g,originalSlot,offset,capacity,coverage,alpha,ShaderValueType.Float,stage:ShaderStage.Fragment);
            if(!additive)
            {
                var currentReactive=g.Call<ShaderFloat>("effectMaterialReactive",Source,ShaderValue.From(age),ShaderValue.From(prior),ShaderValue.From(frames),ShaderValue.From(lifeRadiance),ShaderValue.From(Radiance(oldAge)),ShaderValue.From(lifeOpacity),ShaderValue.From(Opacity(oldAge)));
                var previousPoint=GpuBillboardShapeAuthoring.PreviousPoint(builder,uv,oldShape,localPrior,geometry);
                reactive=Pick(g,originalSlot,offset,capacity,currentReactive,reactive,ShaderValueType.Float,stage:ShaderStage.Fragment);
                point=Pick(g,originalSlot,offset,capacity,previousPoint,point,ShaderValueType.Float3,ShaderSemantic.WorldPosition,ShaderStage.Fragment);
            }
        }
        if(additive)
        {
            var zero=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor);
            return builder.BuildSurface("sharedEffectAdditiveAppearance",new(g.Compose(zero,g.Constant(1f)),g.Constant(0f),
                g.Constant(1f),g.Scale(color,alpha),g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal))
                {LightingRadiance=zero},deviceMaterialAbi);
        }
        Fragment("effectMaterialPriorValid",ShaderValueType.Bool,[P("prior",ShaderValueType.Float4),P("camera",ShaderValueType.Bool)],"prior.x==1.0&&camera");
        var valid=g.Call<ShaderBool>("effectMaterialPriorValid",Source,ShaderValue.From(prior),ShaderValue.From(builder.MaterialPreviousCameraValid()));
        var surface=new ShaderMaterialSurface(g.Compose(color,alpha),g.Constant(0f),g.Constant(1f),color,g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal))
            {LightingRadiance=g.Constant(Vector3.Zero,ShaderSemantic.LinearColor)};
        var temporal=new ShaderMaterialTemporalSurface(point,valid,identity,reactive);
        return deviceMaterialAbi
            ?builder.BuildSurface(MaterialShaderAuthoring.PremultipliedTemporalEntryPoint("sharedEffectAppearance"),surface with{Temporal=temporal},true)
            :builder.BuildPremultipliedTemporalSurface("sharedEffectAppearance",surface,temporal);
    }
}
