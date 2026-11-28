using System.Text.Json;

namespace Engine.Rendering;

public static partial class RenderSceneDocumentJson
{
    private static void WriteCubeView(Utf8JsonWriter writer, RenderViews views, ForwardEnvironment? environment)
    {
        var capture = views.CubeCapture!;
        writer.WriteStartObject("cube");
        writer.WriteString("id", capture.Id);
        Numbers(writer, "origin", [capture.Origin.X, capture.Origin.Y, capture.Origin.Z]);
        writer.WriteNumber("faceSize", capture.FaceSize);
        writer.WriteBoolean("update", capture.Update);
        if (capture.CaptureIfMissing) writer.WriteBoolean("captureIfMissing", true);
        writer.WriteNumber("near", capture.Near);
        writer.WriteNumber("far", capture.Far);
        writer.WriteNumber("layers", capture.Layers);
        if (capture.ExcludeObjectId is { } id) writer.WriteNumber("excludeObjectId", id);
        else writer.WriteNull("excludeObjectId");
        if (capture.Prefilter is { } options)
        {
            writer.WriteStartObject("prefilter");
            writer.WriteNumber("diffuseSize", options.DiffuseSize);
            writer.WriteNumber("samples", options.Samples);
            writer.WriteEndObject();
        }
        else writer.WriteNull("prefilter");
        writer.WriteStartArray("materialInputs");
        foreach (var input in views.CubeMaterialInputs)
        {
            writer.WriteStartObject();
            writer.WriteString("materialId", input.MaterialId);
            writer.WriteString("sampleName", input.SampleName);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        if (environment?.ViewCaptureId is { } captureId)
        {
            writer.WriteStartObject("environment");
            writer.WriteString("captureId", captureId);
            writer.WriteNumber("intensity", environment.Intensity);
            writer.WriteNumber("worldToEnvironmentYaw", environment.WorldToEnvironmentYaw);
            writer.WriteEndObject();
        }
        else writer.WriteNull("environment");
        writer.WriteEndObject();
    }

    private static (RenderCubeCapture Capture, RenderCubeMaterialInput[] Inputs, ForwardEnvironment? Environment)
        ReadCubeView(JsonElement root, long inputBytes)
    {
        var cube = root.GetProperty("cube");
        string[] fields = ["id", "origin", "faceSize", "update", "near", "far", "layers", "excludeObjectId",
            "prefilter", "materialInputs", "environment"];
        bool hasCaptureIfMissing = cube.TryGetProperty("captureIfMissing", out var captureIfMissing);
        Fields(cube, hasCaptureIfMissing ? [.. fields, "captureIfMissing"] : fields);
        var exclude = cube.GetProperty("excludeObjectId");
        var filter = cube.GetProperty("prefilter");
        RenderCubePrefilter? options = null;
        if (filter.ValueKind != JsonValueKind.Null)
        {
            Fields(filter, "diffuseSize", "samples");
            options = new(filter.GetProperty("diffuseSize").GetInt32(), filter.GetProperty("samples").GetInt32());
        }
        var capture = new RenderCubeCapture(Text(cube, "id"), Vector3Value(cube, "origin"), cube.GetProperty("faceSize").GetInt32(),
            cube.GetProperty("update").GetBoolean(), Number(cube, "near"), Number(cube, "far"), cube.GetProperty("layers").GetUInt32(),
            exclude.ValueKind == JsonValueKind.Null ? null : exclude.GetUInt32(), options)
        {
            CaptureIfMissing = hasCaptureIfMissing && captureIfMissing.GetBoolean()
        };
        var inputs = Array(cube, "materialInputs", 0, (int)Math.Min(int.MaxValue, inputBytes / 128)).Select(input =>
        {
            Fields(input, "materialId", "sampleName");
            return new RenderCubeMaterialInput(Text(input, "materialId"), Text(input, "sampleName"));
        }).ToArray();

        var lighting = cube.GetProperty("environment");
        ForwardEnvironment? environment = null;
        if (lighting.ValueKind != JsonValueKind.Null)
        {
            Fields(lighting, "captureId", "intensity", "worldToEnvironmentYaw");
            environment = ForwardEnvironment.FromScene(Text(lighting, "captureId"), Number(lighting, "intensity"),
                Number(lighting, "worldToEnvironmentYaw"));
        }
        return (capture, inputs, environment);
    }
}
