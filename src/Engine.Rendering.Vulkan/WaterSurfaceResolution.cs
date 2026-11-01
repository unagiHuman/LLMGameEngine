using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit render-relative resolution for a water authoring stage.</summary>
public enum WaterPassResolution { Full, Half }

public sealed partial record WaterSurfaceOptions
{
    public WaterPassResolution SignalResolution { get; init; } = WaterPassResolution.Full;
    public WaterPassResolution ColourResolution { get; init; } = WaterPassResolution.Full;
    public WaterPassResolution ReflectionResolution { get; init; } = WaterPassResolution.Full;
    private bool ValidResolution() => Enum.IsDefined(SignalResolution) && Enum.IsDefined(ColourResolution) && Enum.IsDefined(ReflectionResolution);
}

// The low-resolution tap is accepted only for the same current-view object,
// depth and geometric normal. A caller must choose an explicit no-tap value.
internal static class WaterSurfaceReconstruction
{
    internal readonly record struct Result(ShaderExpr<ShaderFloat4> Value, ShaderExpr<ShaderFloat> Weight);
    internal static ShaderExpr<ShaderFloat4> NumericColour(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> color)
    {
        b.Graph.EnsureNative(new("waterLowNumericColour",ShaderValueType.Float4,ShaderSemantic.None,
            [new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor)],"c",[ShaderStage.Compute],["float32"])
            {Source=new("<WaterSurfaceReconstruction>",Symbol:"waterLowNumericColour")});
        return b.Graph.Call<ShaderFloat4>("waterLowNumericColour",null,ShaderValue.From(color));
    }
    internal static RenderColor Colour(RenderAuthoringComposer composer, IRenderScreenOutputs surface,
        RenderColor input,RenderStorageBuffer low,string id,RenderColor? clearBackground,bool reflection=false,
        RenderStorageBuffer? signal=null,bool rejectedBackground=false)
    {
        var b=composer.CreateShaderBuilder(RenderShaderKind.Color,id);var g=b.Graph;var uv=g.Input<ShaderFloat2>("uv");
        var sampled=Sample(b,surface,low,uv,"waterLowColour",validateColourDomain:signal is not null);
        g.EnsureNative(new("waterLowLinearColour",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("c",ShaderValueType.Float4)],"c",[ShaderStage.Compute],["float32"])
            {Source=new("<WaterSurfaceReconstruction>",Symbol:"waterLowLinearColour")});
        var color=g.Call<ShaderFloat4>("waterLowLinearColour",null,ShaderValue.From(sampled.Value));
        if(signal is not null)
        {
            // Valid unit-alpha taps have a unit-alpha weighted average. A final
            // reciprocal multiplication can round that average just above one.
            // Tap validation below keeps genuinely invalid inputs observable;
            // this bounds only the mathematical convex combination's roundoff.
            g.EnsureNative(new("waterLowColourUnitAlpha",ShaderValueType.Float4,ShaderSemantic.LinearColor,
                [new("c",ShaderValueType.Float4,ShaderSemantic.LinearColor)],
                "all((asuint(c)&2139095040)!=2139095040)?float4(c.rgb,clamp(c.a,0.0,1.0)):float4(asfloat(2143289344))",
                [ShaderStage.Compute],["float32"]) {Source=new("<WaterSurfaceReconstruction>",Symbol:"waterLowColourUnitAlpha")});
            color=g.Call<ShaderFloat4>("waterLowColourUnitAlpha",null,ShaderValue.From(color));
        }
        var fallback=reflection?g.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor):g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        if(clearBackground is not null)
        {
            var depth=g.SampleDepth(b.Depth("waterLowClearDepth",surface.Depth),uv);
            var clear=g.Sample(b.Color("waterLowClearBackground",clearBackground,TextureFilter.Nearest),uv,g.Constant(0f));
            fallback=rejectedBackground?clear:g.Select(g.Less(depth,g.Constant(1f)),fallback,clear);
        }
        var valid=g.Less(g.Constant(1e-8f),sampled.Weight);
        if(signal is not null)
        {
            var optical=g.Sample(b.Buffer("waterLowFullSignal",signal,TextureFilter.Nearest,TextureAddress.Clamp),uv,g.Constant(0f));
            valid=g.Select(g.Less(g.Constant(-.5f),g.Component(optical,0)),valid,g.Constant(false));
        }
        return composer.Color(id,input,b.Build("waterLowColourReconstruct",g.Select(valid,color,fallback)));
    }
    internal static Result Sample(RenderShaderBuilder b, IRenderScreenOutputs surface, RenderStorageBuffer buffer,
        ShaderExpr<ShaderFloat2> uv, string binding,bool optical=false,bool validateColourDomain=false)
    {
        var g=b.Graph;
        void Native(string name,ShaderValueType type,ShaderNativeParameter[] args,string body)
            =>g.EnsureNative(new(name,type,ShaderSemantic.None,args,body,[ShaderStage.Compute],["float32"]) { Source=new("<WaterSurfaceReconstruction>",Symbol:name) });
        Native("waterLowExtent",ShaderValueType.Float2,[new("texel",ShaderValueType.Float2)],
            "all((asuint(texel)&2139095040)!=2139095040)&&all(texel>0.0)?max(float2(1.0),ceil(round(1.0/texel)*0.5)):float2(asfloat(2143289344))");
        Native("waterLowTap",ShaderValueType.Float2,[new("uv",ShaderValueType.Float2),new("extent",ShaderValueType.Float2),new("offset",ShaderValueType.Float2)],
            "(clamp(floor(uv*extent-0.5)+offset,float2(0),extent-1.0)+0.5)/extent");
        Native("waterLowBilinear",ShaderValueType.Float,[new("uv",ShaderValueType.Float2),new("extent",ShaderValueType.Float2),new("offset",ShaderValueType.Float2)],
            "lerp(1.0-frac(uv.x*extent.x-0.5),frac(uv.x*extent.x-0.5),offset.x)*lerp(1.0-frac(uv.y*extent.y-0.5),frac(uv.y*extent.y-0.5),offset.y)");
        Native("waterLowWeight",ShaderValueType.Float,
            [new("id",ShaderValueType.Float4),new("tapId",ShaderValueType.Float4),new("z",ShaderValueType.Float),new("tapZ",ShaderValueType.Float),
             new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("tapNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal),new("bilinear",ShaderValueType.Float)],
            "all((asuint(id)&2139095040)!=2139095040)&&all((asuint(tapId)&2139095040)!=2139095040)&&all((asuint(float2(z,tapZ))&2139095040)!=2139095040)&&all((asuint(normal)&2139095040)!=2139095040)&&all((asuint(tapNormal)&2139095040)!=2139095040)?(id.w==1.0&&tapId.w==1.0&&all(id.xy==tapId.xy)&&abs(z-tapZ)<=0.025*max(max(abs(z),abs(tapZ)),0.01)&&dot(normal,tapNormal)>=0.95?bilinear:0.0):asfloat(2143289344)");
        var depth=b.Depth(binding+"Depth",surface.Depth);var motion=b.Motion(binding+"Identity",surface.Motion);var normals=b.Normal(binding+"Normal",surface.Normal);
        var low=b.Buffer(binding+"Values",buffer,TextureFilter.Nearest,TextureAddress.Clamp);
        var currentUv=RenderViewShader.TexelUv(g,uv);var z=g.SampleDepth(depth,currentUv);
        var viewZ=RenderViewShader.Reconstruct(g,currentUv,z).ViewDepth;
        var identity=RenderMotionShader.SurfaceIdentity(g,motion,currentUv);var normal=g.SampleNormal(normals,currentUv);
        var extent=g.Call<ShaderFloat2>("waterLowExtent",null,ShaderValue.From(RenderViewShader.TexelSize(g)));
        var sum=g.Constant(Vector4.Zero);var weights=g.Constant(0f);
        for(int y=0;y<2;y++)for(int x=0;x<2;x++)
        {
            var offset=g.Constant(new Vector2(x,y));
            var tap=g.Call<ShaderFloat2>("waterLowTap",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(offset));
            var tapDepth=g.SampleDepth(depth,tap);var tapZ=RenderViewShader.Reconstruct(g,RenderViewShader.TexelUv(g,tap),tapDepth).ViewDepth;
            var tapId=RenderMotionShader.SurfaceIdentity(g,motion,tap);var tapNormal=g.SampleNormal(normals,tap);
            var bilinear=g.Call<ShaderFloat>("waterLowBilinear",null,ShaderValue.From(uv),ShaderValue.From(extent),ShaderValue.From(offset));
            var weight=g.Call<ShaderFloat>("waterLowWeight",null,ShaderValue.From(identity),ShaderValue.From(tapId),ShaderValue.From(viewZ),ShaderValue.From(tapZ),ShaderValue.From(normal),ShaderValue.From(tapNormal),ShaderValue.From(bilinear));
            var sample=g.Sample(low,tap,g.Constant(0f));
            // Check source alpha before bounding the valid weighted result.
            if(validateColourDomain)
            {
                Native("waterLowValidateColour",ShaderValueType.Float4,[new("c",ShaderValueType.Float4)],
                    "all((asuint(c)&2139095040)!=2139095040)&&c.a>=0.0&&c.a<=1.0?c:float4(asfloat(2143289344))");
                sample=g.Call<ShaderFloat4>("waterLowValidateColour",null,ShaderValue.From(sample));
            }
            if(optical)weight=g.Select(g.Less(g.Constant(-.5f),g.Component(sample,0)),weight,g.Constant(0f));
            sum=g.Add(sum,g.Scale(sample,weight));weights=g.Add(weights,weight);
        }
        return new(g.Scale(sum,g.Divide(g.Constant(1f),g.Max(weights,g.Constant(1e-8f)))),weights);
    }
}

public sealed partial class WaterSurfaceShadingData
{
    private readonly RenderAuthoringComposer composer;
    private readonly IRenderScreenOutputs surface;
    private readonly WaterPassResolution reflectionResolution;
    private RenderShaderBuilder? reflectionBuilder;
    private RenderColor? declaredReflection;
    /// <summary>Create a same-view reflection shader using the requested structural resolution.</summary>
    public RenderShaderBuilder CreateReflectionShader(string id)
    {
        if(reflectionBuilder is not null)throw new RenderContractException("WATER_REFLECTION_BUILDER_DUPLICATE");
        reflectionBuilder=composer.CreateShaderBuilder(reflectionResolution==WaterPassResolution.Half?RenderShaderKind.Compute:RenderShaderKind.Color,id);
        return reflectionBuilder;
    }
    /// <summary>Declare the reflection and reconstruct Half against same-view depth, identity and normal.</summary>
    public RenderColor BuildReflection(string id,RenderColor input,RenderShaderBuilder shader,string entry,ShaderExpr<ShaderFloat4> value)
    {
        if(!ReferenceEquals(reflectionBuilder,shader)||declaredReflection is not null)throw new RenderContractException("WATER_REFLECTION_BUILDER_OWNER");
        if(reflectionResolution==WaterPassResolution.Full)
            return declaredReflection=composer.Color(id,input,shader.Build(entry,value));
        var low=composer.Resources.StorageBuffer(id+"-half",RenderBufferExtent.RenderLevel(1),lifetime:RenderResourceLifetime.FrameTransient);
        composer.Compute(id,low,shader.Build(entry,WaterSurfaceReconstruction.NumericColour(shader,value)));
        return declaredReflection=WaterSurfaceReconstruction.Colour(composer,surface,input,low,id+"-reconstruct",null,reflection:true);
    }
    internal bool HasDeclaredReflection(RenderColor value) => ReferenceEquals(declaredReflection,value);
}

public static partial class WaterSurfaceAuthoring
{
    private static (RenderStorageBuffer Signal,RenderStorageBuffer? Shading) ReconstructSignal(
        RenderAuthoringComposer composer, IRenderScreenOutputs surface,string id,RenderStorageBuffer lowSignal,
        RenderStorageBuffer? lowShading,RenderResourceLifetime lifetime)
    {
        var shader=composer.CreateShaderBuilder(RenderShaderKind.Compute,id+"-signal-reconstruct");var g=shader.Graph;
        var uv=g.Input<ShaderFloat2>("uv");
        var optical=WaterSurfaceReconstruction.Sample(shader,surface,lowSignal,uv,"waterLowOptical",optical:true);
        var valid=g.Less(g.Constant(1e-8f),optical.Weight);
        var value=g.Select(valid,optical.Value,g.Constant(new Vector4(-1,-1,0,0)));
        var output=composer.Resources.StorageBuffer(id+"-signal",RenderBufferExtent.Render,lifetime:lifetime);
        if(lowShading is null)
        {
            composer.Compute(id+"-signal-reconstruct",output,shader.Build("waterSignalReconstruct",value));
            return (output,null);
        }
        var low=WaterSurfaceReconstruction.Sample(shader,surface,lowShading,uv,"waterLowShading");
        g.EnsureNative(new("waterLowShadingUnit",ShaderValueType.Float4,ShaderSemantic.None,
            [new("v",ShaderValueType.Float4),new("weight",ShaderValueType.Float)],
            "all((asuint(v)&2139095040)!=2139095040)&&(asuint(weight)&2139095040)!=2139095040?(weight<=1e-8?float4(0,1,0,0):(dot(v.xyz,v.xyz)>1e-12?float4(normalize(v.xyz),v.w):float4(asfloat(2143289344)))):float4(asfloat(2143289344))",
            [ShaderStage.Compute],["float32"]) {Source=new("<WaterSurfaceReconstruction>",Symbol:"waterLowShadingUnit")});
        var shadingValue=g.Call<ShaderFloat4>("waterLowShadingUnit",null,ShaderValue.From(low.Value),ShaderValue.From(low.Weight));
        var shading=composer.Resources.StorageBuffer(id+"-shading",RenderBufferExtent.Render,lifetime:lifetime);
        var definition=shader.BuildComputePair("waterSignalReconstruct",new("optical",value),new("shading",shadingValue));
        composer.ComputePair(id+"-signal-reconstruct",definition,new("optical",output),new("shading",shading));
        return (output,shading);
    }
}
