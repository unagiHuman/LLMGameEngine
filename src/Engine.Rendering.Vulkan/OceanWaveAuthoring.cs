using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>A fixed local XZ grid. Width/Height count vertices, including both ends of each axis.</summary>
public readonly record struct OceanGridDefinition(int Width, int Height, Vector2 Size, Vector3 Origin)
{
    // Retain an effective target grid across nested factories and later mesh creation. The
    // public authored dimensions and constructor remain unchanged outside an owned policy.
    internal (int Width, int Height)? OwnedLodShape { get; init; }
    internal (int Width, int Height)? OwnedLodSourceShape { get; init; }
    public int VertexCount => checked(Width * Height);
    public RenderBufferExtent BufferExtent => new(checked(Width * 2), Height);
    /// <summary>Two RGBA32Float elements per vertex, matching the 32-byte Position/Normal/UV ABI.</summary>
    public long VertexBufferBytes => checked((long)VertexCount * 32);
    internal void Validate()
    {
        if (Width is < 2 or > 256 || Height is < 2 or > 512 || (long)Width * Height > 65536
            || 6L * (Width - 1) * (Height - 1) > 196608)
            throw new RenderContractException("OCEAN_GRID_SHAPE");
        if (!float.IsFinite(Size.X) || !float.IsFinite(Size.Y) || Size.X is <= 0 or > 100000 || Size.Y is <= 0 or > 100000
            || !float.IsFinite(Origin.X) || !float.IsFinite(Origin.Y) || !float.IsFinite(Origin.Z)
            || MathF.Abs(Origin.X) > 100000 || MathF.Abs(Origin.Y) > 100000 || MathF.Abs(Origin.Z) > 100000)
            throw new RenderContractException("OCEAN_GRID_DOMAIN");
    }
}

/// <summary>One local XZ Gerstner wave. Steepness scales horizontal displacement; Speed multiplies deep-water angular frequency.</summary>
public readonly record struct OceanWave(Vector2 Direction, float Amplitude, float Wavelength,
    float Steepness = .5f, float Speed = 1f, float Phase = 0f);

/// <summary>Immutable C# wave recipe and typed numeric Compute. GPU geometry is render data; it is not authoritative simulation.</summary>
public sealed class OceanWaveShaderDefinition
{
    private readonly OceanWave[] waves;
    public OceanGridDefinition Grid { get; }
    public IReadOnlyList<OceanWave> Waves => Array.AsReadOnly(waves.ToArray());
    public RenderShaderDefinition Shader { get; }
    public RenderShaderParameter<ShaderFloat> Time { get; }
    /// <summary>Conservative local-space envelope across every accepted Time, including all horizontal and vertical displacements.</summary>
    public RenderGeometryBounds Bounds { get; }
    public long VertexBufferBytes => Grid.VertexBufferBytes;
    internal OceanWaveShaderDefinition(OceanGridDefinition grid, OceanWave[] waves, RenderShaderDefinition shader,
        RenderShaderParameter<ShaderFloat> time, RenderGeometryBounds bounds)
    { Grid = grid; this.waves = waves.ToArray(); Shader = shader; Time = time; Bounds = bounds; }

    /// <summary>Change only a numeric Uniform; the ShaderProgram and Cook dependency remain identical.</summary>
    public RenderShaderDefinition WithTime(float seconds)
    { OceanWaveAuthoring.ValidateTime(seconds); return Shader.WithParameter(Time, seconds); }

    /// <summary>Declare the ordinary retained numeric producer and explicit VertexRead consumer before Forward/Deferred.</summary>
    public RenderStorageBuffer Compose(RenderAuthoringComposer composer, string passId, string meshId, string bufferId)
    {
        ArgumentNullException.ThrowIfNull(composer);
        var vertices = composer.Resources.StorageBuffer(bufferId, Grid.BufferExtent,
            RenderBufferUsage.All | RenderBufferUsage.VertexRead, RenderResourceLifetime.Retained, RenderBufferFormat.Rgba32Float);
        OceanGeometryGridLod.RegisterBuffer(vertices, Grid);
        var selected = composer.Resources.ResourceProfile == RenderResourceProfile.DeviceBudget ? Shader.WithSceneDeviceBudget() : Shader;
        composer.Compute(passId, vertices, selected);
        composer.Resources.GeometryVertices(meshId, vertices, Bounds);
        return vertices;
    }

