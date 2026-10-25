using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Build-host receipt. The manifest owns relative shader artifacts; browser validation is a separate execution check.</summary>
public sealed class WebGpuRenderAuthoringReceipt
{
    private readonly WebGpuShaderCliReceipt[] shaders;
    public string ManifestPath { get; }
    public string PlanSha256 { get; }
    public string ManifestSha256 { get; }
    public WebGpuShaderCliReceipt[] Shaders => shaders.ToArray();
    internal WebGpuRenderAuthoringReceipt(string path, string planHash, string manifestHash, WebGpuShaderCliReceipt[] shaders)
    { ManifestPath = path; PlanSha256 = planHash; ManifestSha256 = manifestHash; this.shaders = shaders.ToArray(); }
}

public sealed class WebGpuRenderAuthoringException : Exception
{
    public RenderTargetCheckResult CheckResult { get; }
    internal WebGpuRenderAuthoringException(RenderTargetCheckResult result)
        : base("WEBGPU_AUTHORING_UNSUPPORTED: " + string.Join("; ", result.Diagnostics.Select(d => d.Code + "@" + d.Subject)))
    { CheckResult = result; }
}

/// <summary>A bounded common-plan export. It invokes no Windows backend and does not discard unsupported passes or state.</summary>
public static partial class WebGpuRenderAuthoring
{
    public const string Profile = RenderTargetSupport.RenderAuthoringWebGpuProfile;
    public const string ManifestFileName = "authoring.manifest.json";
    public const int MaximumManifestBytes = RenderAuthoringPlanJson.MaximumBytes;
    public const int MaximumCompositionManifestBytes = 32 * 1024 * 1024;
    public const long TransactionOwnedByteBudget = 256L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private sealed record TilePublication(WebGpuScreenTileProducts Products, WebGpuShaderCliReceipt[] Receipts);

    private static void WriteScreenTileMetadata(Utf8JsonWriter writer, TilePublication tile)
    {
        writer.WriteStartObject("screenTileClassification");
        writer.WritePropertyName("proof"); JsonSerializer.Serialize(writer, tile.Products.Proof, WebGpuShaderJson.Default.WebGpuScreenTileProof);
        var products = new[] { tile.Products.Classifier, tile.Products.Active, tile.Products.Finalizer };
        var names = new[] { "classifier", "active", "finalizer" };
        for (int i = 0; i < products.Length; i++)
        {
            var manifest = products[i].Manifest; var receipt = tile.Receipts[i];
            writer.WriteStartObject(names[i]);
            writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath)); writer.WriteString("reflection", Path.GetFileName(receipt.ReflectionPath));
            writer.WriteString("manifest", Path.GetFileName(receipt.ManifestPath)); writer.WriteString("cacheKey", manifest.CacheKey);
            writer.WriteString("wgslSha256", manifest.WgslSha256); writer.WriteString("sourceBindingAbi", manifest.BindingAbi);
            writer.WriteString("entryPoint", manifest.EntryPoint); writer.WriteNumber("outputChannels", 4);
            writer.WriteStartArray("bindings");
            foreach (var b in manifest.Bindings)
            {
                writer.WriteStartObject(); writer.WriteString("name", b.Name); writer.WriteNumber("group", b.Group); writer.WriteNumber("binding", b.Binding);
                writer.WriteString("kind", b.Kind); writer.WriteString("wgslType", b.WgslType); writer.WriteNumber("minBindingSize", b.MinBindingSize); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("uniformFields");
            foreach (var f in manifest.UniformFields)
            { writer.WriteStartObject(); writer.WriteString("buffer", f.Buffer); writer.WriteString("name", f.Name); writer.WriteNumber("offset", f.Offset); writer.WriteNumber("size", f.Size); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartObject("requiredLimits"); var l = manifest.RequiredLimits;
            writer.WriteNumber("bindGroups", l.BindGroups); writer.WriteNumber("storageBuffersPerStage", l.StorageBuffersPerStage);
            writer.WriteNumber("uniformBuffersPerStage", l.UniformBuffersPerStage); writer.WriteNumber("sampledTexturesPerStage", l.SampledTexturesPerStage);
            writer.WriteNumber("samplersPerStage", l.SamplersPerStage); writer.WriteNumber("vertexAttributes", l.VertexAttributes);
            writer.WriteNumber("workgroupX", l.WorkgroupX); writer.WriteNumber("workgroupY", l.WorkgroupY); writer.WriteNumber("workgroupZ", l.WorkgroupZ);
            writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static void WriteGeometryCompanionMetadata(Utf8JsonWriter writer, string name,
        (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt) product)
    {
        var manifest = product.Result.Manifest; var receipt = product.Receipt;
        writer.WriteStartObject(name);
        writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath)); writer.WriteString("reflection", Path.GetFileName(receipt.ReflectionPath));
        writer.WriteString("manifest", Path.GetFileName(receipt.ManifestPath)); writer.WriteString("cacheKey", manifest.CacheKey);
        writer.WriteString("wgslSha256", manifest.WgslSha256); writer.WriteString("sourceBindingAbi", manifest.BindingAbi);
        writer.WriteString("entryPoint", manifest.EntryPoint); writer.WriteString("stage", manifest.Stage);
        writer.WritePropertyName("geometryDistanceLod"); JsonSerializer.Serialize(writer, manifest.GeometryDistanceLod!, WebGpuShaderJson.Default.WebGpuGeometryDistanceLodProof);
        writer.WriteStartArray("bindings");
        foreach (var b in manifest.Bindings)
        {
            writer.WriteStartObject(); writer.WriteString("name", b.Name); writer.WriteNumber("group", b.Group); writer.WriteNumber("binding", b.Binding);
            writer.WriteString("kind", b.Kind); writer.WriteString("wgslType", b.WgslType); writer.WriteNumber("minBindingSize", b.MinBindingSize); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartObject("requiredLimits"); var limits = manifest.RequiredLimits;
        writer.WriteNumber("bindGroups", limits.BindGroups); writer.WriteNumber("storageBuffersPerStage", limits.StorageBuffersPerStage);
        writer.WriteNumber("uniformBuffersPerStage", limits.UniformBuffersPerStage); writer.WriteNumber("sampledTexturesPerStage", limits.SampledTexturesPerStage);
        writer.WriteNumber("samplersPerStage", limits.SamplersPerStage); writer.WriteNumber("vertexAttributes", limits.VertexAttributes);
        writer.WriteNumber("workgroupX", limits.WorkgroupX); writer.WriteNumber("workgroupY", limits.WorkgroupY); writer.WriteNumber("workgroupZ", limits.WorkgroupZ);
        writer.WriteEndObject(); writer.WriteEndObject();
    }

    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan)
        => RenderTargetSupport.Check(plan, "webgpu", Profile);

