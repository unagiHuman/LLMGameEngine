using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public enum WorldBathymetryBoundary { Dry, Clamp, Reject }
public readonly record struct WorldBathymetrySample(float Depth, Vector3 WorldGradient);
/// <summary>Numerical depth and its world-coordinate gradient. Gradient is a covector, not a unit direction.</summary>
public sealed record ShaderWorldBathymetrySample(ShaderExpr<ShaderFloat> Depth, ShaderExpr<ShaderFloat3> WorldGradient);

/// <summary>One owned Shader resource declaration reused by any number of reads on that same builder.</summary>
public sealed class WorldBathymetryBinding
{
    public WorldBathymetry Source { get; }
    internal RenderShaderBuilder Shader { get; }
    internal ShaderSampled2D Texture { get; }
    internal WorldBathymetryBinding(WorldBathymetry source, RenderShaderBuilder shader, ShaderSampled2D texture)
    { Source = source; Shader = shader; Texture = texture; }
    public ShaderWorldBathymetrySample SampleWithGradient(ShaderExpr<ShaderFloat3> worldPosition)
        => WorldBathymetryAuthoring.SampleWithGradient(this, worldPosition);
    public ShaderExpr<ShaderFloat> Sample(ShaderExpr<ShaderFloat3> worldPosition) => SampleWithGradient(worldPosition).Depth;
}

/// <summary>Anchored mean-water-plane domain. Origin is its corner, axes are orthonormal,
/// and knot depths are nonnegative distances below that plane in Scene world units.</summary>
public sealed record WorldBathymetryDomain
{
    public Vector3 Origin { get; init; }
    public Vector3 AxisU { get; init; } = Vector3.UnitX;
    public Vector3 AxisV { get; init; } = Vector3.UnitZ;
    public Vector2 Size { get; init; } = new(8);
    public WorldBathymetryBoundary Boundary { get; init; } = WorldBathymetryBoundary.Dry;
    public void Validate()
    {
        static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        if (!Finite(Origin) || Origin.Length() > 1000000 || !Finite(AxisU) || !Finite(AxisV)
            || MathF.Abs(AxisU.LengthSquared() - 1) > .0001f || MathF.Abs(AxisV.LengthSquared() - 1) > .0001f
            || MathF.Abs(Vector3.Dot(AxisU, AxisV)) > .0001f || !float.IsFinite(Size.X) || !float.IsFinite(Size.Y)
            || Size.X is < .001f or > 100000 || Size.Y is < .001f or > 100000 || !Enum.IsDefined(Boundary))
            throw new RenderContractException("WORLD_BATHYMETRY_DOMAIN");
    }
}

