using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Core float32 Cube sampling using the shared CPU face projection and adjacent-face tap convention.
/// The v3 corner tap chooses one adjacent face; it is not a native three-face corner average.</summary>
internal static class WebGpuCubeShader
{
    public const string GBufferArrayAbi = "engine-webgpu-gbuffer-cube-array-v1";
    private const string Helpers = """
float3 _engineColorCubeProject(float3 direction) {
    float3 a=abs(direction);
    if(a.x>=a.y&&a.x>=a.z)return direction.x>=0?float3(0,-direction.z/a.x,-direction.y/a.x):float3(1,direction.z/a.x,-direction.y/a.x);
    if(a.y>=a.z)return direction.y>=0?float3(2,direction.x/a.y,direction.z/a.y):float3(3,direction.x/a.y,-direction.z/a.y);
    return direction.z>=0?float3(4,direction.x/a.z,-direction.y/a.z):float3(5,-direction.x/a.z,-direction.y/a.z);
}
float3 _engineColorCubeRawDirection(int face,float2 uv) {
    if(face==0)return float3(1,-uv.y,-uv.x);
    if(face==1)return float3(-1,-uv.y,uv.x);
    if(face==2)return float3(uv.x,1,uv.y);
    if(face==3)return float3(uv.x,-1,-uv.y);
    if(face==4)return float3(uv.x,-uv.y,1);
    return float3(-uv.x,-uv.y,-1);
}
""";

