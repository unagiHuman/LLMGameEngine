using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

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
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
