using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Resolve only premultiplied transparent layer emission; current background attenuation and alpha stay in the current HDR frame.</summary>
public static class TransparentTemporalHistoryAuthoring
{
    public static TemporalSurfaceHistoryComposition Build(RenderAuthoringComposer composer,RenderForwardOutputs view,
        RenderColor inputColor,string id,TemporalSurfaceHistoryOptions? options=null)
        =>BuildCore(composer,view,inputColor,id,options,directLayer:false);

    /// <summary>Read current transparent emission and its 3x3 clamp directly from the same-view image.
    /// Omits the layer import Color pass; current attenuation, alpha and the two View histories keep the Build contract.</summary>
    public static TemporalSurfaceHistoryComposition BuildFromImage(RenderAuthoringComposer composer,RenderForwardOutputs view,
        RenderColor inputColor,string id,TemporalSurfaceHistoryOptions? options=null)
        =>BuildCore(composer,view,inputColor,id,options,directLayer:true);

    private static TemporalSurfaceHistoryComposition BuildCore(RenderAuthoringComposer composer,RenderForwardOutputs view,
        RenderColor inputColor,string id,TemporalSurfaceHistoryOptions? options,bool directLayer)
    {
        ArgumentNullException.ThrowIfNull(composer);ArgumentNullException.ThrowIfNull(view);ArgumentNullException.ThrowIfNull(inputColor);
        options??=new();options.Validate();
        if(id is not{Length:>0 and <=24}||!id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))throw new RenderContractException("TEMPORAL_SURFACE_ID");
        if(view.Color.Owner!=composer.Resources||inputColor.Owner!=composer.Resources)throw new RenderContractException("COLOR_PLAN_OWNER");
        if(inputColor.ColorSpace!=ShaderSemantic.LinearColor)throw new RenderContractException("COLOR_PLAN_SPACE");
        if(inputColor.ResourceId!=view.Color.ResourceId)throw new RenderContractException("TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED");
        string packedId=id+"-surface",resolveId=id+"-resolve";
        var packed=composer.Resources.StorageBuffer(packedId,RenderBufferExtent.Render,lifetime:RenderResourceLifetime.Retained);
        var packBuilder=new RenderShaderBuilder(RenderShaderKind.Compute);var pg=packBuilder.Graph;var uv=pg.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var guide=pg.Sample(packBuilder.Image("transparentGuide",view.TransparentGuide),uv,pg.Constant(0f));
        var coverage=pg.Sample(packBuilder.Image("transparentCoverage",view.TransparentCoverage),uv,pg.Constant(0f));
        pg.EnsureNative(new("transparentTemporalPack",ShaderValueType.Float4,ShaderSemantic.None,
            [new("guide",ShaderValueType.Float4),new("coverage",ShaderValueType.Float4)],
            "(all((asuint(guide)&2139095040)!=2139095040)&&all((asuint(coverage)&2139095040)!=2139095040)&&guide.x>=0.0&&guide.x<1.0&&guide.y>=0.0&&guide.y<=16777216.0&&guide.y==floor(guide.y)&&guide.z>=0.0&&guide.z<=1.0&&guide.w>=0.0&&guide.w<=1.0&&coverage.x>=0.0)?float4(guide.xyz,coverage.x>guide.z+max(0.000001,guide.z*0.00001)?1.0:guide.w):float4(asfloat(2143289344))",
            [ShaderStage.Compute],["float32"]){Source=new("<TransparentTemporalHistoryAuthoring>",Symbol:"Pack")});
        var packShader=packBuilder.Build("transparentTemporalPackMain",pg.Call<ShaderFloat4>("transparentTemporalPack",null,ShaderValue.From(guide),ShaderValue.From(coverage)));
        composer.Compute(packedId,packed,packShader);
        RenderColor? currentLayer=null;
        if(!directLayer)
        {
            var layerBuilder=new RenderShaderBuilder();var lg=layerBuilder.Graph;var luv=lg.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
            var layerShader=layerBuilder.Build("transparentTemporalLayerMain",lg.Sample(layerBuilder.Image("transparentLayer",view.TransparentColor),luv,lg.Constant(0f)));
            currentLayer=composer.Color(id+"-layer",inputColor,layerShader);
        }
        var surfaceHistory=composer.Resources.NumericHistory(id+"-surface-old");var colorHistory=composer.Resources.History(id+"-color-old");
        composer.Resources.HistoryResetScope(surfaceHistory,RenderHistoryResetScope.View);composer.Resources.HistoryResetScope(colorHistory,RenderHistoryResetScope.View);
        if(options.AppearanceScope!=RenderHistoryAppearanceScope.AllAppearance)
        {composer.Resources.HistoryAppearanceScope(surfaceHistory,options.AppearanceScope);composer.Resources.HistoryAppearanceScope(colorHistory,options.AppearanceScope);}
        var resolveBuilder=new RenderShaderBuilder();var rg=resolveBuilder.Graph;var ruv=rg.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var current=rg.Sample(resolveBuilder.Buffer("currentTransparentSurface",packed,TextureFilter.Nearest),ruv,rg.Constant(0f));
        var motion=rg.Sample(resolveBuilder.Image("transparentMotion",view.TransparentMotion),ruv,rg.Constant(0f));
        rg.EnsureNative(new("transparentTemporalPreviousUv",ShaderValueType.Float2,ShaderSemantic.None,[new("motion",ShaderValueType.Float4)],"motion.xy",[ShaderStage.Compute],["float32"]));
        var previousUv=rg.Call<ShaderFloat2>("transparentTemporalPreviousUv",null,ShaderValue.From(motion));
        var old=rg.Sample(resolveBuilder.NumericHistory("oldTransparentSurface",surfaceHistory),previousUv,rg.Constant(0f));
        var weight=resolveBuilder.Uniform("historyWeight",options.HistoryWeight);var depth=resolveBuilder.Uniform("deviceDepthTolerance",options.DeviceDepthTolerance);
        // The generic composition retains the option slot for same-IR value replacement. Transparent billboards
        // deliberately use point correspondence rather than a world-normal donor test while facing a moving Camera.
        var normal=resolveBuilder.Uniform("normalCosThreshold",options.NormalCosThreshold);
        var surface=TransparentTemporalSurface.Reproject(rg,motion,current,old,depth.Expression);
        rg.EnsureNative(new("transparentTemporalConfidence",ShaderValueType.Float,ShaderSemantic.None,
            [new("current",ShaderValueType.Float4),new("previous",ShaderValueType.Float4),new("normalOption",ShaderValueType.Float)],
            "normalOption>=0.0&&normalOption<=1.0?1.0-max(current.w,previous.w):0.0",[ShaderStage.Compute],["float32"]));
        var confidence=rg.Call<ShaderFloat>("transparentTemporalConfidence",null,ShaderValue.From(current),ShaderValue.From(old),ShaderValue.From(normal.Expression));
        var effective=TemporalAppearanceAuthoring.ScaleHistoryWeight(resolveBuilder,weight.Expression,confidence);
        ShaderExpr<ShaderFloat4> color;ShaderSampled2D source;
        if(directLayer)
        {
            source=resolveBuilder.Image("currentColor",view.TransparentColor,TextureFilter.Nearest);
            color=rg.Sample(source,ruv,rg.Constant(0f));
        }
        else
        {
            color=rg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);source=resolveBuilder.Color("currentColor",currentLayer!,TextureFilter.Nearest);
        }
        var previousColor=resolveBuilder.History("previousColor",colorHistory,TextureFilter.Nearest);
        var resolved=directLayer?TemporalAntiAliasing.ResolveSurfaceSampled(rg,color,source,previousColor,surface,effective)
            :TemporalAntiAliasing.ResolveSurface(rg,color,source,previousColor,surface,effective);
        var shader=resolveBuilder.Build("transparentTemporalResolveMain",resolved.Color);var resolvedLayer=composer.Color(resolveId,currentLayer??inputColor,shader);
        var composeBuilder=new RenderShaderBuilder();var cg=composeBuilder.Graph;var cuv=cg.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var full=cg.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        var currentEmission=cg.Sample(directLayer?composeBuilder.Image("currentLayer",view.TransparentColor,TextureFilter.Nearest)
            :composeBuilder.Color("currentLayer",currentLayer!,TextureFilter.Nearest),cuv,cg.Constant(0f));
        var resolvedEmission=cg.Sample(composeBuilder.Color("resolvedLayer",resolvedLayer,TextureFilter.Nearest),cuv,cg.Constant(0f));
        cg.EnsureNative(new("transparentTemporalComposite",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("full",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("currentLayer",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("resolvedLayer",ShaderValueType.Float4,ShaderSemantic.LinearColor)],
            "float4(full.rgb+resolvedLayer.rgb-currentLayer.rgb,full.a)",[ShaderStage.Compute],["float32"])
            {Source=new("<TransparentTemporalHistoryAuthoring>",Symbol:"Composite")});
        var composeShader=composeBuilder.Build("transparentTemporalCompositeMain",cg.Call<ShaderFloat4>("transparentTemporalComposite",null,ShaderValue.From(full),ShaderValue.From(currentEmission),ShaderValue.From(resolvedEmission)));
        var output=composer.Color(id+"-compose",inputColor,composeShader);
        composer.Resources.StoreHistory(surfaceHistory,packed);composer.Resources.StoreHistory(colorHistory,resolvedLayer);
        return new(packed,surfaceHistory,colorHistory,output,"user-"+packedId,"user-"+resolveId,packShader,shader,
            new(StringComparer.Ordinal){[weight.Name]=weight,[depth.Name]=depth,[normal.Name]=normal},options,currentLayer,resolvedLayer,directLayer?view.TransparentColor:null);
    }
}
