using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>One builder-owned logical Surface input. Physical plane packing belongs to the owned lighting Package.</summary>
public sealed class ShaderGBufferSurface
{
    internal ShaderGraphBuilder Owner { get; }
    internal ShaderResourceBinding Binding { get; }
    public string Name => Binding.Name;
    internal ShaderGBufferSurface(ShaderGraphBuilder owner, ShaderResourceBinding binding) { Owner = owner; Binding = binding; }
}

/// <summary>Same-pixel lighting inputs. Identity contains exact low16/high16 halves; ViewDirection points from Surface to Eye.</summary>
public sealed record ShaderGBufferPixel(ShaderMaterialSurface Surface, ShaderExpr<ShaderFloat> Depth,
    ShaderExpr<ShaderFloat> Coverage, ShaderExpr<ShaderFloat2> Identity, ShaderExpr<ShaderFloat3> WorldPosition,
    ShaderExpr<ShaderFloat3> ViewDirection, ShaderExpr<ShaderFloat2> Uv);

public static class RenderGBufferSampling
{
    public const string Kind = "gbufferSurface";
    public const string Capability = "gbuffer-surface-lighting-v1";
    public static bool RequiresGBuffer(ShaderProgram program) => program.Resources.Any(r => r.Kind == Kind);
}

public sealed partial class ShaderGraphBuilder
{
    public bool UsesGBufferSurface => resources.Values.Any(r => r.Kind == RenderGBufferSampling.Kind);
    public ShaderGBufferSurface GBufferSurface(string name = "gbuffer")
    {
        if (UsesGBufferSurface) throw ShaderErrors.Fail("SHADER_GBUFFER_CAPACITY", "This profile accepts one same-view G-buffer.");
        var resource = Resource(name, RenderGBufferSampling.Kind, ShaderValueType.Float4, ShaderSemantic.None);
        return new(this, resource.Binding);
    }
    public ShaderGBufferPixel CurrentPixel(ShaderGBufferSurface resource, ShaderSourceSpan? source = null)
    {
        if (resource is null || !ReferenceEquals(resource.Owner, this) || !resources.TryGetValue(resource.Name, out var binding) || binding != resource.Binding)
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "The G-buffer resource belongs to another graph.");
        source ??= new("<ShaderGraphBuilder.CurrentPixel>", Symbol: resource.Name);
        var surface = new ShaderMaterialSurface(ReuseInput<ShaderFloat4>("gbufferBaseColor", ShaderSemantic.LinearColor, source),
            ReuseInput<ShaderFloat>("gbufferMetallic", ShaderSemantic.None, source), ReuseInput<ShaderFloat>("gbufferRoughness", ShaderSemantic.None, source),
            ReuseInput<ShaderFloat3>("gbufferEmission", ShaderSemantic.LinearColor, source), ReuseInput<ShaderFloat3>("gbufferNormal", ShaderSemantic.WorldNormal, source));
        return new(surface, ReuseInput<ShaderFloat>("gbufferDepth", ShaderSemantic.None, source), ReuseInput<ShaderFloat>("gbufferCoverage", ShaderSemantic.None, source),
            ReuseInput<ShaderFloat2>("gbufferIdentity", ShaderSemantic.None, source), ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source),
            ReuseInput<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection, source), ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None, source));
    }
    /// <summary>Perspective-correct raster Surface UV from a layout that explicitly stores both full-precision components.</summary>
    public ShaderExpr<ShaderFloat2> SurfaceUv(ShaderGBufferSurface resource, ShaderSourceSpan? source = null)
    {
        if (resource is null || !ReferenceEquals(resource.Owner, this) || !resources.TryGetValue(resource.Name, out var binding) || binding != resource.Binding)
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "The G-buffer resource belongs to another graph.");
        return ReuseInput<ShaderFloat2>("gbufferSurfaceUv", ShaderSemantic.None, source ?? new("<ShaderGraphBuilder.SurfaceUv>", Symbol: resource.Name));
    }
    /// <summary>Geometric receiver normal reconstructed from same-object neighboring depth pixels, independent of the normal map.</summary>
    public ShaderExpr<ShaderFloat3> GeometricNormal(ShaderGBufferSurface resource,ShaderSourceSpan? source=null)
    {
        if(resource is null||!ReferenceEquals(resource.Owner,this)||!resources.TryGetValue(resource.Name,out var binding)||binding!=resource.Binding)
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER","The G-buffer resource belongs to another graph.");
        return ReuseInput<ShaderFloat3>("gbufferGeometricNormal",ShaderSemantic.WorldNormal,source??new("<ShaderGraphBuilder.GeometricNormal>",Symbol:resource.Name));
    }
}

