using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>A builder-owned color producer. Authoring does not load a backend or compile a shader.</summary>
public sealed class RenderAuthoringColor
{
    internal RenderAuthoringBuilder Owner { get; }
    public string ResourceId { get; }
    public ShaderSemantic ColorSpace { get; }
    public ColorOutputEncoding OutputEncoding { get; }
    internal RenderAuthoringColor(RenderAuthoringBuilder owner, string resource, ShaderSemantic space,ColorOutputEncoding encoding=ColorOutputEncoding.SceneLinear)
    { Owner = owner; ResourceId = resource; ColorSpace = space; OutputEncoding=encoding; }
}

/// <summary>An explicit same-frame resource connection in a common authoring plan.</summary>
public sealed partial class RenderAuthoringSample
{
    internal RenderAuthoringBuilder? Owner { get; }
    public string Kind { get; }
    public string ResourceId { get; }
    public ShaderSemantic Semantic { get; }
    public TextureFilter Filter { get; }
    public TextureAddress Address { get; }
    private RenderAuthoringSample(RenderAuthoringBuilder? owner, string kind, string resource,
        ShaderSemantic semantic, TextureFilter filter, TextureAddress address)
    { Owner = owner; Kind = kind; ResourceId = resource; Semantic = semantic; Filter = filter; Address = address; }
    public static RenderAuthoringSample Color(RenderAuthoringColor color,
        TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp)
    {
        ArgumentNullException.ThrowIfNull(color);
        if(color.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal();
        if (!Enum.IsDefined(filter) || !Enum.IsDefined(address)) throw new RenderContractException("AUTHORING_SAMPLE_SAMPLER");
        return new(color.Owner, "colorBuffer", color.ResourceId, color.ColorSpace, filter, address);
    }
    /// <summary>The current Scene's device depth, with nearest/clamp sampling. No distance units are implied.</summary>
    public static RenderAuthoringSample Identity() => new(null, RenderIdentitySampling.Kind, "depth", ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    public static RenderAuthoringSample Depth() => new(null, "depth2D", "depth", ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
}

/// <summary>A required engine feature and its author-provided diagnostic subject; no fallback is implicit.</summary>
public sealed record RenderTargetFeatureRequirement(string Feature, string Subject);

/// <summary>An owned, uncooked pass. Mutable value containers returned by inspection are copies.</summary>
public sealed partial class RenderAuthoringPass
{
    private readonly Dictionary<string, float[]> uniforms;
    private readonly Dictionary<string, RenderAuthoringSample> samples;
    public string Id { get; }
    public string Kind { get; }
    public string Input { get; }
    public string? AuxiliaryInput { get; }
    public string Output { get; }
    public ShaderSemantic OutputSpace { get; }
    public ShaderProgram? Program { get; }
    public IReadOnlyDictionary<string, float[]> Uniforms => uniforms.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    public IReadOnlyDictionary<string, RenderAuthoringSample> Samples => new Dictionary<string, RenderAuthoringSample>(samples, StringComparer.Ordinal);
    internal RenderAuthoringPass(string id, string kind, string input, string? auxiliary, string output,
        ShaderSemantic space, ShaderProgram? program, IReadOnlyDictionary<string, float[]>? values = null,
        IReadOnlyDictionary<string, RenderAuthoringSample>? bindings = null)
    {
        Id = id; Kind = kind; Input = input; AuxiliaryInput = auxiliary; Output = output; OutputSpace = space; Program = program;
        uniforms = values?.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
        samples = bindings is null ? new(StringComparer.Ordinal) : new(bindings, StringComparer.Ordinal);
    }
}

/// <summary>Backend-independent Forward/color intent. Native resources and cooked products belong to backend adapters.</summary>
public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringPass[] passes;
    private readonly RenderTargetFeatureRequirement[] requiredFeatures;
    public const int SchemaVersion = 1;
    public string OutputResource { get; }
    public ShaderSemantic OutputSpace => ShaderSemantic.SrgbColor;
    public RenderTargetFeatureRequirement[] RequiredFeatures => requiredFeatures.ToArray();
    public string CanonicalJson { get; }
    public string Sha256 { get; }
    public RenderAuthoringPass[] InspectPasses() => passes.ToArray();
    internal RenderAuthoringPlan(IEnumerable<RenderAuthoringPass> passes, string output,
        IEnumerable<RenderTargetFeatureRequirement> features)
        : this(passes, output, features, RenderAuthoringResourceProfile.Standard,
            RenderAuthoringBuilder.DefaultStorageBufferBudget, [], [], [], []) { }
    internal RenderAuthoringPlan(IEnumerable<RenderAuthoringPass> passes, string output,
        IEnumerable<RenderTargetFeatureRequirement> features, RenderAuthoringResourceProfile profile,
        long storageBudget, RenderAuthoringBufferInspection[] buffers, RenderAuthoringHistoryInspection[] histories,
        RenderAuthoringGeometryInput[] geometry, string[] geometryPrepasses,
        RenderAuthoringMaterialProgram[]? materials = null, RenderAuthoringMaterialFieldInput[]? materialFields = null, string[]? materialPrepasses = null,
        RenderAuthoringGBufferInspection? gbuffer = null, RenderAuthoringLayerInspection[]? layers = null,
        RenderAuthoringLightingInspection[]? lightingBindings = null, RenderAuthoringCubeInspection[]? cubes = null,
        RenderAuthoringShadowInspection[]? shadows = null, RenderAuthoringShadowBindingInspection[]? shadowBindings = null,
        RenderAuthoringCubeBindingInspection[]? cubeBindings = null,RenderAuthoringTextureInspection[]? textures=null,RenderBudgetPolicy? budgetPolicy=null)
    {
        this.passes = passes.ToArray(); OutputResource = output;
        requiredFeatures = features.OrderBy(f => f.Feature, StringComparer.Ordinal).ThenBy(f => f.Subject, StringComparer.Ordinal).ToArray();
        ResourceProfile = profile; StorageBufferBudget = storageBudget; BudgetPolicy=budgetPolicy??RenderBudgetPolicy.Compatibility;
        this.buffers = buffers.ToArray(); this.histories = histories.ToArray(); geometryInputs = geometry.ToArray();
        geometryPrepassIds = geometryPrepasses.ToArray();
        materialPrograms = materials?.ToArray() ?? []; materialInputs = materialFields?.ToArray() ?? [];
        materialPrepassIds = materialPrepasses?.ToArray() ?? []; this.gbuffer = gbuffer; this.layers = layers?.ToArray() ?? [];
        this.lightingBindings = lightingBindings?.ToArray() ?? [];
        this.cubes = cubes?.ToArray() ?? []; this.shadows = shadows?.ToArray() ?? []; this.shadowBindings = shadowBindings?.ToArray() ?? []; this.cubeBindings = cubeBindings?.ToArray() ?? [];
        this.textures=textures?.ToArray() ?? [];
        CanonicalJson = RenderAuthoringPlanJson.Write(this); if(profile==RenderAuthoringResourceProfile.DeviceBudget)BudgetPolicy.ValidateInput(Encoding.UTF8.GetByteCount(CanonicalJson));
        if (Encoding.UTF8.GetByteCount(CanonicalJson) > RenderAuthoringPlanJson.MaximumBytes)
            throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
        Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson)));
    }
}

