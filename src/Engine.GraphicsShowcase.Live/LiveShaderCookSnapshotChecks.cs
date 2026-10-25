using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>White-box CPU ownership/cache tests seeded with an existing cooked Compute product.
/// The fixture is loaded through its ordinary package checks. Test cookers have no toolchain,
/// so these checks cannot compile a Shader or construct a Device.</summary>
internal static class LiveShaderCookSnapshotChecks
{
    internal static int Run(string directory, string postFixtureDirectory)
    {
        directory = Path.GetFullPath(directory); postFixtureDirectory = Path.GetFullPath(postFixtureDirectory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var checks = new List<string>(); string? failure = null;
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_COOK_SNAPSHOT_CHECK: " + name); checks.Add(name); }
        bool Reject(Action action, string code)
        {
            try { action(); return false; }
            catch (RenderContractException error) { return error.Code == code; }
        }
        try
        {
            var fixture = PostShaderPackage.Load(Path.Combine(postFixtureDirectory, "package.json"));
            Check(ComputeShaderAuthoring.IsBindingAbi(fixture.Manifest.BindingAbi), "fixture is an already validated compute package");
            // No compiler files exist beneath this private path. A missed memory receipt fails
            // tool verification before any compiler process could start.
            string noToolchain = Path.Combine(directory, "no-toolchain");
            using var source = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "source"));
            string key = (string)typeof(ShaderDevelopmentCooker).GetMethod("Key", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(source, [fixture.Manifest.IrSha256, fixture.Manifest.SourceSha256, fixture.Manifest.BindingAbi, ""])!;
            string[] names = ["package.json", "program.ir.json", "post.slang", "post.comp.spv", "post.comp.spv.reflection.json"];
            var files = names.ToDictionary(n => n, n => File.ReadAllBytes(Path.Combine(postFixtureDirectory, n)), StringComparer.Ordinal);
            Cache(source, "postCache").Add(key, files);
            // 31 unrequested previous keys make the receipt full, without inventing public
            // imports or consuming slots in the destination job. Only the valid key is loaded.
            for (int i = 0; i < 31; i++) Cache(source, "postCache").Add(i.ToString("x64"), new() { ["unused"] = [1] });
            var seed = source.ExportCache();
            Check(seed.EntryCount == 32 && seed.StorageBytes == files.Values.Sum(b => (long)b.Length) + 31,
                "snapshot retains the existing 32-entry and byte limits");
            files["post.comp.spv"][0] ^= 1;
            source.BeginJob();
            Check(source.ExportCache().EntryCount == 0, "export owns bytes independently of a released source job");

            Exception? workerFailure = null; ShaderCookCacheSnapshot? used = null;
            var worker = new Thread(() =>
            {
                try
                {
                    using var destination = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "worker"));
                    destination.RestoreCache(seed);
                    if (destination.ExportCache().EntryCount != 0)
                        throw new InvalidOperationException("Restoring a source must not prefill this job's slots.");
                    var first = destination.Cook(fixture.Program, RenderShaderKind.Compute,
                        packedBuffers: ComputeShaderAuthoring.UsesPackedBuffers(fixture.Manifest.BindingAbi));
                    var again = destination.Cook(fixture.Program, RenderShaderKind.Compute,
                        packedBuffers: ComputeShaderAuthoring.UsesPackedBuffers(fixture.Manifest.BindingAbi));
                    used = destination.ExportCache();
                    if (!first.CacheHit || !again.CacheHit || first.Package.Manifest.CacheKey != fixture.Manifest.CacheKey
                        || destination.CacheHits != 2 || destination.CookCount != 0 || destination.CompilerStarts != 0
                        || destination.CompilerVerifications != 0 || used.EntryCount != 1)
                        throw new InvalidOperationException("The restored exact product must hit without compiler/tool verification.");
                    destination.BeginJob();
                    if (destination.ExportCache().EntryCount != 0 || Restored(destination) is not null)
                        throw new InvalidOperationException("An explicit phase release must drop both current cache and restore source.");
                }
                catch (Exception error) { workerFailure = error; }
            });
            worker.Start(); worker.Join();
            if (workerFailure is not null) throw new InvalidOperationException("LIVE_COOK_SNAPSHOT_WORKER", workerFailure);
            Check(used?.EntryCount == 1, "another owner restores exact bytes and exports only the used subset without compilation");
            Check(seed.EntryCount == 32, "destination subset does not mutate the original full receipt");
            Check(source.CookCount == 0 && source.CompilerStarts == 0 && source.CacheHits == 0,
                "export and restore do not manufacture Cook or hit counters on the source owner");