/// <summary>Owned instance values for the dedicated G-buffer lighting ABI. Changing values does not recook the expression.</summary>
public sealed class RenderGBufferLightingBinding
{
    private readonly MaterialProgramBinding owned;
    public string ContentSha256 => owned.ContentSha256;
    public string StaticContentSha256 => owned.StaticContentSha256;
    public IReadOnlyDictionary<string, float[]> Uniforms => owned.Uniforms;
    public IReadOnlyDictionary<string, TextureCubeAsset> Cubes => owned.Cubes;
    public RenderLighting? Lighting => owned.Lighting;
    public IReadOnlyDictionary<string, RenderDirectionalShadow> Shadows => owned.Shadows;
    public RenderGBufferLightingBinding(IReadOnlyDictionary<string, float[]>? uniforms = null, RenderLighting? lighting = null,
        IReadOnlyDictionary<string, TextureCubeAsset>? cubes = null, IReadOnlyDictionary<string, RenderDirectionalShadow>? shadows = null)
        => owned = new("gbufferLighting", uniforms, lighting: lighting, cubes: cubes, shadows: shadows);
    public RenderGBufferLightingBinding WithUniforms(IReadOnlyDictionary<string, float[]> uniforms) => new(uniforms, Lighting, Cubes, Shadows);
    public RenderGBufferLightingBinding WithLighting(RenderLighting? lighting) => new(Uniforms, lighting, Cubes, Shadows);
    public RenderGBufferLightingBinding WithCubes(IReadOnlyDictionary<string, TextureCubeAsset> cubes) => new(Uniforms, Lighting, cubes, Shadows);
    public RenderGBufferLightingBinding WithShadows(IReadOnlyDictionary<string, RenderDirectionalShadow> shadows) => new(Uniforms, Lighting, Cubes, shadows);
}

