using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>The fixed host shaders shared by default and authored opaque Forward materials.</summary>
public sealed record WebGpuMaterialShaderSources(string ForwardSource, string HdrSource);

public static partial class WebGpuRenderAuthoring
{
    private static async Task<Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>> CookMaterials(
        RenderAuthoringPlan plan, WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources? sources, CancellationToken token)
    {
        var products = new Dictionary<string, (WebGpuShaderResult, WebGpuShaderCliReceipt)>(StringComparer.Ordinal);
        if (plan.InspectMaterialPrograms().FirstOrDefault(p => p.Fragment.Parameters.Any(x => x.Kind == "input" && x.Name == MaterialShaderAuthoring.RenderViewInput)) is { } viewMaterial)
            throw new WebGpuShaderCookException("WEBGPU_MATERIAL_RENDER_VIEW_UNSUPPORTED", $"Material '{viewMaterial.Id}' reads the render view values (uRenderView), which WebGPU does not provide. Remove the input for the browser target.");
        if (plan.InspectGBuffer() is not null)
        {
            if (sources is null) throw new WebGpuShaderCookException("WEBGPU_GBUFFER_HOST_SOURCES", "G-buffer raster requires the fixed Forward host source.");
            var gbuffer=await CookGBufferMaterials(plan, cooker, directory, sources, token).ConfigureAwait(false);
            foreach(var alpha in plan.InspectMaterialPrograms().Where(p=>MaterialShaderAuthoring.IsStraightAlpha(p.Fragment)))
            {
                string source=SortedAlphaSource(alpha.Fragment,sources);
                var fragment=await cooker.CookAsync(new(source,"fragmentHdrMain",ShaderStage.Fragment),token).ConfigureAwait(false);
                var vertex=await cooker.CookAsync(new(source+"\n[shader(\"vertex\")] VertexOutput commonVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n","commonVertexMain",ShaderStage.Vertex),token).ConfigureAwait(false);
                gbuffer.Add(alpha.Id,(fragment,WebGpuShaderArtifacts.Write(fragment,directory,"material-alpha-"+alpha.Id)));
                gbuffer.Add(alpha.Id+":vertex",(vertex,WebGpuShaderArtifacts.Write(vertex,directory,"material-alpha-vertex-"+alpha.Id)));
            }
            return gbuffer;
        }
        if (plan.InspectMaterialPrograms().Length > 0)
        {
            if (sources is null) throw new WebGpuShaderCookException("WEBGPU_MATERIAL_HOST_SOURCES", "Authored Materials require the fixed Forward and HDR host sources.");
            // Surface uses flat Material varyings; the older default wrapper has a distinct Vertex interface.
            string vertexSource = MaterialShaderAuthoring.Wrap(MaterialShaderAuthoring.SurfaceFragment(), MaterialShaderAuthoring.Vertex(), sources.ForwardSource, sources.HdrSource)
                + "\n[shader(\"vertex\")] VertexOutput commonMaterialVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n";
            var vertex = await cooker.CookAsync(new(vertexSource, "commonMaterialVertexMain", ShaderStage.Vertex)
                { BindingAbi = MaterialShaderAuthoring.SurfaceBindingAbi }, token).ConfigureAwait(false);
            var vertexReceipt = WebGpuShaderArtifacts.Write(vertex, directory, "material-surface-vertex-" + vertex.Manifest.CacheKey);
            products.Add(":vertex", (vertex, vertexReceipt));
        }
        foreach (var material in plan.InspectMaterialPrograms())
        {
            if (sources is null) throw new WebGpuShaderCookException("WEBGPU_MATERIAL_HOST_SOURCES", "Authored Materials require the fixed Forward and HDR host sources.");
            string source = MaterialShaderAuthoring.Wrap(material.Fragment, material.Vertex, sources.ForwardSource, sources.HdrSource);
            source = source.Replace("baseMap.Load(", "commonLoadBase(", StringComparison.Ordinal)
                + "\nfloat4 commonLoadBase(int3 p) { float4 t=baseMap.Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
            var textures = MaterialShaderAuthoring.TextureResources(material.Fragment);
            for (int i = 0; i < textures.Length; i++)
                if (textures[i].Semantic == ShaderSemantic.LinearColor)
                {
                    string resource = "_engineMaterialTexture" + i, helper = "commonLoadMaterial" + i;
                    source = source.Replace(resource + ".Load(", helper + "(", StringComparison.Ordinal)
                        + "\nfloat4 " + helper + "(int3 p) { float4 t=" + resource + ".Load(p);return float4(decodeSrgb(t.rgb),t.a); }\n";
                }
            var result = await cooker.CookAsync(new(source, "fragmentHdrMain", ShaderStage.Fragment)
                { BindingAbi = MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
            foreach (var binding in result.Manifest.Bindings)
            {
                bool valid = binding.Group switch
                {
                    0 => binding.Binding == 0 && binding.Kind == "uniform-buffer" && binding.MinBindingSize == 208
                        || binding.Binding == 1 && binding.Kind == "sampled-texture" || binding.Binding == 2 && binding.Kind == "sampler",
                    1 => binding.Binding == 0 && binding.Kind == "sampled-texture" || binding.Binding == 1 && binding.Kind == "sampler",
                    2 => binding.Binding == 0 && binding.Kind == "uniform-buffer" && binding.MinBindingSize == MaterialShaderAuthoring.UniformByteCount(material.Fragment)
                        || binding.Binding >= 1 && binding.Binding <= textures.Length && binding.Kind == "sampled-texture"
                        || binding.Binding >= 12 && binding.Binding < 12 + MaterialShaderAuthoring.FieldResources(material.Fragment).Length && binding.Kind == "read-only-storage-buffer",
                    _ => false
                };
                if (!valid) throw new WebGpuShaderCookException("WEBGPU_MATERIAL_BINDING_ABI", material.Id + ": " + binding.Group + "/" + binding.Binding + "/" + binding.Kind);
            }
            var receipt = WebGpuShaderArtifacts.Write(result, directory, "material-" + material.Id + "-" + result.Manifest.CacheKey);
            products.Add(material.Id, (result, receipt));
        }
        return products;
    }

    private static void WriteMaterialMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products)
    {
        writer.WriteStartArray("materialPrograms");
        foreach (var material in plan.InspectMaterialPrograms())
        {
            var (result, receipt) = products[material.Id];
            var (vertex, vertexReceipt) = products.GetValueOrDefault(material.Id+":vertex",products[":vertex"]);
            writer.WriteStartObject(); writer.WriteString("id", material.Id);
            writer.WriteString("fragmentSha256", material.Fragment.IrSha256); writer.WriteString("vertexSha256", material.Vertex.IrSha256);
            writer.WriteNumber("uniformByteCount", MaterialShaderAuthoring.UniformByteCount(material.Fragment));
            if (MaterialLighting.RequiresLights(material.Fragment)) writer.WriteNumber("lightingUniformByteCount", RenderLighting.LightBufferBytes);
            writer.WriteStartArray("uniforms"); foreach (var uniform in MaterialShaderAuthoring.UserUniforms(material.Fragment))
            { writer.WriteStartObject(); writer.WriteString("name", uniform.Name); writer.WriteString("type", uniform.Type.ToString()); writer.WriteNumber("count", uniform.Type == ShaderValueType.Bool ? 1 : Components(uniform.Type)); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("textures"); foreach (var texture in MaterialShaderAuthoring.TextureResources(material.Fragment))
            { writer.WriteStartObject(); writer.WriteString("name", texture.Name); writer.WriteString("semantic", texture.Semantic.ToString()); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("fields"); foreach (var field in MaterialShaderAuthoring.FieldResources(material.Fragment)) writer.WriteStringValue(field.Name); writer.WriteEndArray();
            if (RenderShadowSampling.RequiresShadow(material.Fragment))
            {
                writer.WriteStartArray("shadows"); foreach (var shadow in MaterialShaderAuthoring.ShadowResources(material.Fragment))
                { writer.WriteStartObject(); writer.WriteString("name", shadow.Name); writer.WriteString("kind", shadow.Kind); writer.WriteEndObject(); }
                writer.WriteEndArray(); writer.WriteNumber("shadowUniformByteCount", RenderShadowSampling.ParameterBytes(material.Fragment));
            }
            if (plan.InspectGBuffer() is not null&&!MaterialShaderAuthoring.IsStraightAlpha(material.Fragment))
            {
                writer.WritePropertyName("artifact"); WebGpuGBufferShader.WriteArtifact(writer, result, receipt, vertex, vertexReceipt);
                if(products.TryGetValue(material.Id+":masked-shadow",out var maskedShadow)){writer.WritePropertyName("maskedShadowArtifact");WebGpuGBufferShader.WriteArtifact(writer,maskedShadow.Result,maskedShadow.Receipt);}
                if (plan.InspectGBuffer()!.Layout.UsesSurfaceUv)
                { var full = products[material.Id + ":full"]; writer.WritePropertyName("fullArtifact"); WebGpuGBufferShader.WriteArtifact(writer, full.Result, full.Receipt); }
                if (plan.InspectGBuffer()!.Layout.UsesSurfaceUv && !plan.InspectGBuffer()!.Layout.UsesDeformationMotion)
                { var uv = products[material.Id + ":surface-uv"]; writer.WritePropertyName("surfaceUvArtifact"); WebGpuGBufferShader.WriteArtifact(writer, uv.Result, uv.Receipt); }
                if (plan.InspectGBuffer()!.Layout.UsesDeformationMotion)
                { var auxiliary = products[material.Id + ":auxiliary"]; writer.WritePropertyName("auxiliaryArtifact"); WebGpuGBufferShader.WriteArtifact(writer, auxiliary.Result, auxiliary.Receipt); }
                writer.WriteEndObject(); continue;
            }
            writer.WriteStartObject("artifact"); writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath));
            writer.WriteString("wgslSha256", result.Manifest.WgslSha256); writer.WriteString("entryPoint", result.Manifest.EntryPoint);
            writer.WriteString("vertexWgsl", Path.GetFileName(vertexReceipt.WgslPath)); writer.WriteString("vertexWgslSha256", vertex.Manifest.WgslSha256); writer.WriteString("vertexEntryPoint", vertex.Manifest.EntryPoint);
            writer.WriteStartArray("bindings"); foreach (var binding in result.Manifest.Bindings)
            { writer.WriteStartObject(); writer.WriteNumber("group", binding.Group); writer.WriteNumber("binding", binding.Binding); writer.WriteString("kind", binding.Kind); writer.WriteNumber("minBindingSize", binding.MinBindingSize); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
