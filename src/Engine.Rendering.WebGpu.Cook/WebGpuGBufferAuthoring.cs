using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private static async Task<Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>> CookGBufferMaterials(
        RenderAuthoringPlan plan, WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, CancellationToken token)
    {
        var surface = plan.InspectGBuffer()!; var layout = surface.Layout; bool split = layout.UsesSurfaceUv;
        var products = new Dictionary<string, (WebGpuShaderResult, WebGpuShaderCliReceipt)>(StringComparer.Ordinal);
        var defaultFragment = MaterialShaderAuthoring.SurfaceFragment(); var defaultVertex = MaterialShaderAuthoring.Vertex();
        string vertexSource = WebGpuGBufferShader.RasterSource(defaultFragment, defaultVertex, sources, layout)
            + "\n[shader(\"vertex\")] VertexOutput commonMaterialVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n";
        var vertex = await cooker.CookAsync(new(vertexSource, "commonMaterialVertexMain", ShaderStage.Vertex)
        { BindingAbi = WebGpuGBufferShader.VertexAbi + ":" + layout.ContentSha256 }, token).ConfigureAwait(false);
        if (vertex.Manifest.VertexAttributes.Length != 13 || vertex.Manifest.Stage != "vertex"
            || vertex.Manifest.VertexAttributes.Where((a, i) => a.Location != i).Any())
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_VERTEX_ABI", "The common G-buffer must retain the stock common Surface vertex interface.");
        products.Add(":vertex", (vertex, WebGpuShaderArtifacts.Write(vertex, directory, "gbuffer-vertex-" + vertex.Manifest.CacheKey)));
        foreach (var material in new[] { new RenderAuthoringMaterialProgram(":default", defaultFragment, defaultVertex) }.Concat(plan.InspectMaterialPrograms()))
        {
            string source = split ? WebGpuGBufferShader.SplitRasterSource(material.Fragment, material.Vertex, sources, layout)
                : WebGpuGBufferShader.RasterSource(material.Fragment, material.Vertex, sources, layout);
            var result = await cooker.CookAsync(new(source, split ? WebGpuGBufferShader.BaseFragmentEntry : MaterialShaderAuthoring.GBufferFragmentEntry, ShaderStage.Fragment)
            { BindingAbi = WebGpuGBufferShader.RasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
            ValidateGBufferRaster(result, material.Fragment, split ? WebGpuGBufferShader.BaseFragmentEntry : MaterialShaderAuthoring.GBufferFragmentEntry, false);
            string name = material.Id == ":default" ? "gbuffer-default" : "gbuffer-material-" + material.Id;
            products.Add(material.Id, (result, WebGpuShaderArtifacts.Write(result, directory, name + "-" + result.Manifest.CacheKey)));
            if (split)
            {
                var uv = await cooker.CookAsync(new(source, WebGpuGBufferShader.SurfaceUvFragmentEntry, ShaderStage.Fragment)
                { BindingAbi = WebGpuGBufferShader.SurfaceUvRasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
                ValidateGBufferRaster(uv, material.Fragment, WebGpuGBufferShader.SurfaceUvFragmentEntry, true);
                products.Add(material.Id + ":surface-uv", (uv, WebGpuShaderArtifacts.Write(uv, directory, name + "-surface-uv-" + uv.Manifest.CacheKey)));
            }
        }
        var guidesProgram = WebGpuGBufferShader.GuidesProgram();
        var guides = await WebGpuGBufferShader.CookLightingAsync(cooker, guidesProgram, layout, true, token).ConfigureAwait(false);
        WebGpuGBufferShader.ValidateLighting(guides, guidesProgram, layout);
        products.Add(":guides", (guides, WebGpuShaderArtifacts.Write(guides, directory, "gbuffer-guides-" + guides.Manifest.CacheKey)));
        if (split)
        {
            var program = WebGpuGBufferShader.SurfaceUvProgram();
            var uv = await WebGpuGBufferShader.CookLightingAsync(cooker, program, layout, token: token, surfaceUv: true).ConfigureAwait(false);
            WebGpuGBufferShader.ValidateLighting(uv, program, layout);
            products.Add(":surface-uv", (uv, WebGpuShaderArtifacts.Write(uv, directory, "gbuffer-surface-uv-" + uv.Manifest.CacheKey)));
        }
        if (plan.InspectLayers().Length > 0)
        {
            var depth = await WebGpuLayerShader.CookDepthAsync(cooker, layout, token).ConfigureAwait(false);
            WebGpuGBufferShader.ValidateLighting(depth, WebGpuLayerShader.DepthProgram(), layout);
            products.Add(":layer-depth", (depth, WebGpuShaderArtifacts.Write(depth, directory, "gbuffer-layer-depth-" + depth.Manifest.CacheKey)));
        }
        return products;
    }

    private static void ValidateGBufferRaster(WebGpuShaderResult result, ShaderProgram fragment, string entryPoint, bool surfaceUv)
    {
        if (result.Manifest.Stage != "fragment" || result.Manifest.EntryPoint != entryPoint)
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Unexpected Surface raster entry.");
        int textures = MaterialShaderAuthoring.TextureResources(fragment).Length;
        foreach (var b in result.Manifest.Bindings)
        {
            bool valid = b.Group switch
            {
                0 => b.Binding == 0 && b.Kind == "uniform-buffer" && b.MinBindingSize == 208,
                1 => b.Binding == 0 && b.Kind == "sampled-texture" || b.Binding == 1 && b.Kind == "sampler",
                2 => b.Binding == 0 && b.Kind == "uniform-buffer" && b.MinBindingSize == MaterialShaderAuthoring.UniformByteCount(fragment)
                    || b.Binding >= 1 && b.Binding <= textures && b.Kind == "sampled-texture",
                3 => surfaceUv && b.Binding == 0 && b.Kind == "sampled-texture" && b.WgslType == "texture_2d<u32>",
                _ => false
            };
            if (!valid) throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Unexpected raster binding " + b.Group + "/" + b.Binding + ".");
        }
        var outputs = result.Manifest.FragmentOutputs;
        bool exactOutputs = surfaceUv ? outputs.Length == 1 && outputs[0].Location == 0 && outputs[0].Format == "float32x2"
            : outputs.Length == 4 && outputs.Select((o, i) => o.Location == i && o.Format == (i == 3 ? "uint32" : "float32x4")).All(valid => valid);
        if (!exactOutputs || surfaceUv && !result.Manifest.Bindings.Any(b => b.Group == 3 && b.Binding == 0))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "The split Surface raster must retain exact projected MRT and current uint Identity.");
    }

    private static void WriteGBufferMetadata(Utf8JsonWriter writer, RenderAuthoringGBufferInspection surface,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products)
    {
        writer.WriteStartObject("gbuffer"); writer.WriteString("id", surface.Id); writer.WriteString("layoutSha256", surface.Layout.ContentSha256);
        writer.WriteString("layoutCanonicalJson", surface.Layout.CanonicalJson); writer.WritePropertyName("layout"); surface.Layout.WriteTo(writer);
        writer.WriteString("guidesResourceId", surface.GuidesResourceId);
        if (surface.Layout.UsesSurfaceUv)
        {
            writer.WriteString("rasterAbi", WebGpuGBufferShader.SplitRasterAbi);
            writer.WriteString("surfaceUvResourceId", surface.SurfaceUvResourceId);
            foreach (var (name, key) in new[] { ("surfaceUvArtifact", ":surface-uv"), ("defaultSurfaceUvArtifact", ":default:surface-uv") })
            { writer.WritePropertyName(name); var product = products[key]; WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt); }
        }
        foreach (var (name, key) in new[] { ("vertexArtifact", ":vertex"), ("defaultArtifact", ":default"), ("guidesArtifact", ":guides") })
        {
            writer.WritePropertyName(name); var product = products[key];
            WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt);
        }
        writer.WriteEndObject();
    }
}
