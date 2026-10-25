using System.Numerics;

namespace Engine.Rendering;

/// <summary>Bounded single-bounce, opaque screen-space diffuse illumination. Misses contribute zero.
/// The signal is irradiance/pi in linear HDR, before the receiver's diffuse response.</summary>
public sealed record ScreenGlobalIlluminationOptions
{
    public bool Enabled { get; init; } = true;
    public int Rays { get; init; } = 8;
    public int Steps { get; init; } = 16;
    public int RefinementSteps { get; init; } = 4;
    public float MaxDistance { get; init; } = 8;
    public float Thickness { get; init; } = .15f;
    public float SpatialDepthTolerance { get; init; } = .15f;
    public float SpatialNormalCosine { get; init; } = .9f;
    public float Strength { get; init; } = 1;
    public bool Spatial { get; init; } = true;
    /// <summary>Compare guide separation along the reconstructed receiver plane instead of View Z.
    /// Keeps the 3x3 half-resolution footprint isotropic on oblique surfaces. Opt-in preserves existing graphs.</summary>
    public bool SurfacePlaneFiltering { get; init; }
    public bool Temporal { get; init; }
    /// <summary>Use successful rigid Motion and caller supplied bounded world reactive regions. Requires Temporal.</summary>
    public bool Motion { get; init; }
    /// <summary>0 keeps the reference graph. 1..6 builds fused Render levels 1..N and conservatively gates fine Depth reads at level N.</summary>
    public int HiZLevel { get; init; }
    public bool HierarchicalTraversal { get; init; }
    public bool OccupiedDepthSkip { get; init; }
    /// <summary>Store conservative View-depth bounds in the existing Hi-Z records; ssgiDepthSkip=2 enables cached comparisons.</summary>
    public bool PrecomputeDepthIntervals { get; init; }
    public ScreenGiOffscreenFallback? OffscreenFallback { get; init; }
    public float OffscreenStrength { get; init; } = 1;
    public float HistoryWeight { get; init; } = .9f;
    internal void Validate()
    {
        if(!float.IsFinite(OffscreenStrength)||OffscreenStrength<0||OffscreenStrength>1)throw new RenderContractException("SCREEN_GI_OFFSCREEN_STRENGTH");
        if (OccupiedDepthSkip && !HierarchicalTraversal) throw new RenderContractException("SCREEN_GI_INTERVAL_SETTINGS");
        if (PrecomputeDepthIntervals && !OccupiedDepthSkip) throw new RenderContractException("SCREEN_GI_PRECOMPUTED_INTERVAL_SETTINGS");
        if (HierarchicalTraversal && (HiZLevel<1 || Steps is not(8 or 16))) throw new RenderContractException("SCREEN_GI_TRAVERSAL_SETTINGS");
        if (HiZLevel is < 0 or > 6) throw new RenderContractException("SCREEN_GI_HIZ_LEVEL");
        if (Motion && !Temporal) throw new RenderContractException("SCREEN_GI_MOTION_REQUIRES_TEMPORAL");
        if (Rays is < 1 or > 32 || Steps is < 8 or > 32 || RefinementSteps is < 1 or > 8)
            throw new RenderContractException("SCREEN_GI_TRACE_BUDGET");
        if (!float.IsFinite(MaxDistance) || MaxDistance <= 0 || !float.IsFinite(Thickness) || Thickness <= 0 || Thickness >= MaxDistance
            || !float.IsFinite(SpatialDepthTolerance) || SpatialDepthTolerance <= 0
            || !float.IsFinite(SpatialNormalCosine) || SpatialNormalCosine < 0 || SpatialNormalCosine > 1
            || !float.IsFinite(Strength) || Strength < 0 || Strength > 4 || !float.IsFinite(HistoryWeight) || HistoryWeight < 0 || HistoryWeight > .95f)
            throw new RenderContractException("SCREEN_GI_SETTINGS");
    }
}

