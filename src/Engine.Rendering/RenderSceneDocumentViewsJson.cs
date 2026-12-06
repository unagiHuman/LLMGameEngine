using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static string WriteRenderViews(RenderSceneDocument document, RenderViews views) => Json(writer =>
    {
        writer.WriteStartObject();
        int schema = document.JsonSchemaVersion;
        writer.WriteNumber("schemaVersion", schema);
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
            if (view.MaterialValues != default) Numbers(writer, "materialValues", [view.MaterialValues.X, view.MaterialValues.Y, view.MaterialValues.Z, view.MaterialValues.W]);
            if (view.ShadowPcfRadius is { } shadowRadius) writer.WriteNumber("shadowPcfRadius", shadowRadius);
            if (schema >= 18)
            {
                if (view.Reflection is { } reflection)
                {
                    writer.WriteStartObject("reflection");
                    writer.WriteNumber("objectId", reflection.ObjectId);
                    var p = reflection.WorldPoint;
                    var n = reflection.WorldNormal;
                    Numbers(writer, "point", [p.X, p.Y, p.Z]);
                    Numbers(writer, "normal", [n.X, n.Y, n.Z]);
                    writer.WriteNumber("clipBias", reflection.ClipBias);
                    writer.WriteEndObject();
                }
                else writer.WriteNull("reflection");
            }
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
            if (input.Filter is { } filter) writer.WriteString("filter", filter.ToString());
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
            if (input.Filter is { } filter) writer.WriteString("filter", filter.ToString());
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (schema >= 19)
        {
            if (views.CubeCapture is not null) WriteCubeView(writer, views, document.OwnedScene.Environment);
            else writer.WriteNull("cube");
        }
        if (schema >= 20) WriteOutputViewports(writer, views.OutputViews);
        if (views.MainLayers is { } mainLayers) writer.WriteNumber("mainLayers", mainLayers);
        writer.WriteEndObject();
    });

    private static RenderSceneDocument ReadRenderViews(JsonElement root, RenderBudgetPolicy? readerBudget)
    {
        try
        {
            int schema = root.GetProperty("schemaVersion").GetInt32();
            string[] fields = ["schemaVersion", "capability", "scene", "views", "materialInputs", "instanceLayers", "postInputs"];
            Fields(root, schema switch
            {
                21 => [..fields, "cube", "outputViews", "mainLayers"],
                20 => [..fields, "cube", "outputViews"],
                19 => [..fields, "cube"],
                _ => fields
            });
            if (Text(root, "capability") != RenderViews.Capability)
                throw new RenderContractException("SCENE_DOCUMENT_CAPABILITY");
            var embedded = root.GetProperty("scene");
            int embeddedSchema = embedded.GetProperty("schemaVersion").GetInt32();
            if (embeddedSchema is 17 or 18 or 19 or 20 or 21 || embeddedSchema == 10 && readerBudget is null)
                throw new RenderContractException("SCENE_DOCUMENT_SCHEMA");
            var sceneDocument = embeddedSchema == 10
                ? ParseBudget(embedded.GetRawText(), readerBudget!)
                : ParseCore(embedded.GetRawText(), null);
            long inputBytes = sceneDocument.OwnedScene.DeviceBudget?.InputBytes ?? RenderBudgetPolicy.DefaultInputBytes;
            int maxViews = sceneDocument.OwnedScene.DeviceBudget is null
                ? RenderViews.DefaultViewCount : (int)Math.Min(int.MaxValue, inputBytes / 512);
            var views = Array(root, "views", schema >= 19 ? 0 : 1, maxViews).Select(view =>
            {
                string[] viewFields = ["id", "camera", "width", "height", "outputScale", "colorFormat", "retainDepth", "layers", "excludeReaders"];
                bool values = view.TryGetProperty("materialValues", out var materialValues);
                if (values) viewFields = [..viewFields, "materialValues"];
                bool shadowRadius = view.TryGetProperty("shadowPcfRadius", out var radius);
                if (shadowRadius) viewFields = [..viewFields, "shadowPcfRadius"];
                Fields(view, schema >= 18 ? [..viewFields, "reflection"] : viewFields);
                int width = view.GetProperty("width").GetInt32();
                int height = view.GetProperty("height").GetInt32();
                float scale = Number(view, "outputScale");
                var extent = (width, height, scale) switch
                {
                    (0, 0, > 0) => RenderViewExtent.RelativeToOutput(scale),
                    (> 0, > 0, 0) => RenderViewExtent.Fixed(width, height),
                    _ => throw new RenderContractException("RENDER_VIEW_EXTENT")
                };
                var result = new RenderView2D(Text(view, "id"), ReadCamera(view.GetProperty("camera")), extent,
                    EnumValue<RenderViewColorFormat>(view, "colorFormat"), view.GetProperty("retainDepth").GetBoolean(),
                    view.GetProperty("layers").GetUInt32(), view.GetProperty("excludeReaders").GetBoolean());
                if (shadowRadius) result = result with { ShadowPcfRadius = radius.GetInt32() };
                if (values)
                {
                    if (materialValues.ValueKind != JsonValueKind.Array || materialValues.GetArrayLength() != 4) throw new RenderContractException("RENDER_SCENE_SCHEMA");
                    var v = materialValues.EnumerateArray().Select(item => item.GetSingle()).ToArray();
                    result = result with { MaterialValues = new(v[0], v[1], v[2], v[3]) };
                    if (!RenderMath.Finite(result.MaterialValues)) throw new RenderContractException("RENDER_VIEW_MATERIAL_VALUES");
                }
                if (schema < 18) return result;
                var reflection = view.GetProperty("reflection");
                if (reflection.ValueKind == JsonValueKind.Null) return result;
                Fields(reflection, "objectId", "point", "normal", "clipBias");
                return result with { Reflection = new(reflection.GetProperty("objectId").GetUInt32(),
                    Vector3Value(reflection, "point"), Vector3Value(reflection, "normal"), Number(reflection, "clipBias")) };
            });
            var inputs = Array(root, "materialInputs", 0, (int)Math.Min(int.MaxValue, inputBytes / 128)).Select(input =>
            {
                bool hasFilter = input.TryGetProperty("filter", out _);
                Fields(input, hasFilter ? ["materialId", "sampleName", "viewId", "plane", "filter"] :
                    ["materialId", "sampleName", "viewId", "plane"]);
                return new RenderViewMaterialInput(Text(input, "materialId"), NullableText(input, "sampleName"),
                    Text(input, "viewId"), EnumValue<RenderViewPlane>(input, "plane"))
                    { Filter = hasFilter ? EnumValue<TextureFilter>(input, "filter") : null };
            });
            var layers = Array(root, "instanceLayers", 0, sceneDocument.OwnedScene.Instances.Length).Select(entry =>
            {
                Fields(entry, "objectId", "layers");
                return new RenderViewInstanceLayers(entry.GetProperty("objectId").GetUInt32(), entry.GetProperty("layers").GetUInt32());
            });
            var postInputs = Array(root, "postInputs", 0, (int)Math.Min(int.MaxValue, inputBytes / 128)).Select(input =>
            {
                bool hasFilter = input.TryGetProperty("filter", out _);
                Fields(input, hasFilter ? ["passId", "sampleName", "viewId", "plane", "filter"] :
                    ["passId", "sampleName", "viewId", "plane"]);
                return new RenderViewPostInput(Text(input, "passId"), Text(input, "sampleName"),
                    Text(input, "viewId"), EnumValue<RenderViewPlane>(input, "plane"))
                    { Filter = hasFilter ? EnumValue<TextureFilter>(input, "filter") : null };
            });
            var restoredScene = sceneDocument.OwnedScene;
            RenderCubeCapture? cube = null;
            RenderCubeMaterialInput[]? cubeInputs = null;
            ForwardEnvironment? lighting = null;
            if (schema >= 19 && root.GetProperty("cube").ValueKind != JsonValueKind.Null)
                (cube, cubeInputs, lighting) = ReadCubeView(root, inputBytes);
            var outputs = schema >= 20 ? ReadOutputViewports(root, maxViews, allowEmpty: schema == 21) : [];
            uint? mainLayers = schema == 21 ? root.GetProperty("mainLayers").GetUInt32() : null;
            restoredScene = restoredScene with { Views = new RenderViews(views, inputs, layers, postInputs, cube, cubeInputs, outputs, mainLayers),
                Environment = lighting ?? restoredScene.Environment };
            var document = RenderSceneDocument.FromScene(restoredScene,
                sceneDocument.ClearColor, sceneDocument.ShadowEnabled, sceneDocument.ShadowSceneId);
            if (document.JsonSchemaVersion != schema) throw new RenderContractException("SCENE_DOCUMENT_SCHEMA");
            return document;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException or ArgumentException)
        { throw new RenderContractException("SCENE_DOCUMENT_JSON"); }
    }
}
