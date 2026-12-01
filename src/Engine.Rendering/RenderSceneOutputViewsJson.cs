using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static void WriteOutputViewports(Utf8JsonWriter writer, IReadOnlyList<RenderOutputView> views)
    {
        writer.WriteStartArray("outputViews");
        foreach (var view in views)
        {
            writer.WriteStartObject();
            writer.WriteString("id", view.Id);
            Camera(writer, "camera", view.Camera);
            WriteRectangle(writer, "viewport", view.Viewport);
            if (view.Scissor is { } scissor) WriteRectangle(writer, "scissor", scissor);
            else writer.WriteNull("scissor");
            writer.WriteNumber("layers", view.Layers);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteRectangle(Utf8JsonWriter writer, string field, RenderViewportRect rectangle)
    {
        writer.WriteStartArray(field);
        writer.WriteNumberValue(rectangle.X);
        writer.WriteNumberValue(rectangle.Y);
        writer.WriteNumberValue(rectangle.Width);
        writer.WriteNumberValue(rectangle.Height);
        writer.WriteEndArray();
    }

    private static RenderOutputView[] ReadOutputViewports(JsonElement root, int maximum, bool allowEmpty) => Array(root, "outputViews", allowEmpty ? 0 : 1, maximum)
        .Select(view =>
        {
            Fields(view, "id", "camera", "viewport", "scissor", "layers");
            var scissor = view.GetProperty("scissor");
            return new RenderOutputView(Text(view, "id"), ReadCamera(view.GetProperty("camera")),
                ReadRectangle(view.GetProperty("viewport")), scissor.ValueKind == JsonValueKind.Null ? null : ReadRectangle(scissor),
                view.GetProperty("layers").GetUInt32());
        }).ToArray();

    private static RenderViewportRect ReadRectangle(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 4)
            throw new RenderContractException("RENDER_VIEWPORT_RECT");
        return new(value[0].GetInt32(), value[1].GetInt32(), value[2].GetInt32(), value[3].GetInt32());
    }
}