public sealed record ScreenGlobalIlluminationComposition(RenderAuthoringColor Color,
    RenderAuthoringStorageBuffer? Raw, RenderAuthoringStorageBuffer? Filtered)
{
    public RenderAuthoringStorageBuffer? Offscreen {get;init;}
    public RenderAuthoringStorageBuffer? Hybrid {get;init;}
}

/// <summary>Backend-independent SSGI expressions and an explicit half-resolution composition recipe.
/// Temporal reuse is opt-in and needs successful-frame camera/revision metadata. Game RNG is never consumed.</summary>
public static partial class ScreenSpaceGlobalIllumination
{
    private static ShaderNativeParameter P(string n, ShaderValueType t, ShaderSemantic s=ShaderSemantic.None) => new(n,t,s);
    private static void Function(ShaderGraphBuilder g,string n,ShaderValueType t,ShaderSemantic s,ShaderNativeParameter[] p,string e)
        => g.EnsureNative(new(n,t,s,p,e,[ShaderStage.Compute],["float32"]){Source=new("<ScreenSpaceGlobalIllumination>",Symbol:n)});

    /// <summary>Extract the diffuse part of the existing light-table BRDF, including the same shadow.
    /// GGX specular is affine in F0: its dielectric/metal endpoints cancel exactly, without treating it as diffuse.</summary>
    public static ShaderExpr<ShaderFloat3> DirectDiffuse(ShaderGraphBuilder g,ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> viewDirection,
        ShaderShadowMap2D? shadow=null,ShaderExpr<ShaderFloat3>? geometricNormal=null)
    {
        ShaderExpr<ShaderFloat3> Light(ShaderMaterialSurface s) => shadow is null ? g.DirectLighting(s,position,viewDirection)
            : geometricNormal is { } n ? g.DirectLighting(s,position,viewDirection,shadow,n) : g.DirectLighting(s,position,viewDirection,shadow);
        var dielectric=Light(surface with {BaseColor=g.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor),Metallic=g.Constant(0f)});
        var conductor=Light(surface with {Metallic=g.Constant(1f)});
        return g.Max(g.Subtract(Light(surface),g.Lerp(dielectric,conductor,surface.Metallic)),g.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
    }

    /// <summary>RGB is donor direct diffuse plus emission; alpha remains one under the opaque lighting contract.</summary>
    public static ShaderExpr<ShaderFloat4> DonorRecord(ShaderGraphBuilder g,ShaderExpr<ShaderFloat3> radiance)
    {
        return g.Compose(radiance,g.Constant(1f));
    }