    /// <summary>Fixed indices and a flat initial stream. Wave geometry comes from the declared GPU producer on each Draw.</summary>
    public ForwardMesh CreateGeometry(string id)
    {
        var vertices = new ForwardVertex[Grid.VertexCount];
        for (int z = 0; z < Grid.Height; z++) for (int x = 0; x < Grid.Width; x++)
        {
            var uv = new Vector2((float)x / (Grid.Width - 1), (float)z / (Grid.Height - 1));
            vertices[z * Grid.Width + x] = new(new(Grid.Origin.X + (uv.X - .5f) * Grid.Size.X, Grid.Origin.Y,
                Grid.Origin.Z + (uv.Y - .5f) * Grid.Size.Y), Vector3.UnitY, uv);
        }
        var indices = new uint[(Grid.Width - 1) * (Grid.Height - 1) * 6]; int offset = 0;
        for (int z = 0; z < Grid.Height - 1; z++) for (int x = 0; x < Grid.Width - 1; x++)
        {
            uint a = (uint)(z * Grid.Width + x), b = a + (uint)Grid.Width;
            indices[offset++] = a; indices[offset++] = b; indices[offset++] = a + 1;
            indices[offset++] = a + 1; indices[offset++] = b; indices[offset++] = b + 1;
        }
        byte[] vertexBytes = MemoryMarshal.AsBytes(vertices.AsSpan()).ToArray(), indexBytes = MemoryMarshal.AsBytes(indices.AsSpan()).ToArray();
        var mesh = new ForwardMesh(id, vertices, indices, Convert.ToHexStringLower(SHA256.HashData(vertexBytes.Concat(indexBytes).ToArray())),
            "OceanWaveAuthoring.CreateGeometry"); mesh.Validate(); return mesh;
    }

    /// <summary>Independent double-precision analytic reference at a fixed grid vertex; no readback or simulation feedback.</summary>
    public ForwardVertex EvaluateVertex(int x, int z, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (x < 0 || x >= Grid.Width || z < 0 || z >= Grid.Height) throw new RenderContractException("OCEAN_GRID_VERTEX");
        double u = (double)x / (Grid.Width - 1), v = (double)z / (Grid.Height - 1);
        return Evaluate(u, v, seconds);
    }

    /// <summary>Independent reference at an arbitrary normalized base-grid coordinate, useful for derivative checks.</summary>
    public ForwardVertex Evaluate(Vector2 uv, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_GRID_UV");
        return Evaluate(uv.X, uv.Y, seconds);
    }

    private ForwardVertex Evaluate(double u, double v, float seconds)
    {
        double baseX = Grid.Origin.X + (u - .5) * Grid.Size.X, baseZ = Grid.Origin.Z + (v - .5) * Grid.Size.Y;
        double px = baseX, py = Grid.Origin.Y, pz = baseZ;
        double xx = 1, xy = 0, xz = 0, zx = 0, zy = 0, zz = 1;
        foreach (var wave in waves)
        {
            // The f32 coefficient recipe is identical to the authored constants; accumulation and trigonometry are independent double math.
            double k = OceanWaveAuthoring.WaveNumber(wave), omega = OceanWaveAuthoring.AngularFrequency(wave);
            double phase = k * (wave.Direction.X * baseX + wave.Direction.Y * baseZ) - omega * seconds + wave.Phase;
            double sine = Math.Sin(phase), cosine = Math.Cos(phase), horizontal = wave.Amplitude * wave.Steepness;
            px += horizontal * wave.Direction.X * cosine; py += wave.Amplitude * sine; pz += horizontal * wave.Direction.Y * cosine;
            double horizontalDerivative = horizontal * k * sine, verticalDerivative = wave.Amplitude * k * cosine;
            xx -= horizontalDerivative * wave.Direction.X * wave.Direction.X;
            xy += verticalDerivative * wave.Direction.X; xz -= horizontalDerivative * wave.Direction.X * wave.Direction.Y;
            zx -= horizontalDerivative * wave.Direction.X * wave.Direction.Y;
            zy += verticalDerivative * wave.Direction.Y; zz -= horizontalDerivative * wave.Direction.Y * wave.Direction.Y;
        }
        double nx = zy * xz - zz * xy, ny = zz * xx - zx * xz, nz = zx * xy - zy * xx;
        double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        return new(new((float)px, (float)py, (float)pz), new((float)(nx / length), (float)(ny / length), (float)(nz / length)), new((float)u, (float)v));
    }
}