/// <summary>Ordinary C# records owned render intent, validates types/connections, and never invokes a compiler.</summary>
public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumPasses = 16;
    public const int MaximumRequiredFeatures = 64;
    private readonly List<RenderAuthoringPass> passes = [];
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private readonly List<RenderTargetFeatureRequirement> features = [];
    public RenderAuthoringColor SceneColor { get; }
    public RenderAuthoringBuilder() : this(RenderAuthoringResourceProfile.Standard) { }
    public RenderAuthoringBuilder(RenderAuthoringResourceProfile profile):this(profile,null){}
    public RenderAuthoringBuilder(RenderAuthoringResourceProfile profile,RenderBudgetPolicy? budgetPolicy)
    {
        if (!Enum.IsDefined(profile)) throw new RenderContractException("AUTHORING_RESOURCE_PROFILE");
        deviceBudget=budgetPolicy??RenderBudgetPolicy.Compatibility; if(profile!=RenderAuthoringResourceProfile.DeviceBudget&&budgetPolicy is not null)throw new RenderContractException("AUTHORING_RESOURCE_PROFILE"); resourceProfile = profile; SceneColor = new(this, "extracted", ShaderSemantic.LinearColor);
    }
    public void RequireFeature(string feature) => RequireFeature(feature, "plan");
    public void RequireFeature(string feature, string subject)
    {
        Identifier(feature);
        if (subject is not { Length: > 0 and <= 1024 }) throw new RenderContractException("AUTHORING_FEATURE_SUBJECT");
        if (features.Any(f => f.Feature == feature && f.Subject == subject)) throw new RenderContractException("AUTHORING_FEATURE_DUPLICATE");
        if (features.Count >= MaximumRequiredFeatures) throw new RenderContractException("AUTHORING_FEATURE_CAPACITY");
        features.Add(new(feature, subject));
    }
    public RenderAuthoringColor Shader(string id, RenderAuthoringColor input, ShaderProgram program,
        IReadOnlyDictionary<string, float[]>? uniforms = null, RenderAuthoringColor? auxiliary = null,
        IReadOnlyDictionary<string, RenderAuthoringSample>? samples = null)
    {
        Own(input); ArgumentNullException.ThrowIfNull(program); ColorShaderAuthoring.Validate(program);
        if(input.OutputEncoding==ColorOutputEncoding.DisplaySrgb||auxiliary?.OutputEncoding==ColorOutputEncoding.DisplaySrgb)throw ColorOutputContract.DisplayMustBeFinal();
        if (program.Nodes[program.OutputNodeId].Type != ShaderValueType.Float4) throw new RenderContractException("AUTHORING_SHADER_OUTPUT_TYPE");
        var color = program.Parameters.FirstOrDefault(p => p.Kind == "input" && p.Name == "color");
        if (color is not null && color.Semantic != input.ColorSpace) throw new RenderContractException("AUTHORING_COLOR_SPACE");
        var aux = program.Parameters.FirstOrDefault(p => p.Kind == "input" && p.Name == "auxColor");
        if ((aux is null) != (auxiliary is null)) throw new RenderContractException("AUTHORING_AUXILIARY");
        if (auxiliary is not null) { Own(auxiliary); if (aux!.Semantic != auxiliary.ColorSpace) throw new RenderContractException("AUTHORING_COLOR_SPACE"); }
        var expected = program.Parameters.Where(p => p.Kind == "uniform").ToArray();
        if ((uniforms?.Count ?? 0) != expected.Length) throw new RenderContractException("AUTHORING_UNIFORMS");
        var ownedValues = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var parameter in expected)
        {
            int width = parameter.Type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => 0 };
            if (uniforms is null || !uniforms.TryGetValue(parameter.Name, out var value) || value is null || value.Length != width || value.Any(v => !float.IsFinite(v)))
                throw new RenderContractException("AUTHORING_UNIFORM_VALUE");
            ownedValues.Add(parameter.Name, value.ToArray());
        }
        var ownedSamples = new Dictionary<string, RenderAuthoringSample>(StringComparer.Ordinal);
        if ((samples?.Count ?? 0) != program.Resources.Length) throw new RenderContractException("AUTHORING_SAMPLE_BINDINGS");
        foreach (var resource in program.Resources)
        {
            if (samples is null || !samples.TryGetValue(resource.Name, out var binding) || binding is null || binding.Kind != resource.Kind)
                throw new RenderContractException("AUTHORING_SAMPLE_KIND");
            if (binding.Owner is { } owner && !ReferenceEquals(owner, this)) throw new RenderContractException("AUTHORING_COLOR_OWNER");
            if (binding.Semantic != resource.Semantic) throw new RenderContractException("AUTHORING_SAMPLE_SPACE");
            ValidateSampleRead(binding);
            ownedSamples.Add(resource.Name, binding);
        }
        return Add(id, "shader", input, auxiliary, program.OutputSemantic, program, ownedValues, ownedSamples);
    }
    public RenderAuthoringColor Bloom(string id, RenderAuthoringColor input) => Builtin(id, input, "bloom", ShaderSemantic.LinearColor, ShaderSemantic.LinearColor);
    public RenderAuthoringColor ToneMap(string id, RenderAuthoringColor input) => Builtin(id, input, "tone", ShaderSemantic.LinearColor, ShaderSemantic.SrgbColor);
    public RenderAuthoringColor Fxaa(string id, RenderAuthoringColor input) => Builtin(id, input, "fxaa", ShaderSemantic.SrgbColor, ShaderSemantic.SrgbColor);
    public RenderAuthoringPlan Build(RenderAuthoringColor output)
    {
        Own(output);
        if (output.ColorSpace != ShaderSemantic.SrgbColor && output.OutputEncoding!=ColorOutputEncoding.DisplaySrgb) throw new RenderContractException("AUTHORING_OUTPUT_SPACE");
        int display = passes.FindIndex(p => p.Program?.ColorOutputEncoding == ColorOutputEncoding.DisplaySrgb);
        if (display >= 0 && (passes[^1].Output != output.ResourceId
            || (display != passes.Count - 1 && (display != passes.Count - 2
                || passes[^1].Kind != "fxaa" || passes[^1].Input != passes[display].Output))))
            throw ColorOutputContract.DisplayMustBeFinal();
        var geometryPrepasses = ValidateResources();
        var materialPrepasses = ValidateMaterialResources();
        ValidateGBufferResources(geometryPrepasses, materialPrepasses);
        ValidateLayerResources(geometryPrepasses, materialPrepasses);ValidateSortedAlphaLayers();
        return new(passes, output.ResourceId, features, resourceProfile, storageBufferBudget,
            buffers.Values.Select(b => new RenderAuthoringBufferInspection(b.Id, b.ResourceId, b.Extent, b.Usage, b.Lifetime, b.Format)).ToArray(),
            histories.Values.Select(h => new RenderAuthoringHistoryInspection(h.Id, h.ResourceId, h.NextResourceId,
                historySources[h.Id], h.ColorSpace, h.InitialColor, h.Extent, h.ResetScope, h.AppearanceScope)).ToArray(),
            geometryInputs.ToArray(), geometryPrepasses, materialPrograms.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray(),
            materialInputs.OrderBy(i => i.ProgramId, StringComparer.Ordinal).ThenBy(i => i.SampleName, StringComparer.Ordinal).ToArray(), materialPrepasses,
            gbuffer is null ? null : new(gbuffer.Id, gbuffer.Layout),
            layers.Values.Select(l => new RenderAuthoringLayerInspection(l.Id, l.SourceGBuffer.ResourceId, l.Selection, l.Color.ResourceId, l.Depth.ResourceId) { Layout = l.Layout }).ToArray(),
            lightingBindings.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new RenderAuthoringLightingInspection(p.Key, p.Value)).ToArray(),
            cubes.Values.OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => new RenderAuthoringCubeInspection(c.Id, c.ResourceId, c.Asset)).ToArray(),
            shadows.Values.Select(s => new RenderAuthoringShadowInspection(s.Id, s.ResourceId, s.Definition)).ToArray(),
            shadowBindings.OrderBy(b => b.PassId, StringComparer.Ordinal).ThenBy(b => b.Name, StringComparer.Ordinal).ToArray(),
            cubeBindings.OrderBy(b => b.PassId, StringComparer.Ordinal).ThenBy(b => b.Name, StringComparer.Ordinal).ToArray(),
            textures.Values.OrderBy(t=>t.Id,StringComparer.Ordinal).Select(t=>new RenderAuthoringTextureInspection(t.Id,t.ResourceId,t.Asset)).ToArray(),deviceBudget);
    }
    private RenderAuthoringColor Builtin(string id, RenderAuthoringColor input, string kind, ShaderSemantic expected, ShaderSemantic output)
    {
        Own(input);
        if (input.OutputEncoding == ColorOutputEncoding.DisplaySrgb)
        {
            if (kind != "fxaa") throw ColorOutputContract.DisplayMustBeFinal();
        }
        else if (input.ColorSpace != expected) throw new RenderContractException("AUTHORING_COLOR_SPACE");
        return Add(id, kind, input, null, output, null);
    }
    private RenderAuthoringColor Add(string id, string kind, RenderAuthoringColor input, RenderAuthoringColor? auxiliary,
        ShaderSemantic output, ShaderProgram? program, IReadOnlyDictionary<string, float[]>? values = null,
        IReadOnlyDictionary<string, RenderAuthoringSample>? bindings = null)
    {
        Identifier(id);
        if (id == "scene" || ids.Contains(id)) throw new RenderContractException("AUTHORING_PASS_ID");
        ChargeDeclaration(id,program is null?0:Encoding.UTF8.GetByteCount(program.CanonicalJson)); if (passes.Count >= PassCapacity) throw new RenderContractException("AUTHORING_PASS_CAPACITY");
        ids.Add(id); string resource = "user-color-" + id;
        passes.Add(new(id, kind, input.ResourceId, auxiliary?.ResourceId, resource, output, program, values, bindings));
        return new(this, resource, output, kind == "fxaa" ? input.OutputEncoding
            : program?.ColorOutputEncoding ?? ColorOutputEncoding.SceneLinear);
    }
    private void Own(RenderAuthoringColor? color)
    { if (color is null || !ReferenceEquals(color.Owner, this)) throw new RenderContractException("AUTHORING_COLOR_OWNER"); }
    internal static void Identifier(string value)
    { if (value is not { Length: > 0 and <= 48 } || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RenderContractException("AUTHORING_IDENTIFIER"); }
}

