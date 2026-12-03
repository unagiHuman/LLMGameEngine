using System.Buffers.Binary;
using System.Text;

namespace Engine.Rendering;

/// <summary>Builder-owned directional depth resource. Visibility accepts WorldPosition, with no arbitrary UV/LOD sampling.</summary>
public sealed class ShaderShadowMap2D
{
    internal ShaderGraphBuilder Owner {get;}
    internal ShaderResourceBinding Binding {get;}
    public string Name=>Binding.Name;
    public bool IsCascaded=>RenderShadowSampling.IsCascaded(Binding.Kind);
    public RenderShadowFilter Filter=>RenderShadowSampling.IsInterpolated(Binding.Kind)?RenderShadowFilter.Interpolated:RenderShadowFilter.Nearest;
    internal ShaderShadowMap2D(ShaderGraphBuilder owner,ShaderResourceBinding binding){Owner=owner;Binding=binding;}
}

public static class RenderShadowSampling
{
    public const string ColorBindingAbi="engine-shadow-color-64-v1",ComputeBindingAbi="engine-shadow-storage-compute-64-v1";
    public static bool IsGeneric(ShaderProgram program)=>program.Stage==ShaderStage.Compute&&!RenderGBufferSampling.RequiresGBuffer(program)&&RequiresShadow(program);
    public const string Kind="directionalShadow2D";
    public const string Capability="directional-shadow-v1";
    public const string CascadeKind="directionalShadowCascades2D",CascadeCapability="directional-shadow-cascades-v1";
    public const string InterpolatedKind="directionalShadowInterpolated2D",InterpolatedCascadeKind="directionalShadowInterpolatedCascades2D";
    public const string InterpolatedCapability="directional-shadow-interpolated-v1";
    public static bool IsShadow(string kind)=>kind is Kind or CascadeKind or InterpolatedKind or InterpolatedCascadeKind;
    public static bool IsCascaded(string kind)=>kind is CascadeKind or InterpolatedCascadeKind;
    public static bool IsInterpolated(string kind)=>kind is InterpolatedKind or InterpolatedCascadeKind;
    public static string KindFor(RenderDirectionalShadow shadow)
    {ArgumentNullException.ThrowIfNull(shadow);return shadow.Filter==RenderShadowFilter.Interpolated?shadow.IsCascaded?InterpolatedCascadeKind:InterpolatedKind:shadow.IsCascaded?CascadeKind:Kind;}
    public static bool RequiresShadow(ShaderProgram program)=>program.Resources.Any(r=>IsShadow(r.Kind));
    public static bool RequiresCascades(ShaderProgram program)=>program.Resources.Any(r=>IsCascaded(r.Kind));
    public static bool RequiresInterpolated(ShaderProgram program)=>program.Resources.Any(r=>IsInterpolated(r.Kind));
    public static bool RequiresReceiverPlane(ShaderProgram program)=>program.Nodes.Any(n=>n.Operation==nameof(ShaderOperation.ShadowVisibility)&&n.Arguments.Length==2||n.Operation==nameof(ShaderOperation.DirectLightingShadowed)&&n.Arguments.Length==7);
    public static int MapDescriptorCount(ShaderProgram program)=>RequiresCascades(program)?RenderDirectionalShadow.MaximumCascades:RequiresShadow(program)?1:0;
    public static int ParameterBytes(ShaderProgram program)=>RequiresCascades(program)?RenderDirectionalShadow.CascadeParameterBytes:RenderDirectionalShadow.ParameterBytes;
}

