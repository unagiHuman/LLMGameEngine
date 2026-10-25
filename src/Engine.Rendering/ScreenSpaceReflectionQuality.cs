using System.Numerics;
namespace Engine.Rendering;

public sealed record ShaderScreenDepthLevel(ShaderSampled2D Resource,ScreenDepthExtent BaseExtent,int Level)
{
    /// <summary>Use ceil(actual current View extent / 2^Level), rather than a fixed authoring extent.</summary>
    public bool IsRenderRelative {get;private init;}
    /// <summary>The resource uses ScreenDepthViewHierarchy's device min/max plus precomputed View-depth bounds.</summary>
    public bool HasViewDepthBounds {get;init;}
    public ShaderScreenDepthLevel(ShaderSampled2D resource,int renderLevel):this(resource,default,renderLevel)
    {if(renderLevel is <0 or >ScreenDepthHierarchy.MaximumRenderLevel)throw new RenderContractException("SCREEN_DEPTH_LEVEL");IsRenderRelative=true;}
}

/// <summary>Opt-in fixed march, conservative point culling and one same-texel intersection refinement.</summary>
public static class ScreenSpaceReflectionQuality
{
    private static void Function(ShaderGraphBuilder g,string name,ShaderValueType type,ShaderNativeParameter[] args,string expression)
        =>g.EnsureNative(new(name,type,ShaderSemantic.None,args,expression,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceReflectionQuality>",Symbol:name)});
    private static ShaderNativeParameter B(string n)=>new(n,ShaderValueType.Bool);
    private static ShaderNativeParameter F(string n)=>new(n,ShaderValueType.Float);
    private static ShaderNativeParameter U(string n)=>new(n,ShaderValueType.Float2);
    public static ShaderScreenReflection TraceRefined(ShaderGraphBuilder graph,ShaderSampled2D color,ShaderSampled2D depth,
        ShaderSampled2D normal,ShaderSampled2D roughness,ShaderExpr<ShaderFloat> maxDistance,
        ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,int steps=16,int refinementSteps=4,
        ShaderScreenDepthLevel? hierarchy=null)
        =>TraceRefined(graph,color,depth,normal,roughness,maxDistance,thickness,maxRoughness,steps,refinementSteps,hierarchy,conditionalHierarchyFetch:false);

    /// <summary>Optionally skip hierarchy fetches after the coarse hit or outside the View. March/refinement arithmetic is unchanged.</summary>
    public static ShaderScreenReflection TraceRefined(ShaderGraphBuilder graph,ShaderSampled2D color,ShaderSampled2D depth,
        ShaderSampled2D normal,ShaderSampled2D roughness,ShaderExpr<ShaderFloat> maxDistance,
        ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,int steps,int refinementSteps,
        ShaderScreenDepthLevel? hierarchy,bool conditionalHierarchyFetch)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(hierarchy?.HasViewDepthBounds==true)throw new RenderContractException("SCREEN_SSR_DEPTH_SPACE");
        if(steps is <8 or >64)throw new RenderContractException("SCREEN_SSR_STEPS");
        if(refinementSteps is <1 or >8)throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");
        ScreenSpaceShaderFunctions.Register(graph);
        Function(graph,"qualityAnd",ShaderValueType.Bool,[B("a"),B("b")],"a&&b");
        Function(graph,"qualityNot",ShaderValueType.Bool,[B("a")],"!a");
        Function(graph,"qualitySameTexel",ShaderValueType.Bool,[U("a"),U("b")],"all(a==b)");
        Function(graph,"qualityReadDepth",ShaderValueType.Bool,[B("valid"),B("found"),B("surface"),B("front")],"valid&&!found&&surface&&!front");
        Function(graph,"qualityBracket",ShaderValueType.Bool,[B("front"),B("same"),B("valid"),F("delta")],"front&&same&&valid&&delta>=0.0");
        Function(graph,"qualitySelf",ShaderValueType.Bool,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("o",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),F("thickness"),F("rough"),F("maxRoughness")],"dot(p-o,d)>2*thickness&&rough<maxRoughness");
        var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var center=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,uv),graph.SampleDepth(depth,uv));
        var n=graph.SampleNormal(normal,uv);var rough=graph.SampleRoughness(roughness,uv);
        var direction=graph.Call<ShaderFloat3>("screenReflectionDirection",null,ShaderValue.From(RenderViewShader.IncidentDirection(graph,center.WorldPosition)),ShaderValue.From(n));
        var origin=graph.Call<ShaderFloat3>("screenNormalOffset",null,ShaderValue.From(center.WorldPosition),ShaderValue.From(n),ShaderValue.From(graph.Min(graph.Scale(thickness,graph.Constant(.5f)),graph.Scale(maxDistance,graph.Constant(.01f)))));
        ShaderExpr<ShaderBool> And(ShaderExpr<ShaderBool> a,ShaderExpr<ShaderBool> b)=>graph.Call<ShaderBool>("qualityAnd",null,ShaderValue.From(a),ShaderValue.From(b));
        ShaderExpr<ShaderBool> Not(ShaderExpr<ShaderBool> a)=>graph.Call<ShaderBool>("qualityNot",null,ShaderValue.From(a));
        ShaderExpr<ShaderBool> Same(ShaderExpr<ShaderFloat2> a,ShaderExpr<ShaderFloat2> b)=>graph.Call<ShaderBool>("qualitySameTexel",null,ShaderValue.From(a),ShaderValue.From(b));
        ShaderExpr<ShaderBool> Take(ShaderExpr<ShaderBool> found,ShaderExpr<ShaderBool> valid,ShaderViewSurface surface,ShaderExpr<ShaderFloat> rayDepth)
            =>graph.Call<ShaderBool>("screenReflectionHit",null,ShaderValue.From(found),ShaderValue.From(center.Valid),ShaderValue.From(valid),ShaderValue.From(surface.Valid),ShaderValue.From(rayDepth),ShaderValue.From(surface.ViewDepth),ShaderValue.From(surface.WorldPosition),ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(rough),ShaderValue.From(maxRoughness),ShaderValue.From(thickness));
        var found=graph.Constant(false);var hitUv=graph.Constant(Vector2.Zero);var hitDistance=graph.Constant(0f);
        var previousDistance=graph.Constant(0f);var previousUv=graph.Constant(Vector2.Zero);var previousFront=graph.Constant(false);
        var bracket=graph.Constant(false);var lower=graph.Constant(0f);var upper=graph.Constant(0f);var donor=graph.Constant(Vector2.Zero);var donorDepth=graph.Constant(1f);
        for(int i=1;i<=steps;i++)
        {
            var distance=graph.Scale(maxDistance,graph.Constant((float)i/steps));
            var projected=RenderViewShader.Project(graph,ScreenSpaceShaderFunctions.Shift(graph,origin,direction,distance));
            var texel=RenderViewShader.TexelUv(graph,projected.Uv);var read=And(projected.Valid,Not(found));var provenFront=graph.Constant(false);
            var probe=RenderViewShader.Reconstruct(graph,projected.Uv,projected.DeviceDepth);
            if(hierarchy is not null)
            {
                var range=conditionalHierarchyFetch
                    ?hierarchy.IsRenderRelative?ScreenDepthHierarchy.SampleViewWhen(graph,hierarchy.Resource,projected.Uv,hierarchy.Level,read)
                        :ScreenDepthHierarchy.SampleWhen(graph,hierarchy.Resource,projected.Uv,hierarchy.BaseExtent,hierarchy.Level,read)
                    :hierarchy.IsRenderRelative?ScreenDepthHierarchy.SampleView(graph,hierarchy.Resource,projected.Uv,hierarchy.Level)
                        :ScreenDepthHierarchy.Sample(graph,hierarchy.Resource,projected.Uv,hierarchy.BaseExtent,hierarchy.Level);
                var minimum=RenderViewShader.Reconstruct(graph,texel,range.Minimum);
                provenFront=And(projected.Valid,And(range.AnySurface,And(RenderViewShader.DepthIsMonotonic(graph,texel),And(minimum.Valid,graph.Less(probe.ViewDepth,minimum.ViewDepth)))));
                read=graph.Call<ShaderBool>("qualityReadDepth",null,ShaderValue.From(projected.Valid),ShaderValue.From(found),ShaderValue.From(range.AnySurface),ShaderValue.From(provenFront));
            }
            var sceneDepth=graph.SampleDepthWhen(depth,projected.Uv,read,graph.Constant(1f));var surface=RenderViewShader.Reconstruct(graph,texel,sceneDepth);
            var delta=graph.Subtract(probe.ViewDepth,surface.ViewDepth);
            var candidate=And(Not(bracket),And(Not(found),And(center.Valid,graph.Call<ShaderBool>("qualityBracket",null,ShaderValue.From(previousFront),ShaderValue.From(Same(previousUv,texel)),ShaderValue.From(And(projected.Valid,surface.Valid)),ShaderValue.From(delta)))));
            candidate=And(candidate,graph.Call<ShaderBool>("qualitySelf",null,ShaderValue.From(surface.WorldPosition),ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(thickness),ShaderValue.From(rough),ShaderValue.From(maxRoughness)));
            lower=graph.Select(candidate,previousDistance,lower);upper=graph.Select(candidate,distance,upper);donor=graph.Select(candidate,texel,donor);donorDepth=graph.Select(candidate,sceneDepth,donorDepth);bracket=graph.Select(candidate,graph.Constant(true),bracket);
            var take=Take(found,projected.Valid,surface,probe.ViewDepth);hitUv=graph.Select(take,projected.Uv,hitUv);hitDistance=graph.Select(take,distance,hitDistance);found=graph.Select(take,graph.Constant(true),found);
            previousDistance=distance;previousUv=texel;previousFront=And(projected.Valid,graph.Select(provenFront,graph.Constant(true),And(surface.Valid,graph.Less(delta,graph.Constant(0f)))));
        }
        // Refine only the first eligible bracket. Preserve the independent coarse hit as a fallback.
        var donorSurface=RenderViewShader.Reconstruct(graph,donor,donorDepth);var alive=bracket;
        for(int j=0;j<refinementSteps;j++)
        {
            var mid=graph.Scale(graph.Add(lower,upper),graph.Constant(.5f));var p=RenderViewShader.Project(graph,ScreenSpaceShaderFunctions.Shift(graph,origin,direction,mid));
            alive=And(alive,And(p.Valid,Same(RenderViewShader.TexelUv(graph,p.Uv),donor)));var ray=RenderViewShader.Reconstruct(graph,p.Uv,p.DeviceDepth);var front=graph.Less(ray.ViewDepth,donorSurface.ViewDepth);
            lower=graph.Select(And(alive,front),mid,lower);upper=graph.Select(And(alive,Not(front)),mid,upper);
        }
        var refined=RenderViewShader.Project(graph,ScreenSpaceShaderFunctions.Shift(graph,origin,direction,upper));var refinedRay=RenderViewShader.Reconstruct(graph,refined.Uv,refined.DeviceDepth);
        var fine=Take(graph.Constant(false),And(alive,And(refined.Valid,Same(RenderViewShader.TexelUv(graph,refined.Uv),donor))),donorSurface,refinedRay.ViewDepth);
        fine=And(fine,graph.Select(found,graph.Less(upper,hitDistance),graph.Constant(true)));hitUv=graph.Select(fine,refined.Uv,hitUv);hitDistance=graph.Select(fine,upper,hitDistance);found=graph.Select(fine,graph.Constant(true),found);
        var rgb=graph.Rgb(graph.SampleWhen(color,hitUv,graph.Constant(0f),found,graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor)));
        var confidence=graph.Call<ShaderFloat>("screenReflectionConfidence",null,ShaderValue.From(found),ShaderValue.From(hitUv),ShaderValue.From(hitDistance),ShaderValue.From(rough),ShaderValue.From(maxDistance),ShaderValue.From(thickness),ShaderValue.From(maxRoughness));
        if(hierarchy is not null&&!hierarchy.IsRenderRelative)
        {
            Function(graph,"qualityExtent",ShaderValueType.Float,[U("texel"),U("extent")],"(all(abs(texel-1.0/extent)<=0.00000001)?1.0:asfloat(2143289344))");
            confidence=graph.Multiply(confidence,graph.Call<ShaderFloat>("qualityExtent",null,ShaderValue.From(RenderViewShader.TexelSize(graph)),ShaderValue.From(graph.Constant(new Vector2(hierarchy.BaseExtent.Width,hierarchy.BaseExtent.Height)))));
        }
        return new(rgb,found,confidence,hitUv,hitDistance);
    }
}
