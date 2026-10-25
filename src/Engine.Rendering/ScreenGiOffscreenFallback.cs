using System.Numerics;
namespace Engine.Rendering;

/// <summary>Pure authoring callback. Return irradiance/pi RGB and bounded diagnostic coverage in W.
/// The receiver's diffuse response is applied later, once, by the usual GI composite.</summary>
public delegate ShaderExpr<ShaderFloat4> ScreenGiOffscreenBuilder(ScreenGiOffscreenContext context);
public sealed record ScreenGiOffscreenContext(ShaderGraphBuilder Graph,ShaderViewSurface Receiver,
    ShaderExpr<ShaderFloat3> Normal,ShaderExpr<ShaderFloat3> GeometricNormal,ShaderExpr<ShaderFloat2> Uv,
    ShaderExpr<ShaderFloat> Phase,int Rays,float Thickness);

public enum ScreenGiOffscreenBlendMode { ResidualConfidence, DisjointVisibility }

/// <summary>Owned callback bindings. Changes require a new appearance revision / temporal reset.
/// No GPU capture or hidden scene dependency is inferred from the callback.</summary>
public sealed class ScreenGiOffscreenFallback
{
    public ScreenGiOffscreenBuilder Builder {get;}
    private readonly Dictionary<string,float[]> uniforms;
    private readonly Dictionary<string,RenderAuthoringSample> samples;
    public ScreenGiOffscreenBlendMode BlendMode {get;}
    public ScreenGiOffscreenFallback(ScreenGiOffscreenBuilder builder,IReadOnlyDictionary<string,float[]>? uniforms=null):this(builder,uniforms,null){}
    public ScreenGiOffscreenFallback(ScreenGiOffscreenBuilder builder,IReadOnlyDictionary<string,float[]>? uniforms,
        IReadOnlyDictionary<string,RenderAuthoringSample>? samples):this(builder,uniforms,samples,ScreenGiOffscreenBlendMode.ResidualConfidence){}
    /// <summary>DisjointVisibility requires a callback that already excludes every screen-owned path.
    /// Such an integral is additive; multiplying by screen confidence would attenuate it twice.</summary>
    public ScreenGiOffscreenFallback(ScreenGiOffscreenBuilder builder,IReadOnlyDictionary<string,float[]>? uniforms,
        IReadOnlyDictionary<string,RenderAuthoringSample>? samples,ScreenGiOffscreenBlendMode blendMode)
    {
        ArgumentNullException.ThrowIfNull(builder);if(!Enum.IsDefined(blendMode))throw new RenderContractException("SCREEN_GI_OFFSCREEN_BLEND");BlendMode=blendMode;Builder=builder;this.uniforms=new(StringComparer.Ordinal);
        if(uniforms is not null)foreach(var p in uniforms)
        {
            if(p.Key is not{Length:>0 and <=64}||p.Key is "ssgiPhase" or "ssgiOffscreenStrength"||
                p.Value is not{Length:>=1 and <=4}||p.Value.Any(v=>!float.IsFinite(v))||this.uniforms.Count>=32)
                throw new RenderContractException("SCREEN_GI_OFFSCREEN_BINDING");
            this.uniforms.Add(p.Key,p.Value.ToArray());
        }
        this.samples=new(StringComparer.Ordinal);
        if(samples is not null)foreach(var p in samples)
        {
            RenderAuthoringBuilder.Identifier(p.Key);
            if(p.Key is "sceneDepth" or "sceneNormal" or "screen"||p.Value is null||this.samples.Count>=5)
                throw new RenderContractException("SCREEN_GI_OFFSCREEN_SAMPLE");
            this.samples.Add(p.Key,p.Value);
        }
    }
    public IReadOnlyDictionary<string,float[]> Uniforms=>uniforms.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    public IReadOnlyDictionary<string,RenderAuthoringSample> Samples=>new Dictionary<string,RenderAuthoringSample>(samples,StringComparer.Ordinal);
}

