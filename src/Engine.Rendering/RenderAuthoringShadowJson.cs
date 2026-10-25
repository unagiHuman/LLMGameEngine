using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderAuthoringPlanJson
{
    private static void WriteShadows(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectShadows().Length == 0) return;
        writer.WriteStartArray("shadows");
        foreach (var shadow in plan.InspectShadows())
        {
            writer.WriteStartObject(); writer.WriteString("id", shadow.Id); writer.WriteString("resource", shadow.ResourceId);
            writer.WritePropertyName("declaration"); shadow.Definition.WriteTo(writer); writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (plan.InspectShadowBindings().Length == 0) return;
        writer.WriteStartArray("shadowBindings");
        foreach (var binding in plan.InspectShadowBindings())
        { writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WriteString("name", binding.Name); writer.WriteString("resource", binding.ResourceId); writer.WriteEndObject(); }
        writer.WriteEndArray();
    }
    private static Dictionary<string, RenderAuthoringShadow> ReadShadows(JsonElement root, RenderAuthoringBuilder builder)
    {
        var result = new Dictionary<string, RenderAuthoringShadow>(StringComparer.Ordinal);
        if (!root.TryGetProperty("shadows", out var array)) return result;
        Array(array, RenderAuthoringBuilder.MaximumShadows);
        if (array.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        foreach (var entry in array.EnumerateArray())
        {
            Keys(entry, "id", "resource", "declaration"); var definition = RenderDirectionalShadow.ParseJson(entry.GetProperty("declaration").GetRawText());
            var shadow = builder.Shadow(definition);
            if (Text(entry, "id") != shadow.Id || Text(entry, "resource") != shadow.ResourceId) throw new RenderContractException("AUTHORING_PLAN_RESOURCE_MISMATCH");
            result.Add(shadow.ResourceId, shadow);
        }
        return result;
    }
    private static Dictionary<string, (string Name, string Resource)> ReadShadowBindings(JsonElement root, Dictionary<string, RenderAuthoringShadow> shadows)
    {
        var result = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        if (!root.TryGetProperty("shadowBindings", out var array)) return result;
        Array(array, Text(root, "resourceProfile") == nameof(RenderAuthoringResourceProfile.BoundedComposition) ? RenderAuthoringBuilder.MaximumCompositionPasses : RenderAuthoringBuilder.MaximumExtendedPasses);
        if (array.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        foreach (var entry in array.EnumerateArray())
        {
            Keys(entry, "passId", "name", "resource"); string pass = Text(entry, "passId"), name = Text(entry, "name"), resource = Text(entry, "resource");
            RenderAuthoringBuilder.Identifier(pass); RenderAuthoringBuilder.Identifier(name);
            if (!shadows.ContainsKey(resource)) throw new RenderContractException("AUTHORING_SHADOW_PRODUCER_REQUIRED");
            if (!result.TryAdd(pass, (name, resource))) throw new RenderContractException("AUTHORING_PLAN_SHADOW_BINDING_DUPLICATE");
        }
        return result;
    }
}
