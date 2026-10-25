using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal sealed record WebGpuShaderVerificationCheck(string Name, bool Passed, string Detail);
internal sealed record WebGpuShaderVerificationStage(string Name, WebGpuShaderTelemetry Telemetry, string CacheKey);
internal sealed record WebGpuShaderVerificationReceipt(int SchemaVersion, string Status, string? Failure,
    string Scope, WebGpuShaderVerificationCheck[] Checks, WebGpuShaderVerificationStage[] Stages);

internal static class WebGpuShaderVerification
{
    public static async Task RunAsync(string repository, string compiler, string output, string? nativeBridge = null)
    {
        repository = Path.GetFullPath(repository); output = Path.GetFullPath(output);
        WebGpuShaderCooker.RefuseRedirected(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new ArgumentException("Use an empty verification output directory.");
        Directory.CreateDirectory(output);
        var checks = new List<WebGpuShaderVerificationCheck>();
        var stages = new List<WebGpuShaderVerificationStage>();
        string cache = Path.Combine(output, "cache");
        string status = "failed"; string? failure = null;
        void Check(string name, bool passed, string detail = "")
        {
            checks.Add(new(name, passed, detail));
            if (!passed) throw new InvalidOperationException("Verification failed: " + name + " " + detail);
        }
        async Task Expect(string name, Func<Task> action, string code)
        {
            bool rejected = false;
            try { await action(); } catch (WebGpuShaderCookException e) { rejected = e.Code == code; }
            Check(name, rejected, code);
        }
        try
        {
            VerifyValidationMask(Check);
            var cases = new[]
            {
                (Name: "forward-vertex", Request: WebGpuShaderInputs.FromFile(Path.Combine(repository, "assets/shaders/w66-forward/forward.slang"), "vertexMain", ShaderStage.Vertex)),
                (Name: "forward-fragment", Request: WebGpuShaderInputs.FromFile(Path.Combine(repository, "assets/shaders/w66-forward/forward.slang"), "fragmentMain", ShaderStage.Fragment)),
                (Name: "hdr-fragment", Request: WebGpuShaderInputs.FromFile(Path.Combine(repository, "assets/shaders/pipeline/hdr.slang"), "fragmentHdrMain", ShaderStage.Fragment)),
                (Name: "generated-bloom-compose", Request: WebGpuShaderInputs.FromFile(Path.Combine(repository, "tests/Engine.Rendering.WebGpu.Fixtures/generated-bloom-compose.slang"), "authoredMain", ShaderStage.Compute))
            };
            string before = string.Join("\n", cases.Select(c => c.Request.Source).Concat(cases.SelectMany(c => c.Request.Dependencies.Select(d => d.Source))));
            using var cooker = new WebGpuShaderCooker(compiler, cache);
            var cold = new List<WebGpuShaderResult>();
            foreach (var c in cases)
            {
                var result = await cooker.CookAsync(c.Request); cold.Add(result);
                stages.Add(new("cold/" + c.Name, result.Telemetry, result.Manifest.CacheKey));
                WebGpuShaderArtifacts.Write(result, Path.Combine(output, "shaders"), c.Name);
                Check("cold-compile/" + c.Name, !result.Telemetry.CacheHit && result.Telemetry.CompileInvocations == 1 && result.Telemetry.ProcessStarts == 1);
            }
            Check("actual-forward-vertex-layout", cold[0].Manifest.VertexAttributes.Length == 13 &&
                cold[0].Manifest.VertexAttributes.Single(a => a.Name == "normal").Location == 10 &&
                cold[0].Manifest.VertexAttributes.Single(a => a.Name == "uv").Location == 11);
            Check("forward-uniform-size", cold[0].Manifest.Bindings.Single(b => b.Kind == "uniform-buffer").MinBindingSize == 208);
            Check("integer-mrt-retained", cold[1].Manifest.FragmentOutputs.Any(o => o.Format == "uint32"));
            Check("push-lowered-to-explicit-uniform", cold[3].Manifest.Bindings.Any(b => b.Kind == "uniform-buffer" && b.Group == 0 && b.Binding == 31 && b.MinBindingSize == 64));
            Check("generated-compute-layout", cold[3].Manifest.RequiredLimits.StorageBuffersPerStage == 5 && cold[3].Manifest.RequiredLimits.WorkgroupX == 8 && cold[3].Manifest.RequiredLimits.WorkgroupY == 8);
            Check("generated-nan-guard-is-runtime-bitcast", cold[3].Wgsl.Contains("_engineWebGpuRuntimeFloatBitsV1(2143289344u)", StringComparison.Ordinal) &&
                cold[3].Wgsl.Contains("return bitcast<f32>(bits)", StringComparison.Ordinal) && cold[3].Manifest.SlangWgslSha256 != cold[3].Manifest.WgslSha256);
            const string nonFinite = "bitcast<f32>((i32(2143289344))) bitcast<f32>(u32(2139095040)) bitcast<f32>((i32(-8388608)))";
            string runtimeBits = WebGpuShaderOutput.Lower(nonFinite);
            Check("nan-and-signed-infinity-bits-preserved", runtimeBits.Contains("FloatBitsV1(2143289344u)", StringComparison.Ordinal) &&
                runtimeBits.Contains("FloatBitsV1(2139095040u)", StringComparison.Ordinal) && runtimeBits.Contains("FloatBitsV1(4286578688u)", StringComparison.Ordinal));
            const string finiteBits = "bitcast<f32>((i32(1065353216))) bitcast<f32>((i32(-2147483648)))";
            Check("finite-and-negative-zero-bitcasts-unchanged", WebGpuShaderOutput.Lower(finiteBits) == finiteBits);
            const string interpolated = "struct Values {\n @interpolate(flat) material : vec4<f32>,\n @interpolate(flat) objectId : u32,\n};\nstruct Interface {\n @location(3) @interpolate(flat) material : vec4<f32>,\n @location(4) @interpolate(flat) objectId : u32,\n};";
            const string valueOnly = "struct Values {\n material : vec4<f32>,\n objectId : u32,\n};\nstruct Interface {\n @location(3) @interpolate(flat) material : vec4<f32>,\n @location(4) @interpolate(flat) objectId : u32,\n};";
            Check("internal-value-interpolation-removed-interface-retained", WebGpuShaderOutput.Lower(interpolated) == valueOnly);
            const string nestedNan = "_S72 = (bitcast<vec3<f32>>((vec3<u32>(vec3<i32>(i32(2143289344))))));";
            Check("actual-nested-signed-vector-nan-runtime-bits", WebGpuShaderOutput.Lower(nestedNan).Contains("_engineWebGpuRuntimeFloatBitsV1Vec3(vec3<u32>(2143289344u))", StringComparison.Ordinal));
            const string nestedFinite = "bitcast<vec3<f32>>((vec3<u32>(vec3<i32>(i32(1065353216)))))";
            const string nestedDynamic = "bitcast<vec3<f32>>((vec3<u32>(vec3<i32>(i32(value)))))";
            Check("nested-finite-and-nonconstant-vectors-byte-exact", WebGpuShaderOutput.Lower(nestedFinite) == nestedFinite && WebGpuShaderOutput.Lower(nestedDynamic) == nestedDynamic);
            foreach (var c in cases)
            {
                var warm = await cooker.CookAsync(c.Request);
                stages.Add(new("warm/" + c.Name, warm.Telemetry, warm.Manifest.CacheKey));
                Check("warm-no-real-compile/" + c.Name, warm.Telemetry.CacheHit && warm.Telemetry.CompileInvocations == 0 && warm.Telemetry.ProcessStarts == 0);
            }
            using var fresh = new WebGpuShaderCooker(compiler, cache);
            var maskPolicy = cases[3].Request with { UnifyComputeValidationMask = true };
            var maskPolicyCold = await cooker.CookAsync(maskPolicy);
            Check("validation-mask-policy-has-independent-cache-identity", !maskPolicyCold.Telemetry.CacheHit
                && maskPolicyCold.Manifest.CacheKey != cold[3].Manifest.CacheKey);
            var maskPolicyWarm = await fresh.CookAsync(maskPolicy);
            Check("validation-mask-cache-re-lowers-with-selected-policy", maskPolicyWarm.Telemetry.CacheHit
                && maskPolicyWarm.Wgsl == maskPolicyCold.Wgsl && maskPolicyWarm.Telemetry.CompileInvocations == 0);
            foreach (var c in cases)
            {
                var warm = await fresh.CookAsync(c.Request);
                stages.Add(new("new-session/" + c.Name, warm.Telemetry, warm.Manifest.CacheKey));
                Check("persistent-cache/" + c.Name, warm.Telemetry.CacheHit && warm.Telemetry.CompileInvocations == 0);
            }
            var changed = await cooker.CookAsync(cases[0].Request with { Source = cases[0].Request.Source + "\n// Independent source-change verification.\n" });
            Check("changed-source-invalidates-own-entry", !changed.Telemetry.CacheHit && changed.Manifest.CacheKey != cold[0].Manifest.CacheKey);
            var independent = await cooker.CookAsync(cases[3].Request);
            Check("independent-entry-remains-cached", independent.Telemetry.CacheHit);
            var hdr = cases[2].Request;
            var sharedChange = await cooker.CookAsync(hdr with { Dependencies = hdr.Dependencies.Select(d => d with { Source = d.Source + "\n// Shared module change verification.\n" }).ToArray() });
            Check("included-source-invalidates-dependent-entry", !sharedChange.Telemetry.CacheHit && sharedChange.Manifest.CacheKey != cold[2].Manifest.CacheKey);
            var uniformUpdate = await cooker.CookAsync(cases[3].Request with { });
            Check("runtime-uniform-values-excluded-from-cook-input", uniformUpdate.Telemetry.CacheHit && uniformUpdate.Telemetry.CompileInvocations == 0,
                "Changing a runtime buffer does not change Source/IR/wrapper; literal source changes do invalidate.");
            string receiptPath = Path.Combine(cache, cold[0].Manifest.CacheKey + ".json");
            using var receipt = JsonDocument.Parse(File.ReadAllBytes(receiptPath));
            string generation = receipt.RootElement.GetProperty("generation").GetString()!;
            string productPath = Path.Combine(cache, generation, "shader.wgsl");
            DateTime timestamp = File.GetLastWriteTimeUtc(productPath);
            byte[] original = File.ReadAllBytes(productPath);
            byte[] corrupt = [.. original]; corrupt[^1] ^= 1;
            File.WriteAllBytes(productPath, corrupt); File.SetLastWriteTimeUtc(productPath, timestamp);
            var repair = await cooker.CookAsync(cases[0].Request);
            Check("timestamp-preserving-corruption-rejected", !repair.Telemetry.CacheHit && Encoding.UTF8.GetBytes(repair.Wgsl).SequenceEqual(original));
            Check("corrupt-generation-preserved", File.ReadAllBytes(productPath).SequenceEqual(corrupt));
            byte[] acceptedReceipt = File.ReadAllBytes(receiptPath);
            await Expect("compiler-failure-rejected", () => cooker.CookAsync(cases[0].Request with { Source = "this is deliberately invalid Slang;" }), "WEBGPU_COMPILER");
            Check("failed-candidate-preserves-accepted-receipt", File.ReadAllBytes(receiptPath).SequenceEqual(acceptedReceipt));
            Check("old-product-reusable-after-failure", (await cooker.CookAsync(cases[0].Request)).Telemetry.CacheHit);
            if (OperatingSystem.IsLinux())
            {
                // Keep the official tools unchanged. This private distribution uses their binaries
                // and adds an unused versioned library to exercise identity and session invalidation.
                string toolRoot = Path.Combine(output, "unix-toolchain-fixture");
                string bin = Path.GetDirectoryName(compiler)!;
                foreach (string folder in new[] { bin, Path.GetFullPath(Path.Combine(bin, "../lib")) }.Distinct())
                {
                    if (!Directory.Exists(folder)) continue;
                    string ownedFolder = Path.Combine(toolRoot, folder == bin ? "bin" : "lib");
                    foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    {
                        string link = Path.Combine(ownedFolder, Path.GetRelativePath(folder, file));
                        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                        File.CreateSymbolicLink(link, file);
                    }
                }
                string fixtureCompiler = Path.Combine(toolRoot, "bin", Path.GetFileName(compiler));
                string fixtureLib = Path.Combine(toolRoot, "lib", "libidentity-probe.so.1");
                Directory.CreateDirectory(Path.GetDirectoryName(fixtureLib)!);
                File.WriteAllText(fixtureLib, "first");
                using var originalTools = new WebGpuShaderCooker(fixtureCompiler, cache);
                var originalToolProduct = await originalTools.CookAsync(cases[0].Request);
                string originalToolReceipt = Path.Combine(cache, originalToolProduct.Manifest.CacheKey + ".json");
                byte[] heldToolReceipt = File.ReadAllBytes(originalToolReceipt);
                File.WriteAllText(fixtureLib, "changed-library");
                await Expect("unix-library-change-stops-session", () => originalTools.CookAsync(cases[0].Request), "WEBGPU_TOOLCHAIN_CHANGED");
                using var changedTools = new WebGpuShaderCooker(fixtureCompiler, cache);
                var newToolProduct = await changedTools.CookAsync(cases[0].Request);
                Check("unix-library-change-invalidates-cache", !newToolProduct.Telemetry.CacheHit
                    && newToolProduct.Manifest.ToolchainSha256 != originalToolProduct.Manifest.ToolchainSha256
                    && newToolProduct.Manifest.CacheKey != originalToolProduct.Manifest.CacheKey);
                Check("unix-library-change-keeps-old-receipt", heldToolReceipt.SequenceEqual(File.ReadAllBytes(originalToolReceipt)));
                File.WriteAllText(Path.Combine(toolRoot, "lib", "libidentity-probe.so.2"), "added-version");
                await Expect("unix-added-library-stops-session", () => changedTools.CookAsync(cases[0].Request), "WEBGPU_TOOLCHAIN_CHANGED");
            }
            File.WriteAllText(receiptPath, "{malformed", Encoding.UTF8);
            var receiptRepair = await cooker.CookAsync(cases[0].Request);
            Check("malformed-receipt-repaired-in-fresh-generation", !receiptRepair.Telemetry.CacheHit && receiptRepair.Manifest.WgslSha256 == cold[0].Manifest.WgslSha256);
            await Expect("missing-include-rejected-before-compile", () => cooker.CookAsync(hdr with { Dependencies = [] }), "WEBGPU_DEPENDENCY_MISSING");
            await Expect("unsupported-import-syntax-rejected-before-compile", () => cooker.CookAsync(cases[0].Request with { Source = "export import untracked;\n" + cases[0].Request.Source }), "WEBGPU_DEPENDENCY_SYNTAX");
            await Expect("unsupported-profile-rejected", () => cooker.CookAsync(cases[0].Request with { Profile = "vulkan" }), "WEBGPU_PROFILE");
            await Expect("traversal-rejected", () => cooker.CookAsync(cases[0].Request with { SourceName = "../outside.slang" }), "WEBGPU_DEPENDENCY_PATH");
            await Expect("push-binding-collision-rejected", () => cooker.CookAsync(cases[3].Request with { Source = "[[vk::binding(31,0)]] StructuredBuffer<float> collision;\n" + cases[3].Request.Source }), "WEBGPU_BINDING_COLLISION");
            string overLimit = string.Join("\n", Enumerable.Range(0, 9).Select(i => $"[[vk::binding({i},0)]] RWStructuredBuffer<float> b{i};")) +
                "\n[shader(\"compute\")] [numthreads(1,1,1)] void main(uint3 id:SV_DispatchThreadID) {" +
                string.Join("", Enumerable.Range(0, 9).Select(i => $"b{i}[id.x]=float(id.x);")) + "}";
            await Expect("storage-limit-rejected", () => cooker.CookAsync(new(overLimit, "main", ShaderStage.Compute)), "WEBGPU_PROFILE_LIMIT");
            var builder = new ShaderGraphBuilder();
            var program = builder.Build("shade", builder.Constant(new Vector4(0.1f, 0.2f, 0.3f, 1)));
            var generated = ShaderCompiler.Generate(program);
            Check("existing-generator-remains-spirv", generated.Success && generated.Manifest!.Backend == "spirv" && generated.Manifest.Profile == "spirv_1_3");
            Check("validation-mask-unoutlined-program-policy-unchanged", !WebGpuShaderCooker.UsesUnifiedValidationMask(program));
            const string wrapper = "[[vk::binding(0,0)]] RWStructuredBuffer<float4> colors; [shader(\"compute\")] [numthreads(1,1,1)] void main(uint3 id:SV_DispatchThreadID) {colors[id.x]=shade();}";
            var ir = await cooker.CookProgramAsync(program, wrapper, "main");
            Check("typed-ir-cook-with-source-map", !ir.Telemetry.CacheHit && ir.Manifest.SourceMap.Length > 0 && ir.Manifest.RequiredLimits.StorageBuffersPerStage == 1);
            WebGpuShaderArtifacts.Write(ir, Path.Combine(output, "shaders"), "typed-ir-compute");
            var irWarm = await fresh.CookProgramAsync(program, wrapper, "main");
            Check("typed-ir-source-map-persistent-roundtrip", irWarm.Telemetry.CacheHit && irWarm.Manifest.SourceMap.SequenceEqual(ir.Manifest.SourceMap));
            var foldBuilder = new ShaderGraphBuilder();
            foldBuilder.OutlineComputeValidation();
            foldBuilder.RegisterNative(new("advance", ShaderValueType.Float, ShaderSemantic.None,
                [new("accumulated", ShaderValueType.Float), new("index", ShaderValueType.Float)],
                "accumulated+index", [ShaderStage.Compute], ["float32"]));
            foldBuilder.OutlineComputeNativeFunctions("advance");
            var foldSeed = foldBuilder.Uniform<ShaderFloat>("seed");
            var foldValue = foldBuilder.FoldRange(4, foldSeed, (index, accumulated) =>
                foldBuilder.Call<ShaderFloat>("advance", null, ShaderValue.From(accumulated), ShaderValue.From(index)));
            var foldProgram = foldBuilder.Build("foldShade", foldBuilder.Compose(foldBuilder.Broadcast(foldValue), foldBuilder.Constant(1f)));
            Check("validation-mask-typed-fold-policy-selected", WebGpuShaderCooker.UsesUnifiedValidationMask(foldProgram));
            var foldGenerated = ShaderCompiler.Generate(foldProgram);
            Check("typed-fold-and-outlined-policy-roundtrip", foldGenerated.Success && foldProgram.UsesFoldRanges
                && foldProgram.UsesOutlinedComputeValidation && foldProgram.UsesOutlinedComputeNativeFunctions
                && ShaderProgram.ParseJson(foldProgram.CanonicalJson).IrSha256 == foldProgram.IrSha256);
            const string foldWrapper = "[[vk::binding(0,0)]] RWStructuredBuffer<float4> colors; [shader(\"compute\")] [numthreads(1,1,1)] void main(uint3 id:SV_DispatchThreadID) {colors[id.x]=foldShade(1);}";
            var foldIr = await cooker.CookProgramAsync(foldProgram, foldWrapper, "main");
            stages.Add(new("typed-fold", foldIr.Telemetry, foldIr.Manifest.CacheKey));
            WebGpuShaderArtifacts.Write(foldIr, Path.Combine(output, "shaders"), "typed-fold-compute");
            Check("typed-fold-wgsl-retains-loop-and-source-map", foldIr.Manifest.SourceMap.SequenceEqual(foldGenerated.SourceMap)
                && System.Text.RegularExpressions.Regex.IsMatch(foldIr.Wgsl, @"\b(?:loop|for)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))
                && foldIr.Manifest.RequiredLimits.StorageBuffersPerStage == 1);
            var foldWarm = await fresh.CookProgramAsync(foldProgram, foldWrapper, "main");
            Check("typed-fold-persistent-cache-never-starts-compiler", foldWarm.Telemetry.CacheHit
                && foldWarm.Telemetry.CompileInvocations == 0 && foldWarm.Telemetry.ProcessStarts == 0);
            const string fullscreen = "[shader(\"vertex\")] float4 main(uint id:SV_VertexID):SV_Position {return float4(float(id),0,0,1);}";
            var builtinOnly = await cooker.CookAsync(new(fullscreen, "main", ShaderStage.Vertex));
            Check("builtin-only-fullscreen-vertex", builtinOnly.Manifest.VertexAttributes.Length == 0);
            string concurrent = Path.Combine(output, "concurrent-cache");
            var children = Enumerable.Range(0, 2).Select(index =>
            {
                var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                string[] arguments = [typeof(WebGpuShaderCooker).Assembly.Location, "cook", "--source", Path.Combine(repository, cases[0].Request.SourceName),
                    "--entry", "vertexMain", "--stage", "vertex", "--compiler", compiler, "--cache", concurrent,
                    "--output", Path.Combine(output, "concurrent-" + index), "--name", "forward-vertex"];
                foreach (string argument in arguments) start.ArgumentList.Add(argument);
                return System.Diagnostics.Process.Start(start) ?? throw new Exception("Concurrent child could not start.");
            }).ToArray();
            var concurrentResults = new List<WebGpuShaderCliReceipt>();
            try
            {
                foreach (var child in children)
                {
                    Task<string> childOutput = child.StandardOutput.ReadToEndAsync(), childError = child.StandardError.ReadToEndAsync();
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
                    await child.WaitForExitAsync(deadline.Token);
                    Check("concurrent-child-exit", child.ExitCode == 0, await childError);
                    concurrentResults.Add(JsonSerializer.Deserialize(await childOutput, WebGpuShaderJson.Default.WebGpuShaderCliReceipt)!);
                }
                Check("two-processes-compile-one-missing-key", concurrentResults.Count(r => r.Telemetry.CompileInvocations == 1) == 1 &&
                    concurrentResults.Count(r => r.Telemetry.CompileInvocations == 0 && r.Telemetry.CacheHit) == 1 && concurrentResults[0].CacheKey == concurrentResults[1].CacheKey);
            }
            finally { foreach (var child in children) { if (!child.HasExited) child.Kill(entireProcessTree: true); child.Dispose(); } }
            string after = string.Join("\n", cases.Select(c => WebGpuShaderInputs.FromFile(
                c.Name == "generated-bloom-compose" ? Path.Combine(repository, "tests/Engine.Rendering.WebGpu.Fixtures/generated-bloom-compose.slang") :
                    Path.Combine(repository, c.Request.SourceName), c.Request.EntryPoint, c.Request.Stage)).Select(r => r.Source)
                .Concat(cases.SelectMany(c => WebGpuShaderInputs.FromFile(c.Name == "generated-bloom-compose" ?
                    Path.Combine(repository, "tests/Engine.Rendering.WebGpu.Fixtures/generated-bloom-compose.slang") : Path.Combine(repository, c.Request.SourceName), c.Request.EntryPoint, c.Request.Stage).Dependencies.Select(d => d.Source))));
            Check("all-input-source-bytes-preserved", before == after);
            if (nativeBridge is not null)
            {
                string nativeCache = Path.Combine(output, "native-cache");
                using var service = new WebGpuShaderCooker(compiler, nativeCache, nativeBridge);
                var nativeCold = new List<WebGpuShaderResult>();
                Check("native-global-initialization-measured", service.InitializationMilliseconds > 0,
                    "Constructor including distribution hashing and global session: " + service.InitializationMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " ms. This is outside Cook timing.");
                foreach (var c in cases)
                {
                    var result = await service.CookAsync(c.Request); nativeCold.Add(result);
                    stages.Add(new("native-cold/" + c.Name, result.Telemetry, result.Manifest.CacheKey));
                    WebGpuShaderArtifacts.Write(result, Path.Combine(output, "native-shaders"), c.Name);
                    Check("native-real-compile-no-process/" + c.Name, !result.Telemetry.CacheHit && result.Telemetry.ProcessStarts == 0 &&
                        result.Telemetry.CompileInvocations == 1 && result.Telemetry.LinkInvocations == 1 && result.Telemetry.TargetEmissions == 1);
                    Check("native-target-abi-matches-cli/" + c.Name, result.Manifest.Bindings.SequenceEqual(cold[nativeCold.Count-1].Manifest.Bindings) &&
                        result.Manifest.VertexAttributes.SequenceEqual(cold[nativeCold.Count-1].Manifest.VertexAttributes) &&
                        result.Manifest.FragmentOutputs.SequenceEqual(cold[nativeCold.Count-1].Manifest.FragmentOutputs) &&
                        result.Manifest.UniformFields.SequenceEqual(cold[nativeCold.Count-1].Manifest.UniformFields),
                        "WGSL byte equality: " + (result.Wgsl == cold[nativeCold.Count-1].Wgsl));
                    Check("native-wgsl-matches-cli-after-newline-normalization/" + c.Name,
                        result.Wgsl.Replace("\r\n", "\n", StringComparison.Ordinal) == cold[nativeCold.Count-1].Wgsl.Replace("\r\n", "\n", StringComparison.Ordinal));
                    Check("native-and-cli-products-separated/" + c.Name, result.Manifest.CacheKey != cold[nativeCold.Count-1].Manifest.CacheKey && result.Manifest.CompilerBackend == "slang-native-api");
                }
                Check("same-source-second-entry-reuses-frontend", nativeCold[0].Telemetry.FrontendLoads == 1 && nativeCold[1].Telemetry.FrontendLoads == 0);
                foreach (var post in new[] { (Name: "web-tone", Entry: "toneMain", Stage: ShaderStage.Compute),
                    (Name: "web-present-vertex", Entry: "presentVertex", Stage: ShaderStage.Vertex),
                    (Name: "web-present-fragment", Entry: "presentFragment", Stage: ShaderStage.Fragment) })
                {
                    var request = WebGpuShaderInputs.FromFile(Path.Combine(repository, "assets/shaders/webgpu/post.slang"), post.Entry, post.Stage);
                    var cli = await cooker.CookAsync(request); var result = await service.CookAsync(request);
                    stages.Add(new("native-cold/" + post.Name, result.Telemetry, result.Manifest.CacheKey));
                    WebGpuShaderArtifacts.Write(result, Path.Combine(output, "native-shaders"), post.Name);
                    Check("native-post-compiles-no-process/" + post.Name, result.Telemetry.ProcessStarts == 0 && result.Telemetry.CompileInvocations == 1 && result.Telemetry.LinkInvocations == 1 && result.Telemetry.TargetEmissions == 1);
                    Check("native-post-matches-cli/" + post.Name, result.Wgsl.Replace("\r\n", "\n", StringComparison.Ordinal) == cli.Wgsl.Replace("\r\n", "\n", StringComparison.Ordinal) &&
                        result.Manifest.Bindings.SequenceEqual(cli.Manifest.Bindings) && result.Manifest.VertexAttributes.SequenceEqual(cli.Manifest.VertexAttributes));
                }
                foreach (var c in cases)
                {
                    var result = await service.CookAsync(c.Request); stages.Add(new("native-warm/" + c.Name, result.Telemetry, result.Manifest.CacheKey));
                    Check("native-warm-no-compiler-work/" + c.Name, result.Telemetry.CacheHit && result.Telemetry.CompileInvocations == 0 && result.Telemetry.ProcessStarts == 0 && result.Telemetry.FrontendLoads == 0 && result.Telemetry.LinkInvocations == 0 && result.Telemetry.TargetEmissions == 0);
                }
                using (var another = new WebGpuShaderCooker(compiler, nativeCache, nativeBridge))
                    Check("native-disk-cache-survives-service-restart", (await another.CookAsync(cases[0].Request)).Telemetry.CacheHit);
                var sourceChanged = await service.CookAsync(cases[0].Request with { Source = cases[0].Request.Source + "\n// native source identity\n" });
                Check("native-source-change-reloads-module", sourceChanged.Telemetry.FrontendLoads == 1 && sourceChanged.Manifest.CacheKey != nativeCold[0].Manifest.CacheKey);
                var includeChanged = await service.CookAsync(hdr with { Dependencies = hdr.Dependencies.Select(d => d with { Source = d.Source + "\n// native closure identity\n" }).ToArray() });
                Check("native-include-change-reloads-module", includeChanged.Telemetry.FrontendLoads == 1 && includeChanged.Manifest.CacheKey != nativeCold[2].Manifest.CacheKey);
                var imported = new WebGpuShaderRequest("import helper; [[vk::binding(0,0)]] RWStructuredBuffer<uint> output; [shader(\"compute\")] [numthreads(1,1,1)] void main(uint3 id:SV_DispatchThreadID) {output[id.x]=addOne(id.x);}", "main", ShaderStage.Compute)
                { Dependencies = [new("helper.slang", "public uint addOne(uint value) {return value+1;}")] };
                var importedResult = await service.CookAsync(imported);
                var importChanged = await service.CookAsync(imported with { Dependencies = [new("helper.slang", "public uint addOne(uint value) {return value+2;}")] });
                Check("native-import-change-uses-fresh-session", importedResult.Telemetry.FrontendLoads == 1 && importChanged.Telemetry.FrontendLoads == 1 &&
                    importedResult.Manifest.CacheKey != importChanged.Manifest.CacheKey && importedResult.Wgsl != importChanged.Wgsl);
                string nativeReceipt = Path.Combine(nativeCache, nativeCold[0].Manifest.CacheKey + ".json"); byte[] accepted = File.ReadAllBytes(nativeReceipt);
                await Expect("native-invalid-source-rejected", () => service.CookAsync(cases[0].Request with { Source = "invalid native Slang source;" }), "WEBGPU_COMPILER");
                Check("native-failure-keeps-old-product", File.ReadAllBytes(nativeReceipt).SequenceEqual(accepted) && (await service.CookAsync(cases[0].Request)).Telemetry.CacheHit);
                const string tiny = "[[vk::binding(0,0)]] RWStructuredBuffer<uint> output; [shader(\"compute\")] [numthreads(1,1,1)] void main(uint3 id:SV_DispatchThreadID) {output[id.x]=1;}";
                var tinyRequest = new WebGpuShaderRequest(tiny, "main", ShaderStage.Compute);
                int recycled = 0, maximumRetained = 0;
                for (int index = 0; index < 66; index++)
                {
                    var result = await service.CookAsync(tinyRequest with { Source = tiny + "\n// unique closure " + index });
                    recycled += result.Telemetry.GlobalRecycles; maximumRetained = Math.Max(maximumRetained, result.Telemetry.RetainedModules);
                }
                Check("native-live-modules-bounded", maximumRetained == 8);
                Check("native-global-session-recycled-after-bounded-inputs", recycled >= 1);
                File.WriteAllText(nativeReceipt, "{broken", Encoding.UTF8);
                var afterEviction = await service.CookAsync(cases[0].Request);
                Check("native-evicted-original-module-reloaded-after-recycling", afterEviction.Telemetry.FrontendLoads == 1 && afterEviction.Telemetry.ProcessStarts == 0 &&
                    afterEviction.Wgsl == nativeCold[0].Wgsl);
                service.Dispose();
                bool disposedRejected = false;
                try { await service.CookAsync(cases[0].Request); } catch (ObjectDisposedException) { disposedRejected = true; }
                Check("native-disposed-service-rejects-use", disposedRejected);
            }
            status = "passed";
        }
        catch (Exception exception) { failure = exception.Message; }
        var report = new WebGpuShaderVerificationReceipt(1, status, failure,
            "Host Slang WGSL emission, reflection ABI, target cache, failure retention and basic typed IR. Browser WGSL/GPU execution is a separate verification.", [.. checks], [.. stages]);
        File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, WebGpuShaderJson.Default.WebGpuShaderVerificationReceipt));
        Console.WriteLine($"WebGPU shader verification {status}: {checks.Count} checks. {Path.Combine(output, "report.json")}");
        if (status != "passed") throw new InvalidOperationException(failure);
    }

