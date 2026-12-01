using System.Text.Json;

namespace Engine.Rendering;

public sealed partial class RenderSceneDocument
{
    private static void ValidateExportBinding(MaterialProgramBinding binding)
    {
        if (binding.Cubes.Count != 0)
            throw new RenderContractException("SCENE_DOCUMENT_MATERIAL_RESOURCE_UNSUPPORTED");
    }

    private static void ValidateMaterialBindings(ForwardScene scene, RenderAuthoringPlan plan, string target,
        Action<string, string, string, string, string> reject)
    {
        foreach (var material in scene.Materials)
        {
            if (material.ProgramBinding is not { } binding) continue;
            string subject = "material:" + material.Id;
            var program = plan.InspectMaterialPrograms().SingleOrDefault(p => p.Id == binding.ProgramId);
            if (program is null) { reject("TARGET_SCENE_MATERIAL_PROGRAM_MISSING", "A Scene Material binding must resolve an uncooked common plan definition.", subject, "declared program", binding.ProgramId); continue; }
            try { MaterialShaderAuthoring.ValidateBinding(program.Fragment, program.Vertex, scene.Views?.MaterialSamplerLayout(material.Id, program.Fragment, binding) ?? binding); }
            catch (Exception error) when (error is RenderContractException or ShaderBuildException)
            {
                string code = error is RenderContractException contract ? contract.Code : ((ShaderBuildException)error).Diagnostic.Code;
                string message = code is "MATERIAL_TEXTURE_BINDING" or "MATERIAL_TEXTURE_COLOR_SPACE"
                    ? $"Material '{material.Id}': {error.Message}"
                    : "The Scene Material binding must match the public Shader contract.";
                reject(code, message, subject, "matching binding", binding.ProgramId);
                continue;
            }
            foreach (var field in binding.Fields)
            {
                var declared = plan.InspectMaterialInputs().SingleOrDefault(i => i.ProgramId == binding.ProgramId && i.SampleName == field.Key);
                var value = field.Value;
                if (declared is null || value.ResourceId != declared.ResourceId || value.Width != declared.Width || value.Height != declared.Height
                    || value.Filter != declared.Filter || value.Address != declared.Address)
                    reject("TARGET_SCENE_MATERIAL_FIELD_MISMATCH", "A Scene field must match its same-owner pre-raster declaration exactly.", subject + "/" + field.Key, "matching field declaration", value.ResourceId);
            }
            if (target == "webgpu")
            {
                foreach (var diagnostic in program.CheckWebGpu())
                    reject(diagnostic.Code, diagnostic.Message, subject, diagnostic.Expected ?? "supported Material", diagnostic.Actual ?? binding.ProgramId);
                if (binding.Cubes.Count != 0)
                    reject("TARGET_SCENE_MATERIAL_RESOURCE_UNSUPPORTED", "The common Browser Material binding supports Uniforms, Texture2D, retained fields and owned Shadow.", subject, "uniform/Texture2D/field/owned Shadow", "cube");
                foreach (var pair in binding.Shadows)
                {
                    if (plan.InspectGBuffer() is null)
                        reject("TARGET_SCENE_MATERIAL_SHADOW_GBUFFER_REQUIRED", "The Browser Material Shadow route requires the declared deferred Surface raster.", subject, "declared GBuffer", "Forward");
                    var declared = plan.InspectShadows().SingleOrDefault(s => s.Id == pair.Value.Id);
                    if (declared is null || declared.Definition.ContentSha256 != pair.Value.ContentSha256)
                        reject("TARGET_SCENE_MATERIAL_SHADOW_MISMATCH", "A Material Shadow must match the same-owner producer declaration.", subject + "/" + pair.Key, "matching owned Shadow", pair.Value.Id);
                }
            }
        }
    }

