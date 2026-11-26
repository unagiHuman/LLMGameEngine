using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>World-width ribbon orientation. View needs an explicit current Camera; FixedNormal uses Normal.</summary>
public enum RenderLineAlignment { View, FixedNormal }
public enum RenderLineTextureMode { Stretch, Tile }
public enum RenderLineCorner { Miter, Bevel, Round }
public enum RenderLineCap { Butt, Square, Round }
/// <summary>Piecewise-linear multiplier of Width at normalized cumulative world arc length.</summary>
public readonly record struct RenderLineWidthKey(float Position, float Multiplier);
/// <summary>Piecewise-linear HDR RGB and opacity at normalized cumulative world arc length.</summary>
public readonly record struct RenderLineColorKey(float Position, Vector4 ColorLinear);

/// <summary>Bounded CPU line authoring. A Definition copies both key collections before accepting these options.</summary>
public sealed record RenderLineOptions
{
    public float Width { get; init; } = .1f;
    public IReadOnlyList<RenderLineWidthKey> WidthCurve { get; init; } = Array.AsReadOnly(new RenderLineWidthKey[] { new(0, 1), new(1, 1) });
    public IReadOnlyList<RenderLineColorKey> ColorGradient { get; init; } = Array.AsReadOnly(new RenderLineColorKey[] { new(0, Vector4.One), new(1, Vector4.One) });
    public RenderLineAlignment Alignment { get; init; } = RenderLineAlignment.View;
    public Vector3 Normal { get; init; } = Vector3.UnitZ;
    public bool Loop { get; init; }
    public RenderLineTextureMode TextureMode { get; init; } = RenderLineTextureMode.Stretch;
    /// <summary>World metres for one texture repetition in Tile mode. Width and gradient retain world arc-length meaning.</summary>
    public float TileLength { get; init; } = 1;
    public RenderLineCorner Corner { get; init; } = RenderLineCorner.Miter;
    /// <summary>Maximum join offset / half-width. Excessive and reversing miters fall back to a bevel.</summary>
    public float MiterLimit { get; init; } = 4;
    public int CornerSegments { get; init; } = 6;
    public RenderLineCap Cap { get; init; } = RenderLineCap.Butt;
    public int CapSegments { get; init; } = 8;
    public float EmissionScale { get; init; } = 1;
    /// <summary>Normalized width at each edge used by the optional unlit Material. Zero makes a hard edge.</summary>
    public float EdgeFeather { get; init; } = .08f;
    /// <summary>Opt into DeviceBudget scene mesh capacity. The scene must declare a compatible budget.</summary>
    public RenderBudgetPolicy? DeviceBudget { get; init; }
    /// <summary>Optional dash and gap lengths in world metres for the additive and premultiplied materials.</summary>
    public RenderLineDash? Dash { get; init; }
}

public readonly record struct RenderLineDash(float DashSize, float GapSize);

/// <summary>Immutable, arbitrary point-sequence line authoring through the existing 32-byte indexed Mesh ABI.
/// Positions are world positions; use an identity World instance for world width. WithTransform explicitly
/// bakes a local-to-world transform into a new owned point sequence. This is a CPU-controlled LineRenderer,
/// not a GPU attachment history or automatic Scene component. Every CreateMesh returns independent arrays.</summary>
public sealed class RenderLineDefinition
{
    public const int MaximumPoints = 1024;
    public const int MaximumKeys = 8;
    public const string UvLengthUniform = "lineUvLength";
    private const double MinimumSegmentLength = 1e-6;
    private static readonly ShaderSourceSpan Source = new("<RenderLineDefinition>");
    private readonly Vector3[] positions;
    private readonly Vector3[] polyline;
    private readonly double[] distances;
    private readonly RenderLineWidthKey[] widthKeys;
    private readonly RenderLineColorKey[] colorKeys;
    private readonly bool closed;
    private readonly double totalLength;
    private readonly ReadOnlyCollection<Vector3> positionView;
    public RenderLineOptions Options { get; }
    public IReadOnlyList<Vector3> Positions => positionView;
    public int PositionCount => positions.Length;
    public float Length { get; }
    /// <summary>One for Stretch; cumulative world length / TileLength for Tile, including a closing segment.</summary>
    public float UvLength { get; }
    /// <summary>Conservative world envelope, including capped miters and Square/Round caps.</summary>
    public RenderGeometryBounds Bounds { get; }

