using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>A CPU receipt captured when a declaration is accepted. Capture before editing external
/// files: comparing their paths after an edit cannot prove the old GPU product's identity.</summary>
internal sealed class LiveDeclarationSnapshot
{
    internal required PreparedRendererDeclarationRequest Request { get; init; }
    internal required string Structure { get; init; }
    internal required string SceneStructure { get; init; }
    internal required string SceneValues { get; init; }
    internal required string ShaderReplacementScene { get; init; }
    internal required RenderShaderUniformUpdate[] Uniforms { get; init; }
    internal required ColorPipelinePlan BindingPlan { get; set; }
    internal required string[] ExternalProducts { get; init; }
}

internal sealed record LiveDeclarationDeltaResult(bool Compatible, string Reason,
    RenderShaderUniformUpdate[] UniformUpdates, RenderShaderUniformUpdate[] RollbackUniformUpdates,
    LiveDeclarationSnapshot? Candidate, bool SceneChanged = false, bool RequiresHistoryReset = false);

internal sealed record LiveColorShaderReplacementDeltaResult(bool Compatible, string Reason,
    string? PassId, LiveDeclarationSnapshot? Candidate);

/// <summary>Conservative declaration comparison for the explicit Live delta mode. This does no GPU
/// work and proves no output-domain finite result. Unknown or changed declarations use a full candidate.
/// Only owned numeric payloads cross to the old renderer; candidate producer/history handles do not.</summary>
internal static class LiveDeclarationDelta
{
    /// <summary>Evaluate the old active module at the candidate clock without rereading accepted
    /// external products. This separates normal animation from an edit's Scene/value change.</summary>
    internal static LiveDeclarationSnapshot WithFrame(LiveDeclarationSnapshot snapshot, RenderFramePacket frame)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(frame);
        var input = frame.Scene.ToForwardFrameInput(); ForwardFrameValidation.Validate(input);
        var next = new LiveDeclarationSnapshot
        {
            Request = snapshot.Request with { Frame = frame }, Structure = snapshot.Structure,
            SceneStructure = SceneShape(frame), SceneValues = SceneValues(input),
            ShaderReplacementScene = ShaderSceneExtras(input),
            Uniforms = Clone(snapshot.Uniforms), BindingPlan = snapshot.BindingPlan,
            ExternalProducts = snapshot.ExternalProducts
        };
        _ = ValidateUpdates(next, frame.ParameterUpdates);
        return next;
    }

    internal static LiveDeclarationSnapshot Capture(PreparedRendererDeclarationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var descriptor = request.Descriptor;
        var plan = descriptor.PipelinePaths?.ColorPipeline ?? throw new RenderContractException("LIVE_DELTA_PLAN_REQUIRED");
        if (descriptor.Settings is null) throw new RenderContractException("LIVE_DELTA_SETTINGS_REQUIRED");
        var inspections = plan.Inspect();
        foreach (var pass in inspections.Where(p => p.ShaderCacheKey is not null))
            ValidateUniforms(plan.ShaderPackage(pass.Id).Program, pass.Uniforms);
        var values = inspections.Where(p => p.ShaderCacheKey is not null)
            .Select(p => new RenderShaderUniformUpdate(p.Id, Copy(p.Uniforms))).ToArray();
        var external = ExternalFiles(request);
        var structure = new LiveDeltaPlanStructure(plan.OutputResource, plan.StorageBufferBudget,
            plan.ResourceProfile.ToString(), inspections.Select(p => p with { Uniforms = new(StringComparer.Ordinal) }).ToArray(),
            plan.InspectBuffers(), plan.InspectImages(), plan.InspectHistory(), plan.InspectGeometryInputs(),
            plan.InspectMaterialInputs(), plan.Composition is null ? null : RenderTargetCompositionJson.Write(plan.Composition),
            plan.Deferred is null ? null : RenderDeferredPipelineJson.Write(plan.Deferred,
                p => p.Manifest.CacheKey, p => p.Manifest.CacheKey, p => p.ContentSha256),
            descriptor.Paths.MaterialPackage?.Manifest.CacheKey,
            descriptor.Paths.MaterialPrograms is null ? null : MaterialProgramLibraryJson.Write(descriptor.Paths.MaterialPrograms,
                p => p.Manifest.CacheKey, p => p.ContentSha256, p => p.ContentSha256),
            external, request.ValidateFiniteReference, plan.BudgetPolicy);
        var frame = request.Frame.Scene.ToForwardFrameInput();
        ForwardFrameValidation.Validate(frame);
        return new()
        {
            Request = request, Structure = JsonSerializer.Serialize(structure, LiveDeltaJson.Default.LiveDeltaPlanStructure),
            SceneStructure = SceneShape(request.Frame), SceneValues = SceneValues(frame),
            ShaderReplacementScene = ShaderSceneExtras(frame), Uniforms = values, BindingPlan = plan,
            ExternalProducts = external
        };
    }

    // Only the private candidate's immutable declarations are prepared on the worker.
    // Files can still change between preparation and acceptance; verify their real bytes
    // on Main before either classifier reuses this receipt. Never call the active Module here.
    internal static void ValidatePreparedExternalProducts(LiveDeclarationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.ExternalProducts.SequenceEqual(ExternalFiles(snapshot.Request), StringComparer.Ordinal))
            throw new RenderContractException("LIVE_DELTA_PREPARED_EXTERNAL_CHANGED");
    }

    private static LiveDeclarationSnapshot ResolveSnapshot(PreparedRendererDeclarationRequest request,
        LiveDeclarationSnapshot? prepared)
    {
        if (prepared is null) return Capture(request);
        if (!ReferenceEquals(prepared.Request, request))
            throw new RenderContractException("LIVE_DELTA_PREPARED_REQUEST");
        return prepared;
    }

    /// <summary>Separate, strict eligibility for one same-Device Color Shader replacement. Unlike a
    /// numeric delta, this permits the selected Shader product/IR hash to change while retaining every
    /// other rendering declaration and value. Supply an explicit same-clock old frame when needed.
    /// This neither prepares a GPU pipeline nor validates the candidate's image output domain.</summary>
    internal static LiveColorShaderReplacementDeltaResult CompareColorShaderReplacement(
        LiveDeclarationSnapshot accepted, PreparedRendererDeclarationRequest candidate,
        LiveDeclarationSnapshot? prepared = null)
    {
        ArgumentNullException.ThrowIfNull(accepted); ArgumentNullException.ThrowIfNull(candidate);
        LiveColorShaderReplacementDeltaResult RejectShader(string reason) => new(false, reason, null, null);
        try
        {
            var next = ResolveSnapshot(candidate, prepared);
            if (!SameDescriptor(accepted.Request.Descriptor, candidate.Descriptor))
                return RejectShader("LIVE_COLOR_SHADER_DESCRIPTOR_CHANGED");
            if (accepted.SceneStructure != next.SceneStructure || accepted.SceneValues != next.SceneValues
                || accepted.ShaderReplacementScene != next.ShaderReplacementScene)
                return RejectShader("LIVE_COLOR_SHADER_SCENE_CHANGED");
            var compatibility = ColorShaderReplacement.Compare(
                accepted.Request.Descriptor.PipelinePaths!.ColorPipeline!, candidate.Descriptor.PipelinePaths!.ColorPipeline!);
            if (!compatibility.Compatible) return RejectShader(compatibility.Code);
            if (compatibility.PassId is null || compatibility.PreviousShaderCacheKey is null
                || compatibility.CandidateShaderCacheKey is null)
                return RejectShader("LIVE_COLOR_SHADER_CLASSIFICATION");
            if (ShaderStructure(accepted, compatibility.PassId, compatibility.PreviousShaderCacheKey)
                != ShaderStructure(next, compatibility.PassId, compatibility.CandidateShaderCacheKey))
                return RejectShader("LIVE_COLOR_SHADER_STRUCTURE_CHANGED");
            var before = Merge(accepted.Uniforms, ValidateUpdates(accepted, accepted.Request.Frame.ParameterUpdates));
            var after = Merge(next.Uniforms, ValidateUpdates(next, candidate.Frame.ParameterUpdates));
            if (before.Length != after.Length || before.Where((p, i) => p.PassId != after[i].PassId
                || !UniformsEqual(p.Values, after[i].Values)).Any())
                return RejectShader("LIVE_COLOR_SHADER_VALUES_CHANGED");
            // The candidate keeps its new authored Program for per-frame parameter validation.
            // The caller rebinds BindingPlan only after backend validation and atomic commit succeed.
            return new(true, "LIVE_COLOR_SHADER_COMPATIBLE", compatibility.PassId, next);
        }
        catch (Exception error) when (error is RenderContractException or ShaderBuildException or IOException
            or InvalidDataException or ArgumentException or InvalidOperationException or JsonException)
        {
            return RejectShader(error is RenderContractException contract ? contract.Code : "LIVE_COLOR_SHADER_UNSUPPORTED");
        }
    }

    private static string ShaderStructure(LiveDeclarationSnapshot snapshot, string passId, string shaderKey)
    {
        // Read the frozen receipt, not a current file path or mutable runtime uniform buffer.
        var value = JsonSerializer.Deserialize(snapshot.Structure, LiveDeltaJson.Default.LiveDeltaPlanStructure)
            ?? throw new RenderContractException("LIVE_COLOR_SHADER_STRUCTURE");
        value = value with
        {
            Passes = value.Passes.Select(p => p.Id == passId ? p with { ShaderCacheKey = "color-shader-replacement" } : p).ToArray(),
            Composition = value.Composition is null ? null : ShaderComposition(value.Composition, shaderKey)
        };
        return JsonSerializer.Serialize(value, LiveDeltaJson.Default.LiveDeltaPlanStructure);
    }

    private static string ShaderComposition(string json, string shaderKey)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        Write(document.RootElement, true); writer.Flush();
        return Encoding.UTF8.GetString(stream.ToArray());
        void Write(JsonElement value, bool root = false)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                writer.WriteStartObject();
                foreach (var field in value.EnumerateObject())
                {
                    writer.WritePropertyName(field.Name);
                    // Composition identity is derived from the selected immutable Shader hash.
                    // All declaration, selection, resource and pass data remains in the receipt.
                    if (root && field.Name == "identity" || field.Name == "shaderCacheKey"
                        && field.Value.ValueKind == JsonValueKind.String && field.Value.GetString() == shaderKey)
                        writer.WriteStringValue("color-shader-replacement");
                    else Write(field.Value);
                }
                writer.WriteEndObject();
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Write(item); writer.WriteEndArray();
            }
            else value.WriteTo(writer);
        }
    }

    private static string ShaderSceneExtras(ForwardFrameInput input)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            Jitter(input.Scene.Camera); Jitter(input.Scene.DirectionalShadowSelectionCamera);
            foreach (var mesh in input.Scene.Meshes)
            { writer.WriteStringValue(mesh.AssetSha256); writer.WriteStringValue(mesh.SourceSymbol); }
            foreach (var material in input.Scene.Materials)
            {
                writer.WriteStringValue(material.AssetSha256); writer.WriteStringValue(material.SourceSymbol);
                writer.WriteStringValue(material.ImportSourceSha256); writer.WriteStringValue(material.ImportTextureSha256);
                writer.WriteStringValue(material.ImportAdapter); writer.WriteBase64StringValue(material.BaseColorSrgbRgba);
            }
            writer.WriteEndArray();
            void Jitter(ForwardCamera? camera)
            {
                writer.WriteBooleanValue(camera is not null);
                if (camera is not null)
                { writer.WriteNumberValue(BitConverter.SingleToInt32Bits(camera.JitterPixels.X)); writer.WriteNumberValue(BitConverter.SingleToInt32Bits(camera.JitterPixels.Y)); }
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }

    internal static LiveDeclarationDeltaResult Compare(LiveDeclarationSnapshot accepted,
        PreparedRendererDeclarationRequest candidate, LiveDeclarationSnapshot? prepared = null)
        => CompareCore(accepted, candidate, declarationOnly: false, prepared);

    /// <summary>CPU eligibility only. Does not call the active module or approve Scene reuse;
    /// the final same-clock comparison still runs after draining an eligible numeric change.</summary>
    internal static LiveDeclarationDeltaResult CompareDeclaration(LiveDeclarationSnapshot accepted,
        PreparedRendererDeclarationRequest candidate, LiveDeclarationSnapshot? prepared = null)
        => CompareCore(accepted, candidate, declarationOnly: true, prepared);

    private static LiveDeclarationDeltaResult CompareCore(LiveDeclarationSnapshot accepted,
        PreparedRendererDeclarationRequest candidate, bool declarationOnly, LiveDeclarationSnapshot? prepared)
    {
        ArgumentNullException.ThrowIfNull(accepted); ArgumentNullException.ThrowIfNull(candidate);
        try
        {
            var next = ResolveSnapshot(candidate, prepared);
            if (!SameDescriptor(accepted.Request.Descriptor, candidate.Descriptor)) return Reject("LIVE_DELTA_DESCRIPTOR_CHANGED");
            if (accepted.Structure != next.Structure) return Reject("LIVE_DELTA_DECLARATION_CHANGED");
            if (!declarationOnly && accepted.SceneStructure != next.SceneStructure) return Reject("LIVE_DELTA_SCENE_STRUCTURE_CHANGED");
            // Validate the entire batch before exporting any updates. A later invalid pass cannot
            // leave an earlier pass applied; the caller receives nothing on any failure.
            var before = Merge(accepted.Uniforms, ValidateUpdates(accepted, accepted.Request.Frame.ParameterUpdates));
            var after = Merge(next.Uniforms, ValidateUpdates(next, candidate.Frame.ParameterUpdates));
            var oldById = before.ToDictionary(p => p.PassId, StringComparer.Ordinal);
            var changed = after.Where(p => !UniformsEqual(oldById[p.PassId].Values, p.Values)).ToArray();
            bool sceneChanged = !declarationOnly && accepted.SceneValues != next.SceneValues;
            // Generated geometry has bounds/world-grid/projection constraints checked by the
            // backend. A Scene edit must pass complete private-candidate validation there.
            if (sceneChanged && next.BindingPlan.InspectGeometryInputs().Length != 0)
                return Reject("LIVE_DELTA_GENERATED_GEOMETRY_SCENE_CHANGED");
            next.BindingPlan = accepted.BindingPlan;
            return new(true, changed.Length != 0 ? "LIVE_DELTA_VALUES"
                : sceneChanged ? "LIVE_DELTA_SCENE_ONLY" : "LIVE_DELTA_NO_CHANGE",
                Clone(changed), Clone(changed.Select(p => oldById[p.PassId])), next, sceneChanged,
                sceneChanged || changed.Length != 0);
        }
        catch (Exception error) when (error is RenderContractException or ShaderBuildException or IOException
            or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            return Reject(error is RenderContractException contract ? contract.Code : "LIVE_DELTA_UNSUPPORTED");
        }
    }

    /// <summary>Validate against the module's own current declaration, then export only finite numeric
    /// values. The accepted runtime retains its original immutable Binding and History ownership.</summary>
    internal static RenderShaderParameterUpdate[] RebindUpdates(LiveDeclarationSnapshot snapshot,
        IEnumerable<RenderShaderParameterUpdate> updates)
        => ValidateUpdates(snapshot, updates).Select(p => new RenderShaderParameterUpdate(p.PassId,
            snapshot.BindingPlan.ShaderValues(p.PassId, p.Values))).ToArray();

    private static RenderShaderUniformUpdate[] ValidateUpdates(LiveDeclarationSnapshot snapshot,
        IEnumerable<RenderShaderParameterUpdate> updates)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(updates);
        var batch = updates.Take(129).ToArray();
        if (batch.Length > 128 || batch.Any(p => p is null || p.Values is null)
            || batch.Select(p => p.PassId).Distinct(StringComparer.Ordinal).Count() != batch.Length)
            throw new RenderContractException("LIVE_DELTA_UPDATE_BATCH");
        var plan = snapshot.Request.Descriptor.PipelinePaths!.ColorPipeline!;
        return batch.Select(p => new RenderShaderUniformUpdate(ResolvePass(plan, p.PassId),
            Copy(plan.ValidateShaderParameters(p.PassId, p.Values)))).ToArray();
    }

    internal static RenderShaderUniformUpdate[] Clone(IEnumerable<RenderShaderUniformUpdate> updates)
        => updates.Select(p => new RenderShaderUniformUpdate(p.PassId, Copy(p.Values))).ToArray();

    private static LiveDeclarationDeltaResult Reject(string reason) => new(false, reason, [], [], null);
    private static string ResolvePass(ColorPipelinePlan plan, string id)
        => plan.Inspect().SingleOrDefault(p => p.Id == id || p.Id == "user-" + id)?.Id
            ?? throw new RenderContractException("COLOR_PLAN_PASS");
    private static RenderShaderUniformUpdate[] Merge(RenderShaderUniformUpdate[] defaults, RenderShaderUniformUpdate[] updates)
    {
        var merged = defaults.ToDictionary(p => p.PassId, p => p, StringComparer.Ordinal);
        foreach (var update in updates)
        {
            if (!merged.ContainsKey(update.PassId)) throw new RenderContractException("LIVE_DELTA_UPDATE_PASS");
            merged[update.PassId] = update;
        }
        return defaults.Select(p => merged[p.PassId]).ToArray();
    }
    private static Dictionary<string, float[]> Copy(IReadOnlyDictionary<string, float[]> values)
        => values.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    private static bool UniformsEqual(IReadOnlyDictionary<string, float[]> a, IReadOnlyDictionary<string, float[]> b)
        => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var value) && p.Value.Length == value.Length
            && p.Value.Select(BitConverter.SingleToInt32Bits).SequenceEqual(value.Select(BitConverter.SingleToInt32Bits)));
    private static void ValidateUniforms(ShaderProgram program, IReadOnlyDictionary<string, float[]> values)
    {
        var fields = program.Parameters.Where(p => p.Kind == "uniform").ToArray();
        if (values.Count != fields.Length) throw new RenderContractException("COLOR_PLAN_UNIFORMS");
        foreach (var field in fields)
        {
            int width = field.Type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2,
                ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => 0 };
            if (width == 0 || !values.TryGetValue(field.Name, out var value) || value.Length != width
                || value.Any(v => !float.IsFinite(v))) throw new RenderContractException("COLOR_PLAN_UNIFORM_VALUE");
        }
    }
    private static bool SameDescriptor(RenderThreadRendererDescriptor a, RenderThreadRendererDescriptor b)
    {
        // Record equality includes hidden owned fixed products. Normalize only the public plan/library
        // references compared in the structural receipt; do not ignore other future descriptor fields.
        var ap = a.Paths with { MaterialPackage = null, MaterialPrograms = null, InitialForwardFragmentPayload = null };
        var bp = b.Paths with { MaterialPackage = null, MaterialPrograms = null, InitialForwardFragmentPayload = null };
        return ap == bp && a.Settings == b.Settings
            && (a.PipelinePaths! with { ColorPipeline = null }) == (b.PipelinePaths! with { ColorPipeline = null })
            && a.GpuPresentation == b.GpuPresentation && a.GpuFramesInFlight == b.GpuFramesInFlight
            && a.ProfileInitialization == b.ProfileInitialization && a.PipelineCacheDirectory == b.PipelineCacheDirectory;
    }
    private static string[] ExternalFiles(PreparedRendererDeclarationRequest request)
    {
        var paths = request.Descriptor.Paths; var effects = request.Descriptor.PipelinePaths!;
        string[] files = [paths.Vertex, paths.Fragment, paths.ShadowVertex, paths.UiVertex, paths.UiFragment,
            paths.ReflectionJson, effects.EffectsCompute, effects.NeuralCompute ?? "", effects.ImagePackingCompute ?? "",
            effects.TransientValidationCompute ?? "", effects.GeometryValidationCompute ?? "", request.FiniteValidationShaderPath];
        var result = files.Select(path => string.IsNullOrEmpty(path) ? "" : FileIdentity(path)).ToList();
        result.Add(paths.InitialForwardFragmentPayload is { } bytes ? Convert.ToHexStringLower(SHA256.HashData(bytes)) : "");
        result.Add(paths.InitialForwardFragmentSourceSha256 ?? "");
        return result.ToArray();
    }
    private static string FileIdentity(string path)
    {
        path = Path.GetFullPath(path); var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > 64 * 1024 * 1024)
            throw new RenderContractException("LIVE_DELTA_EXTERNAL_PRODUCT");
        using var stream = File.OpenRead(path); return path + "|" + Convert.ToHexStringLower(SHA256.HashData(stream));
    }
    private static string SceneShape(RenderFramePacket packet)
    {
        var input = packet.Scene.ToForwardFrameInput(); var scene = input.Scene;
        using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartArray(); w.WriteStringValue(packet.SceneId); w.WriteStringValue(packet.Scene.CameraId);
            w.WriteStringValue(packet.Scene.LightId); w.WriteStringValue(input.Profile); w.WriteBooleanValue(input.ShadowEnabled);
            w.WriteBooleanValue(input.Instanced);
            foreach (var mesh in scene.Meshes)
            {
                w.WriteStartArray(); w.WriteStringValue(mesh.Id); w.WriteStringValue(mesh.AssetSha256);
                w.WriteBooleanValue(mesh.FixedTopologyMotion);
                w.WriteNumberValue(mesh.Vertices.Length); w.WriteNumberValue(mesh.Indices.Length);
                foreach (var vertex in mesh.Vertices)
                {
                    foreach (float value in new[] { vertex.Position.X, vertex.Position.Y, vertex.Position.Z,
                        vertex.Normal.X, vertex.Normal.Y, vertex.Normal.Z, vertex.Uv.X, vertex.Uv.Y })
                        w.WriteNumberValue(BitConverter.SingleToInt32Bits(value));
                }
                foreach (uint index in mesh.Indices) w.WriteNumberValue(index); w.WriteEndArray();
            }
            foreach (var material in scene.Materials)
            {
                w.WriteStartArray(); w.WriteStringValue(material.Id); w.WriteNumberValue((int)material.Blend);
                w.WriteStringValue(material.BaseTexture?.ContentSha256);
                // Without an explicit texture, these bytes create a native 1x1 texture.
                // They are a static resource edit, unlike the linear color multiplier.
                if (material.BaseTexture is null) w.WriteStringValue(Convert.ToHexStringLower(SHA256.HashData(material.BaseColorSrgbRgba)));
                w.WriteStringValue(material.ProgramBinding?.StaticContentSha256);
                if (material.ProgramBinding is { } binding)
                    foreach (var value in binding.Uniforms.OrderBy(p => p.Key, StringComparer.Ordinal))
                    { w.WriteStringValue(value.Key); w.WriteNumberValue(value.Value.Length); }
                w.WriteEndArray();
            }
            foreach (var instance in scene.Instances)
            {
                w.WriteStartArray(); w.WriteNumberValue(instance.ObjectId); w.WriteNumberValue(instance.MeshIndex);
                w.WriteNumberValue(instance.MaterialIndex); w.WriteBooleanValue(instance.CastShadow);
                w.WriteStringValue(instance.SourceEntityId); w.WriteEndArray();
            }
            w.WriteEndArray();
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
    private static string SceneValues(ForwardFrameInput input)
    {
        var values = new LiveDeltaSceneValues(input.Scene.Camera, input.Scene.DirectionalShadowSelectionCamera,
            input.Scene.Instances.Select(i => i.World).ToArray(), input.Scene.Materials.Select(m =>
                new LiveDeltaMaterialValues(m.BaseColorLinear, m.Metallic, m.Roughness,
                    m.ProgramBinding?.ContentSha256)).ToArray(), input.Ui);
        return JsonSerializer.Serialize(values, LiveDeltaJson.Default.LiveDeltaSceneValues);
    }
}

internal sealed record LiveDeltaPlanStructure(string Output, long Budget, string Profile, ColorPassInspection[] Passes,
    RenderBufferInspection[] Buffers, RenderImageInspection[] Images, ColorHistoryInspection[] Histories,
    RenderGeometryBufferInput[] Geometry, RenderMaterialFieldInput[] MaterialFields, string? Composition, string? Deferred,
    string? MaterialPackage, string? MaterialLibrary, string[] ExternalProducts, bool FiniteReference, RenderBudgetPolicy DeviceBudget);
internal sealed record LiveDeltaMaterialValues(System.Numerics.Vector4 Color, float Metallic, float Roughness,
    string? ProgramValues);
internal sealed record LiveDeltaSceneValues(ForwardCamera Camera, ForwardCamera? ShadowCamera,
    System.Numerics.Matrix4x4[] Transforms, LiveDeltaMaterialValues[] Materials, UiQuad[] Ui);

[JsonSourceGenerationOptions(IncludeFields = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LiveDeltaPlanStructure))]
[JsonSerializable(typeof(LiveDeltaSceneValues))]
internal partial class LiveDeltaJson : JsonSerializerContext;