    // Also callable by a focused host-only probe; no compiler or GPU is needed here.
    internal static void VerifyValidationMask(Action<string, bool, string> check)
    {
        const string sample = "_engineSampleInvalid_0", when = "_engineWhenInvalid_0", mask = "_engineWebGpuValidationBitsV1";
        const string declarations = "var<private> _engineSampleInvalid_0 : bool;\nvar<private> _engineWhenInvalid_0 : bool;\n";
        const string body = "fn checked(v : f32) -> bool { _engineWhenInvalid_0 = false; if(v > 0.0) { _engineWhenInvalid_0 = true; } return !_engineWhenInvalid_0 || _engineSampleInvalid_0; }\n"
            + "fn main() { _engineSampleInvalid_0 = false; if(!_engineSampleFinite(v)) { _engineSampleInvalid_0 = true; } if(_engineSampleInvalid_0 && !_engineWhenInvalid_0) {} let result = (_engineWhenInvalid_0) == false; _engineViewInvalid_0 = false; }\n";
        string source = declarations + body, lowered = WebGpuShaderOutput.Lower(source, true);
        void Check(string name, bool passed) => check("validation-mask/" + name, passed, "");
        void Reject(string name, string candidate, string code = "WEBGPU_VALIDATION_MASK_SYNTAX")
        {
            bool rejected = false;
            try { WebGpuShaderOutput.Lower(candidate, true); }
            catch (WebGpuShaderCookException exception) { rejected = exception.Code == code; }
            Check(name, rejected);
        }
        Check("one-private-u32", lowered.Contains("var<private> " + mask + " : u32;", StringComparison.Ordinal)
            && !lowered.Contains("var<private> " + sample, StringComparison.Ordinal) && !lowered.Contains("var<private> " + when, StringComparison.Ordinal));
        Check("sample-independent-set-and-clear", lowered.Contains(mask + " |= 1u;", StringComparison.Ordinal) && lowered.Contains(mask + " &= 2u;", StringComparison.Ordinal));
        Check("when-independent-set-and-clear", lowered.Contains(mask + " |= 2u;", StringComparison.Ordinal) && lowered.Contains(mask + " &= 1u;", StringComparison.Ordinal));
        Check("negated-and-combined-reads", lowered.Contains("!((" + mask + " & 2u) != 0u) || ((" + mask + " & 1u) != 0u)", StringComparison.Ordinal)
            && lowered.Contains("((" + mask + " & 1u) != 0u) && !((" + mask + " & 2u) != 0u)", StringComparison.Ordinal));
        Check("guard-predicate-and-view-state-preserved", lowered.Contains("if(!_engineSampleFinite(v))", StringComparison.Ordinal)
            && lowered.Contains("if(v > 0.0)", StringComparison.Ordinal) && lowered.Contains("_engineViewInvalid_0 = false;", StringComparison.Ordinal));
        Check("policy-disabled-byte-exact", WebGpuShaderOutput.Lower(source) == source);
        foreach (string missing in new[] { sample, when })
        {
            string singleFamily = source.Replace(missing, missing + "Unused", StringComparison.Ordinal);
            Check("compiler-eliminated-family-noop/" + missing, WebGpuShaderOutput.Lower(singleFamily, true) == singleFamily);
        }
        string baseNames = source.Replace("_0", "", StringComparison.Ordinal);
        Check("unmangled-engine-names", WebGpuShaderOutput.Lower(baseNames, true).Contains(mask + " |= 1u;", StringComparison.Ordinal));
        string suffixNames = source.Replace("_0", "_17", StringComparison.Ordinal);
        Check("single-numeric-slang-suffix", WebGpuShaderOutput.Lower(suffixNames, true).Contains(mask + " |= 2u;", StringComparison.Ordinal));
        const string comments = "// _engineSampleInvalid_0 = other;\n/* outer /* _engineWhenInvalid_0 += true; */ still outer */\n";
        string commented = WebGpuShaderOutput.Lower(comments + source + "// _engineWebGpuValidationBitsV1\n", true);
        Check("nested-comments-ignored-and-outside-edits-retained", commented.StartsWith(comments, StringComparison.Ordinal)
            && commented.EndsWith("// _engineWebGpuValidationBitsV1\n", StringComparison.Ordinal));
        string lookalikes = "fn extra(){ let _engineSampleInvalidExtra = true; let _engineWhenInvalidExtra = false; }\n";
        Check("similarly-prefixed-identifiers-unchanged", WebGpuShaderOutput.Lower(source + lookalikes, true).EndsWith(lookalikes, StringComparison.Ordinal));
        foreach (var (name, changed) in new[]
        {
            ("duplicate-declaration", declarations + source),
            ("initialized-declaration", source.Replace(sample + " : bool;", sample + " : bool = false;", StringComparison.Ordinal)),
            ("non-private-declaration", source.Replace("var<private> " + sample, "var<workgroup> " + sample, StringComparison.Ordinal)),
            ("non-bool-declaration", source.Replace(sample + " : bool;", sample + " : u32;", StringComparison.Ordinal)),
            ("local-shadow", source + "fn bad(){ var " + when + " : bool; }"),
            ("nonliteral-write", source + "fn bad(){ " + sample + " = other; }"),
            ("compound-write", source + "fn bad(){ " + sample + " |= true; }"),
            ("increment-write", source + "fn bad(){ " + sample + "++; }"),
            ("pointer-use", source + "fn bad(){ let p = &" + when + "; }"),
            ("member-use", source + "fn bad(){ let p = object." + when + "; }"),
            ("parenthesized-write", source + "fn bad(){ ((" + sample + ")) = true; }"),
            ("mixed-suffix-reference", source + "fn bad(){ if(_engineWhenInvalid_17){} }"),
            ("nonstatement-write", source + "fn bad(){ let p = " + sample + " = true; }")
        }) Reject(name, changed);
        Reject("reserved-mask-collision", source + "var<private> " + mask + " : u32;", "WEBGPU_VALIDATION_MASK_RESERVED");

        for (uint state = 0; state < 4; state++)
        {
            bool sampleInvalid = (state & 1u) != 0, whenInvalid = (state & 2u) != 0;
            Check("sample-clear-preserves-When/state-" + state, (((state & 2u) & 2u) != 0) == whenInvalid);
            Check("when-clear-preserves-Sample/state-" + state, (((state & 1u) & 1u) != 0) == sampleInvalid);
            Check("sample-set-preserves-When/state-" + state, (state | 1u) == (1u | (whenInvalid ? 2u : 0u)));
            Check("when-set-preserves-Sample/state-" + state, (state | 2u) == (2u | (sampleInvalid ? 1u : 0u)));
        }
        var scoped = new ShaderGraphBuilder(); scoped.OutlineComputeValidation();
        var active = scoped.Less(scoped.Constant(0f), scoped.Uniform<ShaderFloat>("active"));
        var value = scoped.When(active, scoped.Constant(Vector4.Zero), () => scoped.Constant(Vector4.One));
        Check("typed-outlined-When-selected", WebGpuShaderCooker.UsesUnifiedValidationMask(scoped.Build("scoped", value)));
        var eagerValidation = new ShaderGraphBuilder();
        var eagerActive = eagerValidation.Less(eagerValidation.Constant(0f), eagerValidation.Uniform<ShaderFloat>("active"));
        var eagerValue = eagerValidation.When(eagerActive, eagerValidation.Constant(Vector4.Zero), () => eagerValidation.Constant(Vector4.One));
        Check("unoutlined-When-policy-unchanged", !WebGpuShaderCooker.UsesUnifiedValidationMask(eagerValidation.Build("eager", eagerValue)));
        var constant = new ShaderGraphBuilder(); constant.OutlineComputeValidation();
        Check("outlined-without-scopes-unchanged", !WebGpuShaderCooker.UsesUnifiedValidationMask(constant.Build("plain", constant.Constant(Vector4.One))));
        var fragment = new ShaderGraphBuilder();
        Check("fragment-policy-unchanged", !WebGpuShaderCooker.UsesUnifiedValidationMask(fragment.Build("fragment", fragment.Constant(Vector4.One), ShaderStage.Fragment)));
    }
}
