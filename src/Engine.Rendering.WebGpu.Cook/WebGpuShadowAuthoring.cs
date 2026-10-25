using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private static async Task<Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>> CookShadows(
        RenderAuthoringPlan plan, WebGpuShaderCooker cooker, string directory, CancellationToken token)
    {
        var products = new Dictionary<string, (WebGpuShaderResult, WebGpuShaderCliReceipt)>(StringComparer.Ordinal);
        if (plan.InspectShadows().Length == 0) return products;
        foreach (var stage in new[] { ShaderStage.Vertex, ShaderStage.Fragment })
        {
            string entry = stage == ShaderStage.Vertex ? WebGpuShadowShader.VertexEntry : WebGpuShadowShader.FragmentEntry;
            var result = await cooker.CookAsync(new(WebGpuShadowShader.RasterSource, entry, stage) { BindingAbi = WebGpuShadowShader.RasterAbi }, token).ConfigureAwait(false);
            if (stage == ShaderStage.Vertex)
            {
                if (result.Manifest.Bindings.Length != 1 || result.Manifest.Bindings[0] is not { Group: 0, Binding: 0, Kind: "uniform-buffer", MinBindingSize: 64 }
                    || result.Manifest.VertexAttributes.Length != 5 || !result.Manifest.VertexAttributes.Any(a => a.Name == "position" && a.Format == "float32x3")
                    || !Enumerable.Range(0, 4).All(i => result.Manifest.VertexAttributes.Any(a => a.Name == "m" + i && a.Format == "float32x4")))
                    throw new WebGpuShaderCookException("WEBGPU_SHADOW_RASTER_ABI", "The caster vertex must retain Position, four World rows and one immutable VP64 Uniform.");
            }
            else if (result.Manifest.Bindings.Length != 0 || result.Manifest.FragmentOutputs.Length != 1 || result.Manifest.FragmentOutputs[0] is not { Location: 0, Format: "float32" })
                throw new WebGpuShaderCookException("WEBGPU_SHADOW_RASTER_ABI", "The caster fragment must output device depth as one R32 float without material alpha or clip evaluation.");
            products.Add(stage.ToString(), (result, WebGpuShaderArtifacts.Write(result, directory, "shadow-" + stage.ToString().ToLowerInvariant() + "-" + result.Manifest.CacheKey)));
        }
        return products;
    }
    private static void WriteShadowMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products)
    {
        if (plan.InspectShadows().Length == 0) return;
        writer.WriteStartArray("shadows");
        foreach (var shadow in plan.InspectShadows())
        {
            var definition = shadow.Definition; byte[] bytes = MaterialShaderAuthoring.ShadowMetadata(definition);
            writer.WriteStartObject(); writer.WriteString("id", shadow.Id); writer.WriteString("resource", shadow.ResourceId); writer.WriteString("contentSha256", definition.ContentSha256);
            writer.WritePropertyName("declaration"); definition.WriteTo(writer); writer.WriteString("declarationCanonicalJson", definition.ToJson());
            writer.WriteNumber("uniformByteCount", bytes.Length); WriteShadowBytes(writer, bytes); writer.WriteNumber("arraySize", definition.Cascades.Max(c => c.Size)); writer.WriteNumber("mapCount", definition.CascadeCount);
            var vertex = products["Vertex"]; writer.WritePropertyName("vertexArtifact"); WebGpuGBufferShader.WriteArtifact(writer, vertex.Result, vertex.Receipt, includeVertexAttributes: true);
            var fragment = products["Fragment"]; writer.WritePropertyName("fragmentArtifact"); WebGpuGBufferShader.WriteArtifact(writer, fragment.Result, fragment.Receipt);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (plan.InspectShadowBindings().Length == 0) return;
        writer.WriteStartArray("shadowBindings");
        foreach (var binding in plan.InspectShadowBindings())
        {
            var pass = plan.InspectPasses().Single(p => p.Id == binding.PassId); var definition = plan.InspectShadows().Single(s => s.ResourceId == binding.ResourceId).Definition;
            var lights = plan.InspectLightingBindings().SingleOrDefault(b => b.PassId == pass.Id)?.Lighting;
            var values = new RenderGBufferLightingBinding(pass.Uniforms, lights, cubes: plan.InspectCubeBindings().Where(b => b.PassId == pass.Id).ToDictionary(b => b.Name, b => plan.InspectCubes().Single(c => c.ResourceId == b.ResourceId).Asset, StringComparer.Ordinal), shadows: new Dictionary<string, RenderDirectionalShadow> { [binding.Name] = definition });
            byte[] bytes = GBufferLightingShaderAuthoring.ShadowData(pass.Program!, values);
            writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WriteString("name", binding.Name); writer.WriteString("resource", binding.ResourceId);
            writer.WriteNumber("uniformByteCount", bytes.Length); WriteShadowBytes(writer, bytes); writer.WriteNumber("binding", 8); writer.WriteNumber("uniformBinding", 7); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static void WriteShadowBytes(Utf8JsonWriter writer, byte[] bytes)
    { writer.WriteStartArray("uniformBytes"); foreach (byte value in bytes) writer.WriteNumberValue(value); writer.WriteEndArray(); }
}
