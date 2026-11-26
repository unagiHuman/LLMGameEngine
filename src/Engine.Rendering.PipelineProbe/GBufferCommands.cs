using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class ShaderCommands
{
    /// <summary>Bounded standalone Surface Raster tooling. This command neither creates a device nor executes Deferred lighting.</summary>
    private static int RunGBuffer(string[] args)
    {
        string command = args.Length > 0 ? args[0] : "";
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--graph" or "--layout" or "--package" or "--node") || !options.TryAdd(args[i], args[++i])) return 2;
        if (command is not ("build" or "inspect")) return 2;
        bool hasPackage = options.ContainsKey("--package");
        if (command == "build" && (hasPackage || options.ContainsKey("--node") || !options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--graph") || !options.ContainsKey("--layout"))) return 2;
        if (command == "inspect" && (options.ContainsKey("--output") || options.ContainsKey("--engine-root") || hasPackage && (options.ContainsKey("--graph") || options.ContainsKey("--layout")) || !hasPackage && (!options.ContainsKey("--graph") || !options.ContainsKey("--layout")))) return 2;
        try
        {
            RenderGBufferPackage? package = null; ShaderProgram fragment, vertex; RenderGBufferLayout layout;
            if (hasPackage)
            { package = RenderGBufferPackage.Load(options["--package"]); fragment = package.Fragment; vertex = package.Vertex; layout = package.Layout; }
            else
            {
                fragment = ShaderProgram.ParseJson(ReadGraph(options["--graph"])); vertex = MaterialShaderAuthoring.Vertex();
                layout = RenderGBufferLayout.ParseJson(ReadGBufferLayout(options["--layout"]));
                MaterialShaderAuthoring.ValidateGBuffer(fragment, vertex, layout);
                if (command == "build")
                {
                    string output = Path.GetFullPath(options["--output"]);
                    if (Directory.Exists(output) || File.Exists(output)) throw new RenderContractException("SHADER_OUTPUT_EXISTS");
                    package = ShaderDevelopmentCooker.CookGBufferToDirectory(fragment, layout, options["--engine-root"], output);
                }
            }
            WriteGBufferResult(command, package, fragment, vertex, layout, options); return 0;
        }
        catch (Exception error) when (error is ShaderBuildException or RenderContractException or IOException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or OverflowException)
        {
            using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("status", "failed"); writer.WriteString("command", "gbuffer " + command);
                var diagnostic = RenderingAuthoringDiagnostics.FromException(error, subject: options.GetValueOrDefault("--package") ?? options.GetValueOrDefault("--graph"));
                writer.WriteString("failure", diagnostic.Code); writer.WriteStartArray("diagnostics"); RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic); writer.WriteEndArray();
                writer.WriteStartArray("authoringDiagnostics"); RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic); writer.WriteEndArray(); writer.WriteEndObject();
            }
            Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return 1;
        }
    }
    private static string ReadGBufferLayout(string path)
    {
        var file = new FileInfo(path); if (!file.Exists || file.Length is <= 0 or > 65536) throw new RenderContractException("GBUFFER_JSON_SIZE");
        return File.ReadAllText(file.FullName);
    }
    private static void WriteGBufferResult(string command, RenderGBufferPackage? package, ShaderProgram fragment, ShaderProgram vertex,
        RenderGBufferLayout layout, Dictionary<string, string> options)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("status", "passed"); writer.WriteString("command", "gbuffer " + command);
            writer.WriteString("packagePath", package?.PackagePath); writer.WriteString("outputDirectory", options.GetValueOrDefault("--output"));
            writer.WriteString("irSha256", fragment.IrSha256); writer.WriteString("vertexIrSha256", vertex.IrSha256); writer.WriteString("layoutSha256", layout.ContentSha256);
            writer.WriteString("bindingAbi", MaterialShaderAuthoring.AbiFor(fragment)); writer.WriteString("cacheKey", package?.Manifest.CacheKey);
            writer.WriteBoolean("deviceQueried", false); writer.WriteString("gpuStatus", "unverified-by-cli");
            writer.WriteString("scope", "Owned lighting-free opaque Surface Raster product. Deferred lighting, ColorPlan/DPV/Console integration and actual device compatibility are separate.");
            writer.WritePropertyName("layout"); layout.WriteTo(writer);
            writer.WriteStartArray("fields");
            foreach (var channel in GBufferLayoutChannels(layout))
            {
                var location = layout.Find(channel); writer.WriteStartObject(); writer.WriteString("channel", channel.ToString()); writer.WriteString("meaning", RenderGBufferLayout.Meaning(channel));
                writer.WriteString("surfaceAttribute", GBufferFieldAttribute(channel));
                writer.WriteString("storageOperation", channel is RenderGBufferChannel.NormalX or RenderGBufferChannel.NormalY or RenderGBufferChannel.NormalZ ? "normalize-after-surface-validation" : channel == RenderGBufferChannel.Coverage ? "constant-one-for-valid-opaque-fragment" : "identity");
                writer.WriteString("attachmentId", layout.Attachments[location.Attachment].Id); writer.WriteNumber("location", location.Attachment); writer.WriteNumber("component", location.Component);
                int? node = GBufferFieldNode(fragment.SurfaceOutputs!, channel);
                if (node is int n) writer.WriteNumber("nodeId", n); else writer.WriteNull("nodeId"); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("products");
            foreach (var product in package?.Manifest.Products ?? [])
            { writer.WriteStartObject(); writer.WriteString("name", product.Name); writer.WriteString("entry", product.Entry); writer.WriteString("stage", product.Stage); writer.WriteString("binarySha256", product.BinarySha256); writer.WriteString("reflectionSha256", product.ReflectionSha256); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartObject("limits"); writer.WriteNumber("colorAttachments", RenderGBufferLayout.MaximumAttachments); writer.WriteNumber("requiredFloatChannels", 12);
            writer.WriteNumber("objectIdAdditionalAttachments", 1); writer.WriteNumber("sampleCount", 1); writer.WriteNumber("mipCount", 1); writer.WriteNumber("arrayLayers", 1);
            writer.WriteNumber("userUniforms", MaterialProgramBinding.MaximumUniforms); writer.WriteNumber("textures", MaterialProgramBinding.MaximumTextures); writer.WriteNumber("readbackBudgetBytes", 4 * 1024 * 1024);
            writer.WriteNumber("standard1080pLogicalBytesWithD32", RenderGBufferLayout.Standard.LogicalBytes(1920, 1080)); writer.WriteBoolean("actualFormatAndMemoryQueryRequired", true); writer.WriteEndObject();
            writer.WriteStartArray("unsupported"); foreach (string item in new[] { "non-identity vertex", "nonopaque Surface", "per-material LightingRadiance", "sceneLights/Cube/Shadow in attributes", "arbitrary format/raster state", "screen lighting consumer", "ColorPlan/DPV/Console integration" }) writer.WriteStringValue(item); writer.WriteEndArray();
            writer.WriteString("documentation", "spec/deferred-gbuffer-v1.md");
            var inspection = Inspect(fragment, options, package?.PackagePath ?? options.GetValueOrDefault("--graph", ""));
            writer.WritePropertyName("shader"); JsonSerializer.Serialize(writer, inspection, ShaderCommandJson.Default.ShaderInspection);
            var maps = package?.SourceMap ?? MaterialShaderAuthoring.SourceMap(fragment, vertex);
            var fieldNodes = Enum.GetValues<RenderGBufferChannel>().Select(c => GBufferFieldNode(fragment.SurfaceOutputs!, c)).Where(n => n.HasValue).Select(n => n!.Value);
            var selectedNodes = inspection.Nodes.Select(n => n.Id).Concat(fieldNodes).ToHashSet();
            var selectedMaps = maps.Where(m => m.Stage == ShaderStage.Fragment && m.NodeId is int n && selectedNodes.Contains(n)).Take(32).ToArray();
            writer.WriteNumber("sourceMapTotalCount", maps.Length); writer.WriteNumber("sourceMapOmittedCount", maps.Length - selectedMaps.Length); writer.WriteStartArray("sourceMap");
            foreach (var map in selectedMaps)
            {
                writer.WriteStartObject(); writer.WriteString("stage", map.Stage.ToString()); writer.WriteNumber("generatedLineStart", map.GeneratedLineStart); writer.WriteNumber("generatedLineEnd", map.GeneratedLineEnd);
                if (map.NodeId is int nodeId) writer.WriteNumber("nodeId", nodeId); else writer.WriteNull("nodeId");
                writer.WriteStartObject("source"); writer.WriteString("file", map.Source.File); writer.WriteNumber("line", map.Source.Line); writer.WriteNumber("column", map.Source.Column); writer.WriteString("symbol", map.Source.Symbol); writer.WriteEndObject(); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("diagnostics"); writer.WriteEndArray(); writer.WriteStartArray("authoringDiagnostics"); writer.WriteEndArray(); writer.WriteEndObject();
        }
        if (stream.Length >= 32768) throw new RenderContractException("GBUFFER_CLI_CONTEXT_SIZE");
        Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
    }
    private static IEnumerable<RenderGBufferChannel> GBufferLayoutChannels(RenderGBufferLayout layout) =>
        layout.Attachments.SelectMany(attachment => attachment.Channels)
            .Where(channel => channel != RenderGBufferChannel.Zero).Order();

    private static int? GBufferFieldNode(ShaderSurfaceOutputs surface, RenderGBufferChannel channel) => channel switch
    {
        RenderGBufferChannel.BaseColorR or RenderGBufferChannel.BaseColorG or RenderGBufferChannel.BaseColorB => surface.BaseColor,
        RenderGBufferChannel.Metallic => surface.Metallic,
        RenderGBufferChannel.NormalX or RenderGBufferChannel.NormalY or RenderGBufferChannel.NormalZ => surface.Normal,
        RenderGBufferChannel.Roughness => surface.Roughness,
        RenderGBufferChannel.EmissionR or RenderGBufferChannel.EmissionG or RenderGBufferChannel.EmissionB => surface.Emission,
        _ => null
    };
    private static string GBufferFieldAttribute(RenderGBufferChannel channel) => channel switch
    {
        RenderGBufferChannel.BaseColorR or RenderGBufferChannel.BaseColorG or RenderGBufferChannel.BaseColorB => "BaseColor",
        RenderGBufferChannel.Metallic => "Metallic",
        RenderGBufferChannel.NormalX or RenderGBufferChannel.NormalY or RenderGBufferChannel.NormalZ => "Normal",
        RenderGBufferChannel.Roughness => "Roughness",
        RenderGBufferChannel.EmissionR or RenderGBufferChannel.EmissionG or RenderGBufferChannel.EmissionB => "Emission",
        RenderGBufferChannel.Coverage => "producer-Coverage",
        RenderGBufferChannel.SurfaceUvX or RenderGBufferChannel.SurfaceUvY => "raster-SurfaceUv",
        RenderGBufferChannel.PreviousWorldX or RenderGBufferChannel.PreviousWorldY or RenderGBufferChannel.PreviousWorldZ => "raster-PreviousWorldPosition",
        RenderGBufferChannel.DeformationValid => "raster-DeformationValid",
        _ => throw new RenderContractException("GBUFFER_CHANNEL_TYPE")
    };
}
