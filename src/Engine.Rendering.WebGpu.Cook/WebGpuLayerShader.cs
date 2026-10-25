using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuLayerRasterProjectionProgram(string Id, string SharedFragmentSha256,
    string SharedVertexSha256, string PrimaryBaseWgslSha256, string? PrimaryFullWgslSha256, string TargetBaseWgslSha256);

/// <summary>Cook provenance for the common opaque planes; this is not a security signature.</summary>
internal static class WebGpuLayerRasterProjection
{
    internal const string Abi = "engine-webgpu-layer-raster-projection-v1";
    internal static bool Supports(RenderGBufferLayout primary, RenderGBufferLayout target)
        => target.ContentSha256 == RenderGBufferLayout.StandardHalf.ContentSha256
            && (primary.ContentSha256 == RenderGBufferLayout.StandardHalf.ContentSha256
                || primary.ContentSha256 == RenderGBufferLayout.StandardHalfWithSurfaceUv.ContentSha256
                || primary.ContentSha256 == RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation.ContentSha256);
    internal static string? Create(RenderGBufferLayout primary, RenderGBufferLayout target, string authorPlanSha256,
        string primaryVertexWgslSha256, string targetVertexWgslSha256, IEnumerable<WebGpuLayerRasterProjectionProgram> programs)
    {
        if (!Supports(primary, target)) return null;
        var rows = programs.OrderBy(p => p.Id == ":default" ? 0 : 1).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray();
        if (rows.Length == 0 || rows[0].Id != ":default" || rows.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != rows.Length
            || rows.Skip(1).Any(p => p.Id.Length is < 1 or > 48 || p.Id.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-'))))
            throw new WebGpuShaderCookException("WEBGPU_LAYER_RASTER_PROJECTION", "Projection requires one stock default and unique owned material IDs.");
        static bool Hash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        if (!Hash(authorPlanSha256) || !Hash(primaryVertexWgslSha256) || !Hash(targetVertexWgslSha256)
            || rows.Any(p => !Hash(p.SharedFragmentSha256) || !Hash(p.SharedVertexSha256) || !Hash(p.PrimaryBaseWgslSha256)
                || !Hash(p.TargetBaseWgslSha256) || (primary.UsesSurfaceUv ? !Hash(p.PrimaryFullWgslSha256) : p.PrimaryFullWgslSha256 is not null)))
            throw new WebGpuShaderCookException("WEBGPU_LAYER_RASTER_PROJECTION", "Projection hashes must name the exact existing shader products and author inputs.");
        using var payloadBytes = new MemoryStream();
        using (var payload = new Utf8JsonWriter(payloadBytes))
        {
            payload.WriteStartObject();
            payload.WriteNumber("schemaVersion", 1); payload.WriteString("abi", Abi);
            payload.WriteString("authorPlanSha256", authorPlanSha256);
            payload.WriteString("primaryLayoutSha256", primary.ContentSha256); payload.WriteString("targetLayoutSha256", target.ContentSha256);
            payload.WriteString("primaryVertexWgslSha256", primaryVertexWgslSha256); payload.WriteString("targetVertexWgslSha256", targetVertexWgslSha256);
            payload.WriteStartArray("planeMappings"); payload.WriteNumberValue(0); payload.WriteNumberValue(1); payload.WriteNumberValue(2); payload.WriteEndArray();
            payload.WriteBoolean("copyObjectIds", true); payload.WriteStartArray("programs");
            foreach (var row in rows)
            {
                payload.WriteStartObject(); payload.WriteString("id", row.Id);
                payload.WriteString("sharedFragmentSha256", row.SharedFragmentSha256); payload.WriteString("sharedVertexSha256", row.SharedVertexSha256);
                payload.WriteString("primaryBaseWgslSha256", row.PrimaryBaseWgslSha256);
                if (row.PrimaryFullWgslSha256 is null) payload.WriteNull("primaryFullWgslSha256"); else payload.WriteString("primaryFullWgslSha256", row.PrimaryFullWgslSha256);
                payload.WriteString("targetBaseWgslSha256", row.TargetBaseWgslSha256); payload.WriteEndObject();
            }
            payload.WriteEndArray(); payload.WriteEndObject();
        }
        string canonical = Encoding.UTF8.GetString(payloadBytes.ToArray());
        string proof = WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(Abi + "\n" + canonical));
        // All payload strings are restricted ASCII IDs or lowercase hashes, so the fixed
        // writer order also reproduces exactly with JSON.stringify in the browser.
        return canonical[..^1] + ",\"proofSha256\":\"" + proof + "\"}";
    }
}

/// <summary>Shared guarded same-view Layer depth extraction. The full inherited Surface layout is validated before storing depth.</summary>
public static class WebGpuLayerShader
{
    public const string DepthAbi = "engine-webgpu-gbuffer-layer-depth-v1";
    public static ShaderProgram DepthProgram()
    {
        var graph = new ShaderGraphBuilder(); var pixel = graph.CurrentPixel(graph.GBufferSurface());
        graph.RegisterNative(new("commonLayerDepth", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float)], "float4(value,0,0,0)", [ShaderStage.Compute], []));
        return graph.Build("commonLayerDepthReader", graph.Call<ShaderFloat4>("commonLayerDepth", null, ShaderValue.From(pixel.Depth)));
    }
    public static string DepthSource(ShaderProgram program, RenderGBufferLayout layout, ShaderBuildResult generated)
    {
        string wrapped = GBufferLightingShaderAuthoring.Wrap(program, layout, generated), prefix = generated.GeneratedSource + Environment.NewLine;
        if (!wrapped.StartsWith(prefix, StringComparison.Ordinal)) throw new WebGpuShaderCookException("WEBGPU_LAYER_DEPTH_ABI", "Shared typed function must remain the exact source-map prefix.");
        string suffix = wrapped[prefix.Length..];
        const string background = "_engineGBufferStore(index,float4(0));return;";
        if (suffix.Split(background, StringSplitOptions.None).Length != 2)
            throw new WebGpuShaderCookException("WEBGPU_LAYER_DEPTH_ABI", "The numeric reader must have exactly one shared clear-background exit.");
        return prefix + suffix.Replace(background, "_engineGBufferStore(index,float4(1,0,0,0));return;", StringComparison.Ordinal);
    }
    public static Task<WebGpuShaderResult> CookDepthAsync(WebGpuShaderCooker cooker, RenderGBufferLayout layout, CancellationToken token = default)
    {
        var program = DepthProgram(); var generated = GBufferLightingShaderAuthoring.Generate(program);
        if (!generated.Success) throw new WebGpuShaderCookException("WEBGPU_LAYER_DEPTH_IR", string.Join("; ", generated.Diagnostics.Select(d => d.Code)));
        return cooker.CookGeneratedAsync(new(DepthSource(program, layout, generated), GBufferLightingShaderAuthoring.EntryPoint, ShaderStage.Compute)
        {
            SourceName = "common-gbuffer-layer-depth.slang",
            BindingAbi = DepthAbi + ":" + layout.ContentSha256 + ":" + GBufferLightingShaderAuthoring.AbiFor(program)
        }, generated.SourceMap, token);
    }
}