public static partial class ScreenSpaceGlobalIllumination
{
    private static (RenderAuthoringStorageBuffer External,RenderAuthoringStorageBuffer Hybrid) AttachOffscreen(
        RenderAuthoringBuilder b,string id,RenderAuthoringGBuffer surface,RenderAuthoringStorageBuffer screen,ScreenGlobalIlluminationOptions o)
    {
        var half=RenderAuthoringBufferExtent.RenderLevel(1);var external=b.StorageBuffer(id+"-offscreen",half);var hybrid=b.StorageBuffer(id+"-hybrid",half);
        var g=new ShaderGraphBuilder();var strength=OffscreenStrength(g);var input=g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);
        var uv=o.Motion?HalfTexelUv(g,input):RenderViewShader.TexelUv(g,input);var depth=g.Depth2D("sceneDepth");var normal=g.NormalBuffer("sceneNormal");
        var value=g.When(g.Less(g.Constant(0f),strength),g.Constant(Vector4.Zero),()=>
        {
            var receiver=RenderViewShader.Reconstruct(g,uv,g.SampleDepth(depth,uv));
            return g.When(receiver.Valid,g.Constant(Vector4.Zero),()=>
            {
                var n=g.SampleNormal(normal,uv);var geometric=GeometricNormal(g,depth,receiver,uv,n);
                var phase=o.Temporal?g.Uniform<ShaderFloat>("ssgiPhase"):g.Constant(0f);
                var sample=o.OffscreenFallback!.Builder(new(g,receiver,n,geometric,uv,phase,o.Rays,o.Thickness));
                Function(g,"ssgiOffscreenRecord",ShaderValueType.Float4,ShaderSemantic.None,[P("v",ShaderValueType.Float4)],
                    "all(v.rgb>=0)&&v.a>=0&&v.a<=1?v:float4(asfloat(2143289344))");
                return g.Divide(g.Call<ShaderFloat4>("ssgiOffscreenRecord",null,ShaderValue.From(sample)),g.Constant(Vector4.One));
            });
        });
        var values=o.OffscreenFallback!.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);values.Add("ssgiOffscreenStrength",[o.OffscreenStrength]);
        if(o.Temporal)values.Add("ssgiPhase",[0]);
        var signal=g.Sample(g.StorageBuffer("screen"),input,g.Constant(0f));
        Function(g,"ssgiOffscreenBlend",ShaderValueType.Float4,ShaderSemantic.None,
            [P("s",ShaderValueType.Float4),P("f",ShaderValueType.Float4),P("strength",ShaderValueType.Float)],
            o.OffscreenFallback.BlendMode==ScreenGiOffscreenBlendMode.DisjointVisibility?
            "strength==0?s:s.a>=0&&s.a<=1?float4(s.rgb+f.rgb*strength,s.a):float4(asfloat(2143289344))":
            "strength==0?s:s.a>=0&&s.a<=1?float4(s.rgb+(1-s.a)*f.rgb*strength,s.a):float4(asfloat(2143289344))");
        var combined=g.Call<ShaderFloat4>("ssgiOffscreenBlend",null,ShaderValue.From(signal),ShaderValue.From(value),ShaderValue.From(strength));
        var samples=o.OffscreenFallback.Samples.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        samples.Add("sceneDepth",RenderAuthoringSample.Depth());samples.Add("sceneNormal",RenderAuthoringSample.Normal(surface));samples.Add("screen",RenderAuthoringSample.Buffer(screen,TextureFilter.Nearest));
        b.ComputePair(id+"-offscreen",g.BuildComputePair("ssgiOffscreen",new("external",value),new("hybrid",combined)),new("external",external),new("hybrid",hybrid),uniforms:values,samples:samples);
        if(o.Temporal)b.HistoryClock(id+"-offscreen","ssgiPhase");
        return(external,hybrid);
    }
    private static ShaderExpr<ShaderFloat> OffscreenStrength(ShaderGraphBuilder g)
    {
        Function(g,"ssgiOffscreenStrengthCheck",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v>=0&&v<=1?v:asfloat(2143289344)");
        return g.Divide(g.Call<ShaderFloat>("ssgiOffscreenStrengthCheck",null,ShaderValue.From(g.Uniform<ShaderFloat>("ssgiOffscreenStrength"))),g.Constant(1f));
    }
}
