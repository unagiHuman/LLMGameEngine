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

    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan)
        => RenderTargetSupport.Check(plan, "webgpu", Profile);

    /// <summary>Validate every declaration before starting a compiler. Publish the executor manifest only after all content-addressed products exist.</summary>
    public static async Task<WebGpuRenderAuthoringReceipt> CookAsync(RenderAuthoringPlan plan, WebGpuShaderCooker cooker,
        string outputDirectory, CancellationToken cancellationToken = default, WebGpuMaterialShaderSources? materialSources = null,
        WebGpuPostShaderSources? postSources = null)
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
        foreach (var pass in plan.InspectPasses())
        {
            WebGpuShaderResult result;
            if (pass.Kind == "fxaa") result = await WebGpuPostShader.CookFxaaAsync(cooker, postSources!, cancellationToken).ConfigureAwait(false);
            else if (pass.Kind is "gbuffer-lighting" or "gbuffer-layer")
            {
                var layout = pass.Kind == "gbuffer-layer" ? plan.InspectLayers().Single(l => l.Id == pass.Id).Layout ?? plan.InspectGBuffer()!.Layout : plan.InspectGBuffer()!.Layout;
                result = await WebGpuGBufferShader.CookLightingAsync(cooker, pass.Program!, layout, token: cancellationToken).ConfigureAwait(false);
                WebGpuGBufferShader.ValidateLighting(result, pass.Program!, layout);
            }
            else if (pass.Program is not null)
            {
                bool packed = pass.Kind == "compute" && buffers.TryGetValue(pass.Output, out var output) && output.Format != RenderAuthoringBufferFormat.Rgba32Float
                    || pass.Samples.Values.Any(s => buffers.TryGetValue(s.ResourceId, out var sampled) && sampled.Format != RenderAuthoringBufferFormat.Rgba32Float);
                result = await cooker.CookAuthoringProgramAsync(pass, packed, cancellationToken).ConfigureAwait(false);
                ValidateExecutorBindings(pass, result);
            }
            else continue;
            string name = "pass-" + pass.Id + "-" + result.Manifest.CacheKey;
            WebGpuShaderCliReceipt receipt = WebGpuShaderArtifacts.Write(result, directory, name);
            products.Add(pass.Id, (result, receipt));
        }
        var materials = await CookMaterials(plan, cooker, directory, materialSources, cancellationToken).ConfigureAwait(false);
        var shadowProducts = await CookShadows(plan, cooker, directory, cancellationToken).ConfigureAwait(false);
        byte[] manifest = WriteManifest(plan, products, materials, shadowProducts);
        int manifestBudget = plan.ResourceProfile == RenderAuthoringResourceProfile.BoundedComposition ? MaximumCompositionManifestBytes : MaximumManifestBytes;
        if (manifest.Length > manifestBudget) throw new WebGpuShaderCookException("WEBGPU_AUTHORING_MANIFEST_BOUNDS", "The executor manifest exceeds its declared resource profile byte bound.");
        cancellationToken.ThrowIfCancellationRequested(); WebGpuShaderCooker.RefuseRedirected(directory); Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, ManifestFileName); WebGpuShaderCooker.RefuseRedirected(path);
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(candidate, manifest, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); File.Move(candidate, path, overwrite: true);
        return new(path, plan.Sha256, WebGpuShaderCooker.Hash(manifest), products.Values.Concat(materials.Values).Concat(shadowProducts.Values).Select(p => p.Receipt).ToArray());
    }

    private static void ValidateExecutorBindings(RenderAuthoringPass pass, WebGpuShaderResult result)
    {
        WebGpuRenderResourceLayout layout = WebGpuRenderResourceLayout.Create(pass);
        var expected = new Dictionary<int, string> { [0] = "sampled-texture", [1] = "read-only-storage-buffer", [2] = "storage-buffer", [3] = "uniform-buffer", [4] = pass.ComputePairOutputs is null ? "read-only-storage-buffer" : "storage-buffer", [31] = "uniform-buffer" };
        foreach (var sample in layout.Samples.DistinctBy(sample => sample.Binding)) expected.Add(sample.Binding,
            sample.Kind is "depth2D" or "motion2D" or "textureCube" or "texture2D" || RenderShadowSampling.IsShadow(sample.Kind) ? "sampled-texture" : "read-only-storage-buffer");
        if (layout.MotionTableBinding is { } motion) expected.Add(motion, "read-only-storage-buffer");
        foreach (var binding in result.Manifest.Bindings)
            if (binding.Group != 0 || !expected.TryGetValue(binding.Binding, out var kind) || binding.Kind != kind
                || binding.Binding == 3 && binding.MinBindingSize != layout.UniformByteSize
                || layout.Samples.Any(sample => sample.Binding == binding.Binding && (sample.Kind == "textureCube" || RenderShadowSampling.IsShadow(sample.Kind))) && binding.WgslType != "texture_2d_array<f32>"
                || binding.Binding == 31 && binding.MinBindingSize != 64)
                throw new WebGpuShaderCookException("WEBGPU_AUTHORING_BINDING_ABI", "Pass " + pass.Id + " has an active binding outside the implemented executor ABI: " + binding.Group + "/" + binding.Binding + "/" + binding.Kind + ".");
        if (result.Manifest.RequiredLimits.StorageBuffersPerStage > layout.StorageBufferBindings)
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_BINDING_ABI", "Pass " + pass.Id + " exceeds its declared physical StorageBuffer layout.");
        if (result.Manifest.Stage != "compute" || result.Manifest.EntryPoint != "authoredMain"
            || result.Manifest.RequiredLimits.WorkgroupX != 8 || result.Manifest.RequiredLimits.WorkgroupY != 8 || result.Manifest.RequiredLimits.WorkgroupZ != 1)
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_DISPATCH_ABI", "Pass " + pass.Id + " does not retain the existing authoredMain 8x8x1 wrapper ABI.");
    }

    private static byte[] WriteManifest(RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> shadowProducts)
    {
        string canonicalPlan = plan.CanonicalJson;
        string planHash = WebGpuShaderCooker.Hash(Utf8.GetBytes(canonicalPlan));
        if (!string.Equals(planHash, plan.Sha256, StringComparison.Ordinal))
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_PLAN_IDENTITY", "The owned plan SHA does not match its exact canonical UTF8 JSON.");
        byte[] metadata = WriteExecutionMetadata(plan, products, materials, shadowProducts);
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
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> shadowProducts)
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
                WebGpuRenderResourceLayout? layout = pass.Program is null || gbufferLighting ? null : WebGpuRenderResourceLayout.Create(pass);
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
                int offset = 0; var uniforms = gbufferLighting ? GBufferLightingShaderAuthoring.UserUniforms(pass.Program!) : pass.Program?.Parameters.Where(p => p.Kind == "uniform").ToArray() ?? [];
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
