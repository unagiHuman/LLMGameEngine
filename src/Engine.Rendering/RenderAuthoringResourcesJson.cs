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
            if(plan.ResourceProfile==RenderAuthoringResourceProfile.DeviceBudget){writer.WriteString("capability",RenderBudgetPolicy.Capability);writer.WritePropertyName("deviceBudget");plan.BudgetPolicy.WriteTo(writer);}
            writer.WriteString("geometry", plan.InspectGBuffer() is null ? "forward-v1" : "deferred-surface-v1"); writer.WriteString("output", plan.OutputResource);
            if (plan.InspectGBuffer() is { } gbuffer)
            {
                writer.WriteStartObject("gbuffer"); writer.WriteString("id", gbuffer.Id);
                writer.WritePropertyName("layout"); gbuffer.Layout.WriteTo(writer);
                writer.WriteString("guidesResource", gbuffer.GuidesResourceId);
                if (gbuffer.Layout.UsesSurfaceUv) writer.WriteString("surfaceUvResource", gbuffer.SurfaceUvResourceId);
                if (gbuffer.Layout.UsesDeformationMotion) writer.WriteString("deformationResource", gbuffer.DeformationResourceId);
                writer.WriteEndObject();
            }
            if (plan.InspectLayers().Length != 0)
            {
                writer.WriteStartArray("layers");
                foreach (var layer in plan.InspectLayers())
                {
                    writer.WriteStartObject(); writer.WriteString("id", layer.Id); writer.WriteString("sourceGBuffer", layer.SourceGBuffer);
                    WriteLayerSelection(writer, layer.Selection); writer.WriteString("colorResource", layer.ColorResourceId);
                    writer.WriteString("depthResource", layer.DepthResourceId);
                    if (layer.Layout is { } ownLayout) { writer.WritePropertyName("layout"); ownLayout.WriteTo(writer); }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            if (plan.InspectLightingBindings().Length != 0)
            {
                writer.WriteStartArray("lightingBindings");
                foreach (var binding in plan.InspectLightingBindings())
                { writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WritePropertyName("lighting"); binding.Lighting.WriteTo(writer); writer.WriteEndObject(); }
                writer.WriteEndArray();
            }
            if (plan.InspectCubes().Length != 0)
            {
                writer.WriteStartArray("cubes");
                foreach (var cube in plan.InspectCubes())
                {
                    writer.WriteStartObject(); writer.WriteString("id", cube.Id); writer.WriteString("resource", cube.ResourceId);
                    writer.WriteBase64String("payloadBase64", CubePayload.Encode(cube.Asset)); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            WriteTextures(writer, plan);
            WriteShadows(writer, plan);
            WriteCubeBindings(writer, plan);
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
            if (plan.JsonSchemaVersion >= 3) WriteMaterials(writer, plan);
            writer.WriteStartArray("passes");
            foreach (var pass in plan.InspectPasses())
            {
                writer.WriteStartObject(); writer.WriteString("id", pass.Id); writer.WriteString("kind", pass.Kind);
                writer.WriteString("input", pass.Input); writer.WriteString("auxiliaryInput", pass.AuxiliaryInput); writer.WriteString("output", pass.Output);
                writer.WriteString("outputSpace", pass.OutputSpace.ToString()); writer.WritePropertyName("program");
                if (pass.Program is null) writer.WriteNullValue(); else writer.WriteRawValue(pass.Program.CanonicalJson);
                if(pass.TransparentSelection is {} transparent){writer.WriteStartArray("transparentObjectIds");foreach(uint id in transparent.ObjectIds)writer.WriteNumberValue(id);writer.WriteEndArray();}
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
    private static void WriteLayerSelection(Utf8JsonWriter writer, RenderAuthoringSceneSelection selection)
    {
        writer.WriteStartObject("selection"); writer.WriteString("mode", selection.Mode.ToString()); writer.WriteStartArray("objectIds");
        foreach (uint id in selection.ObjectIds) writer.WriteNumberValue(id);
        writer.WriteEndArray(); writer.WriteEndObject();
    }
    private static void WriteVector(Utf8JsonWriter writer, string name, Vector3 value)
    { writer.WriteStartArray(name); writer.WriteNumberValue(value.X); writer.WriteNumberValue(value.Y); writer.WriteNumberValue(value.Z); writer.WriteEndArray(); }
    private static void WriteExtent(Utf8JsonWriter writer, RenderAuthoringBufferExtent extent)
    {
        writer.WriteStartObject("extent"); writer.WriteNumber("width", extent.Width); writer.WriteNumber("height", extent.Height);
        writer.WriteNumber("relativeLevel", extent.RelativeLevel); writer.WriteEndObject();
    }
    private static RenderAuthoringBufferExtent ReadExtent(JsonElement value,RenderBudgetPolicy? budget=null)
    {
        Keys(value, "width", "height", "relativeLevel");
        var extent = new RenderAuthoringBufferExtent(value.GetProperty("width").GetInt32(), value.GetProperty("height").GetInt32())
        { RelativeLevel = value.GetProperty("relativeLevel").GetInt32(),DeviceBudget=value.GetProperty("width").GetInt32()>512||value.GetProperty("height").GetInt32()>512?budget:null }; extent.Validate(); return extent;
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
        if (schema is 7 or 8 or 9 or 10 or 11 or 12 or 13)
        {
            var fields = new List<string> { "schemaVersion", "geometry", "output", schema == 7 ? "cubes" : schema == 8 ? "shadows" : schema == 9 ? "cubeBindings" : "requiredFeatures", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes" };
            if (schema >= 10) fields.RemoveAt(3); if(schema==13){fields.Add("capability");fields.Add("deviceBudget");}
            string[] optionalFields = schema switch
            {
                7 => ["gbuffer", "layers", "lightingBindings"],
                8 => ["gbuffer", "layers", "lightingBindings", "cubes", "shadowBindings"],
                9 => ["gbuffer", "layers", "lightingBindings", "cubes", "shadows", "shadowBindings"],
                _ => ["gbuffer", "layers", "lightingBindings", "cubes", "shadows", "shadowBindings", "cubeBindings", "textures"]
            };
            foreach (string optional in optionalFields) if (root.TryGetProperty(optional, out _)) fields.Add(optional);
            Keys(root, fields.ToArray());
        }
        else if (schema == 6)
        {
            string[] fields = ["schemaVersion", "geometry", "output", "gbuffer", "lightingBindings", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes"];
            Keys(root, root.TryGetProperty("layers", out _) ? fields.Append("layers").ToArray() : fields);
        }
        else if (schema == 5) Keys(root, "schemaVersion", "geometry", "output", "gbuffer", "layers", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes");
        else if (schema == 4) Keys(root, "schemaVersion", "geometry", "output", "gbuffer", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes");
        else if (schema == 3) Keys(root, "schemaVersion", "geometry", "output", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "materialPrograms", "materialInputs", "passes");
        else Keys(root, "schemaVersion", "geometry", "output", "requiredFeatures", "resourceProfile", "storageBufferBudget", "buffers", "histories", "geometryInputs", "passes");
        bool hasGBuffer = schema is 7 or 8 or 9 or 10 or 11 or 12 or 13 ? root.TryGetProperty("gbuffer", out _) : schema >= 4;
        if (schema is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13) || Text(root, "geometry") != (hasGBuffer ? "deferred-surface-v1" : "forward-v1")
            || schema == 9 && (!hasGBuffer || !root.TryGetProperty("cubes", out _))
            || !hasGBuffer && (root.TryGetProperty("layers", out _) || root.TryGetProperty("lightingBindings", out _))) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        var profile = EnumText<RenderAuthoringResourceProfile>(Text(root, "resourceProfile")); if((schema==13)!=(profile==RenderAuthoringResourceProfile.DeviceBudget))throw new RenderContractException("AUTHORING_DEVICE_BUDGET_VERSION");if(schema==13&&Text(root,"capability")!=RenderBudgetPolicy.Capability)throw new RenderContractException("AUTHORING_DEVICE_BUDGET_CAPABILITY");var builder = new RenderAuthoringBuilder(profile,schema==13?RenderBudgetPolicy.Read(root.GetProperty("deviceBudget")):null);
        RenderAuthoringGBuffer? gbuffer = null;
        if (hasGBuffer)
        {
            var declaration = root.GetProperty("gbuffer"); var layout = RenderGBufferLayout.ParseJson(declaration.GetProperty("layout").GetRawText());
            if (layout.UsesDeformationMotion) Keys(declaration, "id", "layout", "guidesResource", "surfaceUvResource", "deformationResource");
            else if (layout.UsesSurfaceUv) Keys(declaration, "id", "layout", "guidesResource", "surfaceUvResource");
            else Keys(declaration, "id", "layout", "guidesResource");
            gbuffer = builder.GBuffer(Text(declaration, "id"), layout);
            if (Text(declaration, "guidesResource") != gbuffer.GuidesResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            if (layout.UsesSurfaceUv && Text(declaration, "surfaceUvResource") != gbuffer.SurfaceUvResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            if (layout.UsesDeformationMotion && Text(declaration, "deformationResource") != gbuffer.DeformationResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
        }
        var textures = ReadTextures(root, builder);
        var layerDeclarations = new Dictionary<string, (RenderAuthoringSceneSelection Selection, string Color, string Depth, RenderGBufferLayout? Layout)>(StringComparer.Ordinal);
        var layers = new Dictionary<string, RenderAuthoringLayer>(StringComparer.Ordinal);
        if (schema >= 5 && root.TryGetProperty("layers", out _))
        {
            var declarations = root.GetProperty("layers"); Array(declarations, RenderAuthoringBuilder.MaximumLayers);
            if (declarations.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
            foreach (var value in declarations.EnumerateArray())
            {
                Keys(value, value.TryGetProperty("layout", out _) ? ["id", "sourceGBuffer", "selection", "colorResource", "depthResource", "layout"] : ["id", "sourceGBuffer", "selection", "colorResource", "depthResource"]); string id = Text(value, "id"); RenderAuthoringBuilder.Identifier(id);
                if (Text(value, "sourceGBuffer") != gbuffer!.ResourceId || Text(value, "colorResource") != "user-color-" + id || Text(value, "depthResource") != "layer-depth-" + id)
                    throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
                var selectionJson = value.GetProperty("selection"); Keys(selectionJson, "mode", "objectIds"); var objectIds = selectionJson.GetProperty("objectIds"); Array(objectIds, 4096);
                var selection = new RenderAuthoringSceneSelection(EnumText<RenderAuthoringSceneSelectionMode>(Text(selectionJson, "mode")), objectIds.EnumerateArray().Select(v => v.GetUInt32()));
                if (!layerDeclarations.TryAdd(id, (selection, Text(value, "colorResource"), Text(value, "depthResource"), value.TryGetProperty("layout", out var layerLayout) ? RenderGBufferLayout.ParseJson(layerLayout.GetRawText()) : null))) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
            }
        }
        var lightingDeclarations = new Dictionary<string, RenderLighting>(StringComparer.Ordinal); var usedLighting = new HashSet<string>(StringComparer.Ordinal);
        if (schema >= 6 && root.TryGetProperty("lightingBindings", out _))
        {
            var declarations = root.GetProperty("lightingBindings"); Array(declarations, profile==RenderAuthoringResourceProfile.DeviceBudget?int.MaxValue:profile == RenderAuthoringResourceProfile.BoundedComposition ? RenderAuthoringBuilder.MaximumCompositionPasses : RenderAuthoringBuilder.MaximumExtendedPasses);
            if (declarations.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
            foreach (var value in declarations.EnumerateArray())
            {
                Keys(value, "passId", "lighting"); string passId = Text(value, "passId"); RenderAuthoringBuilder.Identifier(passId);
                if (!lightingDeclarations.TryAdd(passId, RenderLighting.ParseJson(value.GetProperty("lighting").GetRawText()))) throw new RenderContractException("AUTHORING_PLAN_LIGHTING_DUPLICATE");
            }
        }
        var cubes = new Dictionary<string, RenderAuthoringCube>(StringComparer.Ordinal);
        if (schema >= 7 && root.TryGetProperty("cubes", out _))
        {
            var declarations = root.GetProperty("cubes"); Array(declarations, RenderAuthoringBuilder.MaximumCubes);
            if (declarations.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
            foreach (var value in declarations.EnumerateArray())
            {
                Keys(value, "id", "resource", "payloadBase64"); string id = Text(value, "id");
                if (Text(value, "resource") != "user-cube-" + id) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
                var payload = value.GetProperty("payloadBase64");
                if (payload.ValueKind != JsonValueKind.String || payload.GetRawText().Length > ((long)CubePayload.MaximumBytes + 2) / 3 * 4 + 2)
                    throw new RenderContractException("AUTHORING_CUBE_PAYLOAD_BOUNDS");
                var cube = builder.Cube(id, CubePayload.Decode(payload.GetBytesFromBase64()));
                cubes.Add(cube.ResourceId, cube);
            }
        }
        var cubeDeclarations = ReadCubeBindings(root, cubes); var usedCubes = new HashSet<string>(StringComparer.Ordinal);
        var shadows = ReadShadows(root, builder); var shadowDeclarations = ReadShadowBindings(root, shadows); var usedShadows = new HashSet<string>(StringComparer.Ordinal);
        RenderGBufferLightingBinding Bound(string id, IReadOnlyDictionary<string, float[]> values)
        {
            var bindings = new Dictionary<string, RenderDirectionalShadow>(StringComparer.Ordinal);
            if (shadowDeclarations.TryGetValue(id, out var owned)) { bindings.Add(owned.Name, shadows[owned.Resource].Definition); usedShadows.Add(id); }
            return new(values, lightingDeclarations.GetValueOrDefault(id), cubes: cubeDeclarations.GetValueOrDefault(id)?.ToDictionary(p => p.Key, p => p.Value.Asset, StringComparer.Ordinal), shadows: bindings);
        }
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
        var buffersJson = root.GetProperty("buffers"); Array(buffersJson, profile==RenderAuthoringResourceProfile.DeviceBudget?int.MaxValue:profile == RenderAuthoringResourceProfile.Standard ? RenderAuthoringBuilder.MaximumBuffers : RenderAuthoringBuilder.MaximumExtendedBuffers);
        foreach (var value in buffersJson.EnumerateArray())
        {
            Keys(value, "id", "resource", "extent", "usage", "lifetime", "format");
            var buffer = builder.StorageBuffer(Text(value, "id"), ReadExtent(value.GetProperty("extent"),schema==13?RenderBudgetPolicy.Read(root.GetProperty("deviceBudget")):null), (RenderAuthoringBufferUsage)value.GetProperty("usage").GetInt32(),
                EnumText<RenderAuthoringResourceLifetime>(Text(value, "lifetime")), EnumText<RenderAuthoringBufferFormat>(Text(value, "format")));
            if (Text(value, "resource") != buffer.ResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            if (!buffers.TryAdd(buffer.ResourceId, buffer)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
        }
        var historiesJson = root.GetProperty("histories"); Array(historiesJson, profile==RenderAuthoringResourceProfile.DeviceBudget?int.MaxValue:RenderAuthoringBuilder.MaximumHistories);
        foreach (var value in historiesJson.EnumerateArray())
        {
            Keys(value, "id", "resource", "nextResource", "source", "space", "initial", "extent", "resetScope", "appearanceScope");
            var space = EnumText<ShaderSemantic>(Text(value, "space")); var extent = ReadExtent(value.GetProperty("extent"),schema==13?RenderBudgetPolicy.Read(root.GetProperty("deviceBudget")):null);
            var initial = ReadVector(value.GetProperty("initial"), 4); var vector = new Vector4(initial[0], initial[1], initial[2], initial[3]);
            var history = space == ShaderSemantic.None ? builder.NumericHistory(Text(value, "id"), extent, vector) : builder.History(Text(value, "id"), extent, space, vector);
            if (history.Extent != extent || Text(value, "resource") != history.ResourceId || Text(value, "nextResource") != history.NextResourceId)
                throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            builder.HistoryResetScope(history, EnumText<RenderAuthoringHistoryResetScope>(Text(value, "resetScope")));
            builder.HistoryAppearanceScope(history, EnumText<RenderAuthoringHistoryAppearanceScope>(Text(value, "appearanceScope")));
            if (!histories.TryAdd(history.ResourceId, history)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_DUPLICATE");
            historyStores.Add((history, Text(value, "source")));
        }
        var passesJson = root.GetProperty("passes"); Array(passesJson, profile==RenderAuthoringResourceProfile.DeviceBudget?int.MaxValue:profile == RenderAuthoringResourceProfile.BoundedComposition ? RenderAuthoringBuilder.MaximumCompositionPasses : profile == RenderAuthoringResourceProfile.Extended ? RenderAuthoringBuilder.MaximumExtendedPasses : RenderAuthoringBuilder.MaximumPasses);
        foreach (var value in passesJson.EnumerateArray())
        {
            string[] passKeys=["id", "kind", "input", "auxiliaryInput", "output", "outputSpace", "program", "uniforms", "samples", "updateMode", "computePair", "historyClocks", "numericHistoryInputs"];
            Keys(value,value.GetProperty("kind").GetString()=="sorted-alpha-layer"&&schema>=11?passKeys.Append("transparentObjectIds").ToArray():passKeys);
            string id = Text(value, "id"), kind = Text(value, "kind"), input = Text(value, "input"), output = Text(value, "output");
            var space = EnumText<ShaderSemantic>(Text(value, "outputSpace")); var updateMode = EnumText<RenderAuthoringComputeUpdateMode>(Text(value, "updateMode"));
            var auxJson = value.GetProperty("auxiliaryInput"); string? auxiliary = auxJson.ValueKind == JsonValueKind.Null ? null : auxJson.GetString() ?? throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
            var programJson = value.GetProperty("program");
            ShaderProgram? program = programJson.ValueKind == JsonValueKind.Null ? null : programJson.ValueKind == JsonValueKind.Object ? ShaderProgram.ParseJson(programJson.GetRawText()) : throw new RenderContractException("AUTHORING_PLAN_JSON_SCHEMA");
            var uniforms = ReadUniforms(value.GetProperty("uniforms")); var samples = new Dictionary<string, RenderAuthoringSample>(StringComparer.Ordinal);
            var samplesJson = value.GetProperty("samples"); Object(samplesJson);
            if (profile!=RenderAuthoringResourceProfile.DeviceBudget&&samplesJson.EnumerateObject().Count() > ShaderGraphBuilder.MaximumResources) throw new RenderContractException("AUTHORING_PLAN_JSON_BOUNDS");
            foreach (var binding in samplesJson.EnumerateObject())
            {
                var sampleJson = binding.Value; Keys(sampleJson, "kind", "resource", "semantic", "filter", "address");
                string sampleKind = Text(sampleJson, "kind"), resource = Text(sampleJson, "resource");
                var filter = EnumText<TextureFilter>(Text(sampleJson, "filter")); var address = EnumText<TextureAddress>(Text(sampleJson, "address"));
                RenderAuthoringSample sample;
                if (sampleKind == "texture2D" && textures.TryGetValue(resource, out var texture)) sample = RenderAuthoringSample.Texture(texture);
                else if (sampleKind == "texture2D" && gbuffer is not null && filter == TextureFilter.Nearest && address == TextureAddress.Clamp
                    && gbuffer.Layout.Attachments.SingleOrDefault(a => resource == "gbuffer-" + gbuffer.Id + "-" + a.Id) is { } attachment) sample = RenderAuthoringSample.Attachment(gbuffer, attachment.Id);
                else if (sampleKind == "storageBuffer" && gbuffer?.Layout.UsesDeformationMotion == true && resource == gbuffer.DeformationResourceId && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Deformation(gbuffer);
                else if (sampleKind == "colorBuffer") sample = histories.TryGetValue(resource, out var colorHistory) ? RenderAuthoringSample.History(colorHistory, filter, address) : RenderAuthoringSample.Color(Color(resource), filter, address);
                else if (sampleKind == "storageBuffer") sample = histories.TryGetValue(resource, out var numericHistory) ? RenderAuthoringSample.NumericHistory(numericHistory, filter, address) : RenderAuthoringSample.Buffer(Buffer(resource), filter, address);
                else if(sampleKind==RenderIdentitySampling.Kind && resource=="depth" && filter==TextureFilter.Nearest && address==TextureAddress.Clamp) sample=RenderAuthoringSample.Identity();
                else if (sampleKind == "depth2D" && resource == "depth" && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Depth();
                else if (sampleKind == "textureCube" && cubes.TryGetValue(resource, out var cube) && filter == TextureFilter.Linear && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Cube(cube);
                else if (sampleKind == RenderLayerSampling.DepthBufferKind && layers.Values.SingleOrDefault(l => l.Depth.ResourceId == resource) is { } layer
                    && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Depth(layer);
                else if (sampleKind == RenderMotionSampling.Kind && resource == RenderMotionSampling.ResourceId && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Motion();
                else if (RenderShadowSampling.IsShadow(sampleKind) && shadows.TryGetValue(resource, out var shadow) && RenderShadowSampling.KindFor(shadow.Definition) == sampleKind
                    && filter == TextureFilter.Nearest && address == TextureAddress.Clamp) sample = RenderAuthoringSample.Shadow(shadow);
                else if (gbuffer is not null && resource == gbuffer.GuidesResourceId && filter == TextureFilter.Nearest && address == TextureAddress.Clamp)
                    sample = sampleKind switch { RenderSurfaceSampling.NormalBufferKind => RenderAuthoringSample.Normal(gbuffer), RenderSurfaceSampling.RoughnessBufferKind => RenderAuthoringSample.Roughness(gbuffer), _ => throw new RenderContractException("AUTHORING_SAMPLE_KIND") };
                else if (gbuffer is not null && resource == gbuffer.SurfaceUvResourceId && sampleKind == RenderSurfaceSampling.SurfaceUvBufferKind && filter == TextureFilter.Nearest && address == TextureAddress.Clamp)
                    sample = RenderAuthoringSample.SurfaceUv(gbuffer);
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
                if (kind == "gbuffer-lighting")
                {
                    if (gbuffer is null || program is null || input != gbuffer.ResourceId || auxiliary is not null || samples.Count != 0)
                        throw new RenderContractException("AUTHORING_PLAN_GBUFFER_LIGHTING_FIELDS");
                    if (lightingDeclarations.ContainsKey(id) || shadowDeclarations.ContainsKey(id) || cubeDeclarations.ContainsKey(id))
                    { color = builder.GBufferLightingBound(id, gbuffer, program, Bound(id, uniforms), cubeDeclarations.GetValueOrDefault(id)); if (cubeDeclarations.ContainsKey(id)) usedCubes.Add(id); if (lightingDeclarations.ContainsKey(id)) usedLighting.Add(id); }
                    else
                    {
                        if (MaterialLighting.RequiresLights(program)) throw new RenderContractException("AUTHORING_PLAN_LIGHTING_BINDING_REQUIRED");
                        if (RenderCubeSampling.RequiresCube(program)) throw new RenderContractException("AUTHORING_PLAN_CUBE_BINDING_REQUIRED");
                        color = builder.GBufferLighting(id, gbuffer, program, uniforms);
                    }
                }
                else if (kind == "gbuffer-layer")
                {
                    if (gbuffer is null || program is null || input != "layer-gbuffer-" + id || auxiliary is not null || samples.Count != 0
                        || !layerDeclarations.TryGetValue(id, out var declaration)) throw new RenderContractException("AUTHORING_PLAN_LAYER_FIELDS");
                    RenderAuthoringLayer layer;
                    if (lightingDeclarations.ContainsKey(id) || shadowDeclarations.ContainsKey(id) || cubeDeclarations.ContainsKey(id))
                    { layer = builder.LayerBound(id, gbuffer, declaration.Selection, program, Bound(id, uniforms), cubeDeclarations.GetValueOrDefault(id), declaration.Layout); if (cubeDeclarations.ContainsKey(id)) usedCubes.Add(id); if (lightingDeclarations.ContainsKey(id)) usedLighting.Add(id); }
                    else
                    {
                        if (MaterialLighting.RequiresLights(program)) throw new RenderContractException("AUTHORING_PLAN_LIGHTING_BINDING_REQUIRED");
                        if (RenderCubeSampling.RequiresCube(program)) throw new RenderContractException("AUTHORING_PLAN_CUBE_BINDING_REQUIRED");
                        layer = builder.Layer(id, gbuffer, declaration.Selection, program, uniforms, declaration.Layout);
                    }
                    layers.Add(id, layer); color = layer.Color;
                    if (declaration.Color != color.ResourceId || declaration.Depth != layer.Depth.ResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
                }
                else if(kind=="sorted-alpha-layer")
                {
                    if(schema<11||gbuffer is null||program is null||auxiliary is not null||samples.Count!=0||uniforms.Count!=0)throw new RenderContractException("SORTED_ALPHA_PLAN_FIELDS");
                    var ids=value.GetProperty("transparentObjectIds");if(ids.ValueKind!=JsonValueKind.Array||ids.GetArrayLength() is <1 or >4096)throw new RenderContractException("SORTED_ALPHA_INCLUDE_REQUIRED");
                    color=builder.SortedAlphaLayer(id,Color(input),gbuffer,RenderAuthoringSceneSelection.Include(ids.EnumerateArray().Select(v=>v.GetUInt32()).ToArray()),program);
                }
                else if (kind == "shader")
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
        if (layers.Count != layerDeclarations.Count) throw new RenderContractException("AUTHORING_PLAN_LAYER_PRODUCER_REQUIRED");
        if (usedCubes.Count != cubeDeclarations.Count) throw new RenderContractException("AUTHORING_PLAN_CUBE_BINDING_PASS");
        if (usedShadows.Count != shadowDeclarations.Count) throw new RenderContractException("AUTHORING_PLAN_SHADOW_BINDING_PASS");
        if (usedLighting.Count != lightingDeclarations.Count) throw new RenderContractException("AUTHORING_PLAN_LIGHTING_PASS");
        foreach (var (history, source) in historyStores)
        { if (buffers.ContainsKey(source)) { if(history.ColorSpace==ShaderSemantic.None) builder.StoreHistory(history,Buffer(source)); else builder.StoreColorHistory(history,Buffer(source),history.ColorSpace); } else builder.StoreHistory(history, Color(source)); }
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
        if (schema >= 3) ReadMaterials(root, builder, buffers);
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