public sealed partial class ShaderGraphBuilder
{
    public ShaderShadowMap2D ShadowMap2D(string name,RenderShadowFilter filter=RenderShadowFilter.Nearest)
    {
        if(!Enum.IsDefined(filter))throw ShaderErrors.Fail("SHADER_SHADOW_FILTER","The shadow filter must be Nearest or Interpolated.");
        if(resources.Values.Any(r=>RenderShadowSampling.IsShadow(r.Kind)))throw ShaderErrors.Fail("SHADER_SHADOW_CAPACITY","This profile supports one explicit directional shadow producer.");
        var resource=Resource(name,filter==RenderShadowFilter.Interpolated?RenderShadowSampling.InterpolatedKind:RenderShadowSampling.Kind,ShaderValueType.Float,ShaderSemantic.None);return new(this,resource.Binding);
    }
    /// <summary>One owner with 1–4 independent depth maps, captured ViewDepth splits and an explicit boundary blend.</summary>
    public ShaderShadowMap2D ShadowCascades2D(string name,RenderShadowFilter filter=RenderShadowFilter.Nearest)
    {
        if(!Enum.IsDefined(filter))throw ShaderErrors.Fail("SHADER_SHADOW_FILTER","The shadow filter must be Nearest or Interpolated.");
        if(resources.Values.Any(r=>RenderShadowSampling.IsShadow(r.Kind)))throw ShaderErrors.Fail("SHADER_SHADOW_CAPACITY","This profile supports one explicit directional shadow producer.");
        var resource=Resource(name,filter==RenderShadowFilter.Interpolated?RenderShadowSampling.InterpolatedCascadeKind:RenderShadowSampling.CascadeKind,ShaderValueType.Float,ShaderSemantic.None);return new(this,resource.Binding);
    }
    private ShaderResourceBinding Own(ShaderShadowMap2D? resource)
    {
        if(resource is null||!ReferenceEquals(resource.Owner,this)||!resources.TryGetValue(resource.Name,out var binding)||binding!=resource.Binding)throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER","The shadow resource belongs to a different graph or is missing.");
        return binding;
    }
    /// <summary>Declared nearest or comparison-interpolated visibility, with radius 0/1. UV is half-open [0,1); device depth is [0,1]. Outside receivers/taps are lit.</summary>
    public ShaderExpr<ShaderFloat> ShadowVisibility(ShaderShadowMap2D resource,ShaderExpr<ShaderFloat3> worldPosition,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);return Append<ShaderFloat>(ShaderOperation.ShadowVisibility,ShaderSemantic.None,[Own(worldPosition).Id],[],binding.Name,source??new("<ShaderGraphBuilder.ShadowVisibility>",Symbol:binding.Name));
    }
    /// <summary>Comparison-interpolated PCF with per-tap receiver-plane depth. Supply the geometric WorldNormal, before normal mapping.</summary>
    public ShaderExpr<ShaderFloat> ShadowVisibility(ShaderShadowMap2D resource,ShaderExpr<ShaderFloat3> worldPosition,ShaderExpr<ShaderFloat3> geometricNormal,ShaderSourceSpan? source=null)
    {
        var binding=Own(resource);
        if(!RenderShadowSampling.IsInterpolated(binding.Kind))throw ShaderErrors.Fail("SHADER_SHADOW_RECEIVER_FILTER","Receiver-plane sampling requires Interpolated filtering.");
        return Append<ShaderFloat>(ShaderOperation.ShadowVisibility,ShaderSemantic.None,[Own(worldPosition).Id,Own(geometricNormal).Id],[],binding.Name,source??new("<ShaderGraphBuilder.ShadowVisibility>",Symbol:binding.Name));
    }
    /// <summary>Apply the declared visibility only to its exact ordinal Light ID; emission and IBL are independent expressions.</summary>
    public ShaderExpr<ShaderFloat3> DirectLighting(ShaderMaterialSurface surface,ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> viewDirection,ShaderShadowMap2D shadow,ShaderSourceSpan? source=null)
    {
        ArgumentNullException.ThrowIfNull(surface);var binding=Own(shadow);
        if(!resources.ContainsKey("sceneLights"))_=Resource("sceneLights","sceneLights",ShaderValueType.Float3,ShaderSemantic.LinearColor);
        return Append<ShaderFloat3>(ShaderOperation.DirectLightingShadowed,ShaderSemantic.LinearColor,[Own(surface.BaseColor).Id,Own(surface.Metallic).Id,Own(surface.Roughness).Id,Own(surface.Normal).Id,Own(position).Id,Own(viewDirection).Id],[],binding.Name,source??new("<MaterialLighting.Direct>",Symbol:binding.Name));
    }
    /// <summary>Shadowed lighting with a separate geometric receiver normal; shading normals still control the BRDF.</summary>
    public ShaderExpr<ShaderFloat3> DirectLighting(ShaderMaterialSurface surface,ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> viewDirection,ShaderShadowMap2D shadow,ShaderExpr<ShaderFloat3> geometricNormal,ShaderSourceSpan? source=null)
    {
        ArgumentNullException.ThrowIfNull(surface);var binding=Own(shadow);
        if(!RenderShadowSampling.IsInterpolated(binding.Kind))throw ShaderErrors.Fail("SHADER_SHADOW_RECEIVER_FILTER","Receiver-plane sampling requires Interpolated filtering.");
        if(!resources.ContainsKey("sceneLights"))_=Resource("sceneLights","sceneLights",ShaderValueType.Float3,ShaderSemantic.LinearColor);
        return Append<ShaderFloat3>(ShaderOperation.DirectLightingShadowed,ShaderSemantic.LinearColor,[Own(surface.BaseColor).Id,Own(surface.Metallic).Id,Own(surface.Roughness).Id,Own(surface.Normal).Id,Own(position).Id,Own(viewDirection).Id,Own(geometricNormal).Id],[],binding.Name,source??new("<MaterialLighting.Direct>",Symbol:binding.Name));
    }
}

