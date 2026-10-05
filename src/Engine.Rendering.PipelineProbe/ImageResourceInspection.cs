using System.Text.Json;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class DevelopmentPipelineCommands
{
    private static void WriteImageResourceInspection(Utf8JsonWriter writer,ColorPipelinePlan plan)
    {
        if(plan.ResourceProfile==RenderResourceProfile.Standard&&plan.InspectImages().Length==0&&plan.InspectBuffers().All(b=>b.Lifetime==RenderResourceLifetime.Retained&&b.Format==RenderBufferFormat.Rgba32Float)&&!plan.UsesBufferGuides)return;
        writer.WriteStartObject("imageResources");writer.WriteString("profile",plan.ResourceProfile.ToString());
        writer.WriteBoolean("transientAliasingImplemented",true);writer.WriteString("transientAliasingPolicy","equal-size-nonoverlapping; requires owned finite validator; legacy products retain allocations");writer.WriteStartArray("buffers");
        foreach(var buffer in plan.InspectBuffers())
        {
            writer.WriteStartObject();writer.WriteString("id",buffer.Id);writer.WriteString("resource",buffer.Resource);
            writer.WriteString("format",buffer.Format.ToString());writer.WriteNumber("channels",(int)buffer.Format);writer.WriteString("lifetime",buffer.Lifetime.ToString());writer.WriteString("usage",buffer.Usage.ToString());
            writer.WriteBoolean("publicReadAvailable",buffer.Lifetime==RenderResourceLifetime.Retained);writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteStartArray("images");
        foreach(var image in plan.InspectImages())
        {
            writer.WriteStartObject();writer.WriteString("id",image.Id);writer.WriteString("resource",image.Resource);writer.WriteString("source",image.Source);
            writer.WriteString("format",image.Format.ToString());writer.WriteNumber("channels",(int)image.Format);writer.WriteString("semantic",image.Semantic.ToString());
            writer.WriteNumber("width",image.Extent.Width);writer.WriteNumber("height",image.Extent.Height);writer.WriteNumber("renderRelativeLevel",image.Extent.RelativeLevel);
            writer.WriteString("lifetime","Retained");writer.WriteString("restorePolicy","cold-gpu-regeneration");writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteEndObject();
    }
}