/// <summary>Bounded explicit JSON retains the shader IR and intent; no backend package or reflective serializer is required.</summary>
public static partial class RenderAuthoringPlanJson
{
    public const int MaximumBytes = 8 * 1024 * 1024;
    public static string Write(RenderAuthoringPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.JsonSchemaVersion >= 2) return WriteResources(plan);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", RenderAuthoringPlan.SchemaVersion);
            writer.WriteString("geometry", "forward-v1"); writer.WriteString("output", plan.OutputResource);
            writer.WriteStartArray("requiredFeatures");
            foreach (var feature in plan.RequiredFeatures)
            { writer.WriteStartObject(); writer.WriteString("feature", feature.Feature); writer.WriteString("subject", feature.Subject); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartArray("passes");
            foreach (var pass in plan.InspectPasses())
            {
                writer.WriteStartObject(); writer.WriteString("id", pass.Id); writer.WriteString("kind", pass.Kind);
                writer.WriteString("input", pass.Input); writer.WriteString("auxiliaryInput", pass.AuxiliaryInput); writer.WriteString("output", pass.Output);
                writer.WriteString("outputSpace", pass.OutputSpace.ToString());
                writer.WritePropertyName("program");
                if (pass.Program is null) writer.WriteNullValue(); else writer.WriteRawValue(pass.Program.CanonicalJson);
                writer.WriteStartObject("uniforms");
                foreach (var pair in pass.Uniforms.OrderBy(p => p.Key, StringComparer.Ordinal))
                { writer.WriteStartArray(pair.Key); foreach (float value in pair.Value) writer.WriteNumberValue(value); writer.WriteEndArray(); }
                writer.WriteEndObject(); writer.WriteStartObject("samples");
                foreach (var pair in pass.Samples.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    var sample = pair.Value; writer.WriteStartObject(pair.Key); writer.WriteString("kind", sample.Kind);
                    writer.WriteString("resource", sample.ResourceId); writer.WriteString("semantic", sample.Semantic.ToString());
                    writer.WriteString("filter", sample.Filter.ToString()); writer.WriteString("address", sample.Address.ToString()); writer.WriteEndObject();
                }
                writer.WriteEndObject(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static RenderAuthoringPlan Load(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > MaximumBytes) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
        return Parse(File.ReadAllText(path));
    }
    public static RenderAuthoringPlan Parse(string json)
    {
        if (json is null || Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = 40 }); var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var version) && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int schema) && schema is 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13)
                {if(schema==13)RenderBudgetPolicy.Read(root.GetProperty("deviceBudget")).ValidateInput(Encoding.UTF8.GetByteCount(json));return ParseResources(root);}
            Keys(root, "schemaVersion", "geometry", "output", "requiredFeatures", "passes");
            if (root.GetProperty("schemaVersion").GetInt32() != RenderAuthoringPlan.SchemaVersion || Text(root, "geometry") != "forward-v1")
                throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
            var builder = new RenderAuthoringBuilder(); var colors = new Dictionary<string, RenderAuthoringColor>(StringComparer.Ordinal) { ["extracted"] = builder.SceneColor };
            var features = root.GetProperty("requiredFeatures"); Array(features, RenderAuthoringBuilder.MaximumRequiredFeatures);
            foreach (var feature in features.EnumerateArray())
            { Keys(feature, "feature", "subject"); builder.RequireFeature(Text(feature, "feature"), Text(feature, "subject")); }
            var passes = root.GetProperty("passes"); Array(passes, RenderAuthoringBuilder.MaximumPasses);
            RenderAuthoringColor Color(string id) => colors.TryGetValue(id, out var color) ? color : throw new RenderContractException("AUTHORING_PLAN_RESOURCE_UNDEFINED");
            foreach (var pass in passes.EnumerateArray())
            {
                Keys(pass, "id", "kind", "input", "auxiliaryInput", "output", "outputSpace", "program", "uniforms", "samples");
                string id = Text(pass, "id"), kind = Text(pass, "kind"), output = Text(pass, "output");
                var input = Color(Text(pass, "input"));
                var auxJson = pass.GetProperty("auxiliaryInput");
                var auxiliary = auxJson.ValueKind == JsonValueKind.Null ? null : Color(auxJson.GetString() ?? throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA"));
                var uniformsJson = pass.GetProperty("uniforms"); Object(uniformsJson);
                if (uniformsJson.EnumerateObject().Count() > 64) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
                var uniforms = new Dictionary<string, float[]>(StringComparer.Ordinal);
                foreach (var pair in uniformsJson.EnumerateObject())
                { Array(pair.Value, 4); uniforms.Add(pair.Name, pair.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray()); }
                var samplesJson = pass.GetProperty("samples"); Object(samplesJson);
                if (samplesJson.EnumerateObject().Count() > ShaderGraphBuilder.MaximumResources) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
                var samples = new Dictionary<string, RenderAuthoringSample>(StringComparer.Ordinal);
                foreach (var pair in samplesJson.EnumerateObject())
                {
                    var value = pair.Value; Keys(value, "kind", "resource", "semantic", "filter", "address");
                    string sampleKind = Text(value, "kind"), resource = Text(value, "resource");
                    var filter = EnumText<TextureFilter>(Text(value, "filter")); var address = EnumText<TextureAddress>(Text(value, "address"));
                    var sample = sampleKind switch { "colorBuffer" => RenderAuthoringSample.Color(Color(resource), filter, address), "depth2D" when resource == "depth" && filter == TextureFilter.Nearest && address == TextureAddress.Clamp => RenderAuthoringSample.Depth(), RenderMotionSampling.Kind when resource == RenderMotionSampling.ResourceId && filter == TextureFilter.Nearest && address == TextureAddress.Clamp => RenderAuthoringSample.Motion(), _ => throw new RenderContractException("AUTHORING_SAMPLE_KIND") };
                    if (sample.Semantic != EnumText<ShaderSemantic>(Text(value, "semantic"))) throw new RenderContractException("AUTHORING_SAMPLE_SPACE");
                    samples.Add(pair.Name, sample);
                }
                var programJson = pass.GetProperty("program");
                RenderAuthoringColor color;
                if (kind == "shader")
                {
                    if (programJson.ValueKind != JsonValueKind.Object) throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
                    color = builder.Shader(id, input, ShaderProgram.ParseJson(programJson.GetRawText()), uniforms, auxiliary, samples);
                }
                else
                {
                    if (programJson.ValueKind != JsonValueKind.Null || auxiliary is not null || uniforms.Count != 0 || samples.Count != 0) throw new RenderContractException("AUTHORING_PLAN_BUILTIN_FIELDS");
                    color = kind switch { "bloom" => builder.Bloom(id, input), "tone" => builder.ToneMap(id, input), "fxaa" => builder.Fxaa(id, input), _ => throw new RenderContractException("AUTHORING_PASS_KIND") };
                }
                if (color.ResourceId != output || color.ColorSpace != EnumText<ShaderSemantic>(Text(pass, "outputSpace"))) throw new RenderContractException("AUTHORING_PLAN_OUTPUT_MISMATCH");
                if (!colors.TryAdd(output, color)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
            }
            return builder.Build(Color(Text(root, "output")));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA"); }
    }
    private static string Text(JsonElement value, string name) => value.GetProperty(name).GetString() ?? throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
    private static void Object(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
        var names = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length) throw new RenderContractException("AUTHORING_PLAN_JSON_FIELD");
    }
    private static void Keys(JsonElement value, params string[] fields)
    { Object(value); var names = value.EnumerateObject().Select(p => p.Name).ToArray(); if (names.Length != fields.Length || names.Except(fields, StringComparer.Ordinal).Any()) throw new RenderContractException("AUTHORING_PLAN_JSON_FIELD"); }
    private static void Array(JsonElement value, int maximum)
    { if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maximum) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS"); }
    private static T EnumText<T>(string value) where T : struct, Enum
    { if (!Enum.TryParse<T>(value, out var parsed) || !Enum.IsDefined(parsed) || parsed.ToString() != value) throw new RenderContractException("AUTHORING_PLAN_JSON_ENUM"); return parsed; }
}
