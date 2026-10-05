using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ShaderCacheRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--cache") ||
            !options.TryGetValue("--mode", out var mode) || mode is not ("seed" or "warm" or "repair" or "malformed" or "final")) return 2;
        string output = Path.GetFullPath(options["--output"]), root = Path.GetFullPath(options["--engine-root"]), cache = Path.GetFullPath(options["--cache"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output); var report = new ShaderCacheProbeReport { Mode = mode };
        try
        {
            var shader = new RenderShaderBuilder(); var gain = shader.Uniform("cacheGain", .8f);
            var color = shader.Build("cacheColor", shader.Graph.Scale(shader.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), gain.Expression));
            var material = MaterialShaderAuthoring.SurfaceFragment(); var layout = RenderGBufferLayout.Standard;
            var lighting = new RenderGBufferLightingBuilder(layout);
            var light = lighting.BuildRadiance("cacheLighting", lighting.Graph.Rgb(lighting.Surface.BaseColor));
            string? postKey = null;
            if (mode is "repair" or "malformed")
            {
                // Corrupt only this verification run's generated product. The envelope must reject it.
                using var seed = JsonDocument.Parse(File.ReadAllBytes(options["--seed-report"]));
                string originalKey = seed.RootElement.GetProperty("postKey").GetString()!;
                string entry = Path.Combine(cache, "post-" + originalKey);
                if (mode == "repair")
                {
                    string path = Path.Combine(entry, "post.comp.spv"); byte[] bytes = File.ReadAllBytes(path); bytes[^1] ^= 1; File.WriteAllBytes(path, bytes);
                }
                else
                {
                    string path = Path.Combine(entry, "cache.json");
                    var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(path))!;
                    manifest["files"]![0]!["name"] = null;
                    File.WriteAllText(path, manifest.ToJsonString());
                }
            }
            using (var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), cache))
            {
                var post = cooker.Cook(color); postKey = post.DependencyKey; report.PostKey = postKey; report.Digests["post"] = post.Package.Manifest.CacheKey;
                var surface = cooker.CookMaterial(material, screenData: true); report.Digests["material"] = CacheFilesDigest(surface.Package.ExportFiles());
                var geometry = cooker.CookGBuffer(material, layout); report.Digests["gbuffer"] = CacheFilesDigest(geometry.Package.ExportFiles());
                var illumination = cooker.CookGBufferLighting(light); report.Digests["lighting"] = CacheFilesDigest(illumination.Package.ExportFiles());
                bool cold = mode == "seed", repaired = mode is "repair" or "malformed";
                Check("disk-cook-count", cooker.CookCount == (cold ? 4 : repaired ? 1 : 0), "Only missing or corrupt products compile.");
                Check("disk-compiler-starts", cooker.CompilerStarts == (cold ? 9 : repaired ? 1 : 0), "Actual Stage process starts.");
                Check("disk-one-tool-verification", cooker.CompilerVerifications == 1, "One verified read-locked tool snapshot per opt-in Job.");
                Check("disk-family-hits", cooker.PersistentCacheHits == (cold ? 0 : repaired ? 3 : 4), "Four package families share the opt-in cache.");
                Check("disk-broken-entry", cooker.PersistentCacheRejected == (repaired ? 1 : 0), "Corrupt SPIR-V or malformed envelope is rejected and repaired.");
                var again = cooker.Cook(color.WithParameter(gain, .6f));
                Check("disk-uniform-no-compile", again.CacheHit && cooker.CacheHits == 1 && again.Package.Manifest.CacheKey == report.Digests["post"], "Uniform values reuse validated Shader products.");
                var publicFiles = surface.Package.ExportFiles(); publicFiles["fragment.spv"][^1] ^= 1;
                var materialAgain = cooker.CookMaterial(material, screenData: true);
                Check("disk-owned-isolation", materialAgain.CacheHit && CacheFilesDigest(materialAgain.Package.ExportFiles()) == report.Digests["material"], "Public exported files cannot mutate the accepted cache entry.");
                foreach (var file in new[] { "eng/shader-toolchain.json", ".tools/downloads/slang-2026.19-windows-x86_64.zip", ".tools/slang-2026.19/bin/slangc.exe" })
                {
                    bool denied = false;
                    try { using var writer = new FileStream(Path.Combine(root, file), FileMode.Open, FileAccess.Write, FileShare.ReadWrite); }
                    catch (IOException) { denied = true; }
                    Check("disk-tool-pin-" + Path.GetFileName(file), denied, "Writes are denied while verified bytes belong to the Job; no file bytes were changed.");
                }
                if (mode == "warm")
                {
                    var changed = new RenderShaderBuilder(); var changedGain = changed.Uniform("cacheGain", .8f);
                    var expression = changed.Graph.Scale(changed.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor), changedGain.Expression);
                    var definition = changed.Build("cacheColor", changed.Graph.Add(expression, changed.Graph.Constant(new Vector4(.125f))));
                    int cooks = cooker.CookCount, starts = cooker.CompilerStarts;
                    var replacement = cooker.Cook(definition);
                    Check("disk-expression-invalidates", !replacement.CacheHit && replacement.DependencyKey != postKey && cooker.CookCount == cooks + 1 && cooker.CompilerStarts == starts + 1, "Changing one expression compiles one new product.");
                }
                report.Cooks = cooker.CookCount; report.Starts = cooker.CompilerStarts; report.DiskHits = cooker.PersistentCacheHits;
                report.Verifications = cooker.CompilerVerifications;
                Check("disk-publication", cooker.PersistentCacheWriteFailures == 0, cooker.PersistentCacheLastDiagnostic ?? "Atomic cache publication succeeded.");
            }
            using (var writer = new FileStream(Path.Combine(root, "eng/shader-toolchain.json"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                Check("disk-tool-release", writer.CanWrite, "Dispose releases the tool pin without changing bytes.");
            if (mode != "seed")
            {
                using var seed = JsonDocument.Parse(File.ReadAllBytes(options["--seed-report"]));
                foreach (var pair in report.Digests) Check("disk-owned-bytes-" + pair.Key, seed.RootElement.GetProperty("digests").GetProperty(pair.Key).GetString() == pair.Value, "All owned product bytes match the cold process.");
            }
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, ShaderCacheProbeJson.Default.ShaderCacheProbeReport));
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static string CacheFilesDigest(Dictionary<string, byte[]> files)
    {
        using var bytes = new MemoryStream();
        foreach (var pair in files.OrderBy(p => p.Key, StringComparer.Ordinal)) { bytes.Write(Encoding.UTF8.GetBytes(pair.Key)); bytes.WriteByte(0); bytes.Write(pair.Value); }
        return Hash(bytes.ToArray());
    }
}
internal sealed class ShaderCacheProbeReport
{
    public string Mode { get; set; } = "";
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public int Cooks { get; set; }
    public int Starts { get; set; }
    public int DiskHits { get; set; }
    public int Verifications { get; set; }
    public string PostKey { get; set; } = "";
    public Dictionary<string, string> Digests { get; set; } = new(StringComparer.Ordinal);
    public PipelineCheck[] Checks { get; set; } = [];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ShaderCacheProbeReport))]
internal partial class ShaderCacheProbeJson : JsonSerializerContext;
