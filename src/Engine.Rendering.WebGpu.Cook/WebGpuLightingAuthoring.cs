using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private static void WriteLightingMetadata(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectLightingBindings().Length == 0) return;
        writer.WriteStartArray("lightingBindings");
        foreach (var binding in plan.InspectLightingBindings())
        {
            writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WritePropertyName("lighting"); binding.Lighting.WriteTo(writer);
            writer.WriteString("contentSha256", binding.Lighting.ContentSha256); writer.WriteStartArray("uniformBytes");
            foreach (byte value in binding.Lighting.ExportBuffer()) writer.WriteNumberValue(value);
            writer.WriteEndArray(); writer.WriteNumber("binding", 6); writer.WriteNumber("uniformByteCount", RenderLighting.LightBufferBytes); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
}