    private static ShaderExpr<ShaderFloat3> GeometricNormal(ShaderGraphBuilder g,ShaderSampled2D depth,ShaderViewSurface center,
        ShaderExpr<ShaderFloat2> uv,ShaderExpr<ShaderFloat3> fallback)
    {
        Function(g,"ssgiInBounds",ShaderValueType.Bool,ShaderSemantic.None,[P("uv",ShaderValueType.Float2)],"all(uv>0)&&all(uv<1)");
        Function(g,"ssgiAxis",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [P("c",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("m",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("pv",ShaderValueType.Bool),P("mv",ShaderValueType.Bool)],
            "pv&&(!mv||dot(p-c,p-c)<=dot(c-m,c-m))?p-c:mv?c-m:float3(0)");
        Function(g,"ssgiPlane",ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [P("x",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("y",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "dot(cross(x,y),cross(x,y))>1e-20?normalize(cross(x,y))*(dot(cross(x,y),n)<0?-1:1):n");
        var size=RenderViewShader.TexelSize(g);
        ShaderExpr<ShaderFloat3> Axis(Vector2 delta)
        {
            var a=g.Add(uv,g.Multiply(size,g.Constant(delta)));var b=g.Subtract(uv,g.Multiply(size,g.Constant(delta)));
            var pa=RenderViewShader.Reconstruct(g,a,g.SampleDepth(depth,a));var pb=RenderViewShader.Reconstruct(g,b,g.SampleDepth(depth,b));
            return g.Call<ShaderFloat3>("ssgiAxis",null,ShaderValue.From(center.WorldPosition),ShaderValue.From(pa.WorldPosition),ShaderValue.From(pb.WorldPosition),
                ShaderValue.From(g.And(pa.Valid,g.Call<ShaderBool>("ssgiInBounds",null,ShaderValue.From(a)))),ShaderValue.From(g.And(pb.Valid,g.Call<ShaderBool>("ssgiInBounds",null,ShaderValue.From(b)))));
        }
        return g.Call<ShaderFloat3>("ssgiPlane",null,ShaderValue.From(Axis(Vector2.UnitX)),ShaderValue.From(Axis(Vector2.UnitY)),ShaderValue.From(fallback));
    }

    /// <summary>Cosine-weighted hemisphere sampling. Dividing by ALL rays (including misses) estimates irradiance/pi.
    /// Alpha separately reports the hit fraction; it never renormalizes or multiplies the RGB estimator.</summary>
    public static ShaderExpr<ShaderFloat4> Trace(ShaderGraphBuilder g,ShaderSampled2D donor,ShaderSampled2D depth,
        ShaderSampled2D normal,ScreenGlobalIlluminationOptions? options=null)
        =>Trace(g,donor,depth,normal,options,null);

    /// <summary>Explicit conservative Hi-Z gate. The level must match options.HiZLevel; no ray samples or refinement positions are skipped.</summary>
    public static ShaderExpr<ShaderFloat4> Trace(ShaderGraphBuilder g,ShaderSampled2D donor,ShaderSampled2D depth,
        ShaderSampled2D normal,ScreenGlobalIlluminationOptions? options,ShaderScreenDepthLevel? hierarchy)
        =>TraceCore(g,donor,depth,normal,options,hierarchy,null);

    public static ShaderExpr<ShaderFloat4> TraceHierarchical(ShaderGraphBuilder g,ShaderSampled2D donor,ShaderSampled2D depth,
        ShaderSampled2D normal,ScreenGlobalIlluminationOptions options,IReadOnlyList<ShaderScreenDepthLevel> levels)
        =>TraceCore(g,donor,depth,normal,options,levels.Count>0?levels[0]:null,levels);
    private static ShaderExpr<ShaderFloat4> TraceCore(ShaderGraphBuilder g,ShaderSampled2D donor,ShaderSampled2D depth,
        ShaderSampled2D normal,ScreenGlobalIlluminationOptions? options,ShaderScreenDepthLevel? hierarchy,IReadOnlyList<ShaderScreenDepthLevel>? levels)
    {
        var o=options??new();o.Validate();
        if(o.HierarchicalTraversal!=(levels is not null)||levels is not null&&(levels.Count!=3||levels.Any(l=>!l.IsRenderRelative||l.HasViewDepthBounds!=o.PrecomputeDepthIntervals)))throw new RenderContractException("SCREEN_GI_TRAVERSAL_BINDING");
        if((o.HiZLevel==0)!=(hierarchy is null)||hierarchy is {} h&&(!h.IsRenderRelative||h.Level!=o.HiZLevel))
            throw new RenderContractException("SCREEN_GI_HIZ_BINDING");
        Function(g,"ssgiTangent",ShaderValueType.Float3,ShaderSemantic.None,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n))");
        Function(g,"ssgiDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float3),P("u",ShaderValueType.Float),P("v",ShaderValueType.Float)],
            "normalize(t*sqrt(u)*cos(v*6.28318530718)+cross(n,t)*sqrt(u)*sin(v*6.28318530718)+n*sqrt(1-u))");
        Function(g,"ssgiRotation",ShaderValueType.Float,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("size",ShaderValueType.Float2)],
            "float((uint3(float3(floor(uv*ceil(round(1/size)*.5)),0)).x*1664525^uint3(float3(floor(uv*ceil(round(1/size)*.5)),0)).y*1013904223)&65535)/65536.0");
        Function(g,"ssgiTap",ShaderValueType.Float4,ShaderSemantic.None,
            [P("rgb",ShaderValueType.Float3,ShaderSemantic.LinearColor),P("hit",ShaderValueType.Bool),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("geometric",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],
            "hit&&dot(n,-d)>0&&dot(geometric,d)>0?float4(max(rgb,0),1):float4(0)");
        var inputUv=g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var uv=o.Motion?HalfTexelUv(g,inputUv):RenderViewShader.TexelUv(g,inputUv);
        var receiver=RenderViewShader.Reconstruct(g,uv,g.SampleDepth(depth,uv));
        var n=g.Select(receiver.Valid,g.SampleNormal(normal,uv),g.Constant(Vector3.UnitY,ShaderSemantic.WorldNormal));
        var geometric=GeometricNormal(g,depth,receiver,uv,n);
        var tangent=g.Call<ShaderFloat3>("ssgiTangent",null,ShaderValue.From(n));
        var rotation=g.Call<ShaderFloat>("ssgiRotation",null,ShaderValue.From(uv),ShaderValue.From(RenderViewShader.TexelSize(g)));
        if(o.Temporal)rotation=g.Frac(g.Add(rotation,g.Multiply(g.Uniform<ShaderFloat>("ssgiPhase"),g.Constant(.754877666f))));
        ShaderExpr<ShaderBool>? hierarchyEnabled=null;
        if(hierarchy is not null&&!o.HierarchicalTraversal)
        {
            Function(g,"ssgiHiZSettings",ShaderValueType.Float,ShaderSemantic.None,[P("value",ShaderValueType.Float)],"value==0||value==1?value:asfloat(2143289344)");
            hierarchyEnabled=g.Less(g.Constant(.5f),g.Divide(g.Call<ShaderFloat>("ssgiHiZSettings",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiHiZ"))),g.Constant(1f)));
        }
        ShaderExpr<ShaderFloat>? mode=null;
        if(o.HierarchicalTraversal){Function(g,"ssgiTraversalSettings",ShaderValueType.Float,ShaderSemantic.None,[P("value",ShaderValueType.Float)],o.OccupiedDepthSkip?"value==0||value==1||value==2||value==3?value:asfloat(2143289344)":"value==0||value==1||value==2?value:asfloat(2143289344)");mode=g.Divide(g.Call<ShaderFloat>("ssgiTraversalSettings",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiTraversal"))),g.Constant(1f));}
        ShaderExpr<ShaderBool>? occupiedEnabled=null;
        ShaderExpr<ShaderBool>? precomputedEnabled=null;
        if(o.OccupiedDepthSkip)
        {
            Function(g,"ssgiIntervalSettings",ShaderValueType.Float,ShaderSemantic.None,[P("value",ShaderValueType.Float)],o.PrecomputeDepthIntervals?"value==0||value==1||value==2?value:asfloat(2143289344)":"value==0||value==1?value:asfloat(2143289344)");
            if(o.PrecomputeDepthIntervals){var setting=g.Divide(g.Call<ShaderFloat>("ssgiIntervalSettings",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiDepthSkip"))),g.Constant(1f));occupiedEnabled=g.Less(g.Constant(.5f),setting);precomputedEnabled=g.Less(g.Constant(1.5f),setting);}
            else occupiedEnabled=g.Less(g.Constant(.5f),g.Divide(g.Call<ShaderFloat>("ssgiIntervalSettings",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiDepthSkip"))),g.Constant(1f)));
        }
        var sum=g.FoldRange(o.Rays,g.Constant(Vector4.Zero),(index,accum)=>
        {
            var direction=g.Call<ShaderFloat3>("ssgiDirection",null,ShaderValue.From(n),ShaderValue.From(tangent),
                ShaderValue.From(g.Divide(g.Add(index,g.Constant(.5f)),g.Constant((float)o.Rays))),
                ShaderValue.From(g.Frac(g.Add(g.Multiply(index,g.Constant(.61803398875f)),rotation))));
            ShaderExpr<ShaderFloat4> Contribution(ShaderScreenReflection ray){var hitNormal=g.SampleNormal(normal,ray.HitUv);return g.Call<ShaderFloat4>("ssgiTap",null,ShaderValue.From(ray.Radiance),ShaderValue.From(ray.Hit),ShaderValue.From(hitNormal),ShaderValue.From(geometric),ShaderValue.From(direction));}
            if(o.HierarchicalTraversal)
            {
                if(o.OccupiedDepthSkip)
                {
                    // A single fine kernel serves reference mode (all queries disabled), empty-only and interval modes.
                    // This retains the reference lattice/bracket without duplicating its unrolled shader body.
                    var value=g.When(receiver.Valid,g.Constant(Vector4.Zero),()=>
                    {
                        var ray=ScreenSpaceHierarchicalRay.Trace(g,donor,depth,receiver,geometric,direction,g.Constant(o.MaxDistance),g.Constant(o.Thickness),levels!,o.Steps,o.RefinementSteps,true,occupiedEnabled,g.Less(g.Constant(0f),mode!.Value),precomputedEnabled);
                        return g.Select(g.Equal(mode!.Value,g.Constant(3f)),ray.IntervalStatistics!.Value,g.Select(g.Equal(mode.Value,g.Constant(2f)),ray.Statistics,Contribution(ray.Reflection)));
                    });
                    return g.Add(accum,value);
                }
                var reference=g.When(g.Equal(mode!.Value,g.Constant(0f)),g.Constant(Vector4.Zero),()=>Contribution(ScreenSpaceReflectionProjected.TraceRay(g,donor,depth,receiver,geometric,direction,g.Constant(o.MaxDistance),g.Constant(o.Thickness),o.Steps,o.RefinementSteps)));
                var adaptive=g.When(g.And(receiver.Valid,g.Less(g.Constant(0f),mode.Value)),g.Constant(Vector4.Zero),()=>
                {
                    var ray=ScreenSpaceHierarchicalRay.Trace(g,donor,depth,receiver,geometric,direction,g.Constant(o.MaxDistance),g.Constant(o.Thickness),levels!,o.Steps,o.RefinementSteps,o.OccupiedDepthSkip,occupiedEnabled);
                    var signal=g.Select(g.Equal(mode.Value,g.Constant(2f)),ray.Statistics,Contribution(ray.Reflection));
                    return o.OccupiedDepthSkip?g.Select(g.Equal(mode.Value,g.Constant(3f)),ray.IntervalStatistics!.Value,signal):signal;
                });
                return g.Add(accum,g.Add(reference,adaptive));
            }
            return g.Add(accum,Contribution(ScreenSpaceReflectionProjected.TraceRay(g,donor,depth,receiver,geometric,direction,
                g.Constant(o.MaxDistance),g.Constant(o.Thickness),o.Steps,o.RefinementSteps,hierarchy,hierarchyEnabled)));
        });
        if(o.OccupiedDepthSkip)g.ReuseComputeConstantProofs();
        return g.Scale(sum,g.Constant(1f/o.Rays));
    }

    /// <summary>Attach half-resolution tracing and depth/normal-aware spatial resolve. The donor must be a DonorRecord.
    /// The receiver base-metal attachment is read independently; no previous GI is fed back into the donor.</summary>
    public static ScreenGlobalIlluminationComposition Compose(RenderAuthoringBuilder b,string id,RenderAuthoringGBuffer surface,
        RenderAuthoringColor direct,RenderAuthoringColor donor,ScreenGlobalIlluminationOptions? options=null)
    {
        var o=options??new();o.Validate();
        if(!o.Enabled)return new(direct,null,null);
        // Read the declared channels, rather than assuming StandardHalf plane ordering.
        var fields=new[]{RenderGBufferChannel.BaseColorR,RenderGBufferChannel.BaseColorG,RenderGBufferChannel.BaseColorB,RenderGBufferChannel.Metallic}.Select(surface.Layout.Find).ToArray();
        if(fields.Any(f=>f.Attachment!=fields[0].Attachment))throw new RenderContractException("SCREEN_GI_BASE_METAL_LAYOUT");
        var raw=b.StorageBuffer(id+"-raw",RenderAuthoringBufferExtent.RenderLevel(1));
        var samples=new Dictionary<string,RenderAuthoringSample>{["donor"]=RenderAuthoringSample.Color(donor,TextureFilter.Nearest),
            ["sceneDepth"]=RenderAuthoringSample.Depth(),["sceneNormal"]=RenderAuthoringSample.Normal(surface)};
        var trace=new ShaderGraphBuilder();ShaderScreenDepthLevel? hierarchy=null;var allLevels=new Dictionary<int,RenderAuthoringStorageBuffer>();
        if(o.HiZLevel>0)
        {
            RenderAuthoringStorageBuffer? previous=null;
            for(int level=1;level<=o.HiZLevel;level++)
            {
                var output=b.StorageBuffer(id+"-hiz-"+level,RenderAuthoringBufferExtent.RenderLevel(level));
                var reduction=new ShaderGraphBuilder();var uv=reduction.Input<ShaderFloat2>("uv");
                var value=o.PrecomputeDepthIntervals
                    ?level==1?ScreenDepthViewHierarchy.SeedReducedView(reduction,reduction.Depth2D("depth"),uv):ScreenDepthViewHierarchy.ReduceView(reduction,reduction.StorageBuffer("previous"),uv,level-1)
                    :level==1?ScreenDepthHierarchy.SeedReducedView(reduction,reduction.Depth2D("depth"),uv):ScreenDepthHierarchy.ReduceView(reduction,reduction.StorageBuffer("previous"),uv,level-1);
                b.Compute(id+"-hiz-"+level,reduction.Build("ssgiHiZ"+level,value),output,samples:level==1
                    ?new Dictionary<string,RenderAuthoringSample>{{"depth",RenderAuthoringSample.Depth()}}
                    :new Dictionary<string,RenderAuthoringSample>{{"previous",RenderAuthoringSample.Buffer(previous!,TextureFilter.Nearest)}});
                previous=output;allLevels.Add(level,output);
            }
            if(!o.HierarchicalTraversal){samples.Add("hierarchy",RenderAuthoringSample.Buffer(previous!,TextureFilter.Nearest));hierarchy=new(trace.StorageBuffer("hierarchy"),o.HiZLevel);}
        }
        ShaderExpr<ShaderFloat4> signal;
        if(o.HierarchicalTraversal)
        {
            var selected=new[]{o.HiZLevel,Math.Max(1,o.HiZLevel-2),Math.Max(1,o.HiZLevel-4)};
            var levels=selected.Select((level,index)=>{string name="hierarchy"+index;samples.Add(name,RenderAuthoringSample.Buffer(allLevels[level],TextureFilter.Nearest));return new ShaderScreenDepthLevel(trace.StorageBuffer(name),level){HasViewDepthBounds=o.PrecomputeDepthIntervals};}).ToArray();
            signal=TraceHierarchical(trace,trace.ColorBuffer("donor"),trace.Depth2D("sceneDepth"),trace.NormalBuffer("sceneNormal"),o,levels);
        }
        else signal=Trace(trace,trace.ColorBuffer("donor"),trace.Depth2D("sceneDepth"),trace.NormalBuffer("sceneNormal"),o,hierarchy);
        var traceUniforms=new Dictionary<string,float[]>();
        if(o.Temporal)traceUniforms.Add("ssgiPhase",[0]);
        if(o.HiZLevel>0)traceUniforms.Add(o.HierarchicalTraversal?"ssgiTraversal":"ssgiHiZ",[1]);
        if(o.OccupiedDepthSkip)traceUniforms.Add("ssgiDepthSkip",[o.PrecomputeDepthIntervals?2:1]);
        b.Compute(id+"-trace",trace.Build("ssgiTrace",signal),raw,samples:samples,uniforms:traceUniforms.Count>0?traceUniforms:null);
        if(o.Temporal)b.HistoryClock(id+"-trace","ssgiPhase");
        var filtered=raw;
        RenderAuthoringStorageBuffer? offscreen=null,hybrid=null;
        if(o.OffscreenFallback is not null){var attached=AttachOffscreen(b,id,surface,raw,o);offscreen=attached.External;hybrid=attached.Hybrid;filtered=hybrid;}
        if(o.Spatial)
        {
            var source=filtered;
            filtered=b.StorageBuffer(id+"-filtered",RenderAuthoringBufferExtent.RenderLevel(1));
            var filter=new ShaderGraphBuilder();var value=Filter(filter,filter.StorageBuffer("signal"),filter.Depth2D("sceneDepth"),filter.NormalBuffer("sceneNormal"),o,halfOutput:o.Motion);
            b.Compute(id+"-spatial",filter.Build("ssgiSpatial",value),filtered,samples:new Dictionary<string,RenderAuthoringSample>{
                ["signal"]=RenderAuthoringSample.Buffer(source,TextureFilter.Nearest),["sceneDepth"]=RenderAuthoringSample.Depth(),["sceneNormal"]=RenderAuthoringSample.Normal(surface)});
        }
        if(o.Temporal)filtered=AttachTemporal(b,id,surface,filtered,o);
        var g=new ShaderGraphBuilder();var gi=Filter(g,g.StorageBuffer("signal"),g.Depth2D("sceneDepth"),g.NormalBuffer("sceneNormal"),o);
        var material=g.Sample(g.Texture2D("baseMetal",ShaderSemantic.None),g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None),g.Constant(0f));
        Function(g,"ssgiComposite",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [P("direct",ShaderValueType.Float4,ShaderSemantic.LinearColor),P("signal",ShaderValueType.Float4),P("material",ShaderValueType.Float4),P("strength",ShaderValueType.Float)],
            $"strength>=0&&strength<=4?float4(direct.rgb+signal.rgb*max(material.{"xyzw"[fields[0].Component]}{"xyzw"[fields[1].Component]}{"xyzw"[fields[2].Component]},0)*(1-saturate(material.{"xyzw"[fields[3].Component]}))*.96*strength,direct.w):float4(asfloat(2143289344))");
        var composite=g.Call<ShaderFloat4>("ssgiComposite",null,ShaderValue.From(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor)),ShaderValue.From(gi),ShaderValue.From(material),ShaderValue.From(g.Uniform<ShaderFloat>("ssgiStrength")));
        var color=b.Shader(id+"-composite",direct,g.Build("ssgiCompositeMain",composite),uniforms:new Dictionary<string,float[]>{{"ssgiStrength",[o.Strength]}},samples:new Dictionary<string,RenderAuthoringSample>{
            ["signal"]=RenderAuthoringSample.Buffer(filtered,TextureFilter.Nearest),["sceneDepth"]=RenderAuthoringSample.Depth(),["sceneNormal"]=RenderAuthoringSample.Normal(surface),
            ["baseMetal"]=RenderAuthoringSample.Attachment(surface,surface.Layout.Attachments[fields[0].Attachment].Id)});
        return new(color,raw,filtered){Offscreen=offscreen,Hybrid=hybrid};
    }

    private static ShaderExpr<ShaderFloat4> Filter(ShaderGraphBuilder g,ShaderSampled2D signal,ShaderSampled2D depth,ShaderSampled2D normal,
        ScreenGlobalIlluminationOptions o,bool halfOutput=false)
    {
        // The exact ceil-half signal texel center is used for both its value and full-resolution guides (including odd extents).
        Function(g,"ssgiHalfUv",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("size",ShaderValueType.Float2),P("offset",ShaderValueType.Float2)],
            o.Motion&&!halfOutput?"(floor(uv*round(1/size)*.5)+offset+.5)/ceil(round(1/size)*.5)":"(floor(uv*ceil(round(1/size)*.5))+offset+.5)/ceil(round(1/size)*.5)");
        if(!o.SurfacePlaneFiltering)Function(g,"ssgiWeight",ShaderValueType.Float,ShaderSemantic.None,
            [P("a",ShaderValueType.Float),P("b",ShaderValueType.Float),P("an",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("bn",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("uv",ShaderValueType.Float2),P("valid",ShaderValueType.Bool)],
            $"valid&&all(uv>0)&&all(uv<1)&&abs(a-b)<={o.SpatialDepthTolerance.ToString("R",System.Globalization.CultureInfo.InvariantCulture)}&&dot(an,bn)>={o.SpatialNormalCosine.ToString("R",System.Globalization.CultureInfo.InvariantCulture)}?1.0:0.0");
        var uv=g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);var size=RenderViewShader.TexelSize(g);
        var centerUv=halfOutput?HalfTexelUv(g,uv):RenderViewShader.TexelUv(g,uv);
        var center=RenderViewShader.Reconstruct(g,centerUv,g.SampleDepth(depth,o.Motion?centerUv:uv));var n=g.SampleNormal(normal,o.Motion?centerUv:uv);
        ShaderExpr<ShaderFloat3> geometric=default;
        if(o.SurfacePlaneFiltering){
            geometric=GeometricNormal(g,depth,center,centerUv,n);
            Function(g,"ssgiPlaneWeight",ShaderValueType.Float,ShaderSemantic.None,
                [P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("plane",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("an",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("bn",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("uv",ShaderValueType.Float2),P("valid",ShaderValueType.Bool)],
                $"valid&&all(uv>0)&&all(uv<1)&&abs(dot(b-a,plane))<={o.SpatialDepthTolerance.ToString("R",System.Globalization.CultureInfo.InvariantCulture)}&&dot(an,bn)>={o.SpatialNormalCosine.ToString("R",System.Globalization.CultureInfo.InvariantCulture)}?1.0:0.0");
        }
        var sum=g.Constant(Vector4.Zero);var weights=g.Constant(0f);
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
        {
            var at=g.Call<ShaderFloat2>("ssgiHalfUv",null,ShaderValue.From(uv),ShaderValue.From(size),ShaderValue.From(g.Constant(new Vector2(x,y))));
            var atFull=o.Motion?HalfTexelUv(g,at):RenderViewShader.TexelUv(g,at);
            var pixel=RenderViewShader.Reconstruct(g,atFull,g.SampleDepth(depth,o.Motion?atFull:at));
            var neighborNormal=g.SampleNormal(normal,o.Motion?atFull:at);var valid=g.And(center.Valid,pixel.Valid);
            var w=o.SurfacePlaneFiltering
                ?g.Call<ShaderFloat>("ssgiPlaneWeight",null,ShaderValue.From(center.WorldPosition),ShaderValue.From(pixel.WorldPosition),ShaderValue.From(geometric),ShaderValue.From(n),ShaderValue.From(neighborNormal),ShaderValue.From(at),ShaderValue.From(valid))
                :g.Call<ShaderFloat>("ssgiWeight",null,ShaderValue.From(center.ViewDepth),ShaderValue.From(pixel.ViewDepth),ShaderValue.From(n),ShaderValue.From(neighborNormal),ShaderValue.From(at),ShaderValue.From(valid));
            sum=g.Add(sum,g.Scale(g.Sample(signal,at,g.Constant(0f)),w));weights=g.Add(weights,w);
        }
        return g.Scale(sum,g.Divide(g.Constant(1f),g.Max(weights,g.Constant(1f))));
    }
    // A ceil-half invocation's normalized center lies on a full pixel boundary for even extents.
    // Select integer 2*p+1 explicitly; division/multiplication rounding must not choose the neighbor.
    private static ShaderExpr<ShaderFloat2> HalfTexelUv(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> uv)
    {
        Function(g,"ssgiRepresentativeUv",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2)],
            "(min(max(2*floor(clamp(uv,0,1)*ceil(round(1/s)*.5)),0)+1,round(1/s)-1)+.5)*s");
        return g.Call<ShaderFloat2>("ssgiRepresentativeUv",null,ShaderValue.From(uv),ShaderValue.From(RenderViewShader.TexelSize(g)));
    }

}