    public RenderLineDefinition(IEnumerable<Vector3> positions, RenderLineOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(positions);
        options ??= new();
        var copy = new List<Vector3>();
        foreach (var point in positions)
        {
            if (options.DeviceBudget is null && copy.Count == MaximumPoints)
                throw new RenderContractException("LINE_POINT_CAPACITY", $"Default lines support at most {MaximumPoints} points. Use an explicit DeviceBudget to raise the limit.");
            options.DeviceBudget?.ValidateInput((copy.Count + 1L) * 32);
            ValidatePoint(point); copy.Add(point);
        }
        if (copy.Count < 2) throw new RenderContractException("LINE_POINT_COUNT");
        this.positions = copy.ToArray(); positionView = Array.AsReadOnly(this.positions);
        (widthKeys, colorKeys) = ValidateOptions(options);
        Options = options with { WidthCurve = Array.AsReadOnly(widthKeys), ColorGradient = Array.AsReadOnly(colorKeys), Normal = Unit(options.Normal, Vector3.UnitZ) };
        var filtered = new List<Vector3> { this.positions[0] };
        foreach (var point in this.positions.Skip(1))
            if (Distance(filtered[^1], point) >= MinimumSegmentLength) filtered.Add(point);
        while (Options.Loop && filtered.Count > 1 && Distance(filtered[^1], filtered[0]) < MinimumSegmentLength) filtered.RemoveAt(filtered.Count - 1);
        closed = Options.Loop && filtered.Distinct().Take(3).Count() >= 3;
        if (Options.Loop && !closed) filtered = [this.positions[0]];
        polyline = filtered.ToArray(); distances = new double[polyline.Length];
        for (int i = 1; i < polyline.Length; i++) distances[i] = distances[i - 1] + Distance(polyline[i - 1], polyline[i]);
        totalLength = distances[^1] + (closed ? Distance(polyline[^1], polyline[0]) : 0);
        Length = (float)totalLength; UvLength = Options.TextureMode == RenderLineTextureMode.Stretch ? 1 : (float)(totalLength / Options.TileLength);
        if (!float.IsFinite(Length) || !float.IsFinite(UvLength)) throw new RenderContractException("LINE_LENGTH_NONFINITE");
        float extent = .5f * Options.Width * widthKeys.Max(key => key.Multiplier) * Math.Max(Options.MiterLimit, 1.5f);
        var minimum = this.positions.Aggregate(Vector3.Min) - new Vector3(extent + .001f);
        var maximum = this.positions.Aggregate(Vector3.Max) + new Vector3(extent + .001f);
        Bounds = new(new(MathF.BitDecrement(minimum.X), MathF.BitDecrement(minimum.Y), MathF.BitDecrement(minimum.Z)),
            new(MathF.BitIncrement(maximum.X), MathF.BitIncrement(maximum.Y), MathF.BitIncrement(maximum.Z)));
    }