/// <summary>Reusable bounded Gerstner authoring on ordinary typed C# Shader/Compute/Buffer/Geometry declarations.</summary>
public static class OceanWaveAuthoring
{
    public const int MaximumWaves = 8;
    public const float MaximumTimeSeconds = 86400f;
    public const float MaximumHorizontalSlope = .8f;
    public const float MaximumVerticalSlope = 4f;
    internal static float WaveNumber(OceanWave wave) => 2f * MathF.PI / wave.Wavelength;
    internal static float AngularFrequency(OceanWave wave) => MathF.Sqrt(9.81f * WaveNumber(wave)) * wave.Speed;
    internal static void ValidateTime(float seconds)
    {
        if (!float.IsFinite(seconds) || MathF.Abs(seconds) > MaximumTimeSeconds) throw new RenderContractException("OCEAN_TIME_DOMAIN");
    }

    public static OceanWaveShaderDefinition Build(OceanGridDefinition grid, IReadOnlyList<OceanWave> waves, float initialTime = 0f)
        => BuildCore(grid, waves, initialTime, resolveTargetGrid: true);

    /// <summary>Build a reusable wave recipe for a specific scene profile, before composing its pass.
    /// The returned recipe's WithTime retains exactly the capacity selected here.</summary>
    public static OceanWaveShaderDefinition Build(RenderAuthoringComposer composer, string passId,
        OceanGridDefinition grid, IReadOnlyList<OceanWave> waves, float initialTime = 0f)
    {
        ArgumentNullException.ThrowIfNull(composer);
        return BuildCore(grid, waves, initialTime, resolveTargetGrid: true, composer, passId);
    }

    // FFT/Cascade own separate vertex packers and authored dimensions. Their flat initial
    // mesh must not acquire Wave's target quality without changing the matching producer.
    internal static OceanWaveShaderDefinition BuildUnreduced(OceanGridDefinition grid, IReadOnlyList<OceanWave> waves)
        => BuildCore(grid, waves, 0f, resolveTargetGrid: false);

