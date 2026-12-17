#if SHADER_DEVELOPMENT_WORKER
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record DevelopmentDrawExtent(int[] Rect, int Pixels, float[]? WorldMin, float[]? WorldMax);
public sealed record DevelopmentPixelDraw(uint ObjectId, string ObjectName, string ObjectType, int? SceneIndex,
    string MaterialName, string MaterialType, string MaterialId, string? Shader, int Vertices, int Instances,
    int InstanceIndex, bool WritesDepth, DevelopmentDrawExtent Visible);
public sealed record DevelopmentPixel(int X, int Y, int RasterX, int RasterY, float Depth, float[]? World,
    DevelopmentPixelDraw? Draw, string Summary);
public sealed record DevelopmentPixelInspection(int[] OutputSize, int[] RasterSize, DevelopmentPixel[] Pixels,
    string[] LaterFullscreenPasses, string Scope);

public sealed unsafe partial class ForwardRenderer
{
    private ForwardCamera? _diagnosticCamera;

    /// <summary>One development-only main raster, before display effects. Coordinates start at the top left.</summary>
    public DevelopmentPixelInspection InspectDevelopmentPixels(RenderSceneFrame frame, RenderSceneBuilder builder,
        (int X, int Y)[] points)
    {
        Own();
        if (_pipelineSettings is not { } settings || IsDeferred || builder.DevelopmentScene is not { } three)
            throw new RenderContractException("THREE_INSPECT_PROFILE", "Requires a Windows Forward game-three session.");
        int width = settings.RenderWidth, height = settings.RenderHeight;
        if (points.Length is < 1 or > 8 || points.Any(p => (uint)p.X >= settings.OutputWidth || (uint)p.Y >= settings.OutputHeight))
            throw new RenderContractException("THREE_INSPECT_PIXEL", $"Expected 1–8 points inside {settings.OutputWidth}x{settings.OutputHeight}.");

        // Request the full diagnostic graph only for this draw. It already keeps the integer MRT,
        // depth resolve, actual vertex/fragment programs, instance streams, skinning and discard.
        var input = frame.ToForwardFrameInput();
        // The console may retain earlier diagnostics. Do not keep this request's large arrays
        // alive on the session renderer after returning the small per-point results.
        var saved = (_pipelineIds, _pipelineDepth, _pipelineShadow, _diagnosticCamera);
        uint[] ids;
        float[] depths;
        Matrix4x4 projection;
        try
        {
            CapturePipelineCore(input, diagnostics: true);
            ids = _pipelineIds;
            depths = _pipelineDepth;
            projection = _diagnosticCamera!.ViewProjection;
        }
        finally { (_pipelineIds, _pipelineDepth, _pipelineShadow, _diagnosticCamera) = saved; }
        var scene = input.Scene;
        bool invertible = RenderViewMatrixInverse.TryInvert(projection, out var inverse);
        var extents = new Dictionary<uint, DevelopmentDrawExtent>();
        var pixels = new List<DevelopmentPixel>();
        foreach (var (x, y) in points)
        {
            int rx = (int)((x + .5) * width / settings.OutputWidth);
            int ry = (int)((y + .5) * height / settings.OutputHeight);
            int offset = ry * width + rx;
            uint id = ids[offset];
            float depth = depths[offset];
            var row = Array.Find(scene.Instances, i => i.ObjectId == id);
            if (row is null)
            {
                pixels.Add(new(x, y, rx, ry, depth, null, null, $"({x},{y}) no identified main draw (ID {id})"));
                continue;
            }
            var material = scene.Materials[row.MaterialIndex];
            var mesh = scene.Meshes[row.MeshIndex];
            var source = three.DevelopmentDraw(id, DeclaredMaterialBinding(material)?.ProgramId ?? material.Id);
            uint first = source?.FirstId ?? id;
            int count = source?.InstanceCount ?? 1;
            bool writesDepth = material.RasterState.DepthTest != false &&
                (material.RasterState.DepthWrite ?? material.Blend == ForwardMaterialBlend.Opaque);
            if (!extents.TryGetValue(first, out var visible))
                extents.Add(first, visible = Measure(first, count, writesDepth));
            var draw = new DevelopmentPixelDraw(id, source?.ObjectName ?? row.SourceEntityId, source?.ObjectType ?? "unknown",
                source?.SceneIndex, source?.MaterialName ?? "", source?.MaterialType ?? "unknown", material.Id,
                source?.Shader, mesh.Vertices.Length, count, (int)(id - first), writesDepth, visible);
            var position = writesDepth ? World(rx, ry, depth) : null;
            string range = visible.WorldMin is { } min && visible.WorldMax is { } max
                ? FormattableString.Invariant($"x={min[0]:G5}..{max[0]:G5} y={min[1]:G5}..{max[1]:G5} z={min[2]:G5}..{max[2]:G5}")
                : "world unknown";
            string label = draw.Shader ?? $"{draw.MaterialType} {draw.MaterialName} ({draw.MaterialId})";
            pixels.Add(new(x, y, rx, ry, depth, position is { } p ? Values(p) : null, draw,
                $"({x},{y}) {draw.ObjectName} {label}, {draw.Vertices} vertices, {visible.Pixels} px, {range}"));
        }
        return new([settings.OutputWidth, settings.OutputHeight], [width, height], pixels.ToArray(),
            three.DevelopmentFullscreenPasses(),
            "Last main object ID, resolved depth, inclusive raster bounds. World assumes camera projection. " +
            "Transparent layers, UI, other views and post-processing contributions at the output pixel are unknown.");

        Vector3? World(int x, int y, float z)
        {
            if (!invertible) return null;
            // The Vulkan projection already includes the Y flip and uses depth in [0,1].
            var h = Vector4.Transform(new Vector4((2f*x+1)/width-1, (2f*y+1)/height-1, z, 1), inverse);
            if (h.W == 0) return null;
            var v = new Vector3(h.X, h.Y, h.Z) / h.W;
            return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) ? v : null;
        }

        static float[] Values(Vector3 v) => [v.X, v.Y, v.Z];

        DevelopmentDrawExtent Measure(uint first, int count, bool writesDepth)
        {
            int left = width, top = height, right = -1, bottom = -1, total = 0;
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            for (int i = 0; i < ids.Length; i++)
            {
                uint id = ids[i];
                if (id < first || id - first >= count) continue;
                int x = i % width, y = i / width;
                total++;
                left = Math.Min(x, left); right = Math.Max(x, right);
                top = Math.Min(y, top); bottom = Math.Max(y, bottom);
                if (!writesDepth || World(x, y, depths[i]) is not { } p) continue;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return new([left, top, right, bottom], total, float.IsFinite(min.X) ? Values(min) : null,
                float.IsFinite(max.X) ? Values(max) : null);
        }
    }
}
#endif