    internal static void WritePacketBinding(Utf8JsonWriter writer, MaterialProgramBinding binding, ShaderProgram fragment,ShaderProgram? vertex=null)
    {
        vertex??=MaterialShaderAuthoring.Vertex();
        writer.WriteStartObject("program"); writer.WriteString("id", binding.ProgramId); writer.WriteString("contentSha256", binding.ContentSha256);
        writer.WriteString("staticContentSha256", binding.StaticContentSha256); writer.WriteBase64String("uniformDataBase64", MaterialShaderAuthoring.UniformData(fragment,vertex,binding));
        writer.WriteStartArray("textures");
        foreach (var pair in binding.Textures.OrderBy(p => p.Key, StringComparer.Ordinal))
        { writer.WriteStartObject(); writer.WriteString("name", pair.Key); RenderSceneDocumentJson.Texture(writer, "texture", pair.Value); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartArray("fields");
        foreach (var pair in binding.Fields.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var field = pair.Value; writer.WriteStartObject(); writer.WriteString("name", pair.Key); writer.WriteString("resource", field.ResourceId);
            writer.WriteNumber("width", field.Width); writer.WriteNumber("height", field.Height); writer.WriteString("filter", field.Filter.ToString()); writer.WriteString("address", field.Address.ToString()); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (binding.Shadows.Count != 0)
        {
            writer.WriteStartArray("shadows");
            foreach (var pair in binding.Shadows.OrderBy(p => p.Key, StringComparer.Ordinal))
            { writer.WriteStartObject(); writer.WriteString("name", pair.Key); writer.WriteString("resource", "directional-shadow-" + pair.Value.Id); writer.WriteBase64String("uniformDataBase64", MaterialShaderAuthoring.ShadowData(fragment,vertex,binding)); writer.WriteEndObject(); }
            writer.WriteEndArray();
        }
        if (binding.Lighting is { } lighting)
        {
            writer.WriteStartObject("lighting"); writer.WritePropertyName("definition"); lighting.WriteTo(writer);
            writer.WriteString("contentSha256", lighting.ContentSha256); writer.WriteBase64String("uniformDataBase64", lighting.ExportBuffer()); writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }
}

public static partial class RenderSceneDocumentJson
{
    private static void WriteBinding(Utf8JsonWriter writer, MaterialProgramBinding binding)
    {
        writer.WriteStartObject("programBinding"); writer.WriteString("programId", binding.ProgramId);if(binding.DeviceBudget is{} policy){writer.WriteString("abi",MaterialShaderAuthoring.DeviceBindingAbi);writer.WritePropertyName("budget");policy.WriteTo(writer);}
        writer.WriteString("contentSha256", binding.ContentSha256); writer.WriteString("staticContentSha256", binding.StaticContentSha256);
        writer.WriteStartObject("uniforms");
        foreach (var pair in binding.Uniforms.OrderBy(p => p.Key, StringComparer.Ordinal)) Numbers(writer, pair.Key, pair.Value);
        writer.WriteEndObject(); writer.WriteStartObject("textures");
        foreach (var pair in binding.Textures.OrderBy(p => p.Key, StringComparer.Ordinal)) Texture(writer, pair.Key, pair.Value);
        writer.WriteEndObject(); writer.WriteStartObject("fields");
        foreach (var pair in binding.Fields.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var field = pair.Value; writer.WriteStartObject(pair.Key); writer.WriteString("resource", field.ResourceId); writer.WriteNumber("width", field.Width); writer.WriteNumber("height", field.Height);
            writer.WriteString("filter", field.Filter.ToString()); writer.WriteString("address", field.Address.ToString()); writer.WriteEndObject();
        }
        writer.WriteEndObject();
        if (binding.Shadows.Count != 0)
        {
            writer.WriteStartObject("shadows");
            foreach (var pair in binding.Shadows.OrderBy(p => p.Key, StringComparer.Ordinal))
            { writer.WritePropertyName(pair.Key); pair.Value.WriteTo(writer); }
            writer.WriteEndObject();
        }
        if (binding.Lighting is { } lighting) { writer.WritePropertyName("lighting"); lighting.WriteTo(writer); }
        writer.WriteEndObject();
    }

    private static MaterialProgramBinding ReadBinding(JsonElement value,RenderBudgetPolicy? budget=null)
    {
        var names = new List<string> { "programId", "contentSha256", "staticContentSha256", "uniforms", "textures", "fields" };
        if (value.TryGetProperty("shadows", out _)) names.Add("shadows");
        if (value.TryGetProperty("lighting", out _)) names.Add("lighting");
        RenderBudgetPolicy? bindingBudget=null;if(value.TryGetProperty("abi",out var abi)){names.Add("abi");names.Add("budget");if(budget is null||abi.GetString()!=MaterialShaderAuthoring.DeviceBindingAbi)throw new RenderContractException("SCENE_MATERIAL_DEVICE_ABI_REQUIRED");bindingBudget=RenderBudgetPolicy.Read(value.GetProperty("budget"));if(bindingBudget.NativeBytes>budget.NativeBytes||bindingBudget.InputBytes>budget.InputBytes)throw new RenderContractException("SCENE_MATERIAL_READER_BUDGET");}
        Fields(value, names.ToArray());
        var uniforms = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var pair in BindingObject(value, "uniforms", bindingBudget is null?MaterialProgramBinding.MaximumUniforms:(int)Math.Min(bindingBudget.InputBytes/96,int.MaxValue)))
        {
            if (pair.Value.ValueKind != JsonValueKind.Array || pair.Value.GetArrayLength() is < 1 or > 4) throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
            var numbers = pair.Value.EnumerateArray().Select(v => v.GetSingle()).ToArray();
            if (numbers.Any(v => !float.IsFinite(v))) throw new RenderContractException("MATERIAL_UNIFORM_VALUE");
            uniforms.Add(pair.Name, numbers);
        }
        var textures = new Dictionary<string, Texture2DAsset>(StringComparer.Ordinal);
        foreach (var pair in BindingObject(value, "textures", bindingBudget is null?MaterialProgramBinding.MaximumTextures:(int)Math.Min(bindingBudget.InputBytes/128,int.MaxValue))) textures.Add(pair.Name, ReadTexture(pair.Value,budget));
        var fields = new Dictionary<string, RenderMaterialFieldBinding>(StringComparer.Ordinal);
        foreach (var pair in BindingObject(value, "fields", bindingBudget is null?MaterialProgramBinding.MaximumFields:(int)Math.Min(bindingBudget.InputBytes/128,int.MaxValue)))
        {
            Fields(pair.Value, "resource", "width", "height", "filter", "address");
            fields.Add(pair.Name, new(Text(pair.Value, "resource"), pair.Value.GetProperty("width").GetInt32(), pair.Value.GetProperty("height").GetInt32(),
                EnumValue<TextureFilter>(pair.Value, "filter"), EnumValue<TextureAddress>(pair.Value, "address")));
        }
        var shadows = new Dictionary<string, RenderDirectionalShadow>(StringComparer.Ordinal);
        if (value.TryGetProperty("shadows", out _)) foreach (var pair in BindingObject(value, "shadows", RenderDirectionalShadow.MaximumMaps))
            shadows.Add(pair.Name, RenderDirectionalShadow.ParseJson(pair.Value.GetRawText()));
        var binding = new MaterialProgramBinding(Text(value, "programId"), uniforms, textures, value.TryGetProperty("lighting", out var lighting) ? RenderLighting.ParseJson(lighting.GetRawText(),bindingBudget) : null, null, shadows, fields,bindingBudget);
        if (binding.ContentSha256 != Text(value, "contentSha256") || binding.StaticContentSha256 != Text(value, "staticContentSha256"))
            throw new RenderContractException("SCENE_DOCUMENT_MATERIAL_BINDING_HASH");
        return binding;
    }

    private static JsonProperty[] BindingObject(JsonElement value, string name, int maximum)
    {
        var data = value.GetProperty(name);
        if (data.ValueKind != JsonValueKind.Object) throw new RenderContractException("SCENE_DOCUMENT_FIELDS");
        var pairs = data.EnumerateObject().ToArray();
        if (pairs.Length > maximum || pairs.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != pairs.Length
            || pairs.Any(p => !ShaderTypes.Identifier(p.Name))) throw new RenderContractException("SCENE_DOCUMENT_FIELDS");
        return pairs;
    }
}