            bool wrongOwnerExport = false, wrongOwnerRestore = false;
            var wrongOwner = new Thread(() =>
            {
                wrongOwnerExport = Reject(() => source.ExportCache(), "AUTHORING_THREAD");
                wrongOwnerRestore = Reject(() => source.RestoreCache(seed), "AUTHORING_THREAD");
            });
            wrongOwner.Start(); wrongOwner.Join();
            Check(wrongOwnerExport && wrongOwnerRestore, "cooker export and restore retain owner affinity");

            using var compact = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "compact"), null,
                ShaderCookReflectionEncoding.CompactJson);
            var compactSeed = compact.ExportCache(); compact.RestoreCache(compactSeed);
            Check(Reject(() => compact.RestoreCache(seed), "AUTHORING_COOK_CACHE_RECIPE")
                && ReferenceEquals(Restored(compact), compactSeed), "recipe mismatch fails before replacing the existing source");
            using var limits = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "limits"));
            for (int i = 0; i < 33; i++) Cache(limits, "postCache").Add(i.ToString("x64"), new() { ["unused"] = [1] });
            Check(Reject(() => limits.ExportCache(), "AUTHORING_COOK_CACHE_CAPACITY"),
                "entry overflow rejects before making an exported copy");
            limits.BeginJob(); var sharedPayload = new byte[3 * 1024 * 1024];
            for (int i = 0; i < 22; i++) Cache(limits, "postCache").Add(i.ToString("x64"), new() { ["unused"] = sharedPayload });
            Check(Reject(() => limits.ExportCache(), "AUTHORING_COOK_CACHE_BYTES"),
                "byte overflow rejects before cloning payloads");
            limits.BeginJob();
            foreach (var name in new[] { "postCache", "materialCache", "gBufferCache", "gBufferLightingCache" })
                Cache(limits, name).Add(key, new() { ["unused"] = [1] });
            var families = limits.ExportCache();
            Check(families.EntryCount == 4 && families.StorageBytes == 4, "all four family caches contribute to one bounded receipt");
            Check(typeof(ShaderCookCacheSnapshot).GetProperties().All(p => p.PropertyType == typeof(string)
                || p.PropertyType == typeof(int) || p.PropertyType == typeof(long) || p.PropertyType.IsEnum),
                "public snapshot properties expose no mutable product byte payload");
        }
        catch (Exception error) { failure = error.ToString(); }
        var report = new LiveShaderCookSnapshotCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, LiveCookSnapshotChecksJson.Default.LiveShaderCookSnapshotCheckReport));
        Console.WriteLine($"Live Cook snapshot: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }

    private static Dictionary<string, Dictionary<string, byte[]>> Cache(ShaderDevelopmentCooker cooker, string field)
        => (Dictionary<string, Dictionary<string, byte[]>>)typeof(ShaderDevelopmentCooker)
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cooker)!;
    private static ShaderCookCacheSnapshot? Restored(ShaderDevelopmentCooker cooker)
        => (ShaderCookCacheSnapshot?)typeof(ShaderDevelopmentCooker)
            .GetField("restoredCookCache", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cooker);
}

internal sealed record LiveShaderCookSnapshotCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveShaderCookSnapshotCheckReport))]
internal partial class LiveCookSnapshotChecksJson : JsonSerializerContext;
