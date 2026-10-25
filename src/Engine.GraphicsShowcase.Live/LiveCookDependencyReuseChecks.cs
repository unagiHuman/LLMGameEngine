using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Bounded CPU checks for successful dependency descriptors. Ordinary verified
/// packages supply the four families; the fixture has fixed wrappers but no toolchain.</summary>
internal static class LiveCookDependencyReuseChecks
{
    internal static int Run(string directory, string fixtureCacheDirectory)
    {
        directory = Path.GetFullPath(directory); fixtureCacheDirectory = Path.GetFullPath(fixtureCacheDirectory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var checks = new List<string>(); string? failure = null;
        string? scalarPolicy = Environment.GetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING");
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_COOK_DEPENDENCY_CHECK: " + name); checks.Add(name); }
        bool Reject(Action action, string code)
        { try { action(); return false; } catch (RenderContractException error) { return error.Code == code; } }
        try
        {
            Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", null);
            string Find(string family) => Path.Combine(Directory.EnumerateDirectories(fixtureCacheDirectory, family + "-*")
                .Order(StringComparer.Ordinal).First(), "package.json");
            var post = PostShaderPackage.Load(Find("post"));
            var material = MaterialShaderPackage.Load(Find("material"));
            var gbuffer = RenderGBufferPackage.Load(Find("gbuffer"));
            var lighting = RenderGBufferLightingPackage.Load(Find("gbuffer-lighting"));
            object[] fixtures = [post, material, gbuffer, lighting];
            string[] families = ["post", "material", "gbuffer", "gbuffer-lighting"];
            string[] fields = ["postCache", "materialCache", "gBufferCache", "gBufferLightingCache"];
            string noToolchain = Path.Combine(directory, "no-toolchain");
            var wrapperFiles = material.ExportFiles();
            string Wrapper(string relative, string file)
            {
                string path = Path.Combine(noToolchain, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, wrapperFiles[file]); return path;
            }
            string forwardPath = Wrapper("assets/shaders/w66-forward/forward.slang", "fixed-forward.slang");
            string hdrPath = Wrapper("assets/shaders/pipeline/hdr.slang", "fixed-hdr.slang");
            var postKind = ComputeShaderAuthoring.IsBindingAbi(post.Manifest.BindingAbi) ? RenderShaderKind.Compute
                : post.Manifest.BindingAbi == PostShaderPackage.Abi ? RenderShaderKind.Post : RenderShaderKind.Color;
            bool packed = ComputeShaderAuthoring.UsesPackedBuffers(post.Manifest.BindingAbi);
            Func<ShaderDevelopmentCooker, object>[] resolve = [
                c => Resolve(c, "ResolvePostDependency", post.Program, postKind, packed),
                c => Resolve(c, "ResolveMaterialDependency", material.Fragment, material.Vertex, material.HasScreenData),
                c => Resolve(c, "ResolveGBufferDependency", gbuffer.Fragment, gbuffer.Vertex, gbuffer.Layout),
                c => Resolve(c, "ResolveLightingDependency", lighting.Program, lighting.Layout)];
            Func<ShaderDevelopmentCooker, string>[] cook = [
                c => c.Cook(post.Program, postKind, packedBuffers: packed).DependencyKey,
                c => c.CookMaterial(material.Fragment, material.Vertex, screenData: material.HasScreenData).DependencyKey,
                c => c.CookGBuffer(gbuffer.Fragment, gbuffer.Layout, gbuffer.Vertex).DependencyKey,
                c => c.CookGBufferLighting(lighting.Program, lighting.Layout).DependencyKey];
            using var source = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "source"));
            string[] legacyKeys = [
                Key(source, post.Manifest.IrSha256, post.Manifest.SourceSha256, post.Manifest.BindingAbi, ""),
                Key(source, material.Manifest.FragmentIrSha256, material.Manifest.SourceSha256, material.Manifest.BindingAbi,
                    material.Manifest.VertexIrSha256 + (material.HasScreenData ? "\nscreen-data-v1" : "")),
                Key(source, gbuffer.Manifest.FragmentIrSha256, gbuffer.Manifest.SourceSha256, gbuffer.Manifest.BindingAbi,
                    gbuffer.Manifest.VertexIrSha256 + "\ngbuffer-v1\n" + gbuffer.Layout.ContentSha256),
                Key(source, lighting.Manifest.ProgramIrSha256, lighting.Manifest.SourceSha256, lighting.Manifest.BindingAbi,
                    "gbuffer-lighting-v1\n" + lighting.Layout.ContentSha256)];
            object[] descriptors = resolve.Select(call => call(source)).ToArray();
            Check(descriptors.Select((receipt, i) => Text(receipt, "DependencyKey") == legacyKeys[i]
                && Text(receipt, "Family") == families[i]).All(value => value),
                "all four generated descriptors preserve the existing dependency keys and families");
            for (int i = 0; i < fixtures.Length; i++) Cache(source, fields[i]).Add(legacyKeys[i], Export(fixtures[i]));
            Check(cook.Select((call, i) => call(source) == legacyKeys[i]).All(value => value),
                "ordinary four-family products use the cached success descriptors");
            Check(resolve.Select((call, i) => ReferenceEquals(call(source), descriptors[i])).All(value => value)
                && source.InspectCpuWork().Stages.Single(s => s.Name == "dependency-generate").Calls == 4
                && source.InspectCpuWork().Stages.Single(s => s.Name == "dependency-reuse").Calls == 8,
                "warm requests reuse immutable descriptors without repeated generation");
            var seed = source.ExportCache();
            Check(seed.EntryCount == 4 && seed.DependencyEntries == 4 && seed.DependencyPayloadBytes > 0
                && seed.DependencyPayloadBytes <= 4 * 1024 * 1024,
                "snapshot retains only descriptors for its four used product keys and reports bounded payload");
            Exception? workerFailure = null;
            var worker = new Thread(() =>
            {
                try
                {
                    using var target = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "worker"));
                    target.RestoreCache(seed);
                    if (!cook.Select((call, i) => call(target) == legacyKeys[i]).All(value => value)
                        || target.InspectCpuWork().Stages.Single(s => s.Name == "dependency-generate").Calls != 0
                        || target.InspectCpuWork().Stages.Single(s => s.Name == "dependency-reuse").Calls != 4
                        || target.ExportCache().DependencyEntries != 4 || target.CompilerStarts != 0)
                        throw new InvalidOperationException("Restored dependency keys, counters or ownership differ.");
                }
                catch (Exception error) { workerFailure = error; }
            });
            worker.Start(); worker.Join();
            if (workerFailure is not null) throw new InvalidOperationException("LIVE_COOK_DEPENDENCY_WORKER", workerFailure);
            Check(true, "a different owner restores four success descriptors without generation or a compiler");
            using var compact = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "compact"), null,
                ShaderCookReflectionEncoding.CompactJson);
            Check(Reject(() => compact.RestoreCache(seed), "AUTHORING_COOK_CACHE_RECIPE"),
                "a changed recipe rejects the snapshot rather than reusing its descriptors");

            var tone = PostShaderAuthoring.Preset("tone");
            Check(Text(Resolve(source, "ResolvePostDependency", tone, RenderShaderKind.Post, false), "DependencyKey")
                != Text(Resolve(source, "ResolvePostDependency", tone, RenderShaderKind.Color, false), "DependencyKey"),
                "the same IR with different supported shader kinds has distinct descriptors");
            var color = Color(.3f);
            Check(Text(Resolve(source, "ResolvePostDependency", color, RenderShaderKind.Color, false), "DependencyKey")
                != Text(Resolve(source, "ResolvePostDependency", color, RenderShaderKind.Color, true), "DependencyKey")
                && Reject(() => Resolve(source, "ResolvePostDependency", tone, RenderShaderKind.Post, true), "AUTHORING_PACKED_BUFFER_KIND"),
                "packed storage changes the descriptor and cannot hide an unsupported Post request");
            Check(Text(Resolve(source, "ResolveMaterialDependency", material.Fragment, material.Vertex, !material.HasScreenData), "DependencyKey")
                != legacyKeys[1], "screen-data presence changes the material dependency key");
            var alternateVertex = MaterialShaderAuthoring.Vertex("stretch");
            Check(Text(Resolve(source, "ResolveMaterialDependency", material.Fragment, alternateVertex, material.HasScreenData), "DependencyKey")
                != legacyKeys[1], "changed vertex IR changes the material dependency key");
            var alternateGbuffer = new RenderGBufferLayout("dependency-gbuffer", gbuffer.Layout.Attachments);
            var alternateLighting = new RenderGBufferLayout("dependency-lighting", lighting.Layout.Attachments);
            Check(Text(Resolve(source, "ResolveGBufferDependency", gbuffer.Fragment, gbuffer.Vertex, alternateGbuffer), "DependencyKey") != legacyKeys[2]
                && Text(Resolve(source, "ResolveLightingDependency", lighting.Program, alternateLighting), "DependencyKey") != legacyKeys[3],
                "layout content changes both GBuffer and lighting dependency keys");
            var sampled = SampledColor();
            Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", null);
            string vectorKey = Text(Resolve(source, "ResolvePostDependency", sampled, RenderShaderKind.Color, false), "DependencyKey");
            Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", "1");
            string scalarKey = Text(Resolve(source, "ResolvePostDependency", sampled, RenderShaderKind.Color, false), "DependencyKey");
            Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", scalarPolicy);
            Check(vectorKey != scalarKey, "scalar sampling generation policy participates in dependency invalidation");

            long reuseBeforeFailure = source.InspectCpuWork().Stages.Single(s => s.Name == "dependency-reuse").Calls;
            int entriesBeforeFailure = source.InspectCpuWork().DependencyEntries;
            ShaderProgram BadSource(string file)
            {
                // Adversarial fixture only: public programs are immutable. This intentionally
                // changes metadata outside canonical IR to verify that a hit still checks it.
                var program = ShaderProgram.ParseJson(color.CanonicalJson);
                var nodes = (Array)typeof(ShaderProgram).GetField("nodes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(program)!;
                object node = nodes.GetValue(0)!; node.GetType().GetProperty("Source")!.SetValue(node, new ShaderSourceSpan(file, -1));
                return program;
            }
            ShaderDiagnostic Failure(ShaderProgram program)
            {
                try { Resolve(source, "ResolvePostDependency", program, RenderShaderKind.Color, false); }
                catch (ShaderBuildException error) { return error.Diagnostic; }
                throw new InvalidOperationException("Invalid fresh source metadata must be rejected.");
            }
            var badA = BadSource("candidate-a.cs"); var badB = BadSource("candidate-b.cs");
            var errorA = Failure(badA); var errorB = Failure(badB);
            Check(badA.IrSha256 == color.IrSha256 && badB.IrSha256 == color.IrSha256
                && errorA.Code == "SHADER_SOURCE_IDENTITY" && errorB.Code == errorA.Code
                && errorA.Source?.File == "candidate-a.cs" && errorB.Source?.File == "candidate-b.cs"
                && source.InspectCpuWork().DependencyEntries == entriesBeforeFailure
                && source.InspectCpuWork().Stages.Single(s => s.Name == "dependency-reuse").Calls == reuseBeforeFailure,
                "same-IR invalid metadata bypasses a success hit and each failure carries its fresh SourceSpan");
            File.WriteAllBytes(forwardPath, [.. wrapperFiles["fixed-forward.slang"], (byte)'\n']);
            Check(Reject(() => resolve[1](source), "MATERIAL_WRAPPER_SOURCE")
                && Reject(() => resolve[2](source), "MATERIAL_WRAPPER_SOURCE"),
                "actual changed wrapper bytes reject warm material and GBuffer descriptors");
            File.WriteAllBytes(forwardPath, wrapperFiles["fixed-forward.slang"]);
            string missing = hdrPath + ".missing"; File.Move(hdrPath, missing);
            try
            {
                bool rejected = false; try { resolve[1](source); } catch (FileNotFoundException) { rejected = true; }
                Check(rejected, "a missing actual wrapper is observed even after a descriptor hit");
            }
            finally { File.Move(missing, hdrPath); }
            source.BeginJob();
            Check(source.InspectCpuWork().DependencyEntries == 0 && source.InspectCpuWork().DependencyPayloadBytes == 0
                && source.ExportCache().DependencyEntries == 0, "explicit release drops current descriptors and the restored seed");
            using var bounded = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "bounded"));
            for (int i = 0; i < 33; i++) Resolve(bounded, "ResolvePostDependency", Color(i / 64f), RenderShaderKind.Color, false);
            var boundedWork = bounded.InspectCpuWork();
            Check(boundedWork.DependencyEntries == 32 && boundedWork.DependencyPayloadBytes <= 4 * 1024 * 1024
                && boundedWork.DependencyBudgetFallbacks == 1 && bounded.ExportCache().DependencyEntries == 0
                && bounded.CompilerStarts == 0 && bounded.CompilerVerifications == 0 && source.CompilerStarts == 0,
                "metadata cache falls back at 32 entries; unused descriptors do not enter a snapshot or contact a compiler");
        }
        catch (Exception error) { failure = error.ToString(); }
        finally { Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", scalarPolicy); }
        var report = new LiveCookDependencyReuseCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(report,
            LiveCookDependencyReuseChecksJson.Default.LiveCookDependencyReuseCheckReport));
        Console.WriteLine($"Live Cook dependency reuse: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }
    private static ShaderProgram Color(float value)
    { var b = new ShaderGraphBuilder(); return b.Build("dependencyColor", b.Constant(new Vector4(value, .2f, .1f, 1), ShaderSemantic.LinearColor)); }
    private static ShaderProgram SampledColor()
    { var b = new ShaderGraphBuilder(); return b.Build("dependencySample", b.Sample(b.ColorBuffer("sample"), b.Input<ShaderFloat2>("uv"), b.Constant(0f))); }
    private static object Resolve(ShaderDevelopmentCooker cooker, string method, params object[] arguments)
    {
        try { return typeof(ShaderDevelopmentCooker).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cooker, arguments)!; }
        catch (TargetInvocationException error) when (error.InnerException is not null) { throw error.InnerException; }
    }
    private static string Text(object receipt, string property) => (string)receipt.GetType().GetProperty(property)!.GetValue(receipt)!;
    private static Dictionary<string, byte[]> Export(object package)
        => (Dictionary<string, byte[]>)package.GetType().GetMethod("ExportFiles", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(package, null)!;
    private static string Key(ShaderDevelopmentCooker cooker, string ir, string source, string abi, string vertex)
        => (string)typeof(ShaderDevelopmentCooker).GetMethod("Key", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cooker, [ir, source, abi, vertex])!;
    private static Dictionary<string, Dictionary<string, byte[]>> Cache(ShaderDevelopmentCooker cooker, string field)
        => (Dictionary<string, Dictionary<string, byte[]>>)typeof(ShaderDevelopmentCooker).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cooker)!;
}
internal sealed record LiveCookDependencyReuseCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveCookDependencyReuseCheckReport))]
internal partial class LiveCookDependencyReuseChecksJson : JsonSerializerContext;