    private static OceanWaveShaderDefinition BuildCore(OceanGridDefinition grid, IReadOnlyList<OceanWave> waves,
        float initialTime, bool resolveTargetGrid, RenderAuthoringComposer? composer = null, string? passId = null)
    {
        grid.Validate(); ValidateTime(initialTime); ArgumentNullException.ThrowIfNull(waves);
        if (resolveTargetGrid) grid = OceanGeometryGridLod.ResolveGrid(grid);
        if (waves.Count is < 1 or > MaximumWaves) throw new RenderContractException("OCEAN_WAVE_COUNT");
        var owned = waves.ToArray(); double horizontalSlope = 0, verticalSlope = 0, dx = 0, dz = 0, dy = 0;
        for (int i = 0; i < owned.Length; i++)
        {
            var wave = owned[i];
            if (!float.IsFinite(wave.Direction.X) || !float.IsFinite(wave.Direction.Y) || !float.IsFinite(wave.Direction.LengthSquared())
                || wave.Direction.LengthSquared() < 1e-8f || !float.IsFinite(wave.Amplitude) || wave.Amplitude is < 0 or > 10000
                || !float.IsFinite(wave.Wavelength) || wave.Wavelength is < .01f or > 1000000
                || !float.IsFinite(wave.Steepness) || wave.Steepness is < 0 or > 1
                || !float.IsFinite(wave.Speed) || MathF.Abs(wave.Speed) > 10
                || !float.IsFinite(wave.Phase) || MathF.Abs(wave.Phase) > 2f * MathF.PI)
                throw new RenderContractException("OCEAN_WAVE_DOMAIN");
            wave = wave with { Direction = Vector2.Normalize(wave.Direction) }; owned[i] = wave;
            double slope = wave.Amplitude * (double)WaveNumber(wave);
            verticalSlope += slope; horizontalSlope += slope * wave.Steepness;
            dx += Math.Abs(wave.Direction.X) * (double)wave.Amplitude * wave.Steepness;
            dz += Math.Abs(wave.Direction.Y) * (double)wave.Amplitude * wave.Steepness; dy += wave.Amplitude;
        }
        if (horizontalSlope > MaximumHorizontalSlope || verticalSlope > MaximumVerticalSlope)
            throw new RenderContractException("OCEAN_WAVE_SLOPE");
        // Outward padding covers f32 summation/rounding as well as the flat initial stream.
        var envelope = new Vector3((float)(grid.Size.X * .5 + dx), (float)dy, (float)(grid.Size.Y * .5 + dz));
        float padding = 1e-5f * (1f + grid.Origin.Length() + envelope.Length()); envelope += new Vector3(padding);
        var bounds = new RenderGeometryBounds(grid.Origin - envelope, grid.Origin + envelope);
        bounds.Validate();

        var shader = composer is null ? new RenderShaderBuilder(RenderShaderKind.Compute)
            : composer.CreateShaderBuilder(RenderShaderKind.Compute, passId!); var g = shader.Graph;
        var time = shader.Uniform("oceanTime", initialTime); RegisterMath(g);
        var invocation = g.Input<ShaderFloat2>("uv"); var dimensions = g.Constant(new Vector2(grid.Width * 2, grid.Height));
        var uv = g.Call<ShaderFloat2>("oceanGridUv", null, ShaderValue.From(invocation), ShaderValue.From(dimensions));
        var basePosition = g.Call<ShaderFloat3>("oceanBasePosition", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(grid.Size)), ShaderValue.From(g.Constant(grid.Origin)));
        var position = basePosition; var tangentX = g.Constant(Vector3.UnitX); var tangentZ = g.Constant(Vector3.UnitZ);
        foreach (var wave in owned)
        {
            var spectrum = g.Constant(new Vector4(wave.Direction.X, wave.Direction.Y, WaveNumber(wave), AngularFrequency(wave)));
            var shape = g.Constant(new Vector2(wave.Amplitude, wave.Steepness));
            var phase = g.Call<ShaderFloat>("oceanWavePhase", null, ShaderValue.From(basePosition), ShaderValue.From(spectrum), ShaderValue.From(time.Expression), ShaderValue.From(g.Constant(wave.Phase)));
            var trig = g.Call<ShaderFloat2>("oceanSinCos", null, ShaderValue.From(phase));
            position = g.Add(position, g.Call<ShaderFloat3>("oceanDisplacement", null, ShaderValue.From(spectrum), ShaderValue.From(shape), ShaderValue.From(trig)));
            tangentX = g.Add(tangentX, g.Call<ShaderFloat3>("oceanTangentX", null, ShaderValue.From(spectrum), ShaderValue.From(shape), ShaderValue.From(trig)));
            tangentZ = g.Add(tangentZ, g.Call<ShaderFloat3>("oceanTangentZ", null, ShaderValue.From(spectrum), ShaderValue.From(shape), ShaderValue.From(trig)));
        }
        var normal = g.Call<ShaderFloat3>("oceanAnalyticNormal", null, ShaderValue.From(tangentX), ShaderValue.From(tangentZ));
        var first = g.Call<ShaderFloat4>("oceanVertexFirst", null, ShaderValue.From(position), ShaderValue.From(normal));
        var second = g.Call<ShaderFloat4>("oceanVertexSecond", null, ShaderValue.From(normal), ShaderValue.From(uv));
        var element = g.Call<ShaderFloat>("oceanVertexElement", null, ShaderValue.From(invocation), ShaderValue.From(dimensions));
        var definition = shader.Build("oceanVertices", g.Select(g.Less(element, g.Constant(.25f)), first, second));
        definition.FixedRecipeSceneBudget = true;
        return new(grid, owned, definition, time, bounds);
    }

    private static void RegisterMath(ShaderGraphBuilder g)
    {
        void Native(string name, ShaderValueType result, ShaderNativeParameter[] parameters, string expression)
            => g.RegisterNative(new(name, result, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
                { Source = new("<OceanWaveAuthoring>", Symbol: name) });
        Native("oceanGridUv", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)],
            "float2(floor(floor(uv.x*dimensions.x)*0.5)/(dimensions.x*0.5-1.0),floor(uv.y*dimensions.y)/(dimensions.y-1.0))");
        Native("oceanVertexElement", ShaderValueType.Float, [new("uv", ShaderValueType.Float2), new("dimensions", ShaderValueType.Float2)], "frac(floor(uv.x*dimensions.x)*0.5)");
        Native("oceanBasePosition", ShaderValueType.Float3, [new("uv", ShaderValueType.Float2), new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3)],
            "float3(origin.x+(uv.x-0.5)*size.x,origin.y,origin.z+(uv.y-0.5)*size.y)");
        Native("oceanWavePhase", ShaderValueType.Float, [new("position", ShaderValueType.Float3), new("spectrum", ShaderValueType.Float4), new("time", ShaderValueType.Float), new("phase", ShaderValueType.Float)],
            "dot(position.xz,spectrum.xy)*spectrum.z-spectrum.w*time+phase");
        Native("oceanSinCos", ShaderValueType.Float2, [new("phase", ShaderValueType.Float)], "float2(sin(phase),cos(phase))");
        ShaderNativeParameter[] WaveParameters() => [new("spectrum", ShaderValueType.Float4), new("shape", ShaderValueType.Float2), new("trig", ShaderValueType.Float2)];
        Native("oceanDisplacement", ShaderValueType.Float3, WaveParameters(), "float3(spectrum.x*shape.x*shape.y*trig.y,shape.x*trig.x,spectrum.y*shape.x*shape.y*trig.y)");
        Native("oceanTangentX", ShaderValueType.Float3, WaveParameters(), "float3(-shape.x*shape.y*spectrum.z*spectrum.x*spectrum.x*trig.x,shape.x*spectrum.z*spectrum.x*trig.y,-shape.x*shape.y*spectrum.z*spectrum.x*spectrum.y*trig.x)");
        Native("oceanTangentZ", ShaderValueType.Float3, WaveParameters(), "float3(-shape.x*shape.y*spectrum.z*spectrum.x*spectrum.y*trig.x,shape.x*spectrum.z*spectrum.y*trig.y,-shape.x*shape.y*spectrum.z*spectrum.y*spectrum.y*trig.x)");
        Native("oceanAnalyticNormal", ShaderValueType.Float3, [new("tangentX", ShaderValueType.Float3), new("tangentZ", ShaderValueType.Float3)], "normalize(cross(tangentZ,tangentX))");
        Native("oceanVertexFirst", ShaderValueType.Float4, [new("position", ShaderValueType.Float3), new("normal", ShaderValueType.Float3)], "float4(position,normal.x)");
        Native("oceanVertexSecond", ShaderValueType.Float4, [new("normal", ShaderValueType.Float3), new("uv", ShaderValueType.Float2)], "float4(normal.yz,uv)");
    }
}
