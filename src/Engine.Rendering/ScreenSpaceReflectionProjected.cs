using System.Numerics;

namespace Engine.Rendering;

/// <summary>Opt-in bounded screen-line march with projective ray interpolation and re-sampled crossing refinement.</summary>
public static class ScreenSpaceReflectionProjected
{
    /// <summary>
    /// Trace the visible prefix of a world ray in equally spaced projected intervals. This is a finite step budget,
    /// not an exhaustive pixel DDA. Misses stay zero and the caller owns filtering, history and environment blending.
    /// </summary>
    public static ShaderScreenReflection Trace(ShaderGraphBuilder graph,ShaderSampled2D color,ShaderSampled2D depth,
        ShaderSampled2D normal,ShaderSampled2D roughness,ShaderExpr<ShaderFloat> maxDistance,
        ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,int steps=32,int refinementSteps=4)
        =>TraceCore(graph,color,depth,()=>
        {
            var uv=graph.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
            return (RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,uv),graph.SampleDepth(depth,uv)),
                graph.SampleNormal(normal,uv),graph.SampleRoughness(roughness,uv));
        },maxDistance,thickness,maxRoughness,steps,refinementSteps);

    /// <summary>Trace from an explicitly reconstructed receiver with authored shading normal and roughness
    /// into a separate same-view donor Depth/LinearColor. The caller owns the receiver eligibility and exclusion.
    /// No Pass, buffer, filtering or History is allocated; the old same-source overload retains its graph.
    /// The normal must be finite and unit length, roughness finite [0,1], on this graph.</summary>
    public static ShaderScreenReflection Trace(ShaderGraphBuilder graph,ShaderSampled2D donorColor,ShaderSampled2D donorDepth,
        ShaderViewSurface receiver,ShaderExpr<ShaderFloat3> shadingNormal,ShaderExpr<ShaderFloat> roughness,
        ShaderExpr<ShaderFloat> maxDistance,ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,
        int steps=32,int refinementSteps=4)
        =>TraceCore(graph,donorColor,donorDepth,()=> (receiver,shadingNormal,roughness),
            maxDistance,thickness,maxRoughness,steps,refinementSteps);

    private static ShaderScreenReflection TraceCore(ShaderGraphBuilder graph,ShaderSampled2D color,ShaderSampled2D depth,
        Func<(ShaderViewSurface Center,ShaderExpr<ShaderFloat3> Normal,ShaderExpr<ShaderFloat> Roughness)> receiver,
        ShaderExpr<ShaderFloat> maxDistance,ShaderExpr<ShaderFloat> thickness,ShaderExpr<ShaderFloat> maxRoughness,
        int steps,int refinementSteps)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if(steps is <8 or >64)throw new RenderContractException("SCREEN_SSR_STEPS");
        if(refinementSteps is <1 or >8)throw new RenderContractException("SCREEN_SSR_REFINEMENT_STEPS");
        ScreenSpaceShaderFunctions.Register(graph);
        void Function(string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
            =>graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"])
                {Source=new("<ScreenSpaceReflectionProjected>",Symbol:name)});
        static ShaderNativeParameter B(string name)=>new(name,ShaderValueType.Bool);
        static ShaderNativeParameter F(string name)=>new(name,ShaderValueType.Float);
        static ShaderNativeParameter U(string name)=>new(name,ShaderValueType.Float2);
        const string finite="all((asuint(value)&2139095040)!=2139095040)";
        Function("projectedSsrSettings",ShaderValueType.Float,[new("value",ShaderValueType.Float3)],
            "("+finite+"&&value.x>0&&value.y>0&&value.y<value.x&&value.z>0&&value.z<=1?1.0:asfloat(2143289344))");
        Function("projectedSsrAnd",ShaderValueType.Bool,[B("a"),B("b")],"a&&b");
        Function("projectedSsrNot",ShaderValueType.Bool,[B("a")],"!a");
        // Fit the projective 1-D ray parameter from its projected midpoint. The same expression handles
        // orthographic cameras (midpoint=.5) and perspective cameras without another View ABI field.
        Function("projectedSsrMidpoint",ShaderValueType.Float,[U("start"),U("middle"),U("end")],
            "(dot(end-start,end-start)>1e-12?clamp(dot(middle-start,end-start)/dot(end-start,end-start),1e-6,1.0-1e-6):0.5)");
        Function("projectedSsrParameter",ShaderValueType.Float,[F("distance"),F("midpoint"),F("progress")],
            "distance*(progress*(1.0-midpoint))/(midpoint*(1.0-progress)+progress*(1.0-midpoint))");
        Function("projectedSsrCrossing",ShaderValueType.Bool,
            [B("previous"),B("surface"),F("previousDepth"),F("rayDepth"),F("sceneDepth")],
            "previous&&surface&&previousDepth<sceneDepth&&rayDepth>=sceneDepth");
        Function("projectedSsrFront",ShaderValueType.Bool,[B("surface"),F("rayDepth"),F("sceneDepth")],
            "!surface||rayDepth<sceneDepth");
        Function("projectedSsrSelf",ShaderValueType.Bool,
            [new("position",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("origin",ShaderValueType.Float3,ShaderSemantic.WorldPosition),
             new("direction",ShaderValueType.Float3,ShaderSemantic.WorldDirection),F("thickness"),F("rough"),F("maximum")],
            "rough<maximum&&dot(position-origin,direction)>2.0*thickness");
        ShaderExpr<ShaderBool> And(ShaderExpr<ShaderBool> a,ShaderExpr<ShaderBool> b)
            =>graph.Call<ShaderBool>("projectedSsrAnd",null,ShaderValue.From(a),ShaderValue.From(b));
        ShaderExpr<ShaderBool> Not(ShaderExpr<ShaderBool> value)
            =>graph.Call<ShaderBool>("projectedSsrNot",null,ShaderValue.From(value));
        // Pack only the three settings; the Divide checkpoint preserves rejection even when every ray misses.
        Function("projectedSsrSettingsRecord",ShaderValueType.Float3,[F("distance"),F("thickness"),F("roughness")],"float3(distance,thickness,roughness)");
        var validSettings=graph.Divide(graph.Call<ShaderFloat>("projectedSsrSettings",null,
            ShaderValue.From(graph.Call<ShaderFloat3>("projectedSsrSettingsRecord",null,ShaderValue.From(maxDistance),ShaderValue.From(thickness),ShaderValue.From(maxRoughness)))),graph.Constant(1f));
        var maximum=graph.Multiply(maxDistance,validSettings);
        var (center,n,rough)=receiver();
        var direction=graph.Call<ShaderFloat3>("screenReflectionDirection",null,ShaderValue.From(RenderViewShader.IncidentDirection(graph,center.WorldPosition)),ShaderValue.From(n));
        var origin=graph.Call<ShaderFloat3>("screenNormalOffset",null,ShaderValue.From(center.WorldPosition),ShaderValue.From(n),
            ShaderValue.From(graph.Min(graph.Scale(thickness,graph.Constant(.5f)),graph.Scale(maximum,graph.Constant(.01f)))));
        ShaderViewProjection Project(ShaderExpr<ShaderFloat> distance)
            =>RenderViewShader.Project(graph,ScreenSpaceShaderFunctions.Shift(graph,origin,direction,distance));
        var start=Project(graph.Constant(0f));var far=Project(maximum);
        var clipLower=graph.Constant(0f);var clipUpper=maximum;
        // A ray has a convex valid segment in the frustum. Keep the origin-containing visible prefix;
        // never wrap an offscreen projection through the clamped Depth sampler.
        for(int i=0;i<12;i++)
        {
            var mid=graph.Scale(graph.Add(clipLower,clipUpper),graph.Constant(.5f));var p=Project(mid);
            clipLower=graph.Select(p.Valid,mid,clipLower);clipUpper=graph.Select(p.Valid,clipUpper,mid);
        }
        var endDistance=graph.Select(far.Valid,maximum,clipLower);var end=Project(endDistance);
        var middle=Project(graph.Scale(endDistance,graph.Constant(.5f)));
        var midpoint=graph.Call<ShaderFloat>("projectedSsrMidpoint",null,ShaderValue.From(start.Uv),ShaderValue.From(middle.Uv),ShaderValue.From(end.Uv));
        var rayValid=And(center.Valid,And(start.Valid,And(end.Valid,middle.Valid)));
        ShaderExpr<ShaderFloat> Distance(float progress)=>graph.Call<ShaderFloat>("projectedSsrParameter",null,
            ShaderValue.From(endDistance),ShaderValue.From(midpoint),ShaderValue.From(graph.Constant(progress)));
        ShaderExpr<ShaderBool> Take(ShaderExpr<ShaderBool> found,ShaderViewProjection projected,ShaderViewSurface surface,ShaderExpr<ShaderFloat> rayDepth)
            =>graph.Call<ShaderBool>("screenReflectionHit",null,ShaderValue.From(found),ShaderValue.From(rayValid),ShaderValue.From(projected.Valid),ShaderValue.From(surface.Valid),
                ShaderValue.From(rayDepth),ShaderValue.From(surface.ViewDepth),ShaderValue.From(surface.WorldPosition),ShaderValue.From(origin),ShaderValue.From(direction),
                ShaderValue.From(rough),ShaderValue.From(maxRoughness),ShaderValue.From(thickness));
        var found=graph.Constant(false);var hitUv=graph.Constant(Vector2.Zero);var hitDistance=graph.Constant(0f);
        var previousDistance=graph.Constant(0f);var previousRay=RenderViewShader.Reconstruct(graph,start.Uv,start.DeviceDepth);
        var previousValid=rayValid;var previousDepth=previousRay.ViewDepth;
        var bracket=graph.Constant(false);var lower=graph.Constant(0f);var upper=graph.Constant(0f);
        for(int i=1;i<=steps;i++)
        {
            var distance=Distance((float)i/steps);var projected=Project(distance);
            var read=And(rayValid,And(projected.Valid,Not(found)));
            var surface=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,projected.Uv),graph.SampleDepthWhen(depth,projected.Uv,read,graph.Constant(1f)));
            var ray=RenderViewShader.Reconstruct(graph,projected.Uv,projected.DeviceDepth);
            var crossing=graph.Call<ShaderBool>("projectedSsrCrossing",null,ShaderValue.From(previousValid),ShaderValue.From(And(projected.Valid,surface.Valid)),
                ShaderValue.From(previousDepth),ShaderValue.From(ray.ViewDepth),ShaderValue.From(surface.ViewDepth));
            var self=graph.Call<ShaderBool>("projectedSsrSelf",null,ShaderValue.From(surface.WorldPosition),ShaderValue.From(origin),ShaderValue.From(direction),
                ShaderValue.From(thickness),ShaderValue.From(rough),ShaderValue.From(maxRoughness));
            var eligible=And(Not(bracket),And(Not(found),And(rayValid,And(crossing,self))));
            lower=graph.Select(eligible,previousDistance,lower);upper=graph.Select(eligible,distance,upper);bracket=graph.Select(eligible,graph.Constant(true),bracket);
            var take=Take(found,projected,surface,ray.ViewDepth);
            hitUv=graph.Select(take,projected.Uv,hitUv);hitDistance=graph.Select(take,distance,hitDistance);found=graph.Select(take,graph.Constant(true),found);
            previousDistance=distance;previousDepth=ray.ViewDepth;previousValid=And(rayValid,projected.Valid);
        }
        var alive=bracket;
        for(int i=0;i<refinementSteps;i++)
        {
            var mid=graph.Scale(graph.Add(lower,upper),graph.Constant(.5f));var projected=Project(mid);alive=And(alive,projected.Valid);
            var surface=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,projected.Uv),graph.SampleDepthWhen(depth,projected.Uv,alive,graph.Constant(1f)));
            var ray=RenderViewShader.Reconstruct(graph,projected.Uv,projected.DeviceDepth);
            var front=graph.Call<ShaderBool>("projectedSsrFront",null,ShaderValue.From(surface.Valid),ShaderValue.From(ray.ViewDepth),ShaderValue.From(surface.ViewDepth));
            lower=graph.Select(And(alive,front),mid,lower);upper=graph.Select(And(alive,Not(front)),mid,upper);
        }
        var refined=Project(upper);var refinedSurface=RenderViewShader.Reconstruct(graph,RenderViewShader.TexelUv(graph,refined.Uv),
            graph.SampleDepthWhen(depth,refined.Uv,And(alive,refined.Valid),graph.Constant(1f)));
        var refinedRay=RenderViewShader.Reconstruct(graph,refined.Uv,refined.DeviceDepth);
        var fine=And(alive,Take(graph.Constant(false),refined,refinedSurface,refinedRay.ViewDepth));
        fine=And(fine,graph.Select(found,graph.Less(upper,hitDistance),graph.Constant(true)));
        hitUv=graph.Select(fine,refined.Uv,hitUv);hitDistance=graph.Select(fine,upper,hitDistance);found=graph.Select(fine,graph.Constant(true),found);
        var rgb=graph.Rgb(graph.SampleWhen(color,hitUv,graph.Constant(0f),found,graph.Constant(Vector4.Zero,ShaderSemantic.LinearColor)));
        var confidence=graph.Call<ShaderFloat>("screenReflectionConfidence",null,ShaderValue.From(found),ShaderValue.From(hitUv),ShaderValue.From(hitDistance),
            ShaderValue.From(rough),ShaderValue.From(maxDistance),ShaderValue.From(thickness),ShaderValue.From(maxRoughness));
        return new(rgb,found,confidence,hitUv,hitDistance);
    }
    /// <summary>Bounded explicit World ray with linear View-depth thickness and re-sampled crossing refinement.
    /// The geometric normal controls the origin offset. Miss RGB is zero; the caller owns the direction/PDF.</summary>
    public static ShaderScreenReflection TraceRay(ShaderGraphBuilder g, ShaderSampled2D donor, ShaderSampled2D depth,
        ShaderViewSurface receiver, ShaderExpr<ShaderFloat3> geometricNormal, ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat> maxDistance, ShaderExpr<ShaderFloat> thickness, int steps=16, int refinementSteps=4)
        =>TraceRay(g,donor,depth,receiver,geometricNormal,direction,maxDistance,thickness,steps,refinementSteps,null);

    /// <summary>Same bounded reference march, with a conservative selected-level Hi-Z gate for coarse Depth reads.
    /// Refinement uses the same gate and actual Depth for every possible hit. A failed monotonic projection proof always uses fine Depth.</summary>
    public static ShaderScreenReflection TraceRay(ShaderGraphBuilder g, ShaderSampled2D donor, ShaderSampled2D depth,
        ShaderViewSurface receiver, ShaderExpr<ShaderFloat3> geometricNormal, ShaderExpr<ShaderFloat3> direction,
        ShaderExpr<ShaderFloat> maxDistance, ShaderExpr<ShaderFloat> thickness, int steps, int refinementSteps,
        ShaderScreenDepthLevel? hierarchy,ShaderExpr<ShaderBool>? hierarchyEnabled=null)
    {
        if(steps is <8 or >64||refinementSteps is <1 or >8)throw new RenderContractException("SCREEN_RAY_TRACE_BUDGET");
        if(hierarchy is not null&&!hierarchy.IsRenderRelative)throw new RenderContractException("SCREEN_RAY_HIZ_RENDER_LEVEL");
        if(hierarchy?.HasViewDepthBounds==true)throw new RenderContractException("SCREEN_RAY_HIZ_DEPTH_SPACE");
        void F(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] args,string expression)
            =>g.EnsureNative(new(name,type,semantic,args,expression,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceWorldRay>",Symbol:name)});
        F("worldRayOrigin",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("t",ShaderValueType.Float)],"p+n*t*.5");
        F("worldRayPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("t",ShaderValueType.Float)],"p+d*t");
        F("worldRayHit",ShaderValueType.Bool,ShaderSemantic.None,[new("ray",ShaderValueType.Float),new("scene",ShaderValueType.Float),new("t",ShaderValueType.Float),new("thickness",ShaderValueType.Float)],"t>thickness*2&&ray>=scene&&ray-scene<=thickness");
        F("worldRaySettings",ShaderValueType.Float,ShaderSemantic.None,[new("maximum",ShaderValueType.Float),new("thickness",ShaderValueType.Float)],"maximum>0&&thickness>0&&thickness<maximum?1.0:asfloat(2143289344)");
        maxDistance=g.Multiply(maxDistance,g.Divide(g.Call<ShaderFloat>("worldRaySettings",null,ShaderValue.From(maxDistance),ShaderValue.From(thickness)),g.Constant(1f)));
        var origin=g.Call<ShaderFloat3>("worldRayOrigin",null,ShaderValue.From(receiver.WorldPosition),ShaderValue.From(geometricNormal),ShaderValue.From(thickness));
        ShaderViewDepthProjection Project(ShaderExpr<ShaderFloat> distance)=>RenderViewShader.ProjectWithDepth(g,
            g.Call<ShaderFloat3>("worldRayPoint",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(distance)));
        (ShaderViewDepthProjection Ray,ShaderViewSurface Surface) Read(ShaderExpr<ShaderFloat> distance)
        {
            var ray=Project(distance);var read=g.And(receiver.Valid,ray.Valid);
            if(hierarchy is not null)
            {
                var enabled=hierarchyEnabled??g.Constant(true);var query=g.And(read,enabled);
                var range=hierarchy.IsRenderRelative?ScreenDepthHierarchy.SampleViewWhen(g,hierarchy.Resource,ray.Uv,hierarchy.Level,query)
                    :ScreenDepthHierarchy.SampleWhen(g,hierarchy.Resource,ray.Uv,hierarchy.BaseExtent,hierarchy.Level,query);
                var minimum=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,ray.Uv),range.Minimum);
                var front=g.And(RenderViewShader.DepthIsMonotonic(g,RenderViewShader.TexelUv(g,ray.Uv)),
                    g.And(minimum.Valid,g.Less(g.Add(ray.ViewDepth,g.Max(g.Constant(.0001f),g.Scale(g.Abs(ray.ViewDepth),g.Constant(.00001f)))),minimum.ViewDepth)));
                read=g.And(read,g.Not(g.And(enabled,g.Or(g.Not(range.AnySurface),front))));
            }
            var surface=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,ray.Uv),g.SampleDepthWhen(depth,ray.Uv,read,g.Constant(1f)));
            return(ray,surface);
        }
        ShaderExpr<ShaderBool> Hit(ShaderViewDepthProjection ray,ShaderViewSurface surface,ShaderExpr<ShaderFloat> distance)=>
            g.And(receiver.Valid,g.And(ray.Valid,g.And(surface.Valid,g.Call<ShaderBool>("worldRayHit",null,
                ShaderValue.From(ray.ViewDepth),ShaderValue.From(surface.ViewDepth),ShaderValue.From(distance),ShaderValue.From(thickness)))));
        var found=g.Constant(false);var uv=g.Constant(Vector2.Zero);var hitDistance=g.Constant(0f);
        var previous=Project(g.Constant(0f));var previousDistance=g.Constant(0f);var bracket=g.Constant(false);var lower=g.Constant(0f);var upper=g.Constant(0f);
        for(int i=1;i<=steps;i++)
        {
            var distance=g.Scale(maxDistance,g.Constant((float)i/steps));var (ray,surface)=Read(distance);
            var crossing=g.And(receiver.Valid,g.And(previous.Valid,g.And(ray.Valid,g.And(surface.Valid,g.And(g.Less(previous.ViewDepth,surface.ViewDepth),g.Not(g.Less(ray.ViewDepth,surface.ViewDepth)))))));
            var choose=g.And(g.Not(bracket),g.And(g.Not(found),crossing));
            lower=g.Select(choose,previousDistance,lower);upper=g.Select(choose,distance,upper);bracket=g.Or(bracket,choose);
            var take=g.And(g.Not(found),Hit(ray,surface,distance));uv=g.Select(take,ray.Uv,uv);hitDistance=g.Select(take,distance,hitDistance);found=g.Or(found,take);
            previous=ray;previousDistance=distance;
        }
        for(int i=0;i<refinementSteps;i++)
        {
            var mid=g.Scale(g.Add(lower,upper),g.Constant(.5f));var (ray,surface)=Read(mid);
            var front=g.Or(g.Not(surface.Valid),g.Less(ray.ViewDepth,surface.ViewDepth));
            lower=g.Select(front,mid,lower);upper=g.Select(front,upper,mid);
        }
        var (fine,fineSurface)=Read(upper);var accept=g.And(bracket,g.And(Hit(fine,fineSurface,upper),g.Or(g.Not(found),g.Less(upper,hitDistance))));
        uv=g.Select(accept,fine.Uv,uv);hitDistance=g.Select(accept,upper,hitDistance);found=g.Or(found,accept);
        var radiance=g.Rgb(g.SampleWhen(donor,uv,g.Constant(0f),found,g.Constant(Vector4.Zero,ShaderSemantic.LinearColor)));
        return new(radiance,found,g.Select(found,g.Constant(1f),g.Constant(0f)),uv,hitDistance);
    }
}
