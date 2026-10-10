using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Immutable, owned periodic cellular patches (R) and bubble rings (G). Values are numerical
/// Data, linear/trilinear filtered, Repeat addressed and area mipmapped. Blue is unused; alpha is one.
/// This asset shapes already-authored coverage and introduces neither a simulation nor a History.</summary>
public sealed class FoamDetailTexture
{
    public Texture2DAsset Texture { get; }
    public string ContentSha256 => Texture.ContentSha256;
    public float PatchMean { get; }
    public float BubbleMean { get; }
    private FoamDetailTexture(Texture2DAsset texture)
    {
        Texture = texture;
        var average = texture.Sample(Vector2.Zero, texture.MipCount - 1);
        PatchMean = average.X; BubbleMean = average.Y;
    }
    public static FoamDetailTexture Create(int resolution = 128, uint seed = 0x51f15e5d)
    {
        Resolution(resolution);
        var pixels = new byte[resolution * resolution * 4];
        for (int y = 0; y < resolution; y++) for (int x = 0; x < resolution; x++)
        {
            var uv = new Vector2((x + .5f) / resolution, (y + .5f) / resolution);
            var patch = Cellular(uv, 4, seed); var bubble = Cellular(uv, 16, seed ^ 0x9e3779b9);
            float patchRadius = .48f + .25f * Random(patch.Site, seed ^ 0x6d2b79f5);
            float patchValue = 1 - Smooth(.13f, patchRadius, patch.Distance);
            float radius = .19f + .19f * Random(bubble.Site, seed ^ 0x85ebca6b);
            float ring = Smooth(radius * .55f, radius * .8f, bubble.Distance)
                * (1 - Smooth(radius, radius + .085f, bubble.Distance));
            int i = (y * resolution + x) * 4;
            pixels[i] = Byte(patchValue); pixels[i + 1] = Byte(.10f + .90f * ring);
            pixels[i + 2] = 0; pixels[i + 3] = 255;
        }
        return new(new(resolution, resolution, pixels, TextureColorSpace.Data, TextureFilter.Linear,
            TextureAddress.Repeat, generateMips: true));
    }
    /// <summary>Owns a fresh FTX2 payload. Load retains all pixels and sampler meaning, regenerating
    /// the same area mips; the deterministic procedural seed is not needed to restore authored pixels.</summary>
    public byte[] Save() => ForwardTexturePayload.Encode(Texture);
    public static FoamDetailTexture Load(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes); var texture = ForwardTexturePayload.Decode(bytes);
        Resolution(texture.Width);
        if (texture.Width != texture.Height || texture.ColorSpace != TextureColorSpace.Data
            || texture.Filter != TextureFilter.Linear || texture.Address != TextureAddress.Repeat || !texture.GenerateMips)
            throw new RenderContractException("WATER_FOAM_DETAIL_TEXTURE");
        return new(texture);
    }
    private static void Resolution(int value)
    {
        if (value is < 32 or > 256 || (value & (value - 1)) != 0)
            throw new RenderContractException("WATER_FOAM_DETAIL_RESOLUTION");
    }
    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    private static float Smooth(float low, float high, float value)
    { float t = Math.Clamp((value - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }
    private static uint Hash(uint value)
    { value ^= value >> 16; value *= 0x7feb352d; value ^= value >> 15; value *= 0x846ca68b; return value ^ (value >> 16); }
    private static float Random(uint site, uint seed) => (Hash(site ^ seed) & 0xffffff) / 16777216f;
    private static (float Distance, uint Site) Cellular(Vector2 uv, int cells, uint seed)
    {
        Vector2 p = uv * cells; int ix = (int)MathF.Floor(p.X), iy = (int)MathF.Floor(p.Y);
        float minimum = float.MaxValue; uint nearest = 0;
        for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            int gx = ix + dx, gy = iy + dy;
            int wx = (gx % cells + cells) % cells, wy = (gy % cells + cells) % cells;
            uint site = (uint)(wy * cells + wx);
            var point = new Vector2(gx + .1f + .8f * Random(site, seed), gy + .1f + .8f * Random(site, seed ^ 0x27d4eb2d));
            float distance = Vector2.DistanceSquared(point, p);
            if (distance < minimum) { minimum = distance; nearest = site; }
        }
        return (MathF.Sqrt(minimum), nearest);
    }
}