    public RenderLineDefinition WithPositions(IEnumerable<Vector3> values) => new(values, Options);
    public RenderLineDefinition WithPosition(int index, Vector3 value)
    {
        if ((uint)index >= positions.Length) throw new RenderContractException("LINE_POSITION_INDEX");
        ValidatePoint(value); var copy = positions.ToArray(); copy[index] = value; return new(copy, Options);
    }
    public RenderLineDefinition WithOptions(RenderLineOptions options) { ArgumentNullException.ThrowIfNull(options); return new(positions, options); }
    /// <summary>Bake finite affine coordinates, retaining Width in world metres. Reflection, translation and
    /// nonuniform scale are allowed; perspective matrices and an output outside the bounded domain are rejected.</summary>
    public RenderLineDefinition WithTransform(Matrix4x4 localToWorld)
    {
        if (!RenderMath.Finite(localToWorld) || localToWorld.M14 != 0 || localToWorld.M24 != 0 || localToWorld.M34 != 0 || localToWorld.M44 != 1)
            throw new RenderContractException("LINE_TRANSFORM_AFFINE");
        var transformed = positions.Select(point => Vector3.Transform(point, localToWorld)).ToArray();
        Vector3 normal = Options.Normal;
        if (Options.Alignment == RenderLineAlignment.FixedNormal)
        {
            if (!Matrix4x4.Invert(localToWorld, out var inverse) || !RenderMath.Finite(inverse)) throw new RenderContractException("LINE_TRANSFORM_NORMAL");
            normal = Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse));
            if (!RenderMath.Finite(normal) || Magnitude(normal) < 1e-12) throw new RenderContractException("LINE_TRANSFORM_NORMAL");
            normal = Unit(normal, Vector3.UnitZ);
        }
        return new(transformed, Options with { Normal = normal });
    }

    /// <summary>Generate an indexed ribbon using the explicit Camera for View alignment. Consecutive points
    /// less than 1 micrometre apart coalesce; a completely collapsed line has finite zero-area triangles.
    /// Joins are bounded local ribbons: self intersections and nonplanar reversing strokes are not a union operation.</summary>
    public ForwardMesh CreateMesh(string meshId, ForwardCamera? camera = null)
    {
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128) throw new RenderContractException("LINE_MESH_ID");
        if (Options.Alignment == RenderLineAlignment.View)
        {
            if (camera is null) throw new RenderContractException("LINE_CAMERA_REQUIRED");
            camera.Validate();
        }
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        if (polyline.Length < 2 || Length == 0)
        {
            Vector3 normal = Facing(polyline[0], camera);
            for (int i = 0; i < 4; i++) vertices.Add(new(polyline[0], normal, new(i < 2 ? 0 : UvLength, i % 2)));
            indices.AddRange([0, 2, 1, 1, 2, 3]);
            return Mesh(meshId, vertices, indices);
        }
        int count = polyline.Length, segments = closed ? count : count - 1;
        var tangents = new Vector3[segments];
        for (int i = 0; i < segments; i++) tangents[i] = Unit(polyline[(i + 1) % count] - polyline[i], Vector3.UnitX);
        var incoming = new NodeEdge[count]; var outgoing = new NodeEdge[count];
        for (int i = 0; i < count; i++)
        {
            float half = WidthAt((float)(distances[i] / totalLength)) * .5f; Vector3 point = polyline[i], facing = Facing(point, camera);
            bool hasPrevious = closed || i > 0, hasNext = closed || i < count - 1;
            Vector3 before = tangents[(i + segments - 1) % segments], after = tangents[i % segments];
            if (!hasPrevious) before = after;
            if (!hasNext) after = before;
            Vector3 sideBefore = Side(facing, before), sideAfter = Side(facing, after);
            Vector3 normalBefore = Unit(Vector3.Cross(before, sideBefore), facing), normalAfter = Unit(Vector3.Cross(after, sideAfter), facing);
            float u = UvAt(distances[i]);
            if (!hasPrevious || !hasNext)
            {
                Vector3 tangent = hasNext ? after : before, side = hasNext ? sideAfter : sideBefore;
                Vector3 normal = hasNext ? normalAfter : normalBefore;
                if (Options.Cap == RenderLineCap.Square) point += tangent * (hasNext ? -half : half);
                incoming[i] = outgoing[i] = new(point - side * half, point + side * half, normal, u);
                continue;
            }
            Vector3 summed = sideBefore + sideAfter; double summedLength = Magnitude(summed);
            Vector3 mid = Unit(summed, sideAfter); double denominator = Math.Abs(Vector3.Dot(mid, sideAfter));
            double scale = denominator > 1e-6 ? 1 / denominator : double.PositiveInfinity;
            bool stable = summedLength > 1e-6 && Vector3.Dot(before, after) > -.999999f;
            if (Options.Corner == RenderLineCorner.Miter && stable && scale <= Options.MiterLimit)
            {
                Vector3 offset = mid * (half * (float)scale), normal = Unit(normalBefore + normalAfter, facing);
                incoming[i] = outgoing[i] = new(point - offset, point + offset, normal, u);
                continue;
            }
            float turn = Vector3.Dot(Vector3.Cross(before, after), facing);
            // A reversal has no unique outside corner. Keep each finite endpoint and bridge their complete width.
            if (!stable || Math.Abs(turn) < 1e-6f)
            {
                incoming[i] = new(point - sideBefore * half, point + sideBefore * half, normalBefore, u);
                outgoing[i] = new(point - sideAfter * half, point + sideAfter * half, normalAfter, u);
                JoinBridge(vertices, indices, incoming[i], outgoing[i]);
                CheckMeshBudget(vertices.Count, indices.Count);
                continue;
            }
            int outside = turn > 0 ? -1 : 1;
            Vector3 innerOffset = mid * (half * (float)Math.Min(scale, Options.MiterLimit)) * -outside;
            Vector3 inner = point + innerOffset, outerBefore = point + sideBefore * (half * outside), outerAfter = point + sideAfter * (half * outside);
            incoming[i] = outside < 0 ? new(outerBefore, inner, normalBefore, u) : new(inner, outerBefore, normalBefore, u);
            outgoing[i] = outside < 0 ? new(outerAfter, inner, normalAfter, u) : new(inner, outerAfter, normalAfter, u);
            Vector3 joinNormal = Unit(normalBefore + normalAfter, facing);
            bool round = Options.Corner == RenderLineCorner.Round;
            JoinFan(vertices, indices, point, inner, sideBefore * outside, sideAfter * outside, half, u, outside < 0 ? 0 : 1, joinNormal, round);
            CheckMeshBudget(vertices.Count, indices.Count);
        }
        for (int i = 0; i < segments; i++)
        {
            int next = (i + 1) % count;
            NodeEdge first = outgoing[i], last = incoming[next];
            if (closed && next == 0) last = last with { U = UvLength };
            Quad(vertices, indices, first, last);
            CheckMeshBudget(vertices.Count, indices.Count);
        }
        if (!closed && Options.Cap == RenderLineCap.Round)
        {
            AddCap(vertices, indices, polyline[0], tangents[0], outgoing[0], WidthAt(0) * .5f, true);
            AddCap(vertices, indices, polyline[^1], tangents[^1], incoming[^1], WidthAt(1) * .5f, false);
        }
        return Mesh(meshId, vertices, indices);
    }

    /// <summary>Extrude butt-ended segments by their exact screen-space width for the supplied camera and render extent.</summary>
    public ForwardMesh CreatePixelMesh(string meshId, ForwardCamera camera, int renderWidth, int renderHeight,
        float widthPixels = 1, bool disconnected = false)
    {
        if (string.IsNullOrWhiteSpace(meshId) || meshId.Length > 128) throw new RenderContractException("LINE_MESH_ID");
        ArgumentNullException.ThrowIfNull(camera);
        camera.Validate();
        if (renderWidth < 1 || renderHeight < 1 || !float.IsFinite(widthPixels) || widthPixels <= 0 ||
            !Matrix4x4.Invert(camera.ViewProjection, out var inverse))
            throw new RenderContractException("LINE_PIXEL_SETTINGS");
        if (disconnected && (Options.Loop || positions.Length % 2 != 0 || Options.Dash is not null))
            throw new RenderContractException("LINE_SEGMENTS_OPTIONS", "Disconnected pixel lines require pairs, with Loop and Dash disabled.");

        var vertices = new List<ForwardVertex>();
        var indices = new List<uint>();
        var screen = new Vector2(renderWidth, renderHeight);
        var normal = Vector3.Normalize(camera.ViewDirection);
        var points = disconnected ? positions : polyline;
        int count = disconnected ? points.Length / 2 : closed ? points.Length : points.Length - 1;
        for (int i = 0; i < count; i++)
        {
            int first = disconnected ? 2 * i : i;
            int last = (first + 1) % points.Length;
            var a = Vector4.Transform(new Vector4(points[first], 1), camera.ViewProjection);
            var b = Vector4.Transform(new Vector4(points[last], 1), camera.ViewProjection);
            float u = disconnected ? 0 : UvAt(distances[first]);
            float v = disconnected ? 1 : closed && last == 0 ? UvLength : UvAt(distances[last]);
            if (a.Z < 0 && b.Z < 0) continue;
            if (a.Z < 0)
            {
                float mix = a.Z / (a.Z - b.Z);
                a = Vector4.Lerp(a, b, mix);
                u += (v - u) * mix;
            }
            else if (b.Z < 0)
            {
                float mix = b.Z / (b.Z - a.Z);
                b = Vector4.Lerp(b, a, mix);
                v += (u - v) * mix;
            }
            if (a.W <= 1e-6f || b.W <= 1e-6f) continue;
            var direction = (new Vector2(b.X, b.Y) / b.W - new Vector2(a.X, a.Y) / a.W) * screen;
            if (direction.LengthSquared() <= 1e-12f) continue;
            var edge = Vector2.Normalize(new(-direction.Y, direction.X)) * widthPixels / screen;
            Vector3 Offset(Vector4 clip, Vector2 delta)
            {
                clip.X += delta.X * clip.W;
                clip.Y += delta.Y * clip.W;
                var point = Vector4.Transform(clip, inverse);
                return new Vector3(point.X, point.Y, point.Z) / point.W;
            }
            Quad(vertices, indices, new(Offset(a, -edge), Offset(a, edge), normal, u),
                new(Offset(b, -edge), Offset(b, edge), normal, v));
            CheckMeshBudget(vertices.Count, indices.Count);
        }
        if (vertices.Count == 0)
            Quad(vertices, indices, new(positions[0], positions[0], normal, 0), new(positions[0], positions[0], normal, 1));
        return Mesh(meshId, vertices, indices, enforceWorldBounds: false);
    }

    /// <summary>Optional gradient/edge-feather unlit Surface. Additive folds opacity once into emission;
    /// Premultiplied leaves emission unmultiplied and uses the existing backend alpha contract. Opaque ignores
    /// alpha/feather. Structural gradient/appearance changes require Cook; positions and total UV length do not.</summary>
    public RenderShaderDefinition Material(string entry = "lineSurface", ForwardMaterialBlend blend = ForwardMaterialBlend.Additive)
        => Material(entry, blend, null);

    /// <summary>Opt the line's own fragments into scene-linear depth fog.</summary>
    public RenderShaderDefinition Material(string entry, ForwardMaterialBlend blend, ForwardDepthFogSettings? fog)
    {
        if (!Enum.IsDefined(blend)) throw new RenderContractException("LINE_MATERIAL_BLEND");
        if (Options.Dash is not null && blend is not (ForwardMaterialBlend.Additive or ForwardMaterialBlend.Premultiplied))
            throw new RenderContractException("LINE_DASH_BLEND_UNSUPPORTED", "Dash coverage requires Additive or Premultiplied blending.");
        var builder = new RenderShaderBuilder(RenderShaderKind.Material); var graph = builder.Graph;
        var uv = graph.Input<ShaderFloat2>("uv"); var length = builder.Uniform(UvLengthUniform, UvLength > 0 ? UvLength : 1);
        string value = "saturate(uv.x/max(uvLength,1e-20))";
        string expression = ColorExpression(colorKeys[^1].ColorLinear);
        for (int i = colorKeys.Length - 2; i >= 0; i--)
        {
            string fraction = "saturate((" + value + "-" + Number(colorKeys[i].Position) + ")/" + Number(colorKeys[i + 1].Position - colorKeys[i].Position) + ")";
            expression = "(" + value + "<=" + Number(colorKeys[i + 1].Position) + "?lerp(" + ColorExpression(colorKeys[i].ColorLinear) + "," + ColorExpression(colorKeys[i + 1].ColorLinear) + "," + fraction + "):" + expression + ")";
        }
        Native(graph, "lineGradient", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("uv", ShaderValueType.Float2), new("uvLength", ShaderValueType.Float)], expression);
        var color = graph.Call<ShaderFloat4>("lineGradient", Source, ShaderValue.From(uv), ShaderValue.From(length.Expression));
        string edge = Options.EdgeFeather == 0 ? "1.0" : "smoothstep(0.0," + Number(Options.EdgeFeather) + ",saturate(min(uv.y,1.0-uv.y)))";
        if (Options.Dash is { } dash)
        {
            var world = builder.Uniform("lineWorldLengthPerUv", WorldLengthPerUv);
            Native(graph, "lineDashCoverage", ShaderValueType.Float, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("worldLengthPerUv", ShaderValueType.Float)],
                "frac((uv.x*worldLengthPerUv)/" + Number(dash.DashSize + dash.GapSize) + ")<" +
                Number(dash.DashSize / (dash.DashSize + dash.GapSize)) + "?1.0:0.0");
            var dashCoverage = graph.Call<ShaderFloat>("lineDashCoverage", Source, ShaderValue.From(uv), ShaderValue.From(world.Expression));
            Native(graph, "lineCoverage", ShaderValueType.Float, ShaderSemantic.None,
                [new("uv", ShaderValueType.Float2), new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("dash", ShaderValueType.Float)],
                "color.w*" + edge + "*dash");
            var coverageValue = graph.Call<ShaderFloat>("lineCoverage", Source, ShaderValue.From(uv), ShaderValue.From(color), ShaderValue.From(dashCoverage));
            return BuildMaterial(builder, entry, blend, color, coverageValue, fog);
        }
        Native(graph, "lineCoverage", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor)], blend == ForwardMaterialBlend.Opaque ? "1.0" : "color.w*" + edge);
        var coverage = graph.Call<ShaderFloat>("lineCoverage", Source, ShaderValue.From(uv), ShaderValue.From(color));
        return BuildMaterial(builder, entry, blend, color, coverage, fog);
    }

    private RenderShaderDefinition BuildMaterial(RenderShaderBuilder builder, string entry, ForwardMaterialBlend blend,
        ShaderExpr<ShaderFloat4> color, ShaderExpr<ShaderFloat> coverage, ForwardDepthFogSettings? fog)
    {
        var graph = builder.Graph;
        ShaderExpr<ShaderFloat3> emission;
        if (fog is null)
        {
            Native(graph, "lineEmission", ShaderValueType.Float3, ShaderSemantic.LinearColor,
                [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("coverage", ShaderValueType.Float)],
                "color.rgb*" + Number(Options.EmissionScale) + (blend == ForwardMaterialBlend.Additive ? "*coverage" : ""));
            emission = graph.Call<ShaderFloat3>("lineEmission", Source, ShaderValue.From(color), ShaderValue.From(coverage));
        }
        else
        {
            var radiance = graph.Scale(graph.Rgb(color), graph.Constant(Options.EmissionScale));
            emission = MaterialFragmentFog.Apply(graph, radiance, fog);
            if (blend == ForwardMaterialBlend.Additive) emission = graph.Scale(emission, coverage);
        }
        var surface = new ShaderMaterialSurface(graph.Compose(graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor), blend == ForwardMaterialBlend.Premultiplied ? coverage : graph.Constant(1f)),
            graph.Constant(0f), graph.Constant(1f), emission, graph.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
        { LightingRadiance = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor) };
        return blend == ForwardMaterialBlend.Premultiplied ? builder.BuildPremultipliedSurface(entry, surface) : builder.BuildSurface(entry, surface);
    }

    private float WorldLengthPerUv => Options.TextureMode == RenderLineTextureMode.Tile ? Options.TileLength : Length;

    /// <summary>Use an already cooked line Surface after a point/length update, without rebuilding its IR.
    /// Other Uniform/resource bindings are retained. Use WithOptions appearance changes with a new Material candidate.</summary>
    public MaterialProgramBinding MaterialBinding(RenderShaderDefinition material, string programId)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (material.Kind != RenderShaderKind.Material || !material.Program.Parameters.Any(p => p.Kind == "uniform" && p.Name == UvLengthUniform && p.Type == ShaderValueType.Float))
            throw new RenderContractException("LINE_MATERIAL_UV_LENGTH");
        return MaterialBinding(material.MaterialBinding(programId));
    }
    /// <summary>Update the existing normalization Uniform, retaining textures, lights, fields and other values.</summary>
    public MaterialProgramBinding MaterialBinding(MaterialProgramBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var values = binding.Uniforms.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
        if (!values.TryGetValue(UvLengthUniform, out var old) || old.Length != 1 || !float.IsFinite(old[0]) || old[0] <= 0)
            throw new RenderContractException("LINE_MATERIAL_UV_LENGTH");
        values[UvLengthUniform] = [UvLength > 0 ? UvLength : 1];
        if (values.ContainsKey("lineWorldLengthPerUv")) values["lineWorldLengthPerUv"] = [WorldLengthPerUv];
        return binding.WithUniforms(values);
    }

    private readonly record struct NodeEdge(Vector3 Minus, Vector3 Plus, Vector3 Normal, float U);
    private static void Quad(List<ForwardVertex> vertices, List<uint> indices, NodeEdge first, NodeEdge last)
    {
        uint at = (uint)vertices.Count;
        vertices.Add(new(first.Minus, first.Normal, new(first.U, 0))); vertices.Add(new(first.Plus, first.Normal, new(first.U, 1)));
        vertices.Add(new(last.Minus, last.Normal, new(last.U, 0))); vertices.Add(new(last.Plus, last.Normal, new(last.U, 1)));
        indices.AddRange([at, at + 2, at + 1, at + 1, at + 2, at + 3]);
    }
    private static void JoinBridge(List<ForwardVertex> vertices, List<uint> indices, NodeEdge first, NodeEdge last) => Quad(vertices, indices, first, last);
    private void JoinFan(List<ForwardVertex> vertices, List<uint> indices, Vector3 center, Vector3 inner, Vector3 firstSide, Vector3 lastSide,
        float radius, float u, float outsideV, Vector3 normal, bool round)
    {
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(firstSide, lastSide), -1, 1));
        int parts = round && angle < MathF.PI - .0001f ? Options.CornerSegments : 1;
        uint at = (uint)vertices.Count; vertices.Add(new(inner, normal, new(u, 1 - outsideV)));
        for (int i = 0; i <= parts; i++)
        {
            float t = (float)i / parts;
            Vector3 side = i == 0 ? firstSide : i == parts ? lastSide : angle > .0001f
                ? (firstSide * MathF.Sin((1 - t) * angle) + lastSide * MathF.Sin(t * angle)) / MathF.Sin(angle)
                : Unit(Vector3.Lerp(firstSide, lastSide, t), firstSide);
            vertices.Add(new(center + side * radius, normal, new(u, outsideV)));
            if (i > 0) indices.AddRange([at, at + (uint)i, at + (uint)i + 1]);
        }
    }
    private void AddCap(List<ForwardVertex> vertices, List<uint> indices, Vector3 point, Vector3 tangent, NodeEdge edge, float radius, bool start)
    {
        Vector3 side = Unit(edge.Plus - edge.Minus, Side(edge.Normal, tangent)), outward = start ? -tangent : tangent;
        uint at = (uint)vertices.Count; vertices.Add(new(point, edge.Normal, new(edge.U, .5f)));
        for (int i = 0; i <= Options.CapSegments; i++)
        {
            float angle = MathF.PI * i / Options.CapSegments;
            float c = i == 0 ? 1 : i == Options.CapSegments ? -1 : MathF.Cos(angle), s = i is 0 || i == Options.CapSegments ? 0 : MathF.Sin(angle);
            vertices.Add(new(point + (side * c + outward * s) * radius, edge.Normal, new(edge.U, .5f + .5f * c)));
            if (i > 0) indices.AddRange([at, at + (uint)i, at + (uint)i + 1]);
        }
    }
    private ForwardMesh Mesh(string id, List<ForwardVertex> vertices, List<uint> indices, bool enforceWorldBounds = true)
    {
        if (vertices.Count < 3 || indices.Count < 3 ||
            Options.DeviceBudget is null && (vertices.Count > 65536 || indices.Count > 196608))
            throw new RenderContractException("LINE_MESH_CAPACITY");
        CheckMeshBudget(vertices.Count, indices.Count);
        var ownedVertices = vertices.ToArray(); var ownedIndices = indices.ToArray();
        if (enforceWorldBounds)
            foreach (var vertex in ownedVertices)
                if (vertex.Position.X < Bounds.Minimum.X || vertex.Position.Y < Bounds.Minimum.Y || vertex.Position.Z < Bounds.Minimum.Z
                    || vertex.Position.X > Bounds.Maximum.X || vertex.Position.Y > Bounds.Maximum.Y || vertex.Position.Z > Bounds.Maximum.Z)
                    throw new RenderContractException("LINE_MESH_BOUNDS");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(ownedVertices.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(ownedIndices.AsSpan()));
        var mesh = new ForwardMesh(id, ownedVertices, ownedIndices, Convert.ToHexStringLower(hash.GetHashAndReset()), "RenderLineDefinition.CreateMesh");
        mesh.Validate(Options.DeviceBudget); return mesh;
    }

    private void CheckMeshBudget(int vertices, int indices)
        => Options.DeviceBudget?.ValidateInput(positions.Length * 32L + vertices * 32L + indices * 4L);
    private Vector3 Facing(Vector3 point, ForwardCamera? camera)
        => Options.Alignment == RenderLineAlignment.FixedNormal ? Options.Normal
            : camera!.Orthographic ? Unit(camera.ViewDirection, Vector3.UnitZ) : Unit(camera.Eye - point, Unit(camera.ViewDirection, Vector3.UnitZ));
    private static Vector3 Side(Vector3 facing, Vector3 tangent)
    {
        Vector3 side = Vector3.Cross(facing, tangent);
        if (Magnitude(side) < 1e-6)
        {
            Vector3 axis = Math.Abs(tangent.X) <= Math.Abs(tangent.Y) && Math.Abs(tangent.X) <= Math.Abs(tangent.Z) ? Vector3.UnitX
                : Math.Abs(tangent.Y) <= Math.Abs(tangent.Z) ? Vector3.UnitY : Vector3.UnitZ;
            side = Vector3.Cross(axis, tangent);
        }
        return Unit(side, Vector3.UnitY);
    }
    private float UvAt(double distance) => Options.TextureMode == RenderLineTextureMode.Stretch ? (float)(distance / totalLength) : (float)(distance / Options.TileLength);
    private float WidthAt(float t)
    {
        for (int i = 1; i < widthKeys.Length; i++)
            if (t <= widthKeys[i].Position)
            {
                float f = Math.Clamp((t - widthKeys[i - 1].Position) / (widthKeys[i].Position - widthKeys[i - 1].Position), 0, 1);
                return Options.Width * (widthKeys[i - 1].Multiplier + (widthKeys[i].Multiplier - widthKeys[i - 1].Multiplier) * f);
            }
        return Options.Width * widthKeys[^1].Multiplier;
    }
    private static (RenderLineWidthKey[], RenderLineColorKey[]) ValidateOptions(RenderLineOptions o)
    {
        static bool Range(float x, float a, float b) => float.IsFinite(x) && x >= a && x <= b;
        if (o.Dash is { } dash && (!Range(dash.DashSize, .0001f, 1000000) || !Range(dash.GapSize, 0, 1000000)))
            throw new RenderContractException("LINE_DASH_SIZE", "Dash size must be positive and gap size nonnegative in world metres.");
        if (!Enum.IsDefined(o.Alignment) || !Enum.IsDefined(o.TextureMode) || !Enum.IsDefined(o.Corner) || !Enum.IsDefined(o.Cap)
            || !Range(o.Width, 0, 100) || !RenderMath.Finite(o.Normal) || Magnitude(o.Normal) < 1e-12
            || !Range(o.TileLength, .0001f, 1000000) || !Range(o.MiterLimit, 1, 16) || o.CornerSegments is <1 or >16 || o.CapSegments is <1 or >16
            || o.Cap == RenderLineCap.Round && o.CapSegments < 2
            || !Range(o.EmissionScale, 0, 10000) || !Range(o.EdgeFeather, 0, .5f)) throw new RenderContractException("LINE_OPTIONS");
        if (o.WidthCurve is null || o.WidthCurve.Count is <2 or >MaximumKeys || o.ColorGradient is null || o.ColorGradient.Count is <2 or >MaximumKeys)
            throw new RenderContractException("LINE_CURVE_KEYS");
        var widths = Enumerable.Range(0, o.WidthCurve.Count).Select(index => o.WidthCurve[index]).ToArray();
        var colors = Enumerable.Range(0, o.ColorGradient.Count).Select(index => o.ColorGradient[index]).ToArray();
        if (widths[0].Position != 0 || widths[^1].Position != 1 || colors[0].Position != 0 || colors[^1].Position != 1)
            throw new RenderContractException("LINE_CURVE_ENDPOINTS");
        for (int i = 0; i < widths.Length; i++)
            if (!Range(widths[i].Position, 0, 1) || !Range(widths[i].Multiplier, 0, 16) || i > 0 && widths[i].Position - widths[i - 1].Position < .000001f)
                throw new RenderContractException("LINE_WIDTH_CURVE");
        if (o.Loop && widths[0].Multiplier != widths[^1].Multiplier) throw new RenderContractException("LINE_LOOP_WIDTH_SEAM");
        for (int i = 0; i < colors.Length; i++)
        {
            var c = colors[i].ColorLinear;
            if (!Range(colors[i].Position, 0, 1) || i > 0 && colors[i].Position - colors[i - 1].Position < .000001f
                || !Range(c.X, 0, 10000) || !Range(c.Y, 0, 10000) || !Range(c.Z, 0, 10000) || !Range(c.W, 0, 1)) throw new RenderContractException("LINE_COLOR_GRADIENT");
        }
        return (widths, colors);
    }
    private static void ValidatePoint(Vector3 point)
    {
        if (!RenderMath.Finite(point) || Math.Abs(point.X) > 1000000 || Math.Abs(point.Y) > 1000000 || Math.Abs(point.Z) > 1000000)
            throw new RenderContractException("LINE_POSITION_DOMAIN");
    }
    private static double Magnitude(Vector3 v) => Math.Sqrt((double)v.X * v.X + (double)v.Y * v.Y + (double)v.Z * v.Z);
    private static Vector3 Unit(Vector3 v, Vector3 fallback)
    { double length = Magnitude(v); return double.IsFinite(length) && length > 1e-12 ? new((float)(v.X / length), (float)(v.Y / length), (float)(v.Z / length)) : fallback; }
    private static double Distance(Vector3 a, Vector3 b)
    { double x = (double)a.X - b.X, y = (double)a.Y - b.Y, z = (double)a.Z - b.Z; return Math.Sqrt(x * x + y * y + z * z); }
    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture) + (value == MathF.Truncate(value) ? ".0" : "");
    private static string ColorExpression(Vector4 value) => "float4(" + Number(value.X) + "," + Number(value.Y) + "," + Number(value.Z) + "," + Number(value.W) + ")";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
}
