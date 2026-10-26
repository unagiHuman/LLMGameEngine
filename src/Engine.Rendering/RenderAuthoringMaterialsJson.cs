using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderAuthoringPlanJson
{
    private static void WriteMaterials(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        writer.WriteStartArray("materialPrograms");
        foreach (var program in plan.InspectMaterialPrograms())
        {
            writer.WriteStartObject(); writer.WriteString("id", program.Id);
            writer.WritePropertyName("fragment"); writer.WriteRawValue(program.Fragment.CanonicalJson);
            writer.WritePropertyName("vertex"); writer.WriteRawValue(program.Vertex.CanonicalJson); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartArray("materialInputs");
        foreach (var input in plan.InspectMaterialInputs())
        {
            writer.WriteStartObject(); writer.WriteString("programId", input.ProgramId); writer.WriteString("sampleName", input.SampleName);
            writer.WriteString("resource", input.ResourceId); writer.WriteNumber("width", input.Width); writer.WriteNumber("height", input.Height);
            writer.WriteString("filter", input.Filter.ToString()); writer.WriteString("address", input.Address.ToString()); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void ReadMaterials(JsonElement root, RenderAuthoringBuilder builder, Dictionary<string, RenderAuthoringStorageBuffer> buffers)
    {
        var programs = root.GetProperty("materialPrograms"); Array(programs,builder.SceneScaleBudget is null?RenderAuthoringBuilder.MaximumMaterialPrograms:(int)Math.Min(builder.SceneScaleBudget.InputBytes/256,int.MaxValue));
        foreach (var program in programs.EnumerateArray())
        {
            Keys(program, "id", "fragment", "vertex");
            builder.MaterialProgram(Text(program, "id"), ShaderProgram.ParseJson(program.GetProperty("fragment").GetRawText()),
                ShaderProgram.ParseJson(program.GetProperty("vertex").GetRawText()));
        }
        var inputs = root.GetProperty("materialInputs"); Array(inputs,builder.SceneScaleBudget is null?RenderAuthoringBuilder.MaximumMaterialInputs:(int)Math.Min(builder.SceneScaleBudget.InputBytes/128,int.MaxValue));
        foreach (var input in inputs.EnumerateArray())
        {
            Keys(input, "programId", "sampleName", "resource", "width", "height", "filter", "address");
            if (!buffers.TryGetValue(Text(input, "resource"), out var field)) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_UNDEFINED");
            if (field.Extent.Width != input.GetProperty("width").GetInt32() || field.Extent.Height != input.GetProperty("height").GetInt32())
                throw new RenderContractException("AUTHORING_MATERIAL_FIELD_LAYOUT");
            builder.MaterialField(Text(input, "programId"), Text(input, "sampleName"), field,
                EnumText<TextureFilter>(Text(input, "filter")), EnumText<TextureAddress>(Text(input, "address")));
        }
    }
}