/// <summary>World X/Z dimensions in scene units, flow in scene units/second and a finite two-phase
/// advection period. Inverse stretch lengthens patches along the flow without rotating the rest pattern.
/// Strength zero disables only that multiplication; zero source coverage stays exactly zero.</summary>
public sealed record WaterFoamDetailOptions
{
    public float PatchWorldSize { get; init; } = 1.8f;
    public float BubbleWorldSize { get; init; } = .4f;
    public float FlowPeriodSeconds { get; init; } = 4;
    public float StretchPerSpeed { get; init; } = .8f;
    public float MaximumStretch { get; init; } = 4;
    public float MaximumFlowSpeed { get; init; } = 32;
    public float BreakupStrength { get; init; } = .65f;
    public float BubbleStrength { get; init; } = .55f;
    /// <summary>Declining source coverage widens holes through a cellular threshold. At unresolved patch
    /// footprints this shaping fades back toward the filtered texture average; this is not exact area conservation.</summary>
    public float CoverageErosion { get; init; } = .65f;
    public void Validate()
    {
        if (!float.IsFinite(PatchWorldSize) || PatchWorldSize is < .01f or > 1000
            || !float.IsFinite(BubbleWorldSize) || BubbleWorldSize is < .001f or > 1000
            || !float.IsFinite(FlowPeriodSeconds) || FlowPeriodSeconds is < .05f or > 120
            || !float.IsFinite(StretchPerSpeed) || StretchPerSpeed is < 0 or > 100
            || !float.IsFinite(MaximumStretch) || MaximumStretch is < 1 or > 16
            || !float.IsFinite(MaximumFlowSpeed) || MaximumFlowSpeed is < .001f or > 128
            || !float.IsFinite(BreakupStrength) || BreakupStrength is < 0 or > 1
            || !float.IsFinite(BubbleStrength) || BubbleStrength is < 0 or > 1
            || !float.IsFinite(CoverageErosion) || CoverageErosion is < 0 or > 1)
            throw new RenderContractException("WATER_FOAM_DETAIL_OPTIONS");
    }
}

/// <summary>Explicit CPU coordinates and mip/filter policy corresponding to the public shader helper.</summary>
public readonly record struct WaterFoamDetailCoordinates(Vector2 PatchUvA, Vector2 PatchUvB,
    Vector2 BubbleUvA, Vector2 BubbleUvB, float PatchLod, float BubbleLod, float WeightA, float BubbleAverageBlend, float Stretch);

/// <summary>One owned texture declaration reused by repeated coverage expressions on the same builder.</summary>
public sealed class WaterFoamDetailBinding
{
    public FoamDetailTexture Source { get; }
    internal RenderShaderBuilder Shader { get; }
    internal ShaderSampled2D Texture { get; }
    internal WaterFoamDetailBinding(RenderShaderBuilder shader, FoamDetailTexture source, ShaderSampled2D texture)
    { Shader = shader; Source = source; Texture = texture; }
    public ShaderExpr<ShaderFloat> SampleCoverage(ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat> coverage,
        ShaderExpr<ShaderFloat2> worldXZFlow, ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> worldFootprint,
        WaterFoamDetailOptions? options = null)
        => WaterFoamDetailAuthoring.SampleCoverage(this, worldPosition, coverage, worldXZFlow, time, worldFootprint, options);
}

