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
    public const long TransactionOwnedByteBudget = 256L * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan)
        => RenderTargetSupport.Check(plan, "webgpu", Profile);

    /// <summary>Validate every declaration before starting a compiler. Publish the executor manifest only after all content-addressed products exist.</summary>
    public static async Task<WebGpuRenderAuthoringReceipt> CookAsync(RenderAuthoringPlan plan, WebGpuShaderCooker cooker,
        string outputDirectory, CancellationToken cancellationToken = default, WebGpuMaterialShaderSources? materialSources = null)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(cooker);
        RenderTargetCheckResult check = Check(plan);
        if (!check.Succeeded) throw new WebGpuRenderAuthoringException(check);
        if (plan.InspectMaterialPrograms().Length > 0 && materialSources is null)
            throw new WebGpuShaderCookException("WEBGPU_MATERIAL_HOST_SOURCES", "Authored Materials require the fixed Forward and HDR host sources.");
        cancellationToken.ThrowIfCancellationRequested();
        string directory = Path.GetFullPath(outputDirectory); WebGpuShaderCooker.RefuseRedirected(directory);
        var buffers = plan.InspectBuffers().ToDictionary(b => b.ResourceId, StringComparer.Ordinal);
        var products = new Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>(StringComparer.Ordinal);
        foreach (var pass in plan.InspectPasses())
        {
            if (pass.Program is not { } program) continue;
            bool packed = pass.Kind == "compute" && buffers.TryGetValue(pass.Output, out var output) && output.Format != RenderAuthoringBufferFormat.Rgba32Float
                || pass.Samples.Values.Any(s => buffers.TryGetValue(s.ResourceId, out var sampled) && sampled.Format != RenderAuthoringBufferFormat.Rgba32Float);
            WebGpuShaderResult result = await cooker.CookAuthoringProgramAsync(program, pass.Kind == "shader", packed, cancellationToken).ConfigureAwait(false);
            ValidateExecutorBindings(pass, result);
            string name = "pass-" + pass.Id + "-" + result.Manifest.CacheKey;
            WebGpuShaderCliReceipt receipt = WebGpuShaderArtifacts.Write(result, directory, name);
            products.Add(pass.Id, (result, receipt));
        }
        var materials = await CookMaterials(plan, cooker, directory, materialSources, cancellationToken).ConfigureAwait(false);
        byte[] manifest = WriteManifest(plan, products, materials);
        if (manifest.Length > MaximumManifestBytes) throw new WebGpuShaderCookException("WEBGPU_AUTHORING_MANIFEST_BOUNDS", "The executor manifest exceeds the existing 8 MiB authoring bound.");
        cancellationToken.ThrowIfCancellationRequested(); WebGpuShaderCooker.RefuseRedirected(directory); Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, ManifestFileName); WebGpuShaderCooker.RefuseRedirected(path);
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(candidate, manifest, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested(); File.Move(candidate, path, overwrite: true);
        return new(path, plan.Sha256, WebGpuShaderCooker.Hash(manifest), products.Values.Concat(materials.Values).Select(p => p.Receipt).ToArray());
    }

    private static void ValidateExecutorBindings(RenderAuthoringPass pass, WebGpuShaderResult result)
    {
        var expected = new Dictionary<int, string> { [0] = "sampled-texture", [1] = "read-only-storage-buffer", [2] = "storage-buffer", [3] = "read-only-storage-buffer", [4] = pass.ComputePairOutputs is null ? "read-only-storage-buffer" : "storage-buffer", [31] = "uniform-buffer" };
        for (int slot = 0; slot < pass.Program!.Resources.Length; slot++) expected.Add(5 + slot,
            pass.Program.Resources[slot].Kind is "depth2D" or "motion2D" ? "sampled-texture" : "read-only-storage-buffer");
        if (RenderMotionSampling.RequiresMotion(pass.Program)) expected.Add(5 + pass.Program.Resources.Length, "read-only-storage-buffer");
        foreach (var binding in result.Manifest.Bindings)
            if (binding.Group != 0 || !expected.TryGetValue(binding.Binding, out var kind) || binding.Kind != kind
                || binding.Binding == 31 && binding.MinBindingSize != 64)
                throw new WebGpuShaderCookException("WEBGPU_AUTHORING_BINDING_ABI", "Pass " + pass.Id + " has an active binding outside the implemented executor ABI: " + binding.Group + "/" + binding.Binding + "/" + binding.Kind + ".");
        if (result.Manifest.Stage != "compute" || result.Manifest.EntryPoint != "authoredMain"
            || result.Manifest.RequiredLimits.WorkgroupX != 8 || result.Manifest.RequiredLimits.WorkgroupY != 8 || result.Manifest.RequiredLimits.WorkgroupZ != 1)
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_DISPATCH_ABI", "Pass " + pass.Id + " does not retain the existing authoredMain 8x8x1 wrapper ABI.");
    }

    private static byte[] WriteManifest(RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials)
    {
        string canonicalPlan = plan.CanonicalJson;
        string planHash = WebGpuShaderCooker.Hash(Utf8.GetBytes(canonicalPlan));
        if (!string.Equals(planHash, plan.Sha256, StringComparison.Ordinal))
            throw new WebGpuShaderCookException("WEBGPU_AUTHORING_PLAN_IDENTITY", "The owned plan SHA does not match its exact canonical UTF8 JSON.");
        byte[] metadata = WriteExecutionMetadata(plan, products, materials);
        string metadataJson = Utf8.GetString(metadata);
        using var metadataDocument = JsonDocument.Parse(metadata);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("profile", Profile);
            writer.WriteNumber("transactionOwnedByteBudget", TransactionOwnedByteBudget);
            writer.WriteString("planSha256", planHash); writer.WriteString("planCanonicalJson", canonicalPlan);
            writer.WritePropertyName("plan"); writer.WriteRawValue(canonicalPlan);
            writer.WriteString("executionMetadataSha256", WebGpuShaderCooker.Hash(metadata)); writer.WriteString("executionMetadataJson", metadataJson);
            // Copy exact JSON slices, so the redundant object fields can be compared with the hashed string after parsing.
            writer.WritePropertyName("geometryPrepassIds"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("geometryPrepassIds").GetRawText());
            writer.WritePropertyName("passes"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("passes").GetRawText());
            if (materials.Count > 0) { writer.WritePropertyName("materialPrograms"); writer.WriteRawValue(metadataDocument.RootElement.GetProperty("materialPrograms").GetRawText()); }
            writer.WriteString("validation", "compiler-emission-and-binding-inspection; browser-validation-required"); writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static byte[] WriteExecutionMetadata(RenderAuthoringPlan plan,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> materials)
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
                writer.WriteStartObject(); writer.WriteString("id", pass.Id); writer.WriteString("kind", pass.Kind); writer.WritePropertyName("artifact");
                if (!products.TryGetValue(pass.Id, out var product)) writer.WriteNullValue();
                else
                {
                    var manifest = product.Result.Manifest; var receipt = product.Receipt;
                    writer.WriteStartObject(); writer.WriteString("wgsl", Path.GetFileName(receipt.WgslPath)); writer.WriteString("reflection", Path.GetFileName(receipt.ReflectionPath));
                    writer.WriteString("manifest", Path.GetFileName(receipt.ManifestPath)); writer.WriteString("cacheKey", manifest.CacheKey); writer.WriteString("wgslSha256", manifest.WgslSha256);
                    writer.WriteString("sourceBindingAbi", manifest.BindingAbi); writer.WriteString("entryPoint", manifest.EntryPoint);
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
                    writer.WriteNumber("workgroupX", limits.WorkgroupX); writer.WriteNumber("workgroupY", limits.WorkgroupY); writer.WriteNumber("workgroupZ", limits.WorkgroupZ); writer.WriteEndObject(); writer.WriteEndObject();
                }
                int offset = 0; var uniforms = pass.Program?.Parameters.Where(p => p.Kind == "uniform").ToArray() ?? [];
                int uniformFloats = uniforms.Sum(p => Components(p.Type)); writer.WriteNumber("uniformFloatCount", uniformFloats);
                writer.WriteNumber("viewUniformFloatCount", pass.Program is { } viewProgram ? RenderViewInputs.RequiredUniformFloatCount(viewProgram) : 0);
                if (pass.Program is { } motionProgram && RenderMotionSampling.RequiresMotion(motionProgram))
                {
                    writer.WriteNumber("motionTableBinding", 5 + motionProgram.Resources.Length);
                    writer.WriteBoolean("previousViewRay", RenderPreviousViewShader.RequiresIncidentDirection(motionProgram));
                }
                writer.WriteBoolean("requiresDepth", products.TryGetValue(pass.Id, out var depthProduct)
                    && depthProduct.Result.Manifest.Bindings.Any(b => b.Group == 0 && b.Kind == "sampled-texture" && (b.Binding == 0
                        || pass.Program!.Resources.ElementAtOrDefault(b.Binding - 5)?.Kind == "depth2D")));
                writer.WriteStartArray("uniforms");
                foreach (var uniform in uniforms)
                {
                    int count = Components(uniform.Type); writer.WriteStartObject(); writer.WriteString("name", uniform.Name); writer.WriteNumber("offset", offset);
                    writer.WriteNumber("count", count); writer.WriteEndObject(); offset += count;
                }
                writer.WriteEndArray(); writer.WriteStartArray("samples"); int slot = 0;
                foreach (var resource in pass.Program?.Resources ?? [])
                {
                    var sample = pass.Samples[resource.Name]; writer.WriteStartObject(); writer.WriteString("name", resource.Name); writer.WriteString("kind", sample.Kind);
                    writer.WriteString("resource", sample.ResourceId); writer.WriteString("semantic", sample.Semantic.ToString()); writer.WriteString("filter", sample.Filter.ToString());
                    writer.WriteString("address", sample.Address.ToString()); writer.WriteNumber("uniformOffset", uniformFloats + slot * 16); writer.WriteNumber("metadataFloats", 16);
                    writer.WriteNumber("binding", 5 + slot); writer.WriteNumber("formatChannels", buffers.TryGetValue(sample.ResourceId, out var buffer) ? (int)buffer.Format : 4);
                    writer.WriteEndObject(); slot++;
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (materials.Count > 0) WriteMaterialMetadata(writer, plan, materials);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }
    private static int Components(ShaderValueType type) => type switch
    { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => throw new RenderContractException("WEBGPU_AUTHORING_UNIFORM_TYPE") };
}