    public static string LowerSuffix(string suffix, WebGpuRenderResourceLayout layout)
    {
        if (!layout.HasCube) return suffix;
        var samples = layout.Samples;
        const string sampler = @"\[\[vk::binding\((\d+),0\)\]\] SamplerState _engineColorCubeSampler;";
        var samplers = Regex.Matches(suffix, sampler, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (samplers.Count != 1 || int.Parse(samplers[0].Groups[1].Value, CultureInfo.InvariantCulture) != 5 + samples.Length + (layout.MotionTableBinding is null ? 0 : 1) + (layout.HasShadowCascades ? 3 : 0))
            throw Fail("The generic Cube wrapper must have its one legacy Cube sampler at the exact logical slot.");
        suffix = Regex.Replace(suffix, sampler, "", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        for (int slot = 0; slot < samples.Length; slot++)
        {
            var sample = samples[slot]; if (sample.Kind != "textureCube") continue;
            string declaration = "TextureCube<float4> sampleResource" + slot + ";";
            if (suffix.Split(declaration, StringSplitOptions.None).Length != 2) throw Fail("The logical Cube declaration is not unique.");
            suffix = suffix.Replace(declaration, "Texture2DArray<float4> sampleResource" + slot + ";", StringComparison.Ordinal);
            string pattern = @"float4 _engineSample_" + Regex.Escape(sample.Name) + @"\(float3 direction,float lod\)\{[^\r\n]*\}";
            int replaced = 0;
            suffix = Regex.Replace(suffix, pattern, match =>
            {
                replaced++; string load = "float4 value=sampleResource" + slot + ".SampleLevel(_engineColorCubeSampler,direction,lod);";
                if (match.Value.Split(load, StringSplitOptions.None).Length != 2) throw Fail("The legacy Cube sampling call is not unique.");
                int m = sample.UniformOffset;
                string lowered = "float3 projected=_engineColorCubeProject(direction);int low=int(floor(lod));float4 value=lerp(_engineColorCubeLevel" + slot
                    + "(projected,low,int(uniformValues[" + m + "])),_engineColorCubeLevel" + slot + "(projected,min(low+1,int(uniformValues[" + (m + 2)
                    + "])-1),int(uniformValues[" + m + "])),lod-float(low));";
                return ResourceHelpers(slot) + "\n" + match.Value.Replace(load, lowered, StringComparison.Ordinal);
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            if (replaced != 1) throw Fail("The logical Cube reader is not unique.");
        }
        if (suffix.Contains("_engineColorCubeSampler", StringComparison.Ordinal) || suffix.Contains("TextureCube<", StringComparison.Ordinal))
            throw Fail("The core manual Cube wrapper retained native Cube sampling.");
        return Helpers + "\n" + suffix;
    }

    public static string LowerGBuffer(string wrapped, ShaderBuildResult generated, ShaderProgram program)
    {
        if (!RenderCubeSampling.RequiresCube(program)) return wrapped;
        string prefix = generated.GeneratedSource + Environment.NewLine;
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal)) throw Fail("The shared lighting authoring prefix is not byte-exact.");
        string suffix = wrapped[prefix.Length..]; const string sampler = "[[vk::binding(5,2)]] SamplerState _engineMaterialCubeSampler;";
        if (suffix.Split(sampler, StringSplitOptions.None).Length != 2) throw Fail("The shared deferred Cube sampler must occur exactly once.");
        suffix = suffix.Replace(sampler, "", StringComparison.Ordinal);
        var resources = MaterialShaderAuthoring.TextureResources(program);
        for (int slot = 0; slot < resources.Length; slot++)
        {
            if (resources[slot].Kind != "textureCube") throw Fail("The deferred common reader accepts owned Cubes only.");
            string resource = "_engineMaterialTexture" + slot, declaration = "TextureCube<float4> " + resource + ";";
            if (suffix.Split(declaration, StringSplitOptions.None).Length != 2) throw Fail("The deferred Cube declaration is not unique.");
            suffix = suffix.Replace(declaration, "Texture2DArray<float4> " + resource + ";", StringComparison.Ordinal);
            string pattern = @"float4 _engineSample_" + Regex.Escape(resources[slot].Name) + @"\(float3 direction,float lod\)\{[^\r\n]*\}";
            int replacements = 0;
            suffix = Regex.Replace(suffix, pattern, match =>
            {
                replacements++; string call = "float4 value=" + resource + ".SampleLevel(_engineMaterialCubeSampler,direction,lod);";
                if (match.Value.Split(call, StringSplitOptions.None).Length != 2) throw Fail("The shared deferred Cube sampling call is not unique.");
                string metadata = "_engineMaterialParameters.values[" + (16 + slot) + "]";
                string lowered = "float3 projected=_engineColorCubeProject(direction);int low=int(floor(lod));float4 value=lerp(_engineColorCubeLevel" + slot
                    + "(projected,low,int(" + metadata + ".y)),_engineColorCubeLevel" + slot + "(projected,min(low+1,int(" + metadata + ".x)-1),int(" + metadata + ".y)),lod-float(low));";
                return ResourceHelpers(slot).Replace("sampleResource" + slot, resource, StringComparison.Ordinal) + "\n" + match.Value.Replace(call, lowered, StringComparison.Ordinal);
            }, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            if (replacements != 1) throw Fail("The deferred Cube reader is not unique.");
        }
        if (suffix.Contains("_engineMaterialCubeSampler", StringComparison.Ordinal) || suffix.Contains("TextureCube<", StringComparison.Ordinal)) throw Fail("Native deferred Cube sampling remains.");
        return prefix + Helpers + "\n" + suffix;
    }

    private static string ResourceHelpers(int slot) => $$"""
float4 _engineColorCubeTap{{slot}}(float3 projected,int2 texel,int size,int mip) {
    int face=int(projected.x);
    if(any(texel<0)||any(texel>=size)) {
        float3 adjacent=_engineColorCubeProject(_engineColorCubeRawDirection(face,(float2(texel)+.5)*2/float(size)-1));
        face=int(adjacent.x);texel=clamp(int2(floor((adjacent.yz+1)*.5*float(size))),int2(0),int2(size-1));
    }
    return sampleResource{{slot}}.Load(int4(texel,face,mip));
}
float4 _engineColorCubeLevel{{slot}}(float3 projected,int mip,int baseSize) {
    int size=max(1,baseSize>>mip);float2 pixel=(projected.yz+1)*.5*float(size)-.5;
    int2 low=int2(floor(pixel));float2 weight=pixel-float2(low);
    float4 a=lerp(_engineColorCubeTap{{slot}}(projected,low,size,mip),_engineColorCubeTap{{slot}}(projected,low+int2(1,0),size,mip),weight.x);
    float4 b=lerp(_engineColorCubeTap{{slot}}(projected,low+int2(0,1),size,mip),_engineColorCubeTap{{slot}}(projected,low+int2(1,1),size,mip),weight.x);
    return lerp(a,b,weight.y);
}
""";

    private static WebGpuShaderCookException Fail(string message) => new("WEBGPU_CUBE_WRAPPER_ABI", message);
}

public static partial class WebGpuRenderAuthoring
{
    private static void WriteCubeBindingMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectCubeBindings().Length == 0) return;
        writer.WriteStartArray("cubeBindings");
        foreach (var binding in plan.InspectCubeBindings())
        {
            var pass = plan.InspectPasses().Single(p => p.Id == binding.PassId);
            int slot = Array.FindIndex(MaterialShaderAuthoring.TextureResources(pass.Program!), r => r.Name == binding.Name);
            if (slot < 0) throw new WebGpuShaderCookException("WEBGPU_GBUFFER_CUBE_BINDING", "An owned deferred Cube must retain its logical texture slot.");
            writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WriteString("name", binding.Name); writer.WriteString("resource", binding.ResourceId);
            writer.WriteNumber("binding", slot + 1); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static void WriteCubeMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectCubes().Length == 0) return;
        writer.WriteStartArray("cubes");
        foreach (var cube in plan.InspectCubes())
        {
            writer.WriteStartObject(); writer.WriteString("id", cube.Id); writer.WriteString("resource", cube.ResourceId); writer.WriteString("contentSha256", cube.Asset.ContentSha256);
            writer.WriteNumber("size", cube.Asset.Size); writer.WriteNumber("mipCount", cube.Asset.MipCount); writer.WriteNumber("logicalBytes", cube.Asset.LogicalBytes); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