public static partial class MaterialShaderAuthoring
{
    public static byte[] ShadowMetadata(RenderDirectionalShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(shadow);if(shadow.IsCascaded)return CascadeShadowData(shadow,-1);
        var m=shadow.ViewProjection;float[] values=[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44,-1,shadow.DepthBias,shadow.PcfRadius,shadow.Size];
        var bytes=new byte[80];for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i*4,4),BitConverter.SingleToInt32Bits(values[i]));return bytes;
    }
    internal static string GenericShadowHelpers(ShaderProgram program,int offset)
    {
        if(!RenderShadowSampling.IsGeneric(program))return "";
        string source=ShadowHelpers(program);source=source[source.IndexOf("float _engine",StringComparison.Ordinal)..];
        // GLSL post loops already share their body through structured control flow.
        // Let the Vulkan compiler optimize the cascade and its reads together with
        // that body. Keep the existing outlined form for graph-authored midpoint readers.
        if (!program.IsGlslPass)
            source=source.Replace("float _engine","[noinline] float _engine",StringComparison.Ordinal);
        int slot=Array.FindIndex(program.Resources,r=>RenderShadowSampling.IsShadow(r.Kind));
        int extra=5+program.Resources.Length+(RenderMotionSampling.RequiresMotion(program)?1:0)+RenderIdentitySampling.DescriptorCount(program);
        for(int i=3;i>=0;i--)source=source.Replace("_engineMaterialShadowMap"+i,"sampleResource"+(i==0?slot:extra+i-1),StringComparison.Ordinal);
        source=source.Replace("_engineMaterialShadowMap","sampleResource"+slot,StringComparison.Ordinal).Replace("_engineSurfaceFinite","_engineSampleFinite",StringComparison.Ordinal).Replace("_engineSurfaceInvalid","_engineSampleInvalid",StringComparison.Ordinal);
        if(program.NumericChecks==ShaderNumericChecks.FinalOutput)
        {
            const string nan="asfloat(2143289344)";
            source=source
                .Replace("if(!_engineSampleFinite(position)){_engineSampleInvalid=true;return 0;}","if(!_engineSampleFinite(position))return "+nan+";",StringComparison.Ordinal)
                .Replace("if(!_engineSampleFinite(clip)||!_engineSampleFinite(settings)||clip.w<=0){_engineSampleInvalid=true;return 0;}","if(!_engineSampleFinite(clip))return "+nan+";if(!_engineSampleFinite(settings)||clip.w<=0){_engineSampleInvalid=true;return 0;}",StringComparison.Ordinal)
                .Replace("if(!_engineSampleFinite(projected)||!_engineSampleFinite(uv)){_engineSampleInvalid=true;return 0;}","if(!_engineSampleFinite(projected)||!_engineSampleFinite(uv))return "+nan+";",StringComparison.Ordinal)
                .Replace("if(!_engineSampleFinite(depth)||depth<0||depth>1){_engineSampleInvalid=true;return 0;}","if(!_engineSampleFinite(depth))return "+nan+";if(depth<0||depth>1){_engineSampleInvalid=true;return 0;}",StringComparison.Ordinal)
                .Replace("if(!_engineSampleFinite(depth)||!_engineSampleFinite(ends)||!_engineSampleFinite(widths)||!_engineSampleFinite(config)){_engineSampleInvalid=true;return 0;}","if(!_engineSampleFinite(depth))return "+nan+";if(!_engineSampleFinite(ends)||!_engineSampleFinite(widths)||!_engineSampleFinite(config)){_engineSampleInvalid=true;return 0;}",StringComparison.Ordinal);
        }
        source=System.Text.RegularExpressions.Regex.Replace(source,@"_engineMaterialShadowParameters\.values\[(\d+)\]",m=>{int start=offset+4*int.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);return "float4("+string.Join(',',Enumerable.Range(start,4).Select(v=>"uniformValues["+v+"]"))+")";});
        var declarations=new StringBuilder();if(RenderShadowSampling.RequiresCascades(program))for(int i=0;i<3;i++)declarations.AppendLine($"[[vk::binding({extra+i},0)]] Texture2D<float> sampleResource{extra+i};");
        return declarations.ToString()+source;
    }
    public const string ShadowSurfaceBindingAbi="engine-opaque-surface-shadow-v1";
    public const string CascadeShadowSurfaceBindingAbi="engine-opaque-surface-shadow-cascades-v1";
    public static ShaderResourceBinding[] ShadowResources(ShaderProgram program)=>program.Resources.Where(r=>RenderShadowSampling.IsShadow(r.Kind)).ToArray();
    /// <summary>80-byte row-vector projection and ordinal light/sampling metadata, separate from the unchanged light UBO.</summary>
    public static byte[] ShadowData(ShaderProgram program,MaterialProgramBinding binding)
        =>ShadowData(program,Vertex(),binding);
    public static byte[] ShadowData(ShaderProgram program,ShaderProgram vertex,MaterialProgramBinding binding)
    {
        ValidateBinding(program,vertex,binding);var resource=ShadowResources(program).SingleOrDefault()??throw new RenderContractException("MATERIAL_SHADOW_BINDING");
        var shadow=binding.Shadows[resource.Name];var m=shadow.ViewProjection;
        int index=binding.Lighting is null?-1:Array.FindIndex(binding.Lighting.Lights,l=>l.Id==shadow.LightId);
        if(shadow.IsCascaded)return CascadeShadowData(shadow,index);
        float[] values=[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44,index,shadow.DepthBias,shadow.PcfRadius,shadow.Size];
        var result=new byte[RenderDirectionalShadow.ParameterBytes];for(int i=0;i<values.Length;i++)BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i*4,4),BitConverter.SingleToInt32Bits(values[i]));return result;
    }
    private static string ShadowHelpers(ShaderProgram program)
    {
        if(RenderShadowSampling.RequiresInterpolated(program))return InterpolatedShadowHelpers(program);
        if(RenderShadowSampling.RequiresCascades(program))return CascadeShadowHelpers(program);
        var resource=ShadowResources(program).Single();string name=resource.Name;
        var text=new StringBuilder("struct _engineMaterialShadowBlock{float4 values[5];};\n[[vk::binding(7,2)]] ConstantBuffer<_engineMaterialShadowBlock> _engineMaterialShadowParameters;\n[[vk::binding(8,2)]] Texture2D<float> _engineMaterialShadowMap;\n");
        text.AppendLine($$"""
        float _engineShadowVisibility_{{name}}(float3 position)
        {
            if(!_engineSurfaceFinite(position)){_engineSurfaceInvalid=true;return 0;}
            float4 clip=position.x*_engineMaterialShadowParameters.values[0]+position.y*_engineMaterialShadowParameters.values[1]+position.z*_engineMaterialShadowParameters.values[2]+_engineMaterialShadowParameters.values[3];
            float4 settings=_engineMaterialShadowParameters.values[4];
            if(!_engineSurfaceFinite(clip)||!_engineSurfaceFinite(settings)||clip.w<=0){_engineSurfaceInvalid=true;return 0;}
            float3 projected=clip.xyz/clip.w;float2 uv=projected.xy*.5+.5;
            if(!_engineSurfaceFinite(projected)||!_engineSurfaceFinite(uv)){_engineSurfaceInvalid=true;return 0;}
            if(any(uv<0)||any(uv>=1)||projected.z<0||projected.z>1)return 1;
            int size=int(settings.w),radius=int(settings.z);int2 center=int2(floor(uv*float(size)));float lit=0;int count=0;
            for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++)
            {
                int2 texel=center+int2(x,y);count++;
                if(any(texel<0)||any(texel>=size)){lit+=1;continue;}
                float depth=_engineMaterialShadowMap.Load(int3(texel,0));
                if(!_engineSurfaceFinite(depth)||depth<0||depth>1){_engineSurfaceInvalid=true;return 0;}
                lit+=projected.z-settings.y<=depth?1:0;
            }
            return lit/float(count);
        }
        """);
        if(program.Nodes.Any(n=>n.Operation==nameof(ShaderOperation.DirectLightingShadowed)))
        {
            string helper=LightingHelpers[LightingHelpers.IndexOf("float3 _engineDirectLighting(",StringComparison.Ordinal)..];
            helper=helper.Replace("_engineDirectLighting(","_engineDirectLightingShadowed_"+name+"(",StringComparison.Ordinal)
                .Replace("sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation;","float visibility=j==int(_engineMaterialShadowParameters.values[4].x)?_engineShadowVisibility_"+name+"(position):1;sum+=(diffuse+specular)*c.rgb*c.w*nl*attenuation*visibility;",StringComparison.Ordinal);
            text.AppendLine(helper);
        }
        return text.ToString();
    }
}