public static partial class WebGpuRenderAuthoring
{
    private static void WriteLayerMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials)
    {
        if (plan.InspectLayers().Length == 0) return;
        writer.WriteStartArray("layers");
        foreach (var layer in plan.InspectLayers())
        {
            writer.WriteStartObject(); writer.WriteString("id", layer.Id); writer.WriteString("sourceGBuffer", layer.SourceGBuffer);
            writer.WriteStartObject("selection"); writer.WriteString("mode", layer.Selection.Mode.ToString()); writer.WriteStartArray("objectIds");
            foreach (uint id in layer.Selection.ObjectIds) writer.WriteNumberValue(id);
            writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteString("colorResource", layer.ColorResourceId); writer.WriteString("depthResource", layer.DepthResourceId);
            writer.WritePropertyName("depthArtifact"); var prefix = layer.Layout is null ? "" : ":layer-" + layer.Id + ":"; var product = materials[prefix + ":layer-depth"];
            WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt, outputChannels: 4);
            if (layer.Layout is { } layout)
            {
                writer.WritePropertyName("layout"); layout.WriteTo(writer);
                var own = materials.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(p => p.Key[prefix.Length..], p => p.Value, StringComparer.Ordinal);
                WriteGBufferMetadata(writer, new RenderAuthoringGBufferInspection(layer.Id, layout), own);
                // Selected materials retain their own layout-specific shader products.
                writer.WriteStartArray("materialPrograms");
                foreach (var material in plan.InspectMaterialPrograms())
                {
                    writer.WriteStartObject(); writer.WriteString("id", material.Id);
                    foreach (var (name, key) in new[] { ("artifact", material.Id), ("surfaceUvArtifact", material.Id + ":surface-uv"), ("deformationArtifact", material.Id + ":deformation"), ("auxiliaryArtifact", material.Id + ":auxiliary"), ("fullArtifact", material.Id + ":full") })
                    {
                        if (!own.TryGetValue(key, out var p)) continue;
                        writer.WritePropertyName(name); WebGpuGBufferShader.WriteArtifact(writer, p.Result, p.Receipt);
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            WriteLayerRasterProjectionMetadata(writer, plan, layer, materials);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteLayerRasterProjectionMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan,
        RenderAuthoringLayerInspection layer, Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials)
    {
        var primary = plan.InspectGBuffer();
        if (primary is null) return;
        var target = layer.Layout ?? primary.Layout;
        if (!WebGpuLayerRasterProjection.Supports(primary.Layout, target)) return;
        string prefix = layer.Layout is null ? "" : ":layer-" + layer.Id + ":";
        string Artifact(string key) => materials.TryGetValue(key, out var product) ? product.Result.Manifest.WgslSha256
            : throw new WebGpuShaderCookException("WEBGPU_LAYER_RASTER_PROJECTION", "The projection must refer to an existing cooked artifact: " + key);
        string? Full(string key) => primary.Layout.UsesSurfaceUv ? Artifact(key + ":full") : null;
        var rows = new List<WebGpuLayerRasterProjectionProgram>
        {
            new(":default", MaterialShaderAuthoring.SurfaceFragment().IrSha256, MaterialShaderAuthoring.Vertex().IrSha256,
                Artifact(":default"), Full(":default"), Artifact(prefix + ":default"))
        };
        // Main and selected products were cooked from this same immutable plan and its
        // material inputs; bind that generation fact to each layout-specific WGSL hash.
        foreach (var material in plan.InspectMaterialPrograms())
            rows.Add(new(material.Id, material.Fragment.IrSha256, material.Vertex.IrSha256,
                Artifact(material.Id), Full(material.Id), Artifact(prefix + material.Id)));
        string? receipt = WebGpuLayerRasterProjection.Create(primary.Layout, target,
            WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(plan.CanonicalJson)), Artifact(":vertex"), Artifact(prefix + ":vertex"), rows);
        if (receipt is not null) { writer.WritePropertyName("rasterProjection"); writer.WriteRawValue(receipt); }
    }
}