/// <summary>Immutable owned bathymetry, 2..256 knots per axis. Each exact f32 depth is stored as four Data bytes.
/// Its texture must remain nearest/clamp, with no byte mip or byte interpolation. The public reader performs
/// four decoded-depth taps. Save/Load preserves the domain and f32 bits; GPU plans own the texture and domain expressions.</summary>
public sealed class WorldBathymetry
{
    public const int MaximumResolution = 256, HeaderBytes = 60, MaximumBytes = HeaderBytes + MaximumResolution * MaximumResolution * 4;
    public const float MaximumDepth = 100000;
    public WorldBathymetryDomain Domain { get; }
    public Texture2DAsset Texture { get; }
    public string ContentSha256 { get; }
    private readonly float[] depths;
    private readonly byte[] payload;
    private WorldBathymetry(WorldBathymetryDomain domain, Texture2DAsset texture, float[] values, byte[] payload)
    {
        Domain = domain; Texture = texture; depths = values; this.payload = payload;
        ContentSha256 = Convert.ToHexStringLower(SHA256.HashData(payload));
    }
    public static WorldBathymetry Create(int width, int height, IReadOnlyList<float> values, WorldBathymetryDomain? domain = null)
    {
        ArgumentNullException.ThrowIfNull(values); domain ??= new(); domain.Validate();
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution || values.Count != width * height)
            throw new RenderContractException("WORLD_BATHYMETRY_SHAPE");
        var owned = values.ToArray();
        if (owned.Any(v => !float.IsFinite(v) || v is < 0 or > MaximumDepth))
            throw new RenderContractException("WORLD_BATHYMETRY_DEPTH");
        var bytes = new byte[HeaderBytes + owned.Length * 4]; "WBD1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width); BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), height);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), (int)domain.Boundary);
        float[] frame = [domain.Origin.X, domain.Origin.Y, domain.Origin.Z, domain.AxisU.X, domain.AxisU.Y, domain.AxisU.Z,
            domain.AxisV.X, domain.AxisV.Y, domain.AxisV.Z, domain.Size.X, domain.Size.Y];
        for (int i = 0; i < frame.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16 + i * 4), frame[i]);
        for (int i = 0; i < owned.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(HeaderBytes + i * 4), owned[i]);
        var texture = new Texture2DAsset(width, height, bytes.AsSpan(HeaderBytes).ToArray(), TextureColorSpace.Data, TextureFilter.Nearest, TextureAddress.Clamp);
        return new(domain, texture, owned, bytes);
    }
    public byte[] Save() => payload.ToArray();
    public static WorldBathymetry Load(byte[] bytes)
    {
        if (bytes is null || bytes.Length is < HeaderBytes or > MaximumBytes || !bytes.AsSpan(0, 4).SequenceEqual("WBD1"u8))
            throw new RenderContractException("WORLD_BATHYMETRY_PAYLOAD");
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)), height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
        if (width is < 2 or > MaximumResolution || height is < 2 or > MaximumResolution || bytes.Length != HeaderBytes + width * height * 4)
            throw new RenderContractException("WORLD_BATHYMETRY_SHAPE");
        var frame = new float[11]; for (int i = 0; i < frame.Length; i++) frame[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(16 + i * 4));
        var domain = new WorldBathymetryDomain { Boundary = (WorldBathymetryBoundary)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12)),
            Origin = new(frame[0], frame[1], frame[2]), AxisU = new(frame[3], frame[4], frame[5]), AxisV = new(frame[6], frame[7], frame[8]), Size = new(frame[9], frame[10]) };
        var values = new float[width * height]; for (int i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(HeaderBytes + i * 4));
        return Create(width, height, values, domain);
    }
    /// <summary>Independent CPU bilinear reference at fixed world coordinates, including the declared outside policy.</summary>
    public float Sample(Vector3 worldPosition) => SampleWithGradient(worldPosition).Depth;
    /// <summary>Piecewise bilinear depth and analytic world gradient. At outer knots the inside one-sided cell
    /// is used. Clamp outside one axis has zero derivative on that axis; Dry outside has depth/gradient zero.</summary>
    public WorldBathymetrySample SampleWithGradient(Vector3 worldPosition)
    {
        if (!float.IsFinite(worldPosition.X) || !float.IsFinite(worldPosition.Y) || !float.IsFinite(worldPosition.Z))
            throw new RenderContractException("WORLD_BATHYMETRY_POSITION");
        var relative = worldPosition - Domain.Origin;
        var uv = new Vector2(Vector3.Dot(relative, Domain.AxisU) / Domain.Size.X, Vector3.Dot(relative, Domain.AxisV) / Domain.Size.Y);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) throw new RenderContractException("WORLD_BATHYMETRY_POSITION");
        if (uv.X < 0 || uv.Y < 0 || uv.X > 1 || uv.Y > 1)
        {
            if (Domain.Boundary == WorldBathymetryBoundary.Dry) return new(0, Vector3.Zero);
            if (Domain.Boundary == WorldBathymetryBoundary.Reject) throw new RenderContractException("WORLD_BATHYMETRY_OUTSIDE");
        }
        var originalUv = uv; uv = Vector2.Clamp(uv, Vector2.Zero, Vector2.One); float x = uv.X * (Texture.Width - 1), y = uv.Y * (Texture.Height - 1);
        int ix = Math.Min((int)MathF.Floor(x), Texture.Width - 2), iy = Math.Min((int)MathF.Floor(y), Texture.Height - 2), nx = ix + 1, ny = iy + 1;
        float top = depths[iy * Texture.Width + ix] * (1 - (x - ix)) + depths[iy * Texture.Width + nx] * (x - ix);
        float bottom = depths[ny * Texture.Width + ix] * (1 - (x - ix)) + depths[ny * Texture.Width + nx] * (x - ix);
        float dx = ((depths[iy * Texture.Width + nx] - depths[iy * Texture.Width + ix]) * (1 - (y - iy))
            + (depths[ny * Texture.Width + nx] - depths[ny * Texture.Width + ix]) * (y - iy)) * (Texture.Width - 1) / Domain.Size.X;
        float dy = ((depths[ny * Texture.Width + ix] - depths[iy * Texture.Width + ix]) * (1 - (x - ix))
            + (depths[ny * Texture.Width + nx] - depths[iy * Texture.Width + nx]) * (x - ix)) * (Texture.Height - 1) / Domain.Size.Y;
        if (originalUv.X < 0 || originalUv.X > 1) dx = 0; if (originalUv.Y < 0 || originalUv.Y > 1) dy = 0;
        return new(top * (1 - (y - iy)) + bottom * (y - iy), Domain.AxisU * dx + Domain.AxisV * dy);
    }
}