/// <summary>Four bounded shared Native declarations and four explicit-LOD samples on one Data texture.
/// World anchoring, stretch and staggered phase resets are independent of camera. The supplied nonnegative
/// footprint is a conservative world-space pixel diameter, not UV derivatives or elapsed time. Small bubbles
/// fade toward their owned area average; patch breakup remains filtered rather than becoming solid white.
/// This helper owns no pass, field, clock or History and does not transport authoritative fluid state.</summary>
public static class WaterFoamDetailAuthoring
{
    public const float MaximumWorldCoordinate = 1000000, MaximumTimeSeconds = 1000000, MaximumWorldFootprint = 100000;
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WaterFoamDetailAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
    public static WaterFoamDetailBinding Bind(RenderShaderBuilder shader, FoamDetailTexture source, string bindingName = "waterFoamDetail")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute or RenderShaderKind.Material))
            throw new RenderContractException("WATER_FOAM_DETAIL_STAGE");
        return new(shader, source, shader.Texture(bindingName, source.Texture));
    }
    public static ShaderExpr<ShaderFloat> SampleCoverage(RenderShaderBuilder shader, FoamDetailTexture source,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat> coverage, ShaderExpr<ShaderFloat2> worldXZFlow,
        ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> worldFootprint, WaterFoamDetailOptions? options = null,
        string bindingName = "waterFoamDetail")
        => SampleCoverage(Bind(shader, source, bindingName), worldPosition, coverage, worldXZFlow, time, worldFootprint, options);
    public static ShaderExpr<ShaderFloat> SampleCoverage(WaterFoamDetailBinding binding,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat> coverage, ShaderExpr<ShaderFloat2> worldXZFlow,
        ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> worldFootprint, WaterFoamDetailOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(binding); options ??= new(); options.Validate(); var g = binding.Shader.Graph;
        Require(g, worldPosition, ShaderValueType.Float3, ShaderSemantic.WorldPosition);
        Require(g, coverage, ShaderValueType.Float, ShaderSemantic.None); Require(g, worldXZFlow, ShaderValueType.Float2, ShaderSemantic.None);
        Require(g, time, ShaderValueType.Float, ShaderSemantic.None); Require(g, worldFootprint, ShaderValueType.Float, ShaderSemantic.None);
        ConstantInputs(g, worldPosition, coverage, worldXZFlow, time, worldFootprint, options);
        string guard = Finite("p") + "&&all(abs(p)<=1000000.0)&&" + Finite("v") + "&&dot(v,v)<=maximumFlow*maximumFlow&&"
            + Finite("coverage") + "&&coverage>=0.0&&coverage<=1.0&&" + Finite("t") + "&&abs(t)<=1000000.0&&"
            + Finite("footprint") + "&&footprint>=0.0&&footprint<=100000.0";
        Native(g, "waterFoamDetailValid", ShaderValueType.Bool,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("v", ShaderValueType.Float2), new("coverage", ShaderValueType.Float),
             new("t", ShaderValueType.Float), new("footprint", ShaderValueType.Float), new("maximumFlow", ShaderValueType.Float)], guard);
        var valid = g.Call<ShaderBool>("waterFoamDetailValid", Source, ShaderValue.From(worldPosition), ShaderValue.From(worldXZFlow),
            ShaderValue.From(coverage), ShaderValue.From(time), ShaderValue.From(worldFootprint), ShaderValue.From(g.Constant(options.MaximumFlowSpeed)));
        const string position = "(p.xz-v*(frac(t/q.x+phase)*q.x))";
        string mapped = "(" + position + "-(1.0-1.0/min(q.w,1.0+length(v)*q.z))*v*dot(" + position + ",v)/max(dot(v,v),1e-8))/q.y";
        Native(g, "waterFoamDetailUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("v", ShaderValueType.Float2), new("t", ShaderValueType.Float),
             new("q", ShaderValueType.Float4), new("phase", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "(valid?" + mapped + ":float2(0.0))");
        Native(g, "waterFoamDetailLod", ShaderValueType.Float,
            [new("footprint", ShaderValueType.Float), new("scale", ShaderValueType.Float), new("dimensions", ShaderValueType.Float),
             new("lastMip", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "(valid?clamp(log2(max(1.0,footprint*dimensions/scale)),0.0,lastMip):0.0)");
        ShaderExpr<ShaderFloat4> Sample(float scale, float phase)
        {
            var uv = g.Call<ShaderFloat2>("waterFoamDetailUv", Source, ShaderValue.From(worldPosition), ShaderValue.From(worldXZFlow), ShaderValue.From(time),
                ShaderValue.From(g.Constant(new Vector4(options.FlowPeriodSeconds, scale, options.StretchPerSpeed, options.MaximumStretch))),
                ShaderValue.From(g.Constant(phase)), ShaderValue.From(valid));
            var lod = g.Call<ShaderFloat>("waterFoamDetailLod", Source, ShaderValue.From(worldFootprint), ShaderValue.From(g.Constant(scale)),
                ShaderValue.From(g.Constant((float)binding.Source.Texture.Width)), ShaderValue.From(g.Constant((float)binding.Source.Texture.MipCount - 1)), ShaderValue.From(valid));
            return g.Sample(binding.Texture, uv, lod, Source);
        }
        var patchA = Sample(options.PatchWorldSize, 0); var patchB = Sample(options.PatchWorldSize, .5f);
        var bubbleA = Sample(options.BubbleWorldSize, 0); var bubbleB = Sample(options.BubbleWorldSize, .5f);
        const string weight = "(1.0-abs(2.0*frac(t/q.x)-1.0))";
        string patch = "lerp(b.r,a.r," + weight + ")";
        string patchShape = "lerp(smoothstep((1.0-coverage)*erosion,(1.0-coverage)*erosion+0.25," + patch
            + ")," + patch + ",smoothstep(scales.x*0.125,scales.x*0.5,footprint))";
        Native(g, "waterFoamDetailCoverage", ShaderValueType.Float,
            [new("a", ShaderValueType.Float4), new("b", ShaderValueType.Float4), new("c", ShaderValueType.Float4), new("d", ShaderValueType.Float4),
             new("coverage", ShaderValueType.Float), new("t", ShaderValueType.Float), new("footprint", ShaderValueType.Float),
             new("scales", ShaderValueType.Float2), new("q", ShaderValueType.Float4), new("erosion", ShaderValueType.Float), new("valid", ShaderValueType.Bool)],
            "(valid?coverage*lerp(1.0," + patchShape + ",q.y)*lerp(1.0,lerp(lerp(d.g,c.g," + weight
            + "),q.w,smoothstep(scales.y*0.25,scales.y,footprint)),q.z):" + Invalid + ")");
        return g.Call<ShaderFloat>("waterFoamDetailCoverage", Source, ShaderValue.From(patchA), ShaderValue.From(patchB), ShaderValue.From(bubbleA), ShaderValue.From(bubbleB),
            ShaderValue.From(coverage), ShaderValue.From(time), ShaderValue.From(worldFootprint), ShaderValue.From(g.Constant(new Vector2(options.PatchWorldSize, options.BubbleWorldSize))),
            ShaderValue.From(g.Constant(new Vector4(options.FlowPeriodSeconds, options.BreakupStrength, options.BubbleStrength, binding.Source.BubbleMean))),
            ShaderValue.From(g.Constant(options.CoverageErosion)), ShaderValue.From(valid));
    }
    private static void Require<T>(ShaderGraphBuilder graph, ShaderExpr<T> expression, ShaderValueType type, ShaderSemantic semantic) where T : struct
    {
        if (!ReferenceEquals(expression.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Foam detail inputs must belong to the bound Shader graph.");
        var node = graph.Node(expression.NodeId);
        if (node.Type != type || node.Semantic != semantic)
            throw ShaderErrors.Fail("WATER_FOAM_DETAIL_MEANING", "Foam detail requires WorldPosition and otherwise numerical scalar/vector inputs.", node);
    }
    private static void ConstantInputs(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> world, ShaderExpr<ShaderFloat> coverage,
        ShaderExpr<ShaderFloat2> flow, ShaderExpr<ShaderFloat> time, ShaderExpr<ShaderFloat> footprint, WaterFoamDetailOptions options)
    {
        var p = graph.Node(world.NodeId); var c = graph.Node(coverage.NodeId); var v = graph.Node(flow.NodeId);
        var t = graph.Node(time.NodeId); var f = graph.Node(footprint.NodeId);
        bool bad = p.Operation == ShaderOperation.Constant && p.Values.Any(x => !float.IsFinite(x) || MathF.Abs(x) > MaximumWorldCoordinate)
            || c.Operation == ShaderOperation.Constant && (!float.IsFinite(c.Values[0]) || c.Values[0] is < 0 or > 1)
            || v.Operation == ShaderOperation.Constant && (!v.Values.All(float.IsFinite) || v.Values[0] * v.Values[0] + v.Values[1] * v.Values[1] > options.MaximumFlowSpeed * options.MaximumFlowSpeed)
            || t.Operation == ShaderOperation.Constant && (!float.IsFinite(t.Values[0]) || MathF.Abs(t.Values[0]) > MaximumTimeSeconds)
            || f.Operation == ShaderOperation.Constant && (!float.IsFinite(f.Values[0]) || f.Values[0] is < 0 or > MaximumWorldFootprint);
        if (bad) throw new RenderContractException("WATER_FOAM_DETAIL_INPUT");
    }
    private static void Inputs(Vector3 world, float coverage, Vector2 flow, float time, float footprint, WaterFoamDetailOptions options)
    {
        if (!float.IsFinite(world.X) || !float.IsFinite(world.Y) || !float.IsFinite(world.Z)
            || MathF.Max(MathF.Abs(world.X), MathF.Max(MathF.Abs(world.Y), MathF.Abs(world.Z))) > MaximumWorldCoordinate
            || !float.IsFinite(coverage) || coverage is < 0 or > 1 || !float.IsFinite(flow.X) || !float.IsFinite(flow.Y)
            || flow.LengthSquared() > options.MaximumFlowSpeed * options.MaximumFlowSpeed
            || !float.IsFinite(time) || MathF.Abs(time) > MaximumTimeSeconds
            || !float.IsFinite(footprint) || footprint is < 0 or > MaximumWorldFootprint)
            throw new RenderContractException("WATER_FOAM_DETAIL_INPUT");
    }
    public static WaterFoamDetailCoordinates Coordinates(FoamDetailTexture source, Vector3 worldPosition, Vector2 worldXZFlow,
        float time, float worldFootprint, WaterFoamDetailOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source); options ??= new(); options.Validate(); Inputs(worldPosition, 0, worldXZFlow, time, worldFootprint, options);
        float phase = time / options.FlowPeriodSeconds, a = phase - MathF.Floor(phase), b = phase + .5f - MathF.Floor(phase + .5f);
        float stretch = MathF.Min(options.MaximumStretch, 1 + worldXZFlow.Length() * options.StretchPerSpeed);
        Vector2 Map(float p, float scale)
        {
            Vector2 position = new Vector2(worldPosition.X, worldPosition.Z) - worldXZFlow * (p * options.FlowPeriodSeconds);
            return (position - (1 - 1 / stretch) * worldXZFlow * Vector2.Dot(position, worldXZFlow) / MathF.Max(worldXZFlow.LengthSquared(), 1e-8f)) / scale;
        }
        float Lod(float scale) => Math.Clamp(MathF.Log2(MathF.Max(1, worldFootprint * source.Texture.Width / scale)), 0, source.Texture.MipCount - 1);
        float fade = Math.Clamp((worldFootprint - options.BubbleWorldSize * .25f) / (options.BubbleWorldSize * .75f), 0, 1);
        return new(Map(a, options.PatchWorldSize), Map(b, options.PatchWorldSize), Map(a, options.BubbleWorldSize), Map(b, options.BubbleWorldSize),
            Lod(options.PatchWorldSize), Lod(options.BubbleWorldSize), 1 - MathF.Abs(2 * a - 1), fade * fade * (3 - 2 * fade), stretch);
    }
    /// <summary>Independent CPU sample/filter reference using the same owned texels and explicit LOD.
    /// It reproduces the shader mapping algebra, not implementation-dependent GPU interpolation precision.</summary>
    public static float Evaluate(FoamDetailTexture source, Vector3 worldPosition, float coverage, Vector2 worldXZFlow,
        float time, float worldFootprint, WaterFoamDetailOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source); options ??= new(); options.Validate(); Inputs(worldPosition, coverage, worldXZFlow, time, worldFootprint, options);
        var coordinates = Coordinates(source, worldPosition, worldXZFlow, time, worldFootprint, options);
        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        float patch = Lerp(source.Texture.Sample(coordinates.PatchUvB, coordinates.PatchLod).X,
            source.Texture.Sample(coordinates.PatchUvA, coordinates.PatchLod).X, coordinates.WeightA);
        static float Smooth(float low, float high, float value)
        { float t = Math.Clamp((value - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }
        patch = Lerp(Smooth((1 - coverage) * options.CoverageErosion, (1 - coverage) * options.CoverageErosion + .25f, patch),
            patch, Smooth(options.PatchWorldSize * .125f, options.PatchWorldSize * .5f, worldFootprint));
        float bubble = Lerp(source.Texture.Sample(coordinates.BubbleUvB, coordinates.BubbleLod).Y,
            source.Texture.Sample(coordinates.BubbleUvA, coordinates.BubbleLod).Y, coordinates.WeightA);
        bubble = Lerp(bubble, source.BubbleMean, coordinates.BubbleAverageBlend);
        return coverage * Lerp(1, patch, options.BreakupStrength) * Lerp(1, bubble, options.BubbleStrength);
    }
}
