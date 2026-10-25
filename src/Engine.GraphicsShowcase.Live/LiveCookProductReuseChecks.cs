using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Focused CPU checks using one ordinary verified product from each family.
/// The cooker root contains fixed wrappers only, so a cache miss cannot start a compiler.</summary>
internal static class LiveCookProductReuseChecks
{
    internal static int Run(string directory, string fixtureCacheDirectory)
    {
        directory = Path.GetFullPath(directory); fixtureCacheDirectory = Path.GetFullPath(fixtureCacheDirectory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var checks = new List<string>(); string? failure = null;
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_COOK_REUSE_CHECK: " + name); checks.Add(name); }
        bool Reject(Action action, string code)
        { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
        try
        {
            string Find(string family) => Path.Combine(Directory.EnumerateDirectories(fixtureCacheDirectory, family + "-*")
                .Order(StringComparer.Ordinal).First(), "package.json");
            var post = PostShaderPackage.Load(Find("post"));
            var material = MaterialShaderPackage.Load(Find("material"));
            var gbuffer = RenderGBufferPackage.Load(Find("gbuffer"));
            var lighting = RenderGBufferLightingPackage.Load(Find("gbuffer-lighting"));
            object[] fixtures = [post, material, gbuffer, lighting];
            string[] families = ["post", "material", "gbuffer", "gbuffer-lighting"];
            string[] cacheFields = ["postCache", "materialCache", "gBufferCache", "gBufferLightingCache"];
            string noToolchain = Path.Combine(directory, "no-toolchain");
            var wrapperFiles = material.ExportFiles();
            void Wrapper(string relative, string file)
            {
                string path = Path.Combine(noToolchain, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, wrapperFiles[file]);
            }
            Wrapper("assets/shaders/w66-forward/forward.slang", "fixed-forward.slang");
            Wrapper("assets/shaders/pipeline/hdr.slang", "fixed-hdr.slang");
            Func<ShaderDevelopmentCooker, object>[] cook = [
                c => c.Cook(post.Program, ComputeShaderAuthoring.IsBindingAbi(post.Manifest.BindingAbi)
                    ? RenderShaderKind.Compute : post.Manifest.BindingAbi == PostShaderPackage.Abi ? RenderShaderKind.Post : RenderShaderKind.Color,
                    packedBuffers: ComputeShaderAuthoring.UsesPackedBuffers(post.Manifest.BindingAbi)).Package,
                c => c.CookMaterial(material.Fragment, material.Vertex, screenData: material.HasScreenData).Package,
                c => c.CookGBuffer(gbuffer.Fragment, gbuffer.Layout, gbuffer.Vertex).Package,
                c => c.CookGBufferLighting(lighting.Program, lighting.Layout).Package];
            using var source = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "source"));
            string[] keys = [
                Key(source, post.Manifest.IrSha256, post.Manifest.SourceSha256, post.Manifest.BindingAbi, ""),
                Key(source, material.Manifest.FragmentIrSha256, material.Manifest.SourceSha256, material.Manifest.BindingAbi,
                    material.Manifest.VertexIrSha256 + (material.HasScreenData ? "\nscreen-data-v1" : "")),
                Key(source, gbuffer.Manifest.FragmentIrSha256, gbuffer.Manifest.SourceSha256, gbuffer.Manifest.BindingAbi,
                    gbuffer.Manifest.VertexIrSha256 + "\ngbuffer-v1\n" + gbuffer.Layout.ContentSha256),
                Key(source, lighting.Manifest.ProgramIrSha256, lighting.Manifest.SourceSha256, lighting.Manifest.BindingAbi,
                    "gbuffer-lighting-v1\n" + lighting.Layout.ContentSha256)];
            for (int i = 0; i < fixtures.Length; i++)
            {
                // Cold filesystem provenance must not be replaced by a portable receipt.
                Retain(source, families[i], keys[i], fixtures[i], Export(fixtures[i]));
                Cache(source, cacheFields[i]).Add(keys[i], Export(fixtures[i]));
            }
            Check(source.InspectCpuWork().ValidatedPackageReceipts == 0, "cold filesystem products retain original provenance");
            object[] accepted = cook.Select(call => call(source)).ToArray();
            Check(accepted.Select((p, i) => PackagePath(p) == Path.GetFullPath("portable-" + families[i] + "/package.json")).All(v => v),
                "all four first memory hits validate into the existing portable paths");
            Check(cook.Select((call, i) => ReferenceEquals(call(source), accepted[i])).All(v => v),
                "all four subsequent memory hits reuse the exact validated immutable package");
            var work = source.InspectCpuWork();
            Check(work.Stages.Single(s => s.Name == "memory-load").Calls == 4
                && work.Stages.Single(s => s.Name == "memory-reuse").Calls == 4
                && source.CompilerStarts == 0 && source.CompilerVerifications == 0 && source.CookCount == 0,
                "validation and reuse counters are distinct and no compiler is contacted");
            var seed = source.ExportCache();
            Check(seed.EntryCount == 4 && seed.ValidatedPackageEntries == 4 && seed.ValidatedPackagePayloadBytes > seed.StorageBytes,
                "snapshot reports separately bounded raw bytes and decoded logical payload");
            for (int i = 0; i < accepted.Length; i++)
            {
                var exported = Export(accepted[i]); string binary = exported.Keys.First(n => n.EndsWith(".spv", StringComparison.Ordinal));
                byte original = exported[binary][0]; exported[binary][0] ^= 1;
                Check(Export(accepted[i])[binary][0] == original, families[i] + " public export bytes are independent");
            }
            var metadata = ((MaterialShaderPackage)accepted[1]).Manifest.Products;
            metadata[0] = metadata[0] with { Name = "changed-copy" };
            Check(((MaterialShaderPackage)accepted[1]).Manifest.Products[0].Name != "changed-copy",
                "public material metadata arrays are independent");
            var tryReuse = typeof(ShaderCookCacheSnapshot).GetMethod("TryReuse", BindingFlags.Instance | BindingFlags.NonPublic)!;
            bool Reuse(Type type, string family, string key)
                => (bool)tryReuse.MakeGenericMethod(type).Invoke(seed, [family, key, null])!;
            Check(!Reuse(typeof(PostShaderPackage), "post", new string('0', 64))
                && !Reuse(typeof(MaterialShaderPackage), "post", keys[0])
                && !Reuse(typeof(PostShaderPackage), "material", keys[0]), "wrong key, type and family cannot reuse a receipt");
            using var compact = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "compact"), null,
                ShaderCookReflectionEncoding.CompactJson);
            Check(Reject(() => compact.RestoreCache(seed), "AUTHORING_COOK_CACHE_RECIPE"), "a different recipe cannot restore receipts");
            source.BeginJob();
            Check(source.ExportCache().EntryCount == 0 && source.InspectCpuWork().ValidatedPackageReceipts == 0,
                "explicit BeginJob release drops raw cache, decoded receipts and prior seed");
            Exception? workerFailure = null;
            var worker = new Thread(() =>
            {
                try
                {
                    using var target = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "worker"));
                    target.RestoreCache(seed);
                    if (!cook.Select((call, i) => ReferenceEquals(call(target), accepted[i])).All(v => v))
                        throw new InvalidOperationException("Restored packages must preserve the validated portable instance.");
                    var observed = target.InspectCpuWork();
                    if (observed.Stages.Single(s => s.Name == "restored-reuse").Calls != 4
                        || observed.Stages.Single(s => s.Name == "restored-load").Calls != 0
                        || target.ExportCache().ValidatedPackageEntries != 4 || target.CompilerStarts != 0)
                        throw new InvalidOperationException("Restored receipt counters or ownership differ.");
                }
                catch (Exception error) { workerFailure = error; }
            });
            worker.Start(); worker.Join();
            if (workerFailure is not null) throw new InvalidOperationException("LIVE_COOK_REUSE_WORKER", workerFailure);
            Check(true, "another cooker owner shares all four immutable receipts without byte reparsing");
        }
        catch (Exception error) { failure = error.ToString(); }
        var report = new LiveCookProductReuseCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(report,
            LiveCookProductReuseChecksJson.Default.LiveCookProductReuseCheckReport));
        Console.WriteLine($"Live Cook product reuse: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }
    private static Dictionary<string, byte[]> Export(object package)
        => (Dictionary<string, byte[]>)package.GetType().GetMethod("ExportFiles", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(package, null)!;
    private static string PackagePath(object package) => (string)package.GetType().GetProperty("PackagePath")!.GetValue(package)!;
    private static string Key(ShaderDevelopmentCooker cooker, string ir, string source, string abi, string vertex)
        => (string)typeof(ShaderDevelopmentCooker).GetMethod("Key", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cooker, [ir, source, abi, vertex])!;
    private static Dictionary<string, Dictionary<string, byte[]>> Cache(ShaderDevelopmentCooker cooker, string field)
        => (Dictionary<string, Dictionary<string, byte[]>>)typeof(ShaderDevelopmentCooker)
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cooker)!;
    private static void Retain(ShaderDevelopmentCooker cooker, string family, string key, object package, Dictionary<string, byte[]> files)
        => typeof(ShaderDevelopmentCooker).GetMethod("RetainCookPackage", BindingFlags.Instance | BindingFlags.NonPublic)!
            .MakeGenericMethod(package.GetType()).Invoke(cooker, [family, key, package, files]);
}
internal sealed record LiveCookProductReuseCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveCookProductReuseCheckReport))]
internal partial class LiveCookProductReuseChecksJson : JsonSerializerContext;