/// <summary>Pure public typed expressions. Bathymetry is an explicitly authored world asset, not the camera Depth.
/// Attenuation is a visual depth mask, not a shallow-water solver or shoaling/breaking simulation.
/// Geometry authors must recompute normals and declare conservative all-time bounds after modifying displacement.</summary>
public static class WorldBathymetryAuthoring
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<WorldBathymetryAuthoring>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression,
        ShaderSemantic semantic = ShaderSemantic.None)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    public static ShaderExpr<ShaderFloat> Sample(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldBathymetry")
        => SampleWithGradient(shader, source, worldPosition, bindingName).Depth;

    /// <summary>Declare once when multiple positions or effects read the same source on one Shader.</summary>
    public static WorldBathymetryBinding Bind(RenderShaderBuilder shader, WorldBathymetry source, string bindingName = "worldBathymetry")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(source);
        if (shader.Kind is not (RenderShaderKind.Color or RenderShaderKind.Compute)) throw new RenderContractException("WORLD_BATHYMETRY_STAGE");
        return new(source, shader, shader.Texture(bindingName, source.Texture));
    }

    public static ShaderWorldBathymetrySample SampleWithGradient(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> worldPosition, string bindingName = "worldBathymetry")
        => SampleWithGradient(Bind(shader, source, bindingName), worldPosition);

    /// <summary>Four exact decoded knots supply both depth and its piecewise bilinear gradient.</summary>
    public static ShaderWorldBathymetrySample SampleWithGradient(WorldBathymetryBinding binding, ShaderExpr<ShaderFloat3> worldPosition)
    {
        ArgumentNullException.ThrowIfNull(binding); var source = binding.Source;
        var g = binding.Shader.Graph; var p = source.Domain; var dimensions = g.Constant(new Vector2(source.Texture.Width, source.Texture.Height));
        Native(g, "bathymetryWorldUv", ShaderValueType.Float2,
            [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("o", ShaderValueType.Float3), new("u", ShaderValueType.Float3), new("v", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "(" + Finite("p") + "?float2(dot(p-o,u),dot(p-o,v))/size:float2(" + Invalid + "))");
        var uv = g.Call<ShaderFloat2>("bathymetryWorldUv", Source, ShaderValue.From(worldPosition), ShaderValue.From(g.Constant(p.Origin)),
            ShaderValue.From(g.Constant(p.AxisU)), ShaderValue.From(g.Constant(p.AxisV)), ShaderValue.From(g.Constant(p.Size)));
        Native(g, "bathymetryTapUv", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("offset", ShaderValueType.Float2)],
            "(min(floor(saturate(uv)*(size-1.0)),size-2.0)+offset+0.5)/size");
        string Bytes(string component) => "uint3(round(v." + component + "*255.0),0,0).x";
        Native(g, "bathymetryDecode", ShaderValueType.Float, [new("v", ShaderValueType.Float4)],
            "asfloat(" + Bytes("x") + "|(" + Bytes("y") + "<<8)|(" + Bytes("z") + "<<16)|(" + Bytes("w") + "<<24))");
        var texture = binding.Texture;
        var taps = new ShaderExpr<ShaderFloat>[4]; Vector2[] offsets = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One];
        for (int i = 0; i < 4; i++)
        {
            var tap = g.Call<ShaderFloat2>("bathymetryTapUv", Source, ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(g.Constant(offsets[i])));
            taps[i] = g.Call<ShaderFloat>("bathymetryDecode", Source, ShaderValue.From(g.Sample(texture, tap, g.Constant(0f))));
        }
        string Weight(string axis) => "clamp(saturate(uv." + axis + ")*(size." + axis + "-1.0)-min(floor(saturate(uv." + axis + ")*(size." + axis + "-1.0)),size." + axis + "-2.0),0.0,1.0)";
        string wx = Weight("x"), wy = Weight("y");
        Native(g, "bathymetryBilinear", ShaderValueType.Float,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("d", ShaderValueType.Float4), new("boundary", ShaderValueType.Float)],
            "(" + Finite("uv") + "&&" + Finite("d") + "&&all(d>=0.0)&&all(d<=100000.0)?"
            + "(all(uv>=0.0)&&all(uv<=1.0)||boundary==1.0?(d.x*(1.0-" + wx + ")+d.y*" + wx + ")*(1.0-" + wy + ")"
            + "+(d.z*(1.0-" + wx + ")+d.w*" + wx + ")*" + wy + ":"
            + "(boundary==0.0?0.0:" + Invalid + ")):" + Invalid + ")");
        Native(g, "bathymetryDepthTaps", ShaderValueType.Float4,
            [new("a", ShaderValueType.Float), new("b", ShaderValueType.Float), new("c", ShaderValueType.Float), new("d", ShaderValueType.Float)], "float4(a,b,c,d)");
        var record = g.Call<ShaderFloat4>("bathymetryDepthTaps", Source, ShaderValue.From(taps[0]), ShaderValue.From(taps[1]), ShaderValue.From(taps[2]), ShaderValue.From(taps[3]));
        var depth = g.Call<ShaderFloat>("bathymetryBilinear", Source, ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(record), ShaderValue.From(g.Constant((float)p.Boundary)));
        string du = "((d.y-d.x)*(1.0-" + wy + ")+(d.w-d.z)*" + wy + ")*(size.x-1.0)/extent.x";
        string dv = "((d.z-d.x)*(1.0-" + wx + ")+(d.w-d.y)*" + wx + ")*(size.y-1.0)/extent.y";
        Native(g, "bathymetryGradient", ShaderValueType.Float3,
            [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("d", ShaderValueType.Float4),
             new("extent", ShaderValueType.Float2), new("axisU", ShaderValueType.Float3), new("axisV", ShaderValueType.Float3), new("boundary", ShaderValueType.Float)],
            "(" + Finite("uv") + "&&" + Finite("d") + "&&all(d>=0.0)&&all(d<=100000.0)?"
            + "(all(uv>=0.0)&&all(uv<=1.0)||boundary==1.0?axisU*(uv.x>=0.0&&uv.x<=1.0?" + du + ":0.0)"
            + "+axisV*(uv.y>=0.0&&uv.y<=1.0?" + dv + ":0.0):(boundary==0.0?float3(0):float3(" + Invalid + "))):float3(" + Invalid + "))");
        var gradient = g.Call<ShaderFloat3>("bathymetryGradient", Source, ShaderValue.From(uv), ShaderValue.From(dimensions), ShaderValue.From(record),
            ShaderValue.From(g.Constant(p.Size)), ShaderValue.From(g.Constant(p.AxisU)), ShaderValue.From(g.Constant(p.AxisV)), ShaderValue.From(g.Constant((float)p.Boundary)));
        return new(depth, gradient);
    }

    public static ShaderExpr<ShaderFloat> WaveAttenuation(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> worldPosition, float dryDepth = 0, float fullWaveDepth = 2, string bindingName = "worldBathymetry")
        => WaveAttenuation(shader.Graph, Sample(shader, source, worldPosition, bindingName), dryDepth, fullWaveDepth);

    /// <summary>Smooth visual displacement factor, zero at/below dryDepth and one at/above fullWaveDepth.</summary>
    public static ShaderExpr<ShaderFloat> WaveAttenuation(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> waterDepth,
        float dryDepth = 0, float fullWaveDepth = 2)
    {
        ValidateDepthRange(dryDepth, fullWaveDepth);
        Native(graph, "bathymetryAttenuation", ShaderValueType.Float, [new("d", ShaderValueType.Float), new("lo", ShaderValueType.Float), new("hi", ShaderValueType.Float)],
            "(" + Finite("d") + "&&d>=0.0&&d<=100000.0?pow(saturate((d-lo)/(hi-lo)),2.0)*(3.0-2.0*saturate((d-lo)/(hi-lo))):" + Invalid + ")");
        return graph.Call<ShaderFloat>("bathymetryAttenuation", Source, ShaderValue.From(waterDepth), ShaderValue.From(graph.Constant(dryDepth)), ShaderValue.From(graph.Constant(fullWaveDepth)));
    }

    /// <summary>Scale an author's numerical local displacement. Sample at its anchored rest-world point;
    /// this avoids making shoreline attenuation depend on the displaced surface or the current camera.</summary>
    public static ShaderExpr<ShaderFloat3> AttenuateDisplacement(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> restWorldPosition, ShaderExpr<ShaderFloat3> localDisplacement,
        float dryDepth = 0, float fullWaveDepth = 2, string bindingName = "worldBathymetry")
        => shader.Graph.Scale(localDisplacement, WaveAttenuation(shader, source, restWorldPosition, dryDepth, fullWaveDepth, bindingName));

    /// <summary>Apply a world depth factor to a numerical local surface and both local X/Z derivatives.
    /// restWorldPoint and worldAxisX/Z must describe the same local-to-world transform as restLocalPoint;
    /// defaults are the identity basis. Full product-rule derivatives preserve the coastal normal.
    /// Position remains between rest and the input surface, so input bounds also suffice if they contain rest.</summary>
    public static OceanSurfaceExpressions AttenuateSurface(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> restWorldPoint, OceanSurfaceExpressions surface, ShaderExpr<ShaderFloat3> restLocalPoint,
        float dryDepth = 0, float fullWaveDepth = 2, Vector3? worldAxisX = null, Vector3? worldAxisZ = null,
        string bindingName = "worldBathymetry")
        => AttenuateSurface(Bind(shader, source, bindingName), restWorldPoint, surface, restLocalPoint,
            dryDepth, fullWaveDepth, worldAxisX, worldAxisZ);

    /// <summary>Reuse an existing bathymetry binding when building more than one surface read.</summary>
    public static OceanSurfaceExpressions AttenuateSurface(WorldBathymetryBinding binding, ShaderExpr<ShaderFloat3> restWorldPoint,
        OceanSurfaceExpressions surface, ShaderExpr<ShaderFloat3> restLocalPoint, float dryDepth = 0, float fullWaveDepth = 2,
        Vector3? worldAxisX = null, Vector3? worldAxisZ = null)
    {
        ArgumentNullException.ThrowIfNull(binding); ValidateDepthRange(dryDepth, fullWaveDepth);
        var axisX = worldAxisX ?? Vector3.UnitX; var axisZ = worldAxisZ ?? Vector3.UnitZ;
        static bool Axis(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)
            && v.LengthSquared() is >= 1e-12f and <= 1e12f;
        if (!Axis(axisX) || !Axis(axisZ) || Vector3.Cross(axisX, axisZ).LengthSquared() < 1e-12f)
            throw new RenderContractException("WORLD_BATHYMETRY_WORLD_BASIS");
        var g = binding.Shader.Graph; var sample = SampleWithGradient(binding, restWorldPoint);
        var factor = WaveAttenuation(g, sample.Depth, dryDepth, fullWaveDepth);
        Native(g, "bathymetryAttenuationDerivative", ShaderValueType.Float,
            [new("d", ShaderValueType.Float), new("lo", ShaderValueType.Float), new("hi", ShaderValueType.Float)],
            "(" + Finite("d") + "&&d>=0.0&&d<=100000.0?(d>lo&&d<hi?6.0*((d-lo)/(hi-lo))*(1.0-(d-lo)/(hi-lo))/(hi-lo):0.0):" + Invalid + ")");
        var derivative = g.Call<ShaderFloat>("bathymetryAttenuationDerivative", Source, ShaderValue.From(sample.Depth), ShaderValue.From(g.Constant(dryDepth)), ShaderValue.From(g.Constant(fullWaveDepth)));
        var fx = g.Multiply(derivative, g.Dot(sample.WorldGradient, g.Constant(axisX)));
        var fz = g.Multiply(derivative, g.Dot(sample.WorldGradient, g.Constant(axisZ)));
        var delta = g.Subtract(surface.Position, restLocalPoint); var baseX = g.Constant(Vector3.UnitX); var baseZ = g.Constant(Vector3.UnitZ);
        var position = g.Add(restLocalPoint, g.Scale(delta, factor));
        var tx = g.Add(g.Add(baseX, g.Scale(g.Subtract(surface.TangentX, baseX), factor)), g.Scale(delta, fx));
        var tz = g.Add(g.Add(baseZ, g.Scale(g.Subtract(surface.TangentZ, baseZ), factor)), g.Scale(delta, fz));
        return new(position, tx, tz);
    }

    public static ShaderExpr<ShaderFloat> ShoreFoamSource(RenderShaderBuilder shader, WorldBathymetry source,
        ShaderExpr<ShaderFloat3> worldPosition, float wetDepth = 0, float foamDepth = .5f, string bindingName = "worldBathymetry")
        => ShoreFoamSource(shader.Graph, Sample(shader, source, worldPosition, bindingName), wetDepth, foamDepth);

    /// <summary>Bounded [0,1] world shore source for WaterFoamAuthoring.Build. Dry cells inject zero;
    /// the wet interval (wetDepth, foamDepth) fades from one to zero. No screen-space signal is accumulated.</summary>
    public static ShaderExpr<ShaderFloat> ShoreFoamSource(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> waterDepth,
        float wetDepth = 0, float foamDepth = .5f)
    {
        ValidateDepthRange(wetDepth, foamDepth);
        Native(graph, "bathymetryShoreSource", ShaderValueType.Float, [new("d", ShaderValueType.Float), new("lo", ShaderValueType.Float), new("hi", ShaderValueType.Float)],
            "(" + Finite("d") + "&&d>=0.0&&d<=100000.0?(d>lo?1.0-saturate((d-lo)/(hi-lo)):0.0):" + Invalid + ")");
        return graph.Call<ShaderFloat>("bathymetryShoreSource", Source, ShaderValue.From(waterDepth), ShaderValue.From(graph.Constant(wetDepth)), ShaderValue.From(graph.Constant(foamDepth)));
    }

    public static float EvaluateWaveAttenuation(float waterDepth, float dryDepth = 0, float fullWaveDepth = 2)
    {
        ValidateDepthRange(dryDepth, fullWaveDepth); ValidateDepth(waterDepth);
        float t = Math.Clamp((waterDepth - dryDepth) / (fullWaveDepth - dryDepth), 0, 1); return t * t * (3 - 2 * t);
    }
    public static float EvaluateShoreFoamSource(float waterDepth, float wetDepth = 0, float foamDepth = .5f)
    {
        ValidateDepthRange(wetDepth, foamDepth); ValidateDepth(waterDepth);
        return waterDepth > wetDepth ? 1 - Math.Clamp((waterDepth - wetDepth) / (foamDepth - wetDepth), 0, 1) : 0;
    }
    private static void ValidateDepthRange(float lo, float hi)
    {
        if (!float.IsFinite(lo) || !float.IsFinite(hi) || lo < 0 || hi > WorldBathymetry.MaximumDepth || hi - lo < .0001f)
            throw new RenderContractException("WORLD_BATHYMETRY_DEPTH_RANGE");
    }
    private static void ValidateDepth(float depth)
    { if (!float.IsFinite(depth) || depth is < 0 or > WorldBathymetry.MaximumDepth) throw new RenderContractException("WORLD_BATHYMETRY_DEPTH"); }
}