    /// <summary>Validate every declaration before starting a compiler. Publish the executor manifest only after all content-addressed products exist.</summary>
    public static async Task<WebGpuRenderAuthoringReceipt> CookAsync(RenderAuthoringPlan plan, WebGpuShaderCooker cooker,
        string outputDirectory, CancellationToken cancellationToken = default, WebGpuMaterialShaderSources? materialSources = null,
        WebGpuPostShaderSources? postSources = null, bool screenTileClassification = false)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(cooker);
        RenderTargetCheckResult check = Check(plan);
        if (!check.Succeeded) throw new WebGpuRenderAuthoringException(check);
        if (plan.InspectMaterialPrograms().Length > 0 && materialSources is null)
            throw new WebGpuShaderCookException("WEBGPU_MATERIAL_HOST_SOURCES", "Authored Materials require the fixed Forward and HDR host sources.");
        if (plan.InspectGBuffer() is not null && materialSources is null)
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_HOST_SOURCES", "G-buffer raster requires the fixed Forward host source.");
        if (plan.InspectPasses().Any(p => p.Kind == "fxaa") && postSources is null)
            throw new WebGpuShaderCookException("WEBGPU_POST_HOST_SOURCES", "FXAA requires the fixed pipeline effects source.");
        cancellationToken.ThrowIfCancellationRequested();
        string directory = Path.GetFullPath(outputDirectory); WebGpuShaderCooker.RefuseRedirected(directory);
        var buffers = plan.InspectBuffers().ToDictionary(b => b.ResourceId, StringComparer.Ordinal);
        var products = new Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>(StringComparer.Ordinal);
        var geometryResolves = new Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>(StringComparer.Ordinal);
        var geometryAnchors = new Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>(StringComparer.Ordinal);
        var geometryTopology = new Dictionary<string, TopologyPublication>(StringComparer.Ordinal);
        var geometryTopologyReaders = new Dictionary<string, TopologyReaderPublication>(StringComparer.Ordinal);
        var tiles = new Dictionary<string, TilePublication>(StringComparer.Ordinal);
        foreach (var pass in plan.InspectPasses())
        {
            WebGpuShaderResult result;
            bool packed = false;
            if (pass.Kind == "fxaa") result = await WebGpuPostShader.CookFxaaAsync(cooker, postSources!, cancellationToken).ConfigureAwait(false);
            else if (pass.Kind is "gbuffer-lighting" or "gbuffer-layer")
            {
                var layout = pass.Kind == "gbuffer-layer" ? plan.InspectLayers().Single(l => l.Id == pass.Id).Layout ?? plan.InspectGBuffer()!.Layout : plan.InspectGBuffer()!.Layout;
                result = await WebGpuGBufferShader.CookLightingAsync(cooker, pass.Program!, layout, token: cancellationToken).ConfigureAwait(false);
                WebGpuGBufferShader.ValidateLighting(result, pass.Program!, layout);
            }
            else if (pass.TransparentSelection is not null) continue;
            else if (pass.Program is not null)
            {
                packed = pass.Kind == "compute" && buffers.TryGetValue(pass.Output, out var output) && output.Format != RenderAuthoringBufferFormat.Rgba32Float
                    || pass.Samples.Values.Any(s => buffers.TryGetValue(s.ResourceId, out var sampled) && sampled.Format != RenderAuthoringBufferFormat.Rgba32Float);
                buffers.TryGetValue(pass.Output, out var fieldOutput);
                RenderAuthoringBufferInspection? secondFieldOutput = pass.ComputePairOutputs is { } pair && buffers.TryGetValue(pair.SecondResource, out var second) ? second : null;
                result = await cooker.CookAuthoringProgramAsync(pass, packed, cancellationToken, fieldOutput, secondFieldOutput).ConfigureAwait(false);
                ValidateExecutorBindings(pass, result);
                var resolve = result.Manifest.GeometryDistanceLod?.Recipe is "gdlod4" or "gdlod5"
                    ? await cooker.CookGeometryDistanceLodResolveAsync(pass, packed, cancellationToken, fieldOutput, secondFieldOutput).ConfigureAwait(false) : null;
                if (resolve is not null)
                {
                    ValidateExecutorBindings(pass, resolve);
                    if (result.Manifest.GeometryDistanceLod?.Recipe is not ("gdlod4" or "gdlod5")
                        || resolve.Manifest.GeometryDistanceLod != result.Manifest.GeometryDistanceLod
                        || resolve.Manifest.BindingAbi != result.Manifest.BindingAbi + ":resolve"
                        || !resolve.Manifest.Bindings.Select(b => b.Binding).Order().SequenceEqual(pass.ComputePairOutputs is null ? new[] { 2, 31 } : new[] { 2, 4, 31 }))
                        throw new WebGpuShaderCookException("WEBGPU_GEOMETRY_DISTANCE_LOD_RESOLVE_ABI", "Sparse geometry requires the paired private interpolation product.");
                    geometryResolves.Add(pass.Id, (resolve, WebGpuShaderArtifacts.Write(resolve, directory, "geometry-resolve-" + pass.Id + "-" + resolve.Manifest.CacheKey)));
                }
                if (result.Manifest.GeometryDistanceLod?.Recipe == "gdlod5")
                {
                    var anchors = await cooker.CookGeometryDistanceLodAnchorsAsync(pass, packed, cancellationToken, fieldOutput, secondFieldOutput).ConfigureAwait(false)
                        ?? throw new WebGpuShaderCookException("WEBGPU_GEOMETRY_DISTANCE_LOD_ANCHORS_ABI", "Sparse geometry requires the compact far-anchor product.");
                    ValidateExecutorBindings(pass, anchors);
                    if (resolve is null || anchors.Manifest.GeometryDistanceLod != result.Manifest.GeometryDistanceLod
                        || anchors.Manifest.BindingAbi != result.Manifest.BindingAbi + ":anchors"
                        || !anchors.Manifest.Bindings.SequenceEqual(result.Manifest.Bindings)
                        || anchors.Manifest.RequiredLimits != result.Manifest.RequiredLimits)
                        throw new WebGpuShaderCookException("WEBGPU_GEOMETRY_DISTANCE_LOD_ANCHORS_ABI", "Far anchors preserve the complete direct resource layout and workgroup limits.");
                    geometryAnchors.Add(pass.Id, (anchors, WebGpuShaderArtifacts.Write(anchors, directory, "geometry-anchors-" + pass.Id + "-" + anchors.Manifest.CacheKey)));
                }
            }
            else continue;
            string name = "pass-" + pass.Id + "-" + result.Manifest.CacheKey;
            WebGpuShaderCliReceipt receipt = WebGpuShaderArtifacts.Write(result, directory, name);
            products.Add(pass.Id, (result, receipt));
            var topologyGeometries = plan.InspectGeometryInputs().Where(g => g.ResourceId == pass.Output).ToArray();
            if (result.Manifest.GeometryDistanceLod is { } distance && topologyGeometries.Length == 1
                && topologyGeometries[0] is { WorldGrid: { } grid }
                && grid.Width == distance.GridWidth && grid.Height == distance.GridHeight)
            {
                buffers.TryGetValue(pass.Output, out var topologyOutput);
                var topologySecond = pass.ComputePairOutputs is { } topologyPair && buffers.TryGetValue(topologyPair.SecondResource, out var topologyBuffer) ? topologyBuffer : null;
                var optionalTopology = await cooker.CookGeometryTopologyLodAsync(pass, packed, cancellationToken, topologyOutput, topologySecond).ConfigureAwait(false);
                if (optionalTopology is not null)
                {
                    var selected = WebGpuShaderArtifacts.Write(optionalTopology.Selected, directory, "geometry-topology-selected-" + pass.Id + "-" + optionalTopology.Selected.Manifest.CacheKey);
                    var reference = WebGpuShaderArtifacts.Write(optionalTopology.Reference, directory, "geometry-topology-reference-" + pass.Id + "-" + optionalTopology.Reference.Manifest.CacheKey);
                    geometryTopology.Add(pass.Id, new(optionalTopology, selected, reference));
                }
            }
            if (screenTileClassification && pass.Kind == "shader" && pass.Program is not null)
            {
                var optional = await cooker.CookScreenTileProductsAsync(pass, packed, cancellationToken).ConfigureAwait(false);
                if (optional is not null)
                {
                    var exported = new[] { optional.Classifier, optional.Active, optional.Finalizer }
                        .Select((shader, index) => WebGpuShaderArtifacts.Write(shader, directory,
                            "screen-tile-" + pass.Id + "-" + index + "-" + shader.Manifest.CacheKey)).ToArray();
                    tiles.Add(pass.Id, new(optional, exported));
                }
            }
        }
        foreach (var pass in plan.InspectPasses().Where(p => p.Program is not null))
        {
            var candidates = new List<(string Role, string Resource, string Mesh, WebGpuGeometryTopologyLodProof Proof)>();
            foreach (var publication in geometryTopology)
            {
                var producer = plan.InspectPasses().Single(p => p.Id == publication.Key);
                var geometry = plan.InspectGeometryInputs().Single(g => g.ResourceId == producer.Output);
                foreach (string sampled in pass.Samples.Values.Select(s => s.ResourceId).Distinct(StringComparer.Ordinal))
                {
                    if (sampled == producer.Output) candidates.Add(("current", sampled, geometry.MeshId, publication.Value.Products.Proof));
                    else if (plan.InspectHistories().Any(h => h.ResourceId == sampled && h.SourceResourceId == producer.Output))
                        candidates.Add(("previous", sampled, geometry.MeshId, publication.Value.Products.Proof));
                }
            }
            if (candidates.Count != 1) continue;
            var readerCandidate = candidates[0];
            bool packed = pass.Kind == "compute" && buffers.TryGetValue(pass.Output, out var buffer) && buffer.Format != RenderAuthoringBufferFormat.Rgba32Float
                || pass.Samples.Values.Any(s => buffers.TryGetValue(s.ResourceId, out var sampled) && sampled.Format != RenderAuthoringBufferFormat.Rgba32Float);
            var reader = await cooker.CookGeometryTopologyReaderAsync(pass, readerCandidate.Proof, readerCandidate.Mesh, readerCandidate.Role, readerCandidate.Resource, packed, cancellationToken).ConfigureAwait(false);
            if (reader is null) continue;
            var receipt = WebGpuShaderArtifacts.Write(reader.Artifact, directory, "geometry-topology-reader-" + pass.Id + "-" + reader.Artifact.Manifest.CacheKey);
            geometryTopologyReaders.Add(pass.Id, new(reader, receipt));
        }
        var materials = await CookMaterials(plan, cooker, directory, materialSources, cancellationToken).ConfigureAwait(false);
        var shadowProducts = await CookShadows(plan, cooker, directory, cancellationToken).ConfigureAwait(false);
        var alphaProducts=await CookSortedAlpha(plan,cooker,directory,materialSources,cancellationToken).ConfigureAwait(false);
        byte[] manifest = WriteManifest(plan, products, materials, shadowProducts, tiles, geometryResolves, geometryAnchors, geometryTopology, geometryTopologyReaders, alphaProducts);
        int manifestBudget = plan.ResourceProfile == RenderAuthoringResourceProfile.BoundedComposition ? MaximumCompositionManifestBytes : MaximumManifestBytes;
        if (manifest.Length > manifestBudget) throw new WebGpuShaderCookException("WEBGPU_AUTHORING_MANIFEST_BOUNDS", "The executor manifest exceeds its declared resource profile byte bound.");
        cancellationToken.ThrowIfCancellationRequested(); WebGpuShaderCooker.RefuseRedirected(directory); Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, ManifestFileName); WebGpuShaderCooker.RefuseRedirected(path);
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(candidate, manifest, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); File.Move(candidate, path, overwrite: true);
        return new(path, plan.Sha256, WebGpuShaderCooker.Hash(manifest), products.Values.Concat(materials.Values).Concat(shadowProducts.Values)
            .Select(p => p.Receipt).Concat(tiles.Values.SelectMany(t => t.Receipts)).Concat(geometryResolves.Values.Select(p => p.Receipt)).Concat(geometryAnchors.Values.Select(p => p.Receipt))
            .Concat(alphaProducts.Values.SelectMany(a=>new[]{a.FragmentReceipt,a.VertexReceipt})).Concat(geometryTopology.Values.SelectMany(p => new[] { p.Selected, p.Reference })).Concat(geometryTopologyReaders.Values.Select(p => p.Receipt)).ToArray());
    }

    private static void ValidateExecutorBindings(RenderAuthoringPass pass, WebGpuShaderResult result)
    {
        WebGpuRenderResourceLayout layout = WebGpuRenderResourceLayout.Create(pass);
        var expected = new Dictionary<int, string> { [0] = "sampled-texture", [1] = "read-only-storage-buffer", [2] = "storage-buffer", [3] = "uniform-buffer", [4] = pass.ComputePairOutputs is null ? "read-only-storage-buffer" : "storage-buffer", [31] = "uniform-buffer" };
        foreach (var sample in layout.Samples.DistinctBy(sample => sample.Binding)) expected.Add(sample.Binding,
            sample.Kind is "depth2D" or "motion2D" or "textureCube" or "texture2D" or RenderIdentitySampling.Kind || RenderShadowSampling.IsShadow(sample.Kind) ? "sampled-texture" : "read-only-storage-buffer");
        if (layout.MotionTableBinding is { } motion) expected.Add(motion, "read-only-storage-buffer");
        for(int i=0;i<layout.Samples.Count(s=>s.Kind==RenderIdentitySampling.Kind);i++)expected.Add(layout.IdentityBinding(i),"sampled-texture");
        foreach (var binding in result.Manifest.Bindings)
            if (binding.Group != 0 || !expected.TryGetValue(binding.Binding, out var kind) || binding.Kind != kind
                || binding.Binding == 3 && binding.MinBindingSize != layout.UniformByteSize
                || layout.Samples.Any(sample => sample.Binding == binding.Binding && (sample.Kind == "textureCube" || RenderShadowSampling.IsShadow(sample.Kind))) && binding.WgslType != "texture_2d_array<f32>"
                || binding.Binding == 31 && binding.MinBindingSize != 64)
                throw new WebGpuShaderCookException("WEBGPU_AUTHORING_BINDING_ABI", "Pass " + pass.Id + " has an active binding outside the implemented executor ABI: " + binding.Group + "/" + binding.Binding + "/" + binding.Kind + ".");
        if (result.Manifest.RequiredLimits.StorageBuffersPerStage > layout.StorageBufferBindings)
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_BINDING_ABI", "Pass " + pass.Id + " exceeds its declared physical StorageBuffer layout.");
        int workgroupSize = result.Manifest.GeometryDistanceLod?.Recipe == "gdlod3" ? 9 : 8;
        if (result.Manifest.Stage != "compute" || result.Manifest.EntryPoint != "authoredMain"
            || result.Manifest.RequiredLimits.WorkgroupX != workgroupSize || result.Manifest.RequiredLimits.WorkgroupY != workgroupSize || result.Manifest.RequiredLimits.WorkgroupZ != 1)
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_DISPATCH_ABI", "Pass " + pass.Id + " does not retain its authoredMain " + workgroupSize + "x" + workgroupSize + "x1 wrapper ABI.");
    }

    private static byte[] WriteManifest(RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> shadowProducts,
        Dictionary<string, TilePublication> tiles,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> geometryResolves,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> geometryAnchors,
        Dictionary<string, TopologyPublication> geometryTopology,
        Dictionary<string, TopologyReaderPublication> geometryTopologyReaders, Dictionary<string,AlphaPublication> alphaProducts)
    {
        string canonicalPlan = plan.CanonicalJson;
        string planHash = WebGpuShaderCooker.Hash(Utf8.GetBytes(canonicalPlan));
        if (!string.Equals(planHash, plan.Sha256, StringComparison.Ordinal))
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_PLAN_IDENTITY", "The owned plan SHA does not match its exact canonical UTF8 JSON.");
        byte[] metadata = WriteExecutionMetadata(plan, products, materials, shadowProducts, tiles, geometryResolves, geometryAnchors, geometryTopology, geometryTopologyReaders, alphaProducts);
        string metadataJson = Utf8.GetString(metadata);
        using var metadataDocument = JsonDocument.Parse(metadata);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("profile", Profile);
            writer.WriteNumber("transactionOwnedByteBudget", plan.ResourceProfile == RenderAuthoringResourceProfile.BoundedComposition ? 2147483648L : TransactionOwnedByteBudget);
            writer.WriteString("planSha256", planHash); writer.WriteString("planCanonicalJson", canonicalPlan);
            writer.WritePropertyName("plan"); writer.WriteRawValue(canonicalPlan);
            writer.WriteString("executionMetadataSha256", WebGpuShaderCooker.Hash(metadata)); writer.WriteString("executionMetadataJson", metadataJson);
            // Copy exact JSON slices, so the redundant object fields can be compared with the hashed string after parsing.
            writer.WritePropertyName("geometryPrepassIds"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("geometryPrepassIds").GetRawText());
            writer.WritePropertyName("passes"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("passes").GetRawText());
            if (plan.InspectMaterialPrograms().Length > 0) { writer.WritePropertyName("materialPrograms"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("materialPrograms").GetRawText()); }
            if (plan.InspectGBuffer() is not null) { writer.WritePropertyName("gbuffer"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("gbuffer").GetRawText()); }
            if (plan.InspectLayers().Length > 0) { writer.WritePropertyName("layers"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("layers").GetRawText()); }
            if (plan.InspectLightingBindings().Length > 0) { writer.WritePropertyName("lightingBindings"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("lightingBindings").GetRawText()); }
            if (plan.InspectTextures().Length > 0) { writer.WritePropertyName("textures"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("textures").GetRawText()); }
            if (plan.InspectCubes().Length > 0) { writer.WritePropertyName("cubes"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("cubes").GetRawText()); }
            if (plan.InspectShadows().Length > 0) { writer.WritePropertyName("shadows"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("shadows").GetRawText()); }
            if (plan.InspectShadowBindings().Length > 0) { writer.WritePropertyName("shadowBindings"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("shadowBindings").GetRawText()); }
            if (plan.InspectCubeBindings().Length > 0) { writer.WritePropertyName("cubeBindings"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("cubeBindings").GetRawText()); }
            writer.WriteString("validation", "compiler-emission-and-binding-inspection; browser-validation-required"); writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static byte[] WriteExecutionMetadata(RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> shadowProducts,
        Dictionary<string, TilePublication> tiles,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> geometryResolves,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> geometryAnchors,
        Dictionary<string, TopologyPublication> geometryTopology,
        Dictionary<string, TopologyReaderPublication> geometryTopologyReaders, Dictionary<string,AlphaPublication> alphaProducts)
    {
        var buffers = plan.InspectBuffers().ToDictionary(b => b.ResourceId, StringComparer.Ordinal);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            var prepasses = plan.InspectGeometryPrepassIds().Concat(plan.InspectMaterialPrepassIds()).ToHashSet(StringComparer.Ordinal);
            writer.WriteStartArray("geometryPrepassIds"); foreach (var pass in plan.InspectPasses().Where(p => prepasses.Contains(p.Id))) writer.WriteStringValue(pass.Id); writer.WriteEndArray();
            writer.WriteStartArray("passes");
            foreach (var pass in plan.InspectPasses())
            {
                bool gbufferLighting = pass.Kind is "gbuffer-lighting" or "gbuffer-layer";
                WebGpuRenderResourceLayout? layout = pass.Program is null || gbufferLighting || pass.TransparentSelection is not null ? null : WebGpuRenderResourceLayout.Create(pass);
                writer.WriteStartObject(); writer.WriteString("id", pass.Id); writer.WriteString("kind", pass.Kind);
                if (pass.Kind == "fxaa") writer.WriteString("kernelAbi", WebGpuPostShader.FxaaAbi);
                if (gbufferLighting) { writer.WriteString("kernelAbi", WebGpuGBufferShader.LightingKernelAbi); writer.WriteString("gbufferId", plan.InspectGBuffer()!.Id); }
                if (pass.Kind == "gbuffer-layer") writer.WriteString("layerId", pass.Id);
                writer.WritePropertyName("artifact");
                if (!products.TryGetValue(pass.Id, out var product)) writer.WriteNullValue();
                else
                {
                    var manifest = product.Result.Manifest; var receipt = product.Receipt;
                    writer.WriteStartObject(); writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath)); writer.WriteString("reflection", Path.GetFileName(receipt.ReflectionPath));
                    writer.WriteString("manifest", Path.GetFileName(receipt.ManifestPath)); writer.WriteString("cacheKey", manifest.CacheKey); writer.WriteString("wgslSha256", manifest.WgslSha256);
                    writer.WriteString("sourceBindingAbi", manifest.BindingAbi); writer.WriteString("entryPoint", manifest.EntryPoint);
                    if (manifest.FixedFieldLod is { } fieldLod) { writer.WritePropertyName("fixedFieldLod"); JsonSerializer.Serialize(writer, fieldLod, WebGpuShaderJson.Default.WebGpuFixedFieldLodProof); }
                    if (manifest.GeometryDistanceLod is { } geometryLod) { writer.WritePropertyName("geometryDistanceLod"); JsonSerializer.Serialize(writer, geometryLod, WebGpuShaderJson.Default.WebGpuGeometryDistanceLodProof); }
                    if (pass.Kind == "fxaa" || gbufferLighting) writer.WriteString("stage", manifest.Stage);
                    writer.WriteNumber("outputChannels", buffers.TryGetValue(pass.Output, out var output) ? (int)output.Format : 4);
                    writer.WriteStartArray("bindings");
                    foreach (var binding in manifest.Bindings)
                    {
                        writer.WriteStartObject(); writer.WriteString("name", binding.Name); writer.WriteNumber("group", binding.Group); writer.WriteNumber("binding", binding.Binding);
                        writer.WriteString("kind", binding.Kind); writer.WriteString("wgslType", binding.WgslType); writer.WriteNumber("minBindingSize", binding.MinBindingSize); writer.WriteEndObject();
                    }
                    writer.WriteEndArray(); writer.WriteStartArray("uniformFields");
                    foreach (var field in manifest.UniformFields)
                    { writer.WriteStartObject(); writer.WriteString("buffer", field.Buffer); writer.WriteString("name", field.Name); writer.WriteNumber("offset", field.Offset); writer.WriteNumber("size", field.Size); writer.WriteEndObject(); }
                    writer.WriteEndArray(); writer.WriteStartObject("requiredLimits"); var limits = manifest.RequiredLimits;
                    writer.WriteNumber("bindGroups", limits.BindGroups); writer.WriteNumber("storageBuffersPerStage", limits.StorageBuffersPerStage);
                    writer.WriteNumber("uniformBuffersPerStage", limits.UniformBuffersPerStage); writer.WriteNumber("sampledTexturesPerStage", limits.SampledTexturesPerStage);
                    writer.WriteNumber("samplersPerStage", limits.SamplersPerStage); writer.WriteNumber("vertexAttributes", limits.VertexAttributes);
                    writer.WriteNumber("workgroupX", limits.WorkgroupX); writer.WriteNumber("workgroupY", limits.WorkgroupY); writer.WriteNumber("workgroupZ", limits.WorkgroupZ); writer.WriteEndObject();
                    if (gbufferLighting) { writer.WriteStartArray("fragmentOutputs"); writer.WriteEndArray(); }
                    writer.WriteEndObject();
                }
                if(alphaProducts.TryGetValue(pass.Id,out var alpha)) WriteSortedAlpha(writer,alpha);
                if (tiles.TryGetValue(pass.Id, out var tile)) WriteScreenTileMetadata(writer, tile);
                if (geometryResolves.TryGetValue(pass.Id, out var resolve)) WriteGeometryCompanionMetadata(writer, "geometryDistanceLodResolve", resolve);
                if (geometryAnchors.TryGetValue(pass.Id, out var anchors)) WriteGeometryCompanionMetadata(writer, "geometryDistanceLodAnchors", anchors);
                if (geometryTopology.TryGetValue(pass.Id, out var topology)) WriteTopologyMetadata(writer, topology);
                if (geometryTopologyReaders.TryGetValue(pass.Id, out var topologyReader)) WriteTopologyReaderMetadata(writer, topologyReader);
                if (layout is not null)
                {
                    writer.WriteStartObject("resourceLayout"); writer.WriteString("abi", layout.LayoutAbi);
                    writer.WriteNumber("uniformByteSize", layout.UniformByteSize); writer.WriteNumber("storageBufferBindings", layout.StorageBufferBindings);
                    writer.WriteNumber("sampleBindingCount", layout.UniqueSampleBindings);
                    if (layout.ReadOnlyArenaBinding is { } arena)
                    {
                        writer.WriteStartObject("readOnlyArena"); writer.WriteNumber("binding", arena); writer.WriteStartArray("resources");
                        foreach (string resource in layout.ReadOnlyArenaResources) writer.WriteStringValue(resource);
                        writer.WriteEndArray(); writer.WriteEndObject();
                    }
                    writer.WriteEndObject();
                }
                int offset = 0; var uniforms = pass.TransparentSelection is not null ? [] : gbufferLighting ? GBufferLightingShaderAuthoring.UserUniforms(pass.Program!) : pass.Program?.Parameters.Where(p => p.Kind == "uniform").ToArray() ?? [];
                int uniformFloats = gbufferLighting ? uniforms.Sum(p => Components(p.Type)) : layout?.UniformFloatCount ?? 0; writer.WriteNumber("uniformFloatCount", uniformFloats);
                writer.WriteNumber("viewUniformFloatCount", gbufferLighting ? 44 : pass.Program is { } viewProgram ? RenderViewInputs.RequiredUniformFloatCount(viewProgram) : 0);
                if (layout?.HasShadow == true) { writer.WriteNumber("shadowUniformOffset", layout.ShadowUniformOffset); writer.WriteNumber("shadowUniformFloatCount", layout.ShadowUniformFloatCount); }
                if (layout?.MotionTableBinding is { } motion)
                {
                    writer.WriteNumber("motionTableBinding", motion);
                    writer.WriteBoolean("previousViewRay", RenderPreviousViewShader.RequiresIncidentDirection(pass.Program!));
                }
                writer.WriteBoolean("requiresDepth", gbufferLighting || products.TryGetValue(pass.Id, out var depthProduct)
                    && depthProduct.Result.Manifest.Bindings.Any(b => b.Group == 0 && b.Kind == "sampled-texture" && (b.Binding == 0
                        || layout!.Samples.Any(sample => sample.Binding == b.Binding && sample.Kind == "depth2D"))));
                writer.WriteStartArray("uniforms");
                foreach (var uniform in uniforms)
                {
                    int count = Components(uniform.Type); writer.WriteStartObject(); writer.WriteString("name", uniform.Name); writer.WriteNumber("offset", offset);
                    writer.WriteNumber("count", count); writer.WriteEndObject(); offset += gbufferLighting ? 4 : count;
                }
                writer.WriteEndArray(); writer.WriteStartArray("samples");
                foreach (var placement in layout?.Samples ?? [])
                {
                    var sample = pass.Samples[placement.Name]; writer.WriteStartObject(); writer.WriteString("name", placement.Name); writer.WriteString("kind", sample.Kind);
                    writer.WriteString("resource", sample.ResourceId); writer.WriteString("semantic", sample.Semantic.ToString()); writer.WriteString("filter", sample.Filter.ToString());
                    writer.WriteString("address", sample.Address.ToString()); writer.WriteNumber("uniformOffset", placement.UniformOffset); writer.WriteNumber("metadataFloats", placement.MetadataFloats);
                    writer.WriteNumber("binding", placement.Binding); writer.WriteNumber("formatChannels", buffers.TryGetValue(sample.ResourceId, out var buffer) ? (int)buffer.Format : 4);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (plan.InspectMaterialPrograms().Length > 0) WriteMaterialMetadata(writer, plan, materials);
            if (plan.InspectGBuffer() is { } surface) WriteGBufferMetadata(writer, surface, materials);
            WriteLayerMetadata(writer, plan, materials);
            WriteLightingMetadata(writer, plan);
            WriteTextureMetadata(writer, plan);
            WriteCubeMetadata(writer, plan);
            WriteShadowMetadata(writer, plan, shadowProducts);
            WriteCubeBindingMetadata(writer, plan);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }
    private static void WriteTextureMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectTextures().Length == 0) return;
        writer.WriteStartArray("textures");
        foreach (var item in plan.InspectTextures())
        {
            var t = item.Asset;
            writer.WriteStartObject(); writer.WriteString("id", item.Id); writer.WriteString("resource", item.ResourceId);
            writer.WriteStartObject("texture"); writer.WriteNumber("width", t.Width); writer.WriteNumber("height", t.Height);
            writer.WriteString("colorSpace", t.ColorSpace.ToString()); writer.WriteString("filter", t.Filter.ToString()); writer.WriteString("address", t.Address.ToString()); writer.WriteString("contentSha256", t.ContentSha256);
            writer.WriteStartArray("mips"); for (int i = 0; i < t.MipCount; i++) writer.WriteBase64StringValue(t.CopyMip(i)); writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    private static int Components(ShaderValueType type) => type switch
    { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => throw new RenderContractException("WEBGPU_AUTHORING_UNIFORM_TYPE") };
}
