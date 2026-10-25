using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Focused CPU checks for delaying installed-tool verification until compilation
/// is required. Fixed ordinary disk products remain subject to their original byte checks.</summary>
internal static class LiveReloadLatencyChecks
{
    internal static int Run(string directory, string fixtureCacheDirectory)
    {
        directory = Path.GetFullPath(directory); fixtureCacheDirectory = Path.GetFullPath(fixtureCacheDirectory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory); var checks = new List<string>(); string? failure = null;
        string? scalarPolicy = Environment.GetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING");
        void Check(bool success, string name)
        { if (!success) throw new InvalidOperationException("LIVE_RELOAD_LATENCY_CHECK: " + name); checks.Add(name); }
        try
        {
            Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", null);
            string Find(string family) => Directory.EnumerateDirectories(fixtureCacheDirectory, family + "-*")
                .Order(StringComparer.Ordinal).First();
            string[] originals = [Find("post"), Find("material"), Find("gbuffer"), Find("gbuffer-lighting")];
            var post = PostShaderPackage.Load(Path.Combine(originals[0], "package.json"));
            var material = MaterialShaderPackage.Load(Path.Combine(originals[1], "package.json"));
            var gbuffer = RenderGBufferPackage.Load(Path.Combine(originals[2], "package.json"));
            var lighting = RenderGBufferLightingPackage.Load(Path.Combine(originals[3], "package.json"));
            object[] fixtures = [post, material, gbuffer, lighting];
            string cache = Path.Combine(directory, "verified-disk-cache"); Directory.CreateDirectory(cache);
            foreach (string original in originals) CopyEntry(original, cache);
            string noToolchain = Path.Combine(directory, "no-toolchain");
            Directory.CreateDirectory(Path.Combine(noToolchain, "eng"));
            string manifest = Path.GetFullPath(Path.Combine(noToolchain, "eng/shader-toolchain.json"));
            var wrapperFiles = material.ExportFiles();
            void Wrapper(string relative, string file)
            {
                string path = Path.Combine(noToolchain, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, wrapperFiles[file]);
            }
            Wrapper("assets/shaders/w66-forward/forward.slang", "fixed-forward.slang");
            Wrapper("assets/shaders/pipeline/hdr.slang", "fixed-hdr.slang");
            Check(!File.Exists(manifest) && !Directory.Exists(Path.Combine(noToolchain, ".tools")),
                "fixture contains actual fixed wrappers and no toolchain manifest or compiler installation");
            var postKind = ComputeShaderAuthoring.IsBindingAbi(post.Manifest.BindingAbi) ? RenderShaderKind.Compute
                : post.Manifest.BindingAbi == PostShaderPackage.Abi ? RenderShaderKind.Post : RenderShaderKind.Color;
            bool packed = ComputeShaderAuthoring.UsesPackedBuffers(post.Manifest.BindingAbi);
            Func<ShaderDevelopmentCooker, object>[] cook = [
                c => c.Cook(post.Program, postKind, packedBuffers: packed).Package,
                c => c.CookMaterial(material.Fragment, material.Vertex, screenData: material.HasScreenData).Package,
                c => c.CookGBuffer(gbuffer.Fragment, gbuffer.Layout, gbuffer.Vertex).Package,
                c => c.CookGBufferLighting(lighting.Program, lighting.Layout).Package];
            using var source = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "source"), cache);
            object[] accepted = cook.Select(call => call(source)).ToArray();
            Check(accepted.Select((product, i) => EqualFiles(Export(product), Export(fixtures[i]))).All(value => value),
                "all four first disk hits retain the ordinary verified package contents");
            Check(source.PersistentCacheHits == 4 && source.PersistentCacheMisses == 0 && source.PersistentCacheRejected == 0
                && source.CompilerVerifications == 0 && source.CompilerStarts == 0 && source.CookCount == 0,
                "four first disk hits perform zero installed-tool verifications or compiler starts");
            Check(cook.Select((call, i) => ReferenceEquals(call(source), accepted[i])).All(value => value)
                && source.CacheHits == 4 && source.CompilerVerifications == 0,
                "warm reuse preserves accepted package ownership without installed tools");
            var seed = source.ExportCache(); source.BeginJob(); source.RestoreCache(seed);
            Check(cook.Select((call, i) => ReferenceEquals(call(source), accepted[i])).All(value => value)
                && source.PersistentCacheHits == 4 && source.CompilerVerifications == 0 && source.CompilerStarts == 0,
                "explicit next-job snapshot reuse also avoids compiler verification");
            bool MissingTool(Action action)
            {
                try { action(); return false; }
                catch (FileNotFoundException error)
                { return error.FileName is not null && Path.GetFullPath(error.FileName) == manifest; }
            }
            using var warmed = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "explicit-warm"), cache);
            Check(MissingTool(warmed.PrepareCompilerForDevelopment) && warmed.CompilerVerifications == 1
                && warmed.CompilerStarts == 0 && warmed.CookCount == 0,
                "explicit idle preparation uses full normal tool verification and propagates a missing tool without starting a process");
            Check(cook.Select((call, i) => EqualFiles(Export(call(warmed)), Export(fixtures[i]))).All(value => value)
                && warmed.PersistentCacheHits == 4 && warmed.PersistentCacheRejected == 0
                && warmed.CompilerVerifications == 1 && warmed.CompilerStarts == 0,
                "a failed explicit warm attempt still permits all four ordinarily validated disk hits without another verification");
            Exception? ownerFailure = null;
            var wrongOwner = new Thread(() =>
            {
                try { warmed.PrepareCompilerForDevelopment(); }
                catch (Exception error) { ownerFailure = error; }
            });
            wrongOwner.Start(); wrongOwner.Join(); warmed.Dispose();
            bool disposedFailure = false;
            try { warmed.PrepareCompilerForDevelopment(); } catch (ObjectDisposedException) { disposedFailure = true; }
            Check(ownerFailure is RenderContractException { Code: "AUTHORING_THREAD" } && disposedFailure
                && warmed.CompilerVerifications == 1 && warmed.CompilerStarts == 0,
                "explicit preparation preserves owner and disposed guards before contacting installed tools");
            var b = new ShaderGraphBuilder();
            var uncached = b.Build("latencyUncachedColor", b.Constant(new Vector4(.314159f, .271828f, .161803f, 1), ShaderSemantic.LinearColor));
            Check(MissingTool(() => source.Cook(uncached, RenderShaderKind.Color))
                && source.PersistentCacheMisses == 1 && source.PersistentCacheRejected == 0
                && source.CompilerVerifications == 1 && source.CompilerStarts == 0 && source.CookCount == 0,
                "a true disk miss requires normal tool verification and reports the missing manifest before a process start");
            Check(cook.Select((call, i) => ReferenceEquals(call(source), accepted[i])).All(value => value)
                && source.ExportCache().EntryCount == 4 && source.CompilerVerifications == 1,
                "failed new compilation leaves all four accepted cached products reusable");

            string corruptCache = Path.Combine(directory, "corrupt-disk-cache"); Directory.CreateDirectory(corruptCache);
            string corruptEntry = CopyEntry(originals[0], corruptCache);
            string binary = Export(post).Keys.First(name => name.EndsWith(".spv", StringComparison.Ordinal));
            byte[] altered = File.ReadAllBytes(Path.Combine(corruptEntry, binary)); altered[0] ^= 1;
            File.WriteAllBytes(Path.Combine(corruptEntry, binary), altered);
            using var corrupt = new ShaderDevelopmentCooker(noToolchain, Path.Combine(directory, "corrupt"), corruptCache);
            Check(MissingTool(() => cook[0](corrupt)) && corrupt.PersistentCacheRejected == 1
                && corrupt.PersistentCacheMisses == 1 && corrupt.PersistentCacheHits == 0
                && corrupt.PersistentCacheLastDiagnostic == "AUTHORING_PERSISTENT_CACHE_HASH"
                && corrupt.CompilerVerifications == 1 && corrupt.CompilerStarts == 0 && corrupt.CookCount == 0,
                "corrupt disk bytes retain the original hash rejection, then require tools rather than becoming a hit");
            Check(corrupt.ExportCache().EntryCount == 0 && corrupt.InspectCpuWork().ValidatedPackageReceipts == 0,
                "a rejected disk product never enters accepted raw or decoded package caches");

            PostShaderPackage Authored(int nodes)
            {
                foreach (string entry in Directory.EnumerateDirectories(fixtureCacheDirectory, "post-*").Order(StringComparer.Ordinal))
                {
                    using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(entry, "program.ir.json")));
                    if (document.RootElement.GetProperty("entryPoint").GetString() == "authoringCyanResponse"
                        && document.RootElement.GetProperty("nodes").GetArrayLength() == nodes)
                        return PostShaderPackage.Load(Path.Combine(entry, "package.json"));
                }
                throw new InvalidOperationException("The existing C/D authored Color products are required.");
            }
            var before = Authored(47); var after = Authored(51);
            string fixedProduct = Path.Combine(directory, "fixed-product.bin"); File.WriteAllBytes(fixedProduct, [1, 2, 3, 4]);
            var acceptedRequest = Fixture(fixedProduct, before); var acceptedSnapshot = LiveDeclarationDelta.Capture(acceptedRequest);
            var changedRequest = Fixture(fixedProduct, after); var changedSnapshot = LiveDeclarationDelta.Capture(changedRequest);
            var warmPlan = changedSnapshot.BindingPlan; var warmUniforms = changedSnapshot.Uniforms;
            string[] warmExternal = changedSnapshot.ExternalProducts.ToArray();
            string[] warmStamps = [changedSnapshot.Structure, changedSnapshot.SceneStructure,
                changedSnapshot.SceneValues, changedSnapshot.ShaderReplacementScene];
            int warmValue = BitConverter.SingleToInt32Bits(warmUniforms.Single().Values["cyanLift"].Single());
            var selfComparison = LiveDeclarationDelta.CompareColorShaderReplacement(changedSnapshot, changedSnapshot.Request, changedSnapshot);
            Check(!selfComparison.Compatible && selfComparison.Reason == "COLOR_SHADER_REPLACEMENT_ONE_SHADER_REQUIRED"
                && selfComparison.Candidate is null && selfComparison.PassId is null,
                "pure Shader classifier warmup self-comparison cannot authorize a replacement");
            Check(ReferenceEquals(changedSnapshot.Request, changedRequest) && ReferenceEquals(changedSnapshot.BindingPlan, warmPlan)
                && ReferenceEquals(changedSnapshot.Uniforms, warmUniforms)
                && warmValue == BitConverter.SingleToInt32Bits(changedSnapshot.Uniforms.Single().Values["cyanLift"].Single())
                && warmExternal.SequenceEqual(changedSnapshot.ExternalProducts, StringComparer.Ordinal)
                && warmStamps.SequenceEqual([changedSnapshot.Structure, changedSnapshot.SceneStructure,
                    changedSnapshot.SceneValues, changedSnapshot.ShaderReplacementScene], StringComparer.Ordinal),
                "pure Shader classifier warmup preserves the complete candidate receipt and numeric binding identity");
            LiveDeclarationDelta.ValidatePreparedExternalProducts(changedSnapshot);
            var oldDeclaration = LiveDeclarationDelta.CompareDeclaration(acceptedSnapshot, changedRequest);
            var newDeclaration = LiveDeclarationDelta.CompareDeclaration(acceptedSnapshot, changedRequest, changedSnapshot);
            var oldShader = LiveDeclarationDelta.CompareColorShaderReplacement(acceptedSnapshot, changedRequest);
            var newShader = LiveDeclarationDelta.CompareColorShaderReplacement(acceptedSnapshot, changedRequest, changedSnapshot);
            Check(!oldDeclaration.Compatible && oldDeclaration.Reason == newDeclaration.Reason
                && oldDeclaration.Compatible == newDeclaration.Compatible && oldShader.Compatible && newShader.Compatible
                && oldShader.Reason == newShader.Reason && oldShader.PassId == newShader.PassId
                && ReferenceEquals(newShader.Candidate, changedSnapshot),
                "a prepared Shader snapshot preserves strict old classification and is reused by both entry points");
            var valuesRequest = Fixture(fixedProduct, before, uniform: 1.5f);
            var valuesSnapshot = LiveDeclarationDelta.Capture(valuesRequest);
            var oldValues = LiveDeclarationDelta.Compare(acceptedSnapshot, valuesRequest);
            var newValues = LiveDeclarationDelta.Compare(acceptedSnapshot, valuesRequest, valuesSnapshot);
            Check(oldValues.Compatible && newValues.Compatible && oldValues.Reason == newValues.Reason
                && oldValues.RequiresHistoryReset == newValues.RequiresHistoryReset
                && oldValues.UniformUpdates.Single().Values["cyanLift"].Single()
                    == newValues.UniformUpdates.Single().Values["cyanLift"].Single()
                && oldValues.RollbackUniformUpdates.Single().Values["cyanLift"].Single()
                    == newValues.RollbackUniformUpdates.Single().Values["cyanLift"].Single(),
                "prepared numeric comparison preserves exact values, rollback and History-reset classification");
            var sceneRequest = Fixture(fixedProduct, before, roughness: .6f);
            var sceneSnapshot = LiveDeclarationDelta.Capture(sceneRequest);
            var oldScene = LiveDeclarationDelta.Compare(acceptedSnapshot, sceneRequest);
            var newScene = LiveDeclarationDelta.Compare(acceptedSnapshot, sceneRequest, sceneSnapshot);
            Check(oldScene.Compatible && newScene.Compatible && oldScene.Reason == newScene.Reason
                && oldScene.SceneChanged == newScene.SceneChanged && oldScene.RequiresHistoryReset == newScene.RequiresHistoryReset,
                "prepared Scene comparison preserves the old Scene-only classification");
            var anotherRequest = changedRequest with { };
            var wrongDeclaration = LiveDeclarationDelta.CompareDeclaration(acceptedSnapshot, anotherRequest, changedSnapshot);
            var wrongShader = LiveDeclarationDelta.CompareColorShaderReplacement(acceptedSnapshot, anotherRequest, changedSnapshot);
            Check(!wrongDeclaration.Compatible && wrongDeclaration.Reason == "LIVE_DELTA_PREPARED_REQUEST"
                && !wrongShader.Compatible && wrongShader.Reason == "LIVE_DELTA_PREPARED_REQUEST"
                && wrongDeclaration.Candidate is null && wrongShader.Candidate is null,
                "an equal-valued but different request cannot borrow a prepared snapshot");
            File.WriteAllBytes(fixedProduct, [4, 3, 2, 1]);
            bool changedExternal = false;
            try { LiveDeclarationDelta.ValidatePreparedExternalProducts(changedSnapshot); }
            catch (RenderContractException error) { changedExternal = error.Code == "LIVE_DELTA_PREPARED_EXTERNAL_CHANGED"; }
            Check(changedExternal && acceptedSnapshot.Request == acceptedRequest
                && acceptedSnapshot.Uniforms.Single().Values["cyanLift"].Single() == 1.25f,
                "late actual external-byte changes reject preparation and preserve accepted snapshot values");
            File.WriteAllBytes(fixedProduct, [1, 2, 3, 4]);
            LiveDeclarationDelta.ValidatePreparedExternalProducts(changedSnapshot);
            Check(LiveDeclarationDelta.CompareColorShaderReplacement(acceptedSnapshot, changedRequest, changedSnapshot).Compatible,
                "restoring identical external bytes permits the same prepared Shader candidate");
            var holder = new LiveCpuPreparedReload(new("latency-fixture", 1, 2), new LiveReloadRecord(), null,
                changedRequest, declarationSnapshot: changedSnapshot);
            Check(ReferenceEquals(holder.DeclarationSnapshot, changedSnapshot) && ReferenceEquals(holder.RendererRequest, changedRequest),
                "the CPU prepared holder retains only the intended candidate receipt");
            holder.Dispose();
            Check(holder.DeclarationSnapshot is null && holder.RendererRequest is null && holder.Candidate is null,
                "disposing CPU preparation releases its declaration and request references");
        }
        catch (Exception error) { failure = error.ToString(); }
        finally { Environment.SetEnvironmentVariable("ENGINE_SHADER_LEGACY_SCALAR_BUFFER_SAMPLING", scalarPolicy); }
        var report = new LiveReloadLatencyCheckReport(failure is null ? "passed" : "failed", checks.ToArray(), failure);
        File.WriteAllText(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(report,
            LiveReloadLatencyChecksJson.Default.LiveReloadLatencyCheckReport));
        Console.WriteLine($"Live reload latency: {report.Status}, {checks.Count} CPU checks");
        return failure is null ? 0 : 1;
    }
    private static string CopyEntry(string source, string root)
    {
        string target = Path.Combine(root, Path.GetFileName(source)); Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        if (Directory.EnumerateDirectories(source).Any()) throw new InvalidOperationException("Fixture entries must be flat.");
        return target;
    }
    private static Dictionary<string, byte[]> Export(object package)
        => (Dictionary<string, byte[]>)package.GetType().GetMethod("ExportFiles", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(package, null)!;
    private static bool EqualFiles(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b)
        => a.Count == b.Count && a.All(file => b.TryGetValue(file.Key, out var bytes) && file.Value.AsSpan().SequenceEqual(bytes));
    private static PreparedRendererDeclarationRequest Fixture(string fixedProduct, PostShaderPackage package,
        float uniform = 1.25f, float roughness = .4f)
    {
        var colors = new ColorPipelineBuilder();
        var color = colors.Shader("cyan-response", colors.SceneColor, package,
            new Dictionary<string, float[]>(StringComparer.Ordinal) { ["cyanLift"] = [uniform] });
        var plan = colors.Build(colors.ToneMap("tone", color));
        const string hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var scene = new RenderSceneBuilder();
        scene.AddMesh(new("mesh", [new(new(-.5f, -.5f, 0), Vector3.UnitZ, Vector2.Zero),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, Vector2.UnitX), new(new(0, .5f, 0), Vector3.UnitZ, Vector2.UnitY)],
            [0, 1, 2], hash, "Latency.Mesh"));
        scene.AddMaterial(new("material", Vector4.One, 0, roughness, [255, 255, 255, 255], hash, "Latency.Material"));
        scene.AddCamera("camera", ForwardCamera.Patch); scene.AddInstance("one", "mesh", "material", Matrix4x4.Identity, 1u);
        const string state = "{}";
        var frame = scene.BuildFrame(new("latency-check", hash, state,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))), hash, 0, 1, 1), "camera");
        var descriptor = new RenderThreadRendererDescriptor(new("", "", "", "", "", ""), new(16, 16, 16, 16),
            new("") { ColorPipeline = plan }, profileInitialization: true);
        return new(descriptor, new(frame, "scene", 1), fixedProduct);
    }
}
internal sealed record LiveReloadLatencyCheckReport(string Status, string[] Checks, string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LiveReloadLatencyCheckReport))]
internal partial class LiveReloadLatencyChecksJson : JsonSerializerContext;