/// <summary>Dedicated same-view Compute lighting. The authored float4 is Linear HDR; emission and exposure are never added implicitly.</summary>
public static partial class GBufferLightingShaderAuthoring
{
    public const string BindingAbi = "engine-gbuffer-lighting-compute-v1";
    public const string CascadeBindingAbi="engine-gbuffer-lighting-cascades-compute-v1";
    public static string AbiFor(ShaderProgram program)=>RenderShadowSampling.RequiresCascades(program)?CascadeBindingAbi:BindingAbi;
    public const string EntryPoint = "gbufferLightingMain";
    public const int ViewBytes = 176;
    public const int PushConstantBytes = 8;
    private static readonly Dictionary<string, (ShaderValueType Type, ShaderSemantic Semantic)> Inputs = new(StringComparer.Ordinal)
    {
        ["gbufferBaseColor"] = (ShaderValueType.Float4, ShaderSemantic.LinearColor), ["gbufferMetallic"] = (ShaderValueType.Float, ShaderSemantic.None),
        ["gbufferRoughness"] = (ShaderValueType.Float, ShaderSemantic.None), ["gbufferEmission"] = (ShaderValueType.Float3, ShaderSemantic.LinearColor),
        ["gbufferNormal"] = (ShaderValueType.Float3, ShaderSemantic.WorldNormal), ["gbufferDepth"] = (ShaderValueType.Float, ShaderSemantic.None),
        ["gbufferGeometricNormal"] = (ShaderValueType.Float3, ShaderSemantic.WorldNormal),
        ["gbufferCoverage"] = (ShaderValueType.Float, ShaderSemantic.None), ["gbufferIdentity"] = (ShaderValueType.Float2, ShaderSemantic.None),
        ["worldPosition"] = (ShaderValueType.Float3, ShaderSemantic.WorldPosition), ["worldViewDirection"] = (ShaderValueType.Float3, ShaderSemantic.WorldDirection),
        ["uv"] = (ShaderValueType.Float2, ShaderSemantic.None), ["gbufferSurfaceUv"] = (ShaderValueType.Float2, ShaderSemantic.None)
    };
    public static ShaderParameter[] UserUniforms(ShaderProgram program) => program.Parameters.Where(p => p.Kind == "uniform").OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
    private static bool Reserved(string name) => name.StartsWith("_engine", StringComparison.Ordinal) || name.StartsWith("gbuffer", StringComparison.Ordinal) || name is "p" or "factor" or "metallic" or "roughness" or EntryPoint;
    public static void Validate(ShaderProgram program, RenderGBufferLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(program); ShaderValidation.Program(program);
        if (program.NumericChecks == ShaderNumericChecks.FinalOutput) throw new RenderContractException("SHADER_NUMERIC_CHECKS_SCOPE");
        if (program.Stage != ShaderStage.Compute || program.SurfaceOutputs is not null || !RenderGBufferSampling.RequiresGBuffer(program) || program.OutputSemantic is not (ShaderSemantic.LinearColor or ShaderSemantic.None))
            throw new RenderContractException("GBUFFER_LIGHTING_SHADER_CONTRACT");
        if (program.Resources.Count(r => r.Kind == RenderGBufferSampling.Kind) != 1 || program.Resources.Any(r => r.Kind is not (RenderGBufferSampling.Kind or "sceneLights" or "textureCube" or RenderShadowSampling.Kind or RenderShadowSampling.CascadeKind or RenderShadowSampling.InterpolatedKind or RenderShadowSampling.InterpolatedCascadeKind)))
            throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_UNSUPPORTED");
        if (program.Resources.Count(r => r.Kind == "textureCube") > MaterialProgramBinding.MaximumTextures || UserUniforms(program).Length > MaterialProgramBinding.MaximumUniforms)
            throw new RenderContractException("GBUFFER_LIGHTING_CAPACITY");
        if (RenderViewShader.RequiresCoordinates(program) || RenderMotionSampling.RequiresMotion(program) || program.NodeData.ToArray().Any(n => n.Operation is ShaderOperation.Sample2D or ShaderOperation.Sample2DWhen or ShaderOperation.SampleSurfaceIdentity))
            throw new RenderContractException("GBUFFER_LIGHTING_OPERATION_UNSUPPORTED");
        if (Reserved(program.EntryPoint) || program.NativeFunctions.Any(f => Reserved(f.Name) || !f.Stages.Contains(ShaderStage.Compute)))
            throw new RenderContractException("GBUFFER_LIGHTING_RESERVED_OR_STAGE");
        foreach (var parameter in program.Parameters)
        {
            bool valid = parameter.Kind == "input" ? Inputs.TryGetValue(parameter.Name, out var input) && parameter.Type == input.Type && parameter.Semantic == input.Semantic
                : parameter.Kind == "uniform" && parameter.Type != ShaderValueType.Bool && !Inputs.ContainsKey(parameter.Name) && !Reserved(parameter.Name);
            if (!valid) throw new RenderContractException("GBUFFER_LIGHTING_PARAMETER");
        }
        if (layout is not null && layout.ColorAttachmentCount is < 1 or > RenderGBufferLayout.MaximumAttachments) throw new RenderContractException("GBUFFER_ATTACHMENTS");
        if (layout is not null && !layout.UsesSurfaceUv && program.Parameters.Any(p => p.Name == "gbufferSurfaceUv"))
            throw new RenderContractException("GBUFFER_LIGHTING_SURFACE_UV_LAYOUT_REQUIRED");
    }
    public static ShaderBuildResult Generate(ShaderProgram program) { Validate(program); return ShaderCompiler.Generate(program, bindingAbi: AbiFor(program)); }
    public static void ValidateBinding(ShaderProgram program, RenderGBufferLightingBinding binding)
    {
        Validate(program); ArgumentNullException.ThrowIfNull(binding); var uniforms = UserUniforms(program); var values = binding.Uniforms;
        if (values.Count != uniforms.Length || uniforms.Any(p => !values.TryGetValue(p.Name, out var v) || v.Length != ShaderTypes.Components(p.Type) || v.Any(x => !float.IsFinite(x)))) throw new RenderContractException("GBUFFER_LIGHTING_UNIFORMS");
        if (MaterialLighting.RequiresLights(program) != (binding.Lighting is not null)) throw new RenderContractException("GBUFFER_LIGHTING_LIGHTS");
        var cubes = binding.Cubes; var resources = program.Resources.Where(r => r.Kind == "textureCube").ToArray();
        if (cubes.Count != resources.Length || resources.Any(r => !cubes.ContainsKey(r.Name))) throw new RenderContractException("GBUFFER_LIGHTING_CUBES");
        var shadows = binding.Shadows; var maps = MaterialShaderAuthoring.ShadowResources(program);
        if (maps.Length != shadows.Count || maps.Any(r => !shadows.ContainsKey(r.Name))) throw new RenderContractException("GBUFFER_LIGHTING_SHADOWS");
        MaterialShaderAuthoring.ValidateShadowKind(program,shadows,"GBUFFER_LIGHTING_SHADOW_KIND");
        if (binding.Lighting is { } lighting)
        {
            foreach (var shadow in shadows.Values)
            { var light = lighting.Lights.SingleOrDefault(l => l.Id == shadow.LightId); if (light is null || light.Type != RenderLightType.Directional || !light.CastShadow || light.DirectionToLight != shadow.DirectionToLight) throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_LIGHT"); }
            foreach (var light in lighting.Lights.Where(l => l.CastShadow)) if (!shadows.Values.Any(s => s.LightId == light.Id)) throw new RenderContractException("GBUFFER_LIGHTING_SHADOW_REQUIRED");
        }
    }
    public static byte[] UniformData(ShaderProgram program, RenderGBufferLightingBinding binding)
    {
        ValidateBinding(program, binding); var result = new byte[MaterialProgramBinding.UniformBytes]; var values = binding.Uniforms; var fields = UserUniforms(program);
        void Put(int slot, int component, float value) => BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(slot * 16 + component * 4, 4), BitConverter.SingleToInt32Bits(value));
        for (int i = 0; i < fields.Length; i++) { var value = values[fields[i].Name]; for (int c = 0; c < value.Length; c++) Put(i, c, value[c]); }
        var resources = MaterialShaderAuthoring.TextureResources(program); for (int i = 0; i < resources.Length; i++) Put(16 + i, 0, binding.Cubes[resources[i].Name].MipCount);
        return result;
    }
    public static byte[] ShadowData(ShaderProgram program, RenderGBufferLightingBinding binding)
    {
        ValidateBinding(program, binding); var resource = MaterialShaderAuthoring.ShadowResources(program).SingleOrDefault() ?? throw new RenderContractException("GBUFFER_LIGHTING_SHADOWS");
        var shadow = binding.Shadows[resource.Name]; var m = shadow.ViewProjection; int ordinal = binding.Lighting is {} lighting ? Array.FindIndex(lighting.Lights, l => l.Id == shadow.LightId) : -1;
        if(shadow.IsCascaded)return MaterialShaderAuthoring.CascadeShadowData(shadow,ordinal);
        float[] values = [m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44,ordinal,shadow.DepthBias,shadow.PcfRadius,shadow.Size];
        var result = new byte[RenderDirectionalShadow.ParameterBytes]; for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i * 4, 4), BitConverter.SingleToInt32Bits(values[i])); return result;
    }
    public static string Wrap(ShaderProgram program, RenderGBufferLayout layout, ShaderBuildResult generated)
    {
        Validate(program, layout);
        if (!generated.Success || generated.Manifest!.IrSha256 != program.IrSha256 || generated.Manifest.BindingAbi != AbiFor(program)) throw new RenderContractException("GBUFFER_LIGHTING_GENERATION_IDENTITY");
        var text = new StringBuilder(generated.GeneratedSource).AppendLine().AppendLine(Guards()).AppendLine(MaterialShaderAuthoring.GBufferLightingResourceHelpers(program));
        text.AppendLine("[[vk::binding(0,0)]] RWStructuredBuffer<uint> _engineGBufferOutput;");
        text.AppendLine("struct _engineGBufferViewBlock{float4 values[11];};\n[[vk::binding(1,0)]] ConstantBuffer<_engineGBufferViewBlock> _engineGBufferView;\n[[vk::binding(2,0)]] Texture2D<float> _engineGBufferDepth;\n[[vk::binding(3,0)]] Texture2D<uint> _engineGBufferIdentity;");
        for (int i = 0; i < layout.ColorAttachmentCount; i++) text.AppendLine($"[[vk::binding({i + 4},0)]] Texture2D<float4> _engineGBufferPlane{i};");
        text.AppendLine("struct _engineGBufferParameters{uint width,height;};\n[[vk::push_constant]] ConstantBuffer<_engineGBufferParameters> p;");
        text.AppendLine("void _engineGBufferStore(uint index,float4 value){uint4 bits=asuint(value);_engineGBufferOutput[index]=bits.x;_engineGBufferOutput[index+1]=bits.y;_engineGBufferOutput[index+2]=bits.z;_engineGBufferOutput[index+3]=bits.w;}");
        bool geometricNormal=program.Parameters.Any(p=>p.Name=="gbufferGeometricNormal");
        if(geometricNormal)text.AppendLine(GeometricNormalHelpers);
        text.AppendLine("[shader(\"compute\")]\n[numthreads(8,8,1)]\nvoid " + EntryPoint + "(uint3 tid:SV_DispatchThreadID)\n{\nif(tid.x>=p.width||tid.y>=p.height)return;\nuint index=(tid.y*p.width+tid.x)*4;\nfloat4 invalid=asfloat(uint4(0x7fc00000u));\n_engineSurfaceInvalid=false;");
        for (int i = 0; i < layout.ColorAttachmentCount; i++) text.AppendLine(layout.Attachments[i].StorageFormat==RenderGBufferAttachmentFormat.Rg32Float
            ?$"float4 plane{i}=float4(_engineGBufferPlane{i}.Load(int3(tid.xy,0)).xy,0,0);"
            :$"float4 plane{i}=_engineGBufferPlane{i}.Load(int3(tid.xy,0));");
        string Field(RenderGBufferChannel channel) { var f = layout.Find(channel); return "plane" + f.Attachment + "." + "xyzw"[f.Component]; }
        string Three(params RenderGBufferChannel[] channels) => "float3(" + string.Join(',', channels.Select(Field)) + ")";
        text.AppendLine("float gbufferDepth=_engineGBufferDepth.Load(int3(tid.xy,0));uint identity=_engineGBufferIdentity.Load(int3(tid.xy,0));\nfloat gbufferCoverage=" + Field(RenderGBufferChannel.Coverage) + ";");
        string background = program.OutputSemantic == ShaderSemantic.None ? "float4(0)" : "float4(0,0,0,1)";
        text.AppendLine("bool clear=" + string.Join("&&", Enumerable.Range(0, layout.ColorAttachmentCount).Select(i => $"all(plane{i}==float4(0))")) + ";\nif(identity==0&&gbufferDepth==1&&gbufferCoverage==0&&clear){_engineGBufferStore(index," + background + ");return;}");
        text.AppendLine("float4 gbufferBaseColor=float4(" + Three(RenderGBufferChannel.BaseColorR, RenderGBufferChannel.BaseColorG, RenderGBufferChannel.BaseColorB) + ",1);\nfloat gbufferMetallic=" + Field(RenderGBufferChannel.Metallic) + ",gbufferRoughness=" + Field(RenderGBufferChannel.Roughness) + ";\nfloat3 gbufferEmission=" + Three(RenderGBufferChannel.EmissionR, RenderGBufferChannel.EmissionG, RenderGBufferChannel.EmissionB) + ",gbufferNormal=" + Three(RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalZ) + ";");
        string finitePlanes = string.Join("||", Enumerable.Range(0, layout.ColorAttachmentCount).Select(i => $"!_engineSurfaceFinite(plane{i})"));
        var padding = Enumerable.Range(0, layout.ColorAttachmentCount).SelectMany(a => Enumerable.Range(0, 4).Where(c => layout.Attachments[a].Channel(c) == RenderGBufferChannel.Zero).Select(c => "plane" + a + "." + "xyzw"[c] + "!=0")).ToArray();
        bool halfNormal = new[]{RenderGBufferChannel.NormalX, RenderGBufferChannel.NormalY, RenderGBufferChannel.NormalZ}
            .Any(channel => layout.Attachments[layout.Find(channel).Attachment].StorageFormat == RenderGBufferAttachmentFormat.Rgba16Float);
        // The existing .0005 source-normal envelope plus binary16 rounding stays below .002.
        // The old float32 storage path retains its exact guard and generated source.
        string normalTolerance = halfNormal ? ".002" : ".0005";
        text.AppendLine("float normSquared=dot(gbufferNormal,gbufferNormal);\nif(" + finitePlanes + (padding.Length > 0 ? "||" + string.Join("||", padding) : "") + "||identity==0||gbufferCoverage!=1||!_engineSurfaceFinite(gbufferDepth)||gbufferDepth<0||gbufferDepth>=1||any(gbufferBaseColor.rgb<0)||any(gbufferEmission<0)||gbufferMetallic<0||gbufferMetallic>1||gbufferRoughness<0||gbufferRoughness>1||!_engineSurfaceFinite(normSquared)||abs(normSquared-1)>"+normalTolerance+"){_engineGBufferStore(index,invalid);return;}");
        if (halfNormal) text.AppendLine("gbufferNormal/=sqrt(normSquared);");
        if (layout.UsesSurfaceUv) text.AppendLine("float2 gbufferSurfaceUv=float2(" + Field(RenderGBufferChannel.SurfaceUvX) + "," + Field(RenderGBufferChannel.SurfaceUvY) + ");");
        text.AppendLine("float2 uv=(float2(tid.xy)+.5)/float2(p.width,p.height);\nfloat4 clip=float4(uv*2-1,gbufferDepth,1);float4 homogeneous=clip.x*_engineGBufferView.values[0]+clip.y*_engineGBufferView.values[1]+clip.z*_engineGBufferView.values[2]+clip.w*_engineGBufferView.values[3];\nif(!_engineSurfaceFinite(homogeneous)||abs(homogeneous.w)<1e-8){_engineGBufferStore(index,invalid);return;}\nfloat3 worldPosition=homogeneous.xyz/homogeneous.w,delta=_engineGBufferView.values[4].xyz-worldPosition;float squared=dot(delta,delta);\nfloat3 worldViewDirection=_engineGBufferView.values[10].x!=0?-_engineGBufferView.values[5].xyz:delta/sqrt(max(squared,1e-16));\nif(!_engineSurfaceFinite(worldPosition)||!_engineSurfaceFinite(worldViewDirection)||!_engineSurfaceFinite(squared)||(_engineGBufferView.values[10].x==0&&squared<1e-16)){_engineGBufferStore(index,invalid);return;}\nfloat2 gbufferIdentity=float2(identity&65535u,identity>>16);");
        if(geometricNormal)text.AppendLine("float3 gbufferGeometricNormal=_engineGBufferGeometricNormal(int2(tid.xy),identity,worldPosition,gbufferNormal);");
        string Argument(ShaderParameter parameter)
        {
            if (parameter.Kind == "input") return parameter.Name;
            int slot = Array.FindIndex(UserUniforms(program), u => u.Name == parameter.Name); string value = "_engineMaterialParameters.values[" + slot + "]";
            return value + (parameter.Type switch { ShaderValueType.Float => ".x", ShaderValueType.Float2 => ".xy", ShaderValueType.Float3 => ".xyz", _ => "" });
        }
        string resultGuard = program.OutputSemantic == ShaderSemantic.None ? "" : "||any(result.rgb<0)||result.w!=1";
        text.AppendLine("float4 result=" + program.EntryPoint + "(" + string.Join(',', program.Parameters.Select(Argument)) + ");\n_engineGBufferStore(index,(_engineSurfaceInvalid||!_engineSurfaceFinite(result)" + resultGuard + ")?invalid:result);\n}");
        if (Encoding.UTF8.GetByteCount(text.ToString()) > (program.Capacity==ShaderCapacity.DeviceBudget?program.InputBudgetBytes:1048576)) throw new RenderContractException("GBUFFER_LIGHTING_SOURCE_SIZE"); return text.ToString();
    }
    private static string Guards()
    {
        var text = new StringBuilder("static bool _engineSurfaceInvalid;\nfloat3 normalizedOr(float3 value,float3 fallback){float squared=dot(value,value);return squared>=1e-8?value/sqrt(squared):fallback;}\n");
        for (int c = 1; c <= 4; c++)
        {
            string type = c == 1 ? "float" : "float" + c;
            text.AppendLine($"bool _engineSurfaceFinite({type} v){{return " + (c == 1 ? "(asuint(v)&0x7f800000u)!=0x7f800000u;" : "all((asuint(v)&0x7f800000u)!=0x7f800000u);") + "}");
            text.AppendLine($"{type} _engineComputeCheck({type} v){{if(!_engineSurfaceFinite(v))_engineSurfaceInvalid=true;return v;}}\n{type} _engineComputeExp({type} v){{return _engineComputeCheck(exp(v));}}");
            string zero = c == 1 ? "((asuint(b)&0x7fffffffu)==0)" : "any((asuint(b)&0x7fffffffu)==0)";
            text.AppendLine($"{type} _engineSampleDivide({type} a,{type} b){{if(!_engineSurfaceFinite(a)||!_engineSurfaceFinite(b)||{zero}){{_engineSurfaceInvalid=true;return {type}(0);}}return _engineComputeCheck(a/b);}}");
        }
        return text.ToString();
    }
}

public static partial class MaterialShaderAuthoring
{
    internal static string GBufferLightingResourceHelpers(ShaderProgram program) => BoundHelpers(program);
}
