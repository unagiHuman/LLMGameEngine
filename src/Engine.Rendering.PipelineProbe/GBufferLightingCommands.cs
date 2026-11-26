using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class ShaderCommands
{
    /// <summary>Standalone dedicated lighting Cook and bounded inspection. GPU execution and device verification belong to the owning renderer.</summary>
    private static int RunGBufferLighting(string[] args)
    {
        string command = args.Length > 0 ? args[0] : ""; var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--graph" or "--layout" or "--package" or "--node") || !options.TryAdd(args[i], args[++i])) return 2;
        if (command is not ("build" or "inspect")) return 2; bool hasPackage = options.ContainsKey("--package");
        if (command == "build" && (hasPackage || options.ContainsKey("--node") || !options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--graph") || !options.ContainsKey("--layout"))) return 2;
        if (command == "inspect" && (options.ContainsKey("--output") || options.ContainsKey("--engine-root") || hasPackage && (options.ContainsKey("--graph") || options.ContainsKey("--layout")) || !hasPackage && (!options.ContainsKey("--graph") || !options.ContainsKey("--layout")))) return 2;
        try
        {
            RenderGBufferLightingPackage? package = null; ShaderProgram program; RenderGBufferLayout layout;
            if (hasPackage) { package = RenderGBufferLightingPackage.Load(options["--package"]); program = package.Program; layout = package.Layout; }
            else
            {
                program = ShaderProgram.ParseJson(ReadGraph(options["--graph"])); layout = RenderGBufferLayout.ParseJson(ReadGBufferLayout(options["--layout"]));
                GBufferLightingShaderAuthoring.Validate(program, layout);
                if (command == "build")
                {
                    string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) throw new RenderContractException("SHADER_OUTPUT_EXISTS");
                    package = ShaderDevelopmentCooker.CookGBufferLightingToDirectory(program, layout, options["--engine-root"], output);
                }
            }
            WriteGBufferLightingResult(command, package, program, layout, options); return 0;
        }
        catch (Exception error) when (error is ShaderBuildException or RenderContractException or IOException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or OverflowException)
        {
            string? subject = options.GetValueOrDefault("--package") ?? options.GetValueOrDefault("--graph"); if (subject is { Length: > 2048 }) subject = subject[..2048];
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, subject: subject);
            // The shared adapter permits richer contexts. Bound this command even when escaping expands Unicode or control characters.
            string? Short(string? value, int limit)
            { if(value is null||value.Length<=limit)return value; if(char.IsHighSurrogate(value[limit-1])&&char.IsLowSurrogate(value[limit]))limit--; return value[..limit]; }
            diagnostic = diagnostic with { Message = Short(diagnostic.Message, 768)!, Subject = Short(diagnostic.Subject, 128), Expected = Short(diagnostic.Expected, 128), Actual = Short(diagnostic.Actual, 128), Hint = Short(diagnostic.Hint, 512), Source = diagnostic.Source is {} origin ? new(Short(origin.File, 128)!, origin.Line, origin.Column, Short(origin.Symbol, 128)!) : null };
            using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("status", "failed"); writer.WriteString("command", "gbuffer-lighting " + command);
                writer.WriteString("failure", diagnostic.Code); writer.WriteStartArray("diagnostics"); RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic); writer.WriteEndArray();
                writer.WriteStartArray("authoringDiagnostics"); RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic); writer.WriteEndArray(); writer.WriteEndObject();
            }
            Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return 1;
        }
    }
    private static void WriteGBufferLightingResult(string command, RenderGBufferLightingPackage? package, ShaderProgram program, RenderGBufferLayout layout, Dictionary<string, string> options)
    {
        var inspection = Inspect(program, options, package?.PackagePath ?? options.GetValueOrDefault("--graph", "")); var generated = GBufferLightingShaderAuthoring.Generate(program);
        if (!generated.Success) throw new ShaderBuildException(generated.Diagnostics.First());
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("status", "passed"); writer.WriteString("command", "gbuffer-lighting " + command);
            writer.WriteString("packagePath", package?.PackagePath); writer.WriteString("outputDirectory", options.GetValueOrDefault("--output")); writer.WriteString("irSha256", program.IrSha256);
            writer.WriteNumber("irSchemaVersion", program.IrSchemaVersion); writer.WriteString("layoutSha256", layout.ContentSha256); writer.WriteString("bindingAbi", GBufferLightingShaderAuthoring.BindingAbi); writer.WriteString("cacheKey", package?.Manifest.CacheKey);
            writer.WriteBoolean("deviceQueried", false); writer.WriteString("gpuStatus", "unverified-by-cli"); writer.WriteString("scope", "Owned same-pixel opaque Surface lighting in Compute; captured View and actual resources are supplied by the renderer. ColorPlan/Post/DPV/Console integration is separate.");
            writer.WriteString("outputMeaning", "finite-nonnegative-linear-hdr-rgb-with-alpha-one-before-exposure"); writer.WriteString("emissionPolicy", "authored-output-is-used-as-is; BuildRadiance optionally adds emission exactly once");
            writer.WriteString("backgroundPolicy", "all planes clear zero, ID zero, Coverage zero and Depth one skip graph evaluation and return black/alpha one");
            writer.WritePropertyName("layout"); layout.WriteTo(writer); writer.WriteStartArray("fields");
            var nodes = program.Nodes; var fieldNodes = new HashSet<int>();
            foreach (var channel in GBufferLayoutChannels(layout))
            {
                string? input = channel switch
                {
                    RenderGBufferChannel.BaseColorR or RenderGBufferChannel.BaseColorG or RenderGBufferChannel.BaseColorB => "gbufferBaseColor",
                    RenderGBufferChannel.Metallic => "gbufferMetallic",
                    RenderGBufferChannel.Roughness => "gbufferRoughness",
                    RenderGBufferChannel.NormalX or RenderGBufferChannel.NormalY or RenderGBufferChannel.NormalZ => "gbufferNormal",
                    RenderGBufferChannel.EmissionR or RenderGBufferChannel.EmissionG or RenderGBufferChannel.EmissionB => "gbufferEmission",
                    RenderGBufferChannel.Coverage => "gbufferCoverage",
                    RenderGBufferChannel.SurfaceUvX or RenderGBufferChannel.SurfaceUvY => "gbufferSurfaceUv",
                    _ => null
                };
                var node = input is null ? null : nodes.SingleOrDefault(n => n.Operation == "Input" && n.Name == input);
                var location = layout.Find(channel);
                writer.WriteStartObject(); writer.WriteString("channel", channel.ToString()); writer.WriteString("meaning", RenderGBufferLayout.Meaning(channel)); writer.WriteString("input", input);
                writer.WriteString("attachmentId", layout.Attachments[location.Attachment].Id); writer.WriteNumber("location", location.Attachment); writer.WriteNumber("component", location.Component);
                if (node is not null) { writer.WriteNumber("nodeId", node.Id); fieldNodes.Add(node.Id); } else writer.WriteNull("nodeId"); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("capturedViewInputs"); foreach (string name in new[] { "worldPosition", "worldViewDirection", "gbufferDepth", "gbufferIdentity", "uv" }) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteString("identityMeaning", "exact uint ObjectId exposed as float2(low16,high16), without lossy uint-to-float conversion");
            writer.WriteStartArray("products"); foreach (var product in package?.Manifest.Products ?? [])
            { writer.WriteStartObject(); writer.WriteString("name", product.Name); writer.WriteString("entry", product.Entry); writer.WriteString("stage", product.Stage); writer.WriteString("nativeEntry", "main"); writer.WriteString("binarySha256", product.BinarySha256); writer.WriteString("reflectionSha256", product.ReflectionSha256); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartObject("limits"); writer.WriteNumber("gBuffers", 1); writer.WriteNumber("colorPlanes", RenderGBufferLayout.MaximumAttachments); writer.WriteNumber("userUniforms", MaterialProgramBinding.MaximumUniforms); writer.WriteNumber("cubes", MaterialProgramBinding.MaximumTextures); writer.WriteNumber("lights", RenderLighting.MaximumLights); writer.WriteNumber("directionalShadowMaps", RenderDirectionalShadow.MaximumMaps); writer.WriteNumber("viewBytes", GBufferLightingShaderAuthoring.ViewBytes); writer.WriteNumber("uniformBytes", MaterialProgramBinding.UniformBytes); writer.WriteNumber("pushConstantBytes", GBufferLightingShaderAuthoring.PushConstantBytes); writer.WriteNumber("jsonBytesExclusive", 32768); writer.WriteBoolean("samePixelLoadOnly", true); writer.WriteBoolean("actualDeviceQueryRequired", true); writer.WriteEndObject();
            writer.WriteStartArray("unsupported"); foreach (string item in new[] { "2D material textures", "arbitrary UV/filter/LOD G-buffer sampling", "Fragment-only Native functions", "unmarked Compute/Color ABI", "multiple Views/MSAA", "ColorPlan/Post/DPV/Console integration" }) writer.WriteStringValue(item); writer.WriteEndArray();
            writer.WriteString("documentation", "spec/deferred-lighting-v1.md"); writer.WritePropertyName("shader"); JsonSerializer.Serialize(writer, inspection, ShaderCommandJson.Default.ShaderInspection);
            var maps = package?.SourceMap ?? generated.SourceMap; var selected = inspection.Nodes.Select(n => n.Id).Concat(fieldNodes).ToHashSet(); var chosen = maps.Where(m => m.NodeId is int n && selected.Contains(n)).Take(32).ToArray();
            writer.WriteNumber("sourceMapTotalCount", maps.Length); writer.WriteNumber("sourceMapOmittedCount", maps.Length - chosen.Length); writer.WriteStartArray("sourceMap"); foreach (var map in chosen)
            { writer.WriteStartObject(); writer.WriteString("stage", "Compute"); writer.WriteNumber("generatedLineStart", map.GeneratedLineStart); writer.WriteNumber("generatedLineEnd", map.GeneratedLineEnd); if (map.NodeId is int node) writer.WriteNumber("nodeId", node); else writer.WriteNull("nodeId"); writer.WriteStartObject("source"); writer.WriteString("file", map.Source.File); writer.WriteNumber("line", map.Source.Line); writer.WriteNumber("column", map.Source.Column); writer.WriteString("symbol", map.Source.Symbol); writer.WriteEndObject(); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartArray("diagnostics"); writer.WriteEndArray(); writer.WriteStartArray("authoringDiagnostics"); writer.WriteEndArray(); writer.WriteEndObject();
        }
        if (stream.Length >= 32768) throw new RenderContractException("GBUFFER_LIGHTING_CLI_CONTEXT_SIZE"); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
    }
}
