using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderAuthoringPlanJson
{
    private static string WriteResources(RenderAuthoringPlan plan)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", plan.JsonSchemaVersion);
            writer.WriteString("geometry", "forward-v1"); writer.WriteString("output", plan.OutputResource);
            writer.WriteStartArray("requiredFeatures");
            foreach (var feature in plan.RequiredFeatures)
            { writer.WriteStartObject(); writer.WriteString("feature", feature.Feature); writer.WriteString("subject", feature.Subject); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteString("resourceProfile", plan.ResourceProfile.ToString()); writer.WriteNumber("storageBufferBudget", plan.StorageBufferBudget);
            writer.WriteStartArray("buffers");
            foreach (var buffer in plan.InspectBuffers())
            {
                writer.WriteStartObject(); writer.WriteString("id", buffer.Id); writer.WriteString("resource", buffer.ResourceId);
                WriteExtent(writer, buffer.Extent); writer.WriteNumber("usage", (int)buffer.Usage);
                writer.WriteString("lifetime", buffer.Lifetime.ToString()); writer.WriteString("format", buffer.Format.ToString()); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("histories");
            foreach (var history in plan.InspectHistories())
            {
                writer.WriteStartObject(); writer.WriteString("id", history.Id); writer.WriteString("resource", history.ResourceId);
                writer.WriteString("nextResource", history.NextResourceId); writer.WriteString("source", history.SourceResourceId);
                writer.WriteString("space", history.ColorSpace.ToString());
                writer.WriteStartArray("initial"); writer.WriteNumberValue(history.InitialColor.X); writer.WriteNumberValue(history.InitialColor.Y);
                writer.WriteNumberValue(history.InitialColor.Z); writer.WriteNumberValue(history.InitialColor.W); writer.WriteEndArray();
                WriteExtent(writer, history.Extent); writer.WriteString("resetScope", history.ResetScope.ToString());
                writer.WriteString("appearanceScope", history.AppearanceScope.ToString()); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("geometryInputs");
            foreach (var geometry in plan.InspectGeometryInputs())
            {
                writer.WriteStartObject(); writer.WriteString("meshId", geometry.MeshId); writer.WriteString("resource", geometry.ResourceId);
                writer.WriteStartObject("bounds"); WriteVector(writer, "minimum", geometry.Bounds.Minimum); WriteVector(writer, "maximum", geometry.Bounds.Maximum); writer.WriteEndObject();
                writer.WritePropertyName("worldGrid");
                if (geometry.WorldGrid is not { } grid) writer.WriteNullValue();
                else
                { writer.WriteStartObject(); writer.WriteNumber("width", grid.Width); writer.WriteNumber("height", grid.Height); writer.WriteNumber("objectId", grid.ObjectId); writer.WriteEndObject(); }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (plan.JsonSchemaVersion == 3) WriteMaterials(writer, plan);
            writer.WriteStartArray("passes");
            foreach (var pass in plan.InspectPasses())
            {
                writer.WriteStartObject(); writer.WriteString("id", pass.Id); writer.WriteString("kind", pass.Kind);
                writer.WriteString("input", pass.Input); writer.WriteString("auxiliaryInput", pass.AuxiliaryInput); writer.WriteString("output", pass.Output);
                writer.WriteString("outputSpace", pass.OutputSpace.ToString()); writer.WritePropertyName("program");
                if (pass.Program is null) writer.WriteNullValue(); else writer.WriteRawValue(pass.Program.CanonicalJson);
                writer.WriteStartObject("uniforms");
                foreach (var pair in pass.Uniforms.OrderBy(p => p.Key, StringComparer.Ordinal))
                { writer.WriteStartArray(pair.Key); foreach (float value in pair.Value) writer.WriteNumberValue(value); writer.WriteEndArray(); }
                writer.WriteEndObject(); writer.WriteStartObject("samples");
                foreach (var pair in pass.Samples.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    var sample = pair.Value; writer.WriteStartObject(pair.Key); writer.WriteString("kind", sample.Kind); writer.WriteString("resource", sample.ResourceId);
                    writer.WriteString("semantic", sample.Semantic.ToString()); writer.WriteString("filter", sample.Filter.ToString()); writer.WriteString("address", sample.Address.ToString()); writer.WriteEndObject();
                }
                writer.WriteEndObject(); writer.WriteString("updateMode", pass.UpdateMode.ToString()); writer.WritePropertyName("computePair");
                if (pass.ComputePairOutputs is not { } outputs) writer.WriteNullValue();
                else
                {
                    writer.WriteStartObject(); writer.WriteString("firstName", outputs.FirstName); writer.WriteString("secondName", outputs.SecondName);
                    writer.WriteString("secondResource", outputs.SecondResource); writer.WriteEndObject();
                }
                WriteNames(writer, "historyClocks", pass.HistoryClockUniforms); WriteNames(writer, "numericHistoryInputs", pass.NumericHistoryInputUniforms);
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void WriteNames(Utf8JsonWriter writer, string name, string[] values)
    { writer.WriteStartArray(name); foreach (string value in values) writer.WriteStringValue(value); writer.WriteEndArray(); }
    private static void WriteVector(Utf8JsonWriter writer, string name, Vector3 value)
    { writer.WriteStartArray(name); writer.WriteNumberValue(value.X); writer.WriteNumberValue(value.Y); writer.WriteNumberValue(value.Z); writer.WriteEndArray(); }
    private static void WriteExtent(Utf8JsonWriter writer, RenderAuthoringBufferExtent extent)
    {
        writer.WriteStartObject("extent"); writer.WriteNumber("width", extent.Width); writer.WriteNumber("height", extent.Height);
        writer.WriteNumber("relativeLevel", extent.RelativeLevel); writer.WriteEndObject();
    }
    private static RenderAuthoringBufferExtent ReadExtent(JsonElement value)
    {
        Keys(value, "width", "height", "relativeLevel");
        var extent = new RenderAuthoringBufferExtent(value.GetProperty("width").GetInt32(), value.GetProperty("height").GetInt32())
        { RelativeLevel = value.GetProperty("relativeLevel").GetInt32() }; extent.Validate(); return extent;
    }
    private static float[] ReadVector(JsonElement value, int length)
    {
        Array(value, length); if (value.GetArrayLength() != length) throw new RenderContractException("AUTHORING_PLAN_JSON_VECTOR");
        var result = value.EnumerateArray().Select(v => v.GetSingle()).ToArray();
        if (result.Any(v => !float.IsFinite(v))) throw new RenderContractException("AUTHORING_PLAN_JSON_VECTOR"); return result;
    }
    private static RenderAuthoringPlan ParseResources(JsonElement root)
    {
        int schema = root.GetProperty("schemaVersion").GetInt32();
        if (schema == 3) Keys(root, "schemaVersion", "geometry", "output", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes");
        else Keys(root, "schemaVersion", "geometry", "output", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "passes");
        if (schema is not (2 or 3) || Text(root, "geometry") != "forward-v1") throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        var profile = EnumText<RenderAuthoringResourceProfile>(Text(root, "resourceProfile")); var builder = new RenderAuthoringBuilder(profile);
        builder.StorageBudget(root.GetProperty("storageBufferBudget").GetInt64());
        var features = root.GetProperty("requiredFeatures"); Array(features, RenderAuthoringBuilder.MaximumRequiredFeatures);
        foreach (var feature in features.EnumerateArray())
        { Keys(feature, "feature", "subject"); builder.RequireFeature(Text(feature, "feature"), Text(feature, "subject")); }
        var colors = new Dictionary<string, RenderAuthoringColor>(StringComparer.Ordinal) { [builder.SceneColor.ResourceId] = builder.SceneColor };
        var buffers = new Dictionary<string, RenderAuthoringStorageBuffer>(StringComparer.Ordinal);
        var histories = new Dictionary<string, RenderAuthoringHistory>(StringComparer.Ordinal);
        var historyStores = new List<(RenderAuthoringHistory History, string Source)>();
        RenderAuthoringColor Color(string id) => colors.TryGetValue(id, out var color) ? color : throw new RenderContractException("AUTHORING_PLAN_RESOURCE_UNDEFINED");
        RenderAuthoringStorageBuffer Buffer(string id) => buffers.TryGetValue(id, out var buffer) ? buffer : throw new RenderContractException("AUTHORING_PLAN_RESOURCE_UNDEFINED");
        var buffersJson = root.GetProperty("buffers"); Array(buffersJson, profile == RenderAuthoringResourceProfile.Extended ? RenderAuthoringBuilder.MaximumExtendedBuffers : RenderAuthoringBuilder.MaximumBuffers);
        foreach (var value in buffersJson.EnumerateArray())
        {
            Keys(value, "id", "resource", "extent", "usage", "lifetime", "format");
            var buffer = builder.StorageBuffer(Text(value, "id"), ReadExtent(value.GetProperty("extent")), (RenderAuthoringBufferUsage)value.GetProperty("usage").GetInt32(),
                EnumText<RenderAuthoringResourceLifetime>(Text(value, "lifetime")), EnumText<RenderAuthoringBufferFormat>(Text(value, "format")));
            if (Text(value, "resource") != buffer.ResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            if (!buffers.TryAdd(buffer.ResourceId, buffer)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
        }
        var historiesJson = root.GetProperty("histories"); Array(historiesJson, RenderAuthoringBuilder.MaximumHistories);
        foreach (var value in historiesJson.EnumerateArray())
        {
            Keys(value, "id", "resource", "nextResource", "source", "space", "initial", "extent", "resetScope", "appearanceScope");
            var space = EnumText<ShaderSemantic>(Text(value, "space")); var extent = ReadExtent(value.GetProperty("extent"));
            var initial = ReadVector(value.GetProperty("initial"), 4); var vector = new Vector4(initial[0], initial[1], initial[2], initial[3]);
            var history = space == ShaderSemantic.None ? builder.NumericHistory(Text(value, "id"), extent, vector) : builder.History(Text(value, "id"), space, vector);
            if (history.Extent != extent || Text(value, "resource") != history.ResourceId || Text(value, "nextResource") != history.NextResourceId)
                throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            builder.HistoryResetScope(history, EnumText<RenderAuthoringHistoryResetScope>(Text(value, "resetScope")));
            builder.HistoryAppearanceScope(history, EnumText<RenderAuthoringHistoryAppearanceScope>(Text(value, "appearanceScope")));
            if (!histories.TryAdd(history.ResourceId, history)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
            historyStores.Add((history, Text(value, "source")));
        }
        var passesJson = root.GetProperty("passes"); Array(passesJson, profile == RenderAuthoringResourceProfile.Extended ? RenderAuthoringBuilder.MaximumExtendedPasses : RenderAuthoringBuilder.MaximumPasses);
        foreach (var value in passesJson.EnumerateArray())
        {
            Keys(value, "id", "kind", "input", "auxiliaryInput", "output", "outputSpace", "program", "uniforms", "samples", "updateMode", "computePair", "historyClocks", "numericHistoryInputs");
            string id = Text(value, "id"), kind = Text(value, "kind"), input = Text(value, "input"), output = Text(value, "output");
            var space = EnumText<ShaderSemantic>(Text(value, "outputSpace")); var updateMode = EnumText<RenderAuthoringComputeUpdateMode>(Text(value, "updateMode"));
            var auxJson = value.GetProperty("auxiliaryInput"); string? auxiliary = auxJson.ValueKind == JsonValueKind.Null ? null : auxJson.GetString() ?? throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
            var programJson = value.GetProperty("program");
            ShaderProgram? program = programJson.ValueKind == JsonValueKind.Null ? null : programJson.ValueKind == JsonValueKind.Object ? ShaderProgram.ParseJson(programJson.GetRawText()) : throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
            var uniforms = ReadUniforms(value.GetProperty("uniforms")); var samples = new Dictionary<string, RenderAuthoringSample>(StringComparer.Ordinal);
            var samplesJson = value.GetProperty("samples"); Object(samplesJson);
            if (samplesJson.EnumerateObject().Count() > ShaderGraphBuilder.MaximumResources) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
            foreach (var binding in samplesJson.EnumerateObject())
            {
                var sampleJson = binding.Value; Keys(sampleJson, "kind", "resource", "semantic", "filter", "address");
                string sampleKind = Text(sampleJson, "kind"), resource = Text(sampleJson, "resource");
                var filter = EnumText<TextureFilter>(Text(sampleJson, "filter")); var address = EnumText<TextureAddress>(Text(sampleJson, "address"));
                RenderAuthoringSample sample;
                if (sampleKind == "colorBuffer") sample = histories.TryGetValue(resource, out var colorHistory) ? RenderAuthoringSample.History(colorHistory, filter, address) : RenderAuthoringSample.Color(Color(resource), filter, address);
                else if (sampleKind == "storageBuffer") sample = histories.TryGetValue(resource, out var numericHistory) ? RenderAuthoringSample.NumericHistory(numericHistory, filter, address) : RenderAuthoringSample.Buffer(Buffer(resource), filter, address);
                else if (sampleKind == "depth2D" && resource == "depth" && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Depth();
                else if (sampleKind == RenderMotionSampling.Kind && resource == RenderMotionSampling.ResourceId && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Motion();
                else throw new RenderContractException("AUTHORING_SAMPLE_KIND");
                if (sample.Semantic != EnumText<ShaderSemantic>(Text(sampleJson, "semantic"))) throw new RenderContractException("AUTHORING_SAMPLE_SPACE");
                samples.Add(binding.Name, sample);
            }
            var pairJson = value.GetProperty("computePair"); RenderAuthoringComputePairBinding? pair = null;
            if (pairJson.ValueKind != JsonValueKind.Null)
            {
                Keys(pairJson, "firstName", "secondName", "secondResource");
                pair = new(Text(pairJson, "firstName"), Text(pairJson, "secondName"), Text(pairJson, "secondResource"));
            }
            if (kind == "compute")
            {
                if (program is null || auxiliary is not null || input != "dummy" || space != ShaderSemantic.None) throw new RenderContractException("AUTHORING_PLAN_COMPUTE_FIELDS");
                if (pair is null) builder.Compute(id, program, Buffer(output), updateMode, uniforms, samples);
                else builder.ComputePair(id, program, new(pair.FirstName, Buffer(output)), new(pair.SecondName, Buffer(pair.SecondResource)), updateMode, uniforms, samples);
            }
            else if (kind == "copy")
            {
                if (program is not null || auxiliary is not null || pair is not null || updateMode != RenderAuthoringComputeUpdateMode.EveryFrame
                    || space != ShaderSemantic.None || uniforms.Count != 0 || samples.Count != 0) throw new RenderContractException("AUTHORING_PLAN_COPY_FIELDS");
                builder.Copy(id, Buffer(input), Buffer(output));
            }
            else
            {
                if (pair is not null || updateMode != RenderAuthoringComputeUpdateMode.EveryFrame) throw new RenderContractException("AUTHORING_PLAN_COLOR_FIELDS");
                RenderAuthoringColor color;
                if (kind == "shader")
                {
                    if (program is null) throw new RenderContractException("AUTHORING_PLAN_SHADER_FIELDS");
                    color = builder.Shader(id, Color(input), program, uniforms, auxiliary is null ? null : Color(auxiliary), samples);
                }
                else
                {
                    if (program is not null || auxiliary is not null || uniforms.Count != 0 || samples.Count != 0) throw new RenderContractException("AUTHORING_PLAN_BUILTIN_FIELDS");
                    color = kind switch { "bloom" => builder.Bloom(id, Color(input)), "tone" => builder.ToneMap(id, Color(input)), "fxaa" => builder.Fxaa(id, Color(input)), _ => throw new RenderContractException("AUTHORING_PASS_KIND") };
                }
                if (color.ResourceId != output || color.ColorSpace != space) throw new RenderContractException("AUTHORING_PLAN_OUTPUT_MISMATCH");
                if (!colors.TryAdd(output, color)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
            }
            var clocks = ReadNames(value.GetProperty("historyClocks")); var stateInputs = ReadNames(value.GetProperty("numericHistoryInputs"));
            foreach (string clock in clocks) builder.HistoryClock(id, clock);
            foreach (string stateInput in stateInputs) builder.NumericHistoryInput(id, stateInput);
        }
        foreach (var (history, source) in historyStores)
        { if (history.ColorSpace == ShaderSemantic.None) builder.StoreHistory(history, Buffer(source)); else builder.StoreHistory(history, Color(source)); }
        var geometryJson = root.GetProperty("geometryInputs"); Array(geometryJson, RenderAuthoringBuilder.MaximumGeometryInputs);
        foreach (var value in geometryJson.EnumerateArray())
        {
            Keys(value, "meshId", "resource", "bounds", "worldGrid"); var boundsJson = value.GetProperty("bounds"); Keys(boundsJson, "minimum", "maximum");
            var minimum = ReadVector(boundsJson.GetProperty("minimum"), 3); var maximum = ReadVector(boundsJson.GetProperty("maximum"), 3);
            string meshId = Text(value, "meshId"); var vertices = Buffer(Text(value, "resource"));
            builder.GeometryVertices(meshId, vertices, new(new(minimum[0], minimum[1], minimum[2]), new(maximum[0], maximum[1], maximum[2])));
            var gridJson = value.GetProperty("worldGrid");
            if (gridJson.ValueKind != JsonValueKind.Null)
            {
                Keys(gridJson, "width", "height", "objectId");
                builder.RequireWorldSpaceFixedGrid(meshId, vertices, gridJson.GetProperty("width").GetInt32(), gridJson.GetProperty("height").GetInt32(), gridJson.GetProperty("objectId").GetUInt32());
            }
        }
        if (schema == 3) ReadMaterials(root, builder, buffers);
        var plan = builder.Build(Color(Text(root, "output")));
        if (plan.JsonSchemaVersion != schema) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        return plan;
    }
    private static Dictionary<string, float[]> ReadUniforms(JsonElement value)
    {
        Object(value); if (value.EnumerateObject().Count() > 64) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
        var result = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var pair in value.EnumerateObject())
        { Array(pair.Value, 4); var values = pair.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray(); if (values.Any(v => !float.IsFinite(v))) throw new RenderContractException("AUTHORING_UNIFORM_VALUE"); result.Add(pair.Name, values); }
        return result;
    }
    private static string[] ReadNames(JsonElement value)
    {
        Array(value, 64); var result = value.EnumerateArray().Select(v => v.GetString() ?? throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA")).ToArray();
        if (result.Any(n => !ShaderTypes.Identifier(n)) || result.Distinct(StringComparer.Ordinal).Count() != result.Length) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
        return result;
    }
}
