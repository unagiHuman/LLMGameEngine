using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Commands;

/// <summary>Authoring source serialization, deliberately distinct from raw-field canonical IR.</summary>
public static class SceneSourceWriter
{
    public static string Serialize(SceneIr scene)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", scene.SchemaVersion);
            writer.WriteString("revision", scene.Revision.ToString(CultureInfo.InvariantCulture));
            writer.WriteString("sceneId", scene.SceneId); writer.WriteString("numericContract", scene.NumericContract);
            writer.WriteStartArray("entities");
            foreach (var entity in scene.Entities)
            {
                writer.WriteStartObject(); writer.WriteString("id", entity.Id.ToString()); writer.WriteString("name", entity.Name);
                writer.WriteString("position", Fix64.FromRaw(entity.PositionRaw).ToString());
                writer.WriteString("velocity", Fix64.FromRaw(entity.VelocityRaw).ToString());
                writer.WriteString("radius", Fix64.FromRaw(entity.RadiusRaw).ToString());
                if (entity.Reference.HasValue) writer.WriteString("reference", entity.Reference.Value.ToString());
                else writer.WriteNull("reference");
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray()) + "\n";
    }
}
