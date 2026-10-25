using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Factory declarations come from GeometryLod.Probe. This executable never loads Vulkan.</summary>
internal static class WebGpuGeometryDistanceLodVerification
{
    internal static async Task RunAsync(string outputDirectory, string fixturesDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory), input = Path.GetFullPath(fixturesDirectory);
        if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Verification output must be new.");
        string[] files = Directory.GetFiles(input, "geometry-distance-*.plan.json").Order(StringComparer.Ordinal).ToArray();
        if (files.Length == 0) throw new ArgumentException("Actual GeometryLod.Probe distance declarations are required.");
        Directory.CreateDirectory(output);
        // Numeric stress fixtures retain the real factory's packing/grid/History contract.
        // Only the legal authored expression is changed; no backend-only test shader is substituted.
        string seedPath = files.Single(p => Path.GetFileName(p) == "geometry-distance-True-7x11-stride4.plan.json");
        string stressDirectory = Path.Combine(output, "stress-inputs"); Directory.CreateDirectory(stressDirectory);
        foreach (string stress in new[] { "nonlinear-base", "wave", "radius-violation", "nan-full", "nan-reference" })
        {
            var json = JsonNode.Parse(await File.ReadAllTextAsync(seedPath))!.AsObject();
            json["geometryInputs"]![0]!["bounds"]!["minimum"]![1] = -4f;
            json["geometryInputs"]![0]!["bounds"]!["maximum"]![1] = 4f;
            var passJson = json["passes"]!.AsArray().Select(n => n!.AsObject()).Single(p => p["id"]!.GetValue<string>() == "fixture-geometry");
            var ir = passJson["program"]!.AsObject(); var functions = ir["nativeFunctions"]!.AsArray(); var nodes = ir["nodes"]!.AsArray();
            int rootId = ir["computePairOutputs"]!["first"]!["nodeId"]!.GetValue<int>();
            var root = nodes[rootId]!; int positionId = root["arguments"]![1]!.GetValue<int>();
            int referenceId = root["arguments"]![5]!.GetValue<int>();
            var affine = functions.Single(n => n!["name"]!.GetValue<string>() == "fixtureAffinePosition")!.AsObject();
            if (stress == "nonlinear-base") affine["expression"] = "float3((uv.x-0.5)*size.x,sin(uv.x*6.0)+cos(uv.y*5.0),(uv.y-0.5)*size.y)";
            else if (stress == "nan-reference")
            {
                var bad = affine.DeepClone().AsObject(); bad["name"] = "fixtureInvalidReference";
                bad["expression"] = "float3((uv.x-0.5)*size.x,asfloat(2143289344),(uv.y-0.5)*size.y)";
                functions.Add(bad); nodes[referenceId]!["name"] = "fixtureInvalidReference";
            }
            else
            {
                var full = affine.DeepClone().AsObject(); full["name"] = "fixtureFullPosition";
                full["expression"] = stress == "radius-violation" ? "float3((uv.x-0.5)*size.x,3.0,(uv.y-0.5)*size.y)"
                    : stress == "nan-full" ? "float3((uv.x-0.5)*size.x,asfloat(2143289344),(uv.y-0.5)*size.y)"
                    : "float3((uv.x-0.5)*size.x,0.5*sin(uv.x*10.0+uv.y*6.0),(uv.y-0.5)*size.y)";
                functions.Add(full); nodes[positionId]!["name"] = "fixtureFullPosition";
                if (stress == "wave")
                {
                    int fieldId = ir["computePairOutputs"]!["second"]!["nodeId"]!.GetValue<int>();
                    int gridUv = root["arguments"]![3]!.GetValue<int>();
                    nodes[fieldId]!["operation"] = "Native"; nodes[fieldId]!["name"] = "fixtureVaryingField";
                    nodes[fieldId]!["arguments"] = new JsonArray(gridUv); nodes[fieldId]!["values"] = new JsonArray();
                    functions.Add(JsonNode.Parse("""{"name":"fixtureVaryingField","returnType":"Float4","returnSemantic":"None","parameters":[{"name":"uv","type":"Float2","semantic":"None"}],"expression":"float4(uv.x*uv.x,uv.y*uv.y,uv.x*uv.y,1.0)","stages":["Compute"],"requiredCapabilities":["float32"]}"""));
                    var normal = nodes[root["arguments"]![2]!.GetValue<int>()]!;
                    foreach ((string suffix, int argument, string expression) in new[] {
                        ("X", 0, "float3(1.0,5.0*cos(uv.x*10.0+uv.y*6.0)/size.x,0.0)"),
                        ("Z", 1, "float3(0.0,3.0*cos(uv.x*10.0+uv.y*6.0)/size.y,1.0)") })
                    {
                        var tangent = nodes[normal["arguments"]![argument]!.GetValue<int>()]!;
                        tangent["operation"] = "Native"; tangent["name"] = "fixtureTangent" + suffix;
                        tangent["arguments"] = new JsonArray(gridUv, nodes[positionId]!["arguments"]![1]!.GetValue<int>()); tangent["values"] = new JsonArray();
                        var function = affine.DeepClone().AsObject(); function["name"] = "fixtureTangent" + suffix; function["expression"] = expression;
                        functions.Add(function);
                    }
                }
            }
            string stressPath = Path.Combine(stressDirectory, "geometry-distance-" + stress + ".plan.json");
            await File.WriteAllTextAsync(stressPath, json.ToJsonString()); files = [..files, stressPath];
        }
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        var fixtureNames = new List<string>();
        void Check(string name, bool passed)
        {
            checks.Add((name, passed));
            if (!passed) throw new InvalidOperationException("Geometry distance LOD verification failed: " + name);
        }
        void Reject(string name, Action action, string code)
        {
            bool rejected = false;
            try { action(); } catch (WebGpuShaderCookException error) { rejected = error.Code == code; }
            Check(name, rejected);
        }
        foreach (string path in files)
        {
            string name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path));
            var plan = RenderAuthoringPlanJson.Parse(await File.ReadAllTextAsync(path));
            var pass = plan.InspectPasses().Single(p => p.Program?.NativeFunctions.Any(f => f.Name == WebGpuGeometryDistanceLod.Marker) == true);
            var program = pass.Program!; string original = plan.CanonicalJson;
            var buffer = plan.InspectBuffers().Single(b => b.ResourceId == pass.Output);
            var second = pass.ComputePairOutputs is { } pair ? plan.InspectBuffers().Single(b => b.ResourceId == pair.SecondResource) : null;
            var generated = ComputeShaderAuthoring.Generate(program);
            Check(name + "/factory-generated", generated.Success);
            var layout = WebGpuRenderResourceLayout.Create(pass);
            string windows = ComputeShaderAuthoring.Wrap(program, generated), baseline = WebGpuAuthoringWrapper.Lower(windows, generated, layout);
            var lowered = WebGpuGeometryDistanceLod.Lower(pass, generated, baseline, buffer, second);
            var proof = lowered.Proof ?? throw new InvalidOperationException(name + "/not-qualified");
            string resolve = lowered.ResolveSource ?? throw new InvalidOperationException(name + "/missing-private-resolve");
            string anchors = lowered.AnchorSource ?? throw new InvalidOperationException(name + "/missing-private-anchors");
            fixtureNames.Add(name);
            Check(name + "/declared-fixed-grid-layout", proof.GridWidth * 2 == buffer.Extent.Width && proof.GridHeight == buffer.Extent.Height
                && proof.Paired == (second is not null) && proof.Stride is 2 or 4);
            Check(name + "/stable-owned-proof", WebGpuGeometryDistanceLod.Lower(pass, generated, baseline, buffer, second) == lowered
                && proof.ProofSha256.Length == 64 && proof.Recipe == WebGpuGeometryDistanceLod.Recipe && proof.SchemaVersion == 1);
            Check(name + "/preserves-author-program-and-history", plan.CanonicalJson == original
                && ComputeShaderAuthoring.Generate(program).GeneratedSource == generated.GeneratedSource
                && plan.InspectHistories().All(h => h.Extent == buffer.Extent));
            int attributes = baseline.LastIndexOf("[shader(\"compute\")]", StringComparison.Ordinal);
            // Only the owned pure packing marker may add a radius mask; mapped author
            // arithmetic, normals and paired fields otherwise retain their exact text.
            string WithoutMarker(string text)
            {
                int marker = text.IndexOf("float4 " + WebGpuGeometryDistanceLod.Marker + "(", StringComparison.Ordinal);
                if (marker < 0) throw new InvalidOperationException(name + "/missing-marker-source");
                int open = text.IndexOf('{', marker), close = open, depth = 0;
                if (open < 0) throw new InvalidOperationException(name + "/missing-marker-body");
                for (; close < text.Length; close++) { if (text[close] == '{') depth++; if (text[close] == '}' && --depth == 0) break; }
                if (close >= text.Length) throw new InvalidOperationException(name + "/unclosed-marker-body");
                return text.Remove(marker, close - marker + 1);
            }
            Check(name + "/mapped-full-function-preserved-outside-owned-marker", WithoutMarker(lowered.Source).StartsWith(WithoutMarker(baseline[..attributes]), StringComparison.Ordinal)
                && WithoutMarker(resolve).StartsWith(WithoutMarker(baseline[..attributes]), StringComparison.Ordinal)
                && WithoutMarker(anchors).StartsWith(WithoutMarker(baseline[..attributes]), StringComparison.Ordinal));
            string directMain = lowered.Source[lowered.Source.LastIndexOf("[shader(\"compute\")]", StringComparison.Ordinal)..];
            string resolveMain = resolve[resolve.LastIndexOf("[shader(\"compute\")]", StringComparison.Ordinal)..];
            string anchorMain = anchors[anchors.LastIndexOf("[shader(\"compute\")]", StringComparison.Ordinal)..];
            Check(name + "/sparse-original-two-lane-full-guard-and-field", directMain.Contains("uint2 vertex=uint2(tid.x/2u,tid.y)", StringComparison.Ordinal)
                && directMain.Contains("_engineSampleInvalid||!_engineSampleFinite(value)", StringComparison.Ordinal)
                && directMain.Contains("if(c.enabled&&!c.invalidReference&&c.weight>=1.0)", StringComparison.Ordinal)
                && directMain.Contains("asuint(value)", StringComparison.Ordinal)
                && (!proof.Paired || directMain.Contains("asuint(field)", StringComparison.Ordinal)));
            Check(name + "/eight-by-eight-original-full-and-fine-resolve-dispatch", directMain.Contains("[numthreads(8,8,1)]", StringComparison.Ordinal)
                && resolveMain.Contains("[numthreads(8,8,1)]", StringComparison.Ordinal)
                && anchorMain.Contains("[numthreads(8,8,1)]", StringComparison.Ordinal)
                && directMain.Contains("tid.x>=p.outWidth||tid.y>=p.outHeight", StringComparison.Ordinal)
                && resolveMain.Contains("uint2 vertex=tid.xy", StringComparison.Ordinal));
            Check(name + "/one-full-call-site-and-no-full-resolve-evaluation", directMain.Split(program.EntryPoint + "(", StringSplitOptions.None).Length == 2
                && anchorMain.Split(program.EntryPoint + "(", StringSplitOptions.None).Length == 2
                && !resolveMain.Contains(program.EntryPoint + "(", StringComparison.Ordinal)
                && !directMain.Contains("GroupMemoryBarrier", StringComparison.Ordinal) && !resolveMain.Contains("GroupMemoryBarrier", StringComparison.Ordinal)
                && !directMain.Contains("groupshared", StringComparison.Ordinal) && !resolveMain.Contains("groupshared", StringComparison.Ordinal));
            int sparseReturn = directMain.IndexOf("if(c.enabled&&!c.invalidReference&&c.weight>=1.0)", StringComparison.Ordinal);
            int skippedLaneSentinel = directMain.IndexOf("outputValues[(tid.y*p.outWidth+tid.x)*4u]=0x7fc00000u;", StringComparison.Ordinal);
            int sentinelReturn = directMain.IndexOf("return;", Math.Max(0, skippedLaneSentinel), StringComparison.Ordinal);
            int fullCall = directMain.IndexOf(program.EntryPoint + "(", StringComparison.Ordinal);
            Check(name + "/skipped-exact-lane-sentinel-precedes-return-and-full-call", sparseReturn >= 0 && skippedLaneSentinel > sparseReturn
                && sentinelReturn > skippedLaneSentinel && sentinelReturn < fullCall
                && directMain.Contains("uint2 vertex=uint2(tid.x/2u,tid.y)", StringComparison.Ordinal));
            int columns = (proof.GridWidth - 2) / proof.Stride + 2, rows = (proof.GridHeight - 2) / proof.Stride + 2;
            var scheduledAnchors = new HashSet<(int X, int Y)>();
            bool unique = true;
            for (int y = 0; y < rows; y++) for (int x = 0; x < columns; x++)
                unique &= scheduledAnchors.Add((Math.Min(x * proof.Stride, proof.GridWidth - 1), Math.Min(y * proof.Stride, proof.GridHeight - 1)));
            int declaredAnchorCount = Enumerable.Range(0, proof.GridWidth).Count(x => x % proof.Stride == 0 || x == proof.GridWidth - 1)
                * Enumerable.Range(0, proof.GridHeight).Count(y => y % proof.Stride == 0 || y == proof.GridHeight - 1);
            Check(name + "/compact-anchor-bijection-and-unique-nondivisible-endpoints", unique && scheduledAnchors.Count == declaredAnchorCount
                && scheduledAnchors.All(v => (v.X % proof.Stride == 0 || v.X == proof.GridWidth - 1) && (v.Y % proof.Stride == 0 || v.Y == proof.GridHeight - 1))
                && anchorMain.Contains("if(tid.x>=" + (columns * 2) + "u||tid.y>=" + rows + "u)return;", StringComparison.Ordinal)
                && anchorMain.Contains("min(uint2(tid.x/2u,tid.y)*" + proof.Stride + "u,uint2(" + (proof.GridWidth - 1) + "u," + (proof.GridHeight - 1) + "u))", StringComparison.Ordinal));
            int anchorSkip = anchorMain.IndexOf("if(!c.enabled||c.invalidReference||c.weight<1.0)return;", StringComparison.Ordinal);
            int anchorWrite = anchorMain.IndexOf("outputValues[index]=bits.x", StringComparison.Ordinal);
            Check(name + "/compact-anchors-never-overwrite-near-transition-and-retain-fine-uv", anchorSkip >= 0 && anchorWrite > anchorSkip
                && anchorMain.Contains("fineTid=uint2(vertex.x*2u+(tid.x&1u),vertex.y)", StringComparison.Ordinal)
                && anchorMain.Contains("uv=(float2(fineTid)+.5)/float2(p.outWidth,p.outHeight)", StringComparison.Ordinal)
                && anchorMain.Contains("index=(fineTid.y*p.outWidth+fineTid.x)*4u", StringComparison.Ordinal)
                && anchorMain.Contains("_engineSampleInvalid||!_engineSampleFinite(value)", StringComparison.Ordinal)
                && (!proof.Paired || anchorMain.Contains("asuint(field)", StringComparison.Ordinal)));
            int anchorReturn = resolveMain.IndexOf("if(any(vertex>=grid)||_engineGeometryDistanceLodAnchor(vertex))return;", StringComparison.Ordinal);
            int nearReturn = resolveMain.IndexOf("if(!c.enabled||c.weight<=0.0)return;", StringComparison.Ordinal);
            int firstRead = resolveMain.IndexOf("_engineGeometryDistanceLodRead(begin)", StringComparison.Ordinal);
            Check(name + "/immutable-anchors-near-and-edge-before-any-read-or-write", anchorReturn >= 0 && nearReturn > anchorReturn && firstRead > nearReturn
                && resolve.Contains("vertex.x%" + proof.Stride + "u==0u||vertex.x==" + (proof.GridWidth - 1) + "u", StringComparison.Ordinal)
                && resolve.Contains("vertex.y%" + proof.Stride + "u==0u||vertex.y==" + (proof.GridHeight - 1) + "u", StringComparison.Ordinal)
                && resolveMain.Contains("corner=min(begin+" + proof.Stride + "u,grid-1u)", StringComparison.Ordinal));
            Check(name + "/transition-reads-only-its-own-exact-full-record", resolveMain.Contains("if(c.weight<1.0)", StringComparison.Ordinal)
                && resolveMain.IndexOf("_engineGeometryDistanceLodRead(vertex)", StringComparison.Ordinal) > resolveMain.IndexOf("if(c.weight<1.0)", StringComparison.Ordinal)
                && resolve.Contains("oceanAuthoredGridUv(_engineGeometryDistanceLodInvocation(vertex,0u)", StringComparison.Ordinal)
                && resolve.Contains("normalize(n)", StringComparison.Ordinal)
                && resolve.Contains("asuint(r.lane0)", StringComparison.Ordinal)
                && (!proof.Paired || resolve.Contains("asuint(r.field1)", StringComparison.Ordinal)));
            Check(name + "/finite-and-representable-classification-in-both-products", lowered.Source.Contains("farDistance<=protectedNear", StringComparison.Ordinal)
                && resolve.Contains("farDistance<=protectedNear", StringComparison.Ordinal)
                && lowered.Source.Contains("c.invalidReference=c.invalidReference||!_engineSampleFinite(c.weight);", StringComparison.Ordinal)
                && directMain.Contains("invalid=invalid||c.invalidPolicy||c.invalidReference", StringComparison.Ordinal));
            Reject(name + "/bad-shape", () => WebGpuGeometryDistanceLod.Lower(pass, generated, baseline,
                buffer with { Extent = new RenderAuthoringBufferExtent(buffer.Extent.Width + 2, buffer.Extent.Height) }, second), "WEBGPU_GEOMETRY_DISTANCE_LOD_LAYOUT");
            Reject(name + "/missing-shape", () => WebGpuGeometryDistanceLod.Lower(pass, generated, baseline, null, second), "WEBGPU_GEOMETRY_DISTANCE_LOD_LAYOUT");
            Reject(name + "/wrapper-finite-guard-required", () => WebGpuGeometryDistanceLod.Lower(pass, generated,
                baseline.Replace("!_engineSampleFinite(_engineComputeResult)", "false", StringComparison.Ordinal), buffer, second), "WEBGPU_GEOMETRY_DISTANCE_LOD_ABI");
            Reject(name + "/reserved-source-collision", () => WebGpuGeometryDistanceLod.Lower(pass, generated,
                baseline + "// _engineGeometryDistanceLod", buffer, second), "WEBGPU_GEOMETRY_DISTANCE_LOD_ABI");
            RenderAuthoringPass Mutate(Action<JsonObject, JsonObject> edit)
            {
                var json = JsonNode.Parse(original)!.AsObject();
                var target = json["passes"]!.AsArray().Select(n => n!.AsObject()).Single(n => n["id"]!.GetValue<string>() == pass.Id);
                edit(target, target["program"]!.AsObject());
                return RenderAuthoringPlanJson.Parse(json.ToJsonString()).InspectPasses().Single(p => p.Id == pass.Id);
            }
            void RejectProgram(string suffix, RenderAuthoringPass candidate, string code)
            {
                var g = ComputeShaderAuthoring.Generate(candidate.Program!);
                Check(name + "/" + suffix + "-valid-public-shader", g.Success);
                string source = WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(candidate.Program!, g), g, WebGpuRenderResourceLayout.Create(candidate));
                Reject(name + "/" + suffix, () => WebGpuGeometryDistanceLod.Lower(candidate, g, source, buffer, second), code);
            }
            var ordinary = Mutate((_, ir) =>
            {
                var rootNode = ir["nodes"]![program.ComputePairOutputs?.First.NodeId ?? program.OutputNodeId]!;
                rootNode["name"] = "oceanAuthoredVertexPack"; rootNode["arguments"]!.AsArray().RemoveAt(6); rootNode["arguments"]!.AsArray().RemoveAt(5);
                var native = ir["nativeFunctions"]!.AsArray().Single(n => n!["name"]!.GetValue<string>() == WebGpuGeometryDistanceLod.Marker)!;
                native["name"] = "oceanAuthoredVertexPack"; native["parameters"]!.AsArray().RemoveAt(6); native["parameters"]!.AsArray().RemoveAt(5);
            });
            var ordinaryGenerated = ComputeShaderAuthoring.Generate(ordinary.Program!);
            string ordinarySource = WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(ordinary.Program!, ordinaryGenerated), ordinaryGenerated, WebGpuRenderResourceLayout.Create(ordinary));
            var noLod = WebGpuGeometryDistanceLod.Lower(ordinary, ordinaryGenerated, ordinarySource, null);
            Check(name + "/unmarked-default-byte-exact-without-layout", noLod.Proof is null && noLod.Source == ordinarySource && noLod.ResolveSource is null && noLod.AnchorSource is null);
            int root = program.ComputePairOutputs?.First.NodeId ?? program.OutputNodeId;
            int settingsId = program.Nodes[root].Arguments[6];
            foreach ((string label, int lane, float value) in new[] { ("bad-stride", 3, 3f), ("zero-near", 0, 0f), ("negative-transition", 1, -1f), ("zero-radius", 2, 0f) })
                RejectProgram(label, Mutate((_, p) => p["nodes"]![settingsId]!["values"]![lane] = value), "WEBGPU_GEOMETRY_DISTANCE_LOD_DECLARATION");
            RejectProgram("changed-engine-signature", Mutate((_, p) => p["nativeFunctions"]!.AsArray()
                .Single(n => n!["name"]!.GetValue<string>() == WebGpuGeometryDistanceLod.Marker)!["expression"] = "float4(position,0.0)"), "WEBGPU_GEOMETRY_DISTANCE_LOD_DECLARATION");
            RejectProgram("reference-uniform-rejected", Mutate((p, ir) =>
            {
                var n = ir["nodes"]![proof.ReferenceNodeId]!.AsObject();
                n["operation"] = "Uniform"; n["name"] = "fixtureDistanceReference"; n["arguments"] = new JsonArray(); n["values"] = new JsonArray();
                p["uniforms"]!["fixtureDistanceReference"] = new JsonArray(1f, 2f, 3f);
            }), "WEBGPU_GEOMETRY_DISTANCE_LOD_REFERENCE");
            string folder = Path.Combine(output, name); Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "plan.json"), original);
            await File.WriteAllTextAsync(Path.Combine(folder, "old.slang"), baseline);
            await File.WriteAllTextAsync(Path.Combine(folder, "new.slang"), lowered.Source);
            await File.WriteAllTextAsync(Path.Combine(folder, "resolve.slang"), resolve);
            await File.WriteAllTextAsync(Path.Combine(folder, "anchors.slang"), anchors);
            string sourceAbi = "engine-webgpu-wgsl-v1:" + layout.LayoutAbi;
            if (cooker is not null)
            {
                var old = await cooker.CookGeneratedAsync(new(baseline, "authoredMain", ShaderStage.Compute)
                { BindingAbi = sourceAbi + ":geometry-distance-baseline", UnifyComputeValidationMask = WebGpuShaderCooker.UsesUnifiedValidationMask(program) }, generated.SourceMap, default);
                var product = await cooker.CookGeneratedAsync(new(lowered.Source, "authoredMain", ShaderStage.Compute)
                { BindingAbi = sourceAbi + ":" + WebGpuGeometryDistanceLod.Recipe + ":" + proof.ProofSha256, GeometryDistanceLod = proof,
                    UnifyComputeValidationMask = WebGpuShaderCooker.UsesUnifiedValidationMask(program) }, generated.SourceMap, default);
                var resolution = await cooker.CookGeneratedAsync(new(resolve, "authoredMain", ShaderStage.Compute)
                { BindingAbi = sourceAbi + ":" + WebGpuGeometryDistanceLod.Recipe + ":" + proof.ProofSha256 + ":resolve", GeometryDistanceLod = proof,
                    UnifyComputeValidationMask = false }, generated.SourceMap, default);
                var anchorProduct = await cooker.CookGeneratedAsync(new(anchors, "authoredMain", ShaderStage.Compute)
                { BindingAbi = sourceAbi + ":" + WebGpuGeometryDistanceLod.Recipe + ":" + proof.ProofSha256 + ":anchors", GeometryDistanceLod = proof,
                    UnifyComputeValidationMask = WebGpuShaderCooker.UsesUnifiedValidationMask(program) }, generated.SourceMap, default);
                WebGpuShaderArtifacts.Write(old, folder, "old"); WebGpuShaderArtifacts.Write(product, folder, "new"); WebGpuShaderArtifacts.Write(resolution, folder, "resolve"); WebGpuShaderArtifacts.Write(anchorProduct, folder, "anchors");
                Check(name + "/slang-all-three-executors-eight-by-eight", new[] { product, resolution, anchorProduct }.All(p => p.Manifest.RequiredLimits.WorkgroupX == 8
                    && p.Manifest.RequiredLimits.WorkgroupY == 8 && p.Manifest.RequiredLimits.WorkgroupZ == 1));
                Check(name + "/compiled-proof-and-resource-layout", product.Manifest.GeometryDistanceLod == proof
                    && product.Manifest.BindingAbi.Contains(":" + layout.LayoutAbi + ":", StringComparison.Ordinal)
                    && product.Manifest.Bindings.All(b => b.Group == 0) && product.Manifest.RequiredLimits.StorageBuffersPerStage <= layout.StorageBufferBindings);
                Check(name + "/private-resolve-proof-layout-and-no-extra-binding", resolution.Manifest.GeometryDistanceLod == proof
                    && resolution.Manifest.RequiredLimits.StorageBuffersPerStage <= product.Manifest.RequiredLimits.StorageBuffersPerStage
                    && resolution.Manifest.Bindings.All(b => b.Group == 0 && product.Manifest.Bindings.Any(d => d.Group == b.Group && d.Binding == b.Binding && d.Kind == b.Kind)));
                Check(name + "/direct-resolve-separate-owned-products-and-source-map", resolution.Manifest.SourceSha256 != product.Manifest.SourceSha256
                    && resolution.Manifest.CacheKey != product.Manifest.CacheKey && resolution.Manifest.BindingAbi.EndsWith(":resolve", StringComparison.Ordinal)
                    && resolution.Manifest.SourceMap.SequenceEqual(generated.SourceMap) && product.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
                Check(name + "/compact-anchor-common-proof-layout-and-separate-owned-product", anchorProduct.Manifest.GeometryDistanceLod == proof
                    && anchorProduct.Manifest.BindingAbi.EndsWith(":anchors", StringComparison.Ordinal)
                    && anchorProduct.Manifest.CacheKey != product.Manifest.CacheKey && anchorProduct.Manifest.CacheKey != resolution.Manifest.CacheKey
                    && anchorProduct.Manifest.SourceSha256 != product.Manifest.SourceSha256 && anchorProduct.Manifest.SourceSha256 != resolution.Manifest.SourceSha256
                    && anchorProduct.Manifest.SourceMap.SequenceEqual(generated.SourceMap)
                    && anchorProduct.Manifest.Bindings.All(b => b.Group == 0 && product.Manifest.Bindings.Any(d => d.Group == b.Group && d.Binding == b.Binding && d.Kind == b.Kind)));
                var production = await cooker.CookAuthoringProgramAsync(pass, false, default, buffer, second);
                var cache = await cooker.CookAuthoringProgramAsync(pass, false, default, buffer, second);
                Check(name + "/production-cook-and-exact-proof-cache", production.Manifest.GeometryDistanceLod is not null
                    && production.Manifest.GeometryDistanceLod == cache.Manifest.GeometryDistanceLod && cache.Telemetry.CacheHit);
                var productionResolve = await cooker.CookGeometryDistanceLodResolveAsync(pass, false, default, buffer, second)
                    ?? throw new InvalidOperationException(name + "/production-resolve-missing");
                var resolveCache = await cooker.CookGeometryDistanceLodResolveAsync(pass, false, default, buffer, second)
                    ?? throw new InvalidOperationException(name + "/production-resolve-cache-missing");
                Check(name + "/production-resolve-cook-and-separate-proof-cache", productionResolve.Manifest.GeometryDistanceLod == production.Manifest.GeometryDistanceLod
                    && productionResolve.Manifest.GeometryDistanceLod == resolveCache.Manifest.GeometryDistanceLod && resolveCache.Telemetry.CacheHit
                    && productionResolve.Manifest.CacheKey != production.Manifest.CacheKey && productionResolve.Manifest.BindingAbi.EndsWith(":resolve", StringComparison.Ordinal));
                var productionAnchors = await cooker.CookGeometryDistanceLodAnchorsAsync(pass, false, default, buffer, second)
                    ?? throw new InvalidOperationException(name + "/production-anchors-missing");
                var anchorsCache = await cooker.CookGeometryDistanceLodAnchorsAsync(pass, false, default, buffer, second)
                    ?? throw new InvalidOperationException(name + "/production-anchors-cache-missing");
                Check(name + "/production-anchors-cook-and-separate-proof-cache", productionAnchors.Manifest.GeometryDistanceLod == production.Manifest.GeometryDistanceLod
                    && productionAnchors.Manifest.GeometryDistanceLod == anchorsCache.Manifest.GeometryDistanceLod && anchorsCache.Telemetry.CacheHit
                    && productionAnchors.Manifest.CacheKey != production.Manifest.CacheKey && productionAnchors.Manifest.CacheKey != productionResolve.Manifest.CacheKey
                    && productionAnchors.Manifest.BindingAbi.EndsWith(":anchors", StringComparison.Ordinal));
            }
        }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("verification", "geometry-distance-lod-cook-v1");
            writer.WriteString("scope", cooker is null ? "Actual standard declarations and executor structural checks; no Slang or GPU." : "Actual standard declarations, Slang products and production Cook cache; GPU execution is separate.");
            writer.WriteNumber("checkCount", checks.Count); writer.WriteNumber("passedCount", checks.Count(c => c.Passed));
            writer.WriteStartArray("fixtures"); foreach (string name in fixtureNames) writer.WriteStringValue(name); writer.WriteEndArray();
            writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        }
        await File.WriteAllBytesAsync(Path.Combine(output, "verification.json"), stream.ToArray());
        Console.WriteLine("Geometry distance LOD: " + checks.Count + " checks passed. " + output);
    }
}
