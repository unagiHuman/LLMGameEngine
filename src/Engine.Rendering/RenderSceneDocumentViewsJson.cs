using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static string WriteRenderViews(RenderSceneDocument document, RenderViews views) => Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 17);
        writer.WriteString("capability", RenderViews.Capability);
        writer.WritePropertyName("scene");
        writer.WriteRawValue(WriteWithoutViews(document));
        writer.WriteStartArray("views");
        foreach (var view in views.Views)
        {
            writer.WriteStartObject();
            writer.WriteString("id", view.Id);
            Camera(writer, "camera", view.Camera);
            writer.WriteNumber("width", view.Extent.Width);
            writer.WriteNumber("height", view.Extent.Height);
            writer.WriteNumber("outputScale", view.Extent.OutputScale);
            writer.WriteString("colorFormat", view.ColorFormat.ToString());
            writer.WriteBoolean("retainDepth", view.RetainDepth);
            writer.WriteNumber("layers", view.Layers);
            writer.WriteBoolean("excludeReaders", view.ExcludeReaders);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("materialInputs");
        foreach (var input in views.MaterialInputs)
        {
            writer.WriteStartObject();
            writer.WriteString("materialId", input.MaterialId);
            writer.WriteString("sampleName", input.SampleName);
            writer.WriteString("viewId", input.ViewId);
            writer.WriteString("plane", input.Plane.ToString());
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("instanceLayers");
        foreach (var entry in views.InstanceLayers)
        {
            writer.WriteStartObject();
            writer.WriteNumber("objectId", entry.ObjectId);
            writer.WriteNumber("layers", entry.Layers);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("postInputs");
        foreach (var input in views.PostInputs)
        {
            writer.WriteStartObject();
            writer.WriteString("passId", input.PassId);
            writer.WriteString("sampleName", input.SampleName);
            writer.WriteString("viewId", input.ViewId);
            writer.WriteString("plane", input.Plane.ToString());
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    private static RenderSceneDocument ReadRenderViews(JsonElement root, RenderBudgetPolicy? readerBudget)
    {
        try
        {
            Fields(root, "schemaVersion", "capability", "scene", "views", "materialInputs", "instanceLayers", "postInputs");
            if (Text(root, "capability") != RenderViews.Capability)
                throw new RenderContractException("SCENE_DOCUMENT_CAPABILITY");
            var embedded = root.GetProperty("scene");
            int embeddedSchema = embedded.GetProperty("schemaVersion").GetInt32();
            if (embeddedSchema == 17 || embeddedSchema == 10 && readerBudget is null)
                throw new RenderContractException("SCENE_DOCUMENT_SCHEMA");
            var sceneDocument = embeddedSchema == 10
                ? ParseBudget(embedded.GetRawText(), readerBudget!)
                : ParseCore(embedded.GetRawText(), null);
            long inputBytes = sceneDocument.OwnedScene.DeviceBudget?.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes;
            int maxViews = sceneDocument.OwnedScene.DeviceBudget is null
                ? RenderViews.DefaultViewCount : (int)Math.Min(int.MaxValue, inputBytes / 512);
            var views = Array(root, "views", 1, maxViews).Select(view =>
            {
                Fields(view, "id", "camera", "width", "height", "outputScale", "colorFormat", "retainDepth", "layers", "excludeReaders");
                int width = view.GetProperty("width").GetInt32();
                int height = view.GetProperty("height").GetInt32();
                float scale = Number(view, "outputScale");
                var extent = (width, height, scale) switch
                {
                    (0, 0, > 0) => RenderViewExtent.RelativeToOutput(scale),
                    (> 0, > 0, 0) => RenderViewExtent.Fixed(width, height),
                    _ => throw new RenderContractException("RENDER_VIEW_EXTENT")
                };
                return new RenderView2D(Text(view, "id"), ReadCamera(view.GetProperty("camera")), extent,
                    EnumValue<RenderViewColorFormat>(view, "colorFormat"), view.GetProperty("retainDepth").GetBoolean(),
                    view.GetProperty("layers").GetUInt32(), view.GetProperty("excludeReaders").GetBoolean());
            });
            var inputs = Array(root, "materialInputs", 0, (int)Math.Min(int.MaxValue, inputBytes / 128)).Select(input =>
            {
                Fields(input, "materialId", "sampleName", "viewId", "plane");
                return new RenderViewMaterialInput(Text(input, "materialId"), NullableText(input, "sampleName"),
                    Text(input, "viewId"), EnumValue<RenderViewPlane>(input, "plane"));
            });
            var layers = Array(root, "instanceLayers", 0, sceneDocument.OwnedScene.Instances.Length).Select(entry =>
            {
                Fields(entry, "objectId", "layers");
                return new RenderViewInstanceLayers(entry.GetProperty("objectId").GetUInt32(), entry.GetProperty("layers").GetUInt32());
            });
            var postInputs = Array(root, "postInputs", 0, (int)Math.Min(int.MaxValue, inputBytes / 128)).Select(input =>
            {
                Fields(input, "passId", "sampleName", "viewId", "plane");
                return new RenderViewPostInput(Text(input, "passId"), Text(input, "sampleName"),
                    Text(input, "viewId"), EnumValue<RenderViewPlane>(input, "plane"));
            });
            return RenderSceneDocument.FromScene(sceneDocument.OwnedScene with { Views = new(views, inputs, layers, postInputs) },
                sceneDocument.ClearColor, sceneDocument.ShadowEnabled, sceneDocument.ShadowSceneId);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException or ArgumentException)
        { throw new RenderContractException("SCENE_DOCUMENT_JSON"); }
    }
}
