using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal enum TidalCoveGeometryDetail { Virtual, Grid }

internal sealed partial class TidalCovePipeline
{
    internal static CameraHeightfieldLatticeTracking ReadGeometryTracking(TidalCoveGeometryGrid grid)
        => Environment.GetEnvironmentVariable("TIDAL_GEOMETRY_TRACKING") switch
        {
            null or "" or "Auto" => grid == TidalCoveGeometryGrid.CameraLod ? CameraHeightfieldLatticeTracking.SmoothCell : CameraHeightfieldLatticeTracking.Snapped,
            "Snapped" => CameraHeightfieldLatticeTracking.Snapped,
            "SmoothCell" when grid != TidalCoveGeometryGrid.Fixed => CameraHeightfieldLatticeTracking.SmoothCell,
            "SmoothCell" => throw new InvalidOperationException("SmoothCell tracking requires a camera lattice."),
            _ => throw new InvalidOperationException("TIDAL_GEOMETRY_TRACKING: Expected Auto, Snapped or SmoothCell.")
        };
    internal const string GeometryDetailEnvironment = "TIDAL_GEOMETRY_DETAIL";
    internal const float GeometryRippleNyquistMargin = 1.25f;

    internal static TidalCoveGeometryDetail ReadGeometryDetail()
    {
        string? selected = Environment.GetEnvironmentVariable(GeometryDetailEnvironment);
        bool continuous = Environment.GetEnvironmentVariable("TIDAL_SURF_PACKET") == "Continuous";
        bool compatible = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Bands
            && ReadCausticSurface() == TidalCoveCausticSurface.Rendered;
        return selected switch
        {
            null or "" or "Auto" => compatible && !continuous ? TidalCoveGeometryDetail.Grid : TidalCoveGeometryDetail.Virtual,
            "Virtual" => TidalCoveGeometryDetail.Virtual,
            "Grid" when continuous => throw new InvalidOperationException("TIDAL_GEOMETRY_DETAIL: Continuous currently requires Virtual fine waves; folded-surface detail transport is not implemented."),
            "Grid" when compatible => TidalCoveGeometryDetail.Grid,
            "Grid" => throw new InvalidOperationException("TIDAL_GEOMETRY_DETAIL: Grid requires TIDAL_FINE_WAVE_QUALITY=Bands and TIDAL_CAUSTIC_SURFACE=Rendered."),
            _ => throw new InvalidOperationException("TIDAL_GEOMETRY_DETAIL: Expected Auto, Virtual or Grid.")
        };
    }

    // A fixed undeformed-grid filter, not a camera footprint or a guarantee about every deformed cell.
    internal static Vector2 GeometryRippleCell => new(TidalCoveScene.WaterGrid.Size.X / (TidalCoveScene.WaterGrid.Width - 1),
        TidalCoveScene.WaterGrid.Size.Y / (TidalCoveScene.WaterGrid.Height - 1));
    internal static float GeometryRippleSigma => MathF.Max(GeometryRippleCell.X, GeometryRippleCell.Y) / MathF.Sqrt(12);

    internal static bool GeometryResolvesWave(Vector4 wave)
    {
        _ = GeometryWaveNumberSquared(wave);
        var cell = GeometryRippleCell;
        return Math.Abs((double)wave.X) * GeometryRippleNyquistMargin <= Math.PI / cell.X
            && Math.Abs((double)wave.Y) * GeometryRippleNyquistMargin <= Math.PI / cell.Y;
    }

    // This gain includes Gaussian amplitude filtering. The shared Shader sampler applies that
    // Gaussian from its explicit footprint, so its geometryOnly branch applies only the mask above.
    internal static float GeometryWaveGain(Vector4 wave)
    {
        double k2 = GeometryWaveNumberSquared(wave);
        return GeometryResolvesWave(wave)
            ? (float)Math.Exp(-.5 * k2 * GeometryRippleSigma * GeometryRippleSigma) : 0;
    }

    private static double GeometryWaveNumberSquared(Vector4 wave)
    {
        double k2 = (double)wave.X * wave.X + (double)wave.Y * wave.Y;
        if (!float.IsFinite(wave.X) || !float.IsFinite(wave.Y) || !float.IsFinite(wave.Z) || !float.IsFinite(wave.W) || k2 <= 0)
            throw new ArgumentOutOfRangeException(nameof(wave));
        return k2;
    }

    // Helpers do not select Grid/Virtual. The complete candidate decides which consumers need them.
    internal static ShaderExpr<ShaderFloat3> SampleGeometryRipple(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> clock)
        => SampleRippleHeightGradient(shader, worldPoint, clock, shader.Graph.Constant(GeometryRippleSigma), geometryOnly: true);

    internal static ShaderExpr<ShaderFloat4> SampleGeometryRippleTemporal(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> worldPoint, ShaderExpr<ShaderFloat> clock)
    {
        var g = shader.Graph; var spectrum = ActiveRippleSpectrum;
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        string phase = legacy ? "(dot(p.xz,wave.xy)-wave.z*time+dot(wave.xy,float2(0.71,0.29)))"
            : "(dot(p.xz,wave.xy)-wave.z*time+phaseOffset)";
        const string amplitude = "(wave.w/max(length(wave.xy),1e-6)*exp(-0.5*dot(wave.xy,wave.xy)*footprint*footprint))";
        ShaderNativeParameter[] parameters = [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("time", ShaderValueType.Float), new("wave", ShaderValueType.Float4), new("footprint", ShaderValueType.Float)];
        if (!legacy) parameters = [.. parameters, new("phaseOffset", ShaderValueType.Float)];
        Native(g, "tidalGeometryRippleTemporal", ShaderValueType.Float4, ShaderSemantic.None, parameters,
            amplitude + "*float4(sin(" + phase + "),wave.xy*cos(" + phase + "),-wave.z*cos(" + phase + "))");
        var result = g.Constant(Vector4.Zero);
        for (int i = 0; i < spectrum.Length; i++)
        {
            var wave = spectrum[i]; if (!GeometryResolvesWave(wave)) continue;
            ShaderValue[] arguments = [ShaderValue.From(worldPoint), ShaderValue.From(clock), ShaderValue.From(g.Constant(wave)),
                ShaderValue.From(g.Constant(GeometryRippleSigma))];
            if (!legacy) arguments = [.. arguments, ShaderValue.From(g.Constant(RipplePhases[i]))];
            result = g.Add(result, g.Call<ShaderFloat4>("tidalGeometryRippleTemporal", null, arguments));
        }
        return result;
    }

    /// <summary>Pack (height, dHeight/dX, dHeight/dZ) with the shore envelope's product rule.
    /// Fixed world footprint and signed triangle terrain gradient; no new Native declaration.</summary>
    internal static ShaderExpr<ShaderFloat3> ApplyGeometryEnvelope(RenderShaderBuilder shader,
        ShaderExpr<ShaderFloat3> packed, ShaderWorldTerrainHeightSample ground)
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(ground);
        var g = shader.Graph;
        var s = g.Saturate(g.Scale(ground.Height, g.Constant(-1f / TidalCoveScene.FullWaveDepth)));
        var oneMinus = g.Subtract(g.Constant(1f), s);
        var envelope = g.Multiply(g.Multiply(s, s), g.Subtract(g.Constant(3f), g.Multiply(g.Constant(2f), s)));
        var derivative = g.Multiply(g.Multiply(s, oneMinus), g.Constant(-6f / TidalCoveScene.FullWaveDepth));
        var height = g.Dot(packed, g.Constant(Vector3.UnitX));
        var slopeX = g.Dot(packed, g.Constant(Vector3.UnitY));
        var slopeZ = g.Dot(packed, g.Constant(Vector3.UnitZ));
        var ax = g.Multiply(derivative, g.Dot(ground.WorldGradient, g.Constant(Vector3.UnitX)));
        var az = g.Multiply(derivative, g.Dot(ground.WorldGradient, g.Constant(Vector3.UnitZ)));
        var filteredHeight = g.Multiply(envelope, height);
        var filteredX = g.Add(g.Multiply(envelope, slopeX), g.Multiply(height, ax));
        var filteredZ = g.Add(g.Multiply(envelope, slopeZ), g.Multiply(height, az));
        return g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), filteredHeight), g.Scale(g.Constant(Vector3.UnitY), filteredX)),
            g.Scale(g.Constant(Vector3.UnitZ), filteredZ));
    }

    internal static int GeometryRippleCount => ActiveRippleSpectrum.Count(GeometryResolvesWave);
    internal static float GeometryRippleHeightBound => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        Math.Abs((double)w.W) * GeometryWaveGain(w) / Math.Sqrt(GeometryWaveNumberSquared(w))));
    // This is the spectral gradient bound before the shore envelope. Terrain adds its separate product-rule term.
    internal static float GeometryRippleSlopeBound => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        Math.Abs((double)w.W) * GeometryWaveGain(w)));
    internal static float GeometryRippleHeightRateBound => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        Math.Abs((double)w.W * w.Z) * GeometryWaveGain(w) / Math.Sqrt(GeometryWaveNumberSquared(w))));
    internal static float GeometryEnvelopeSlopeBound(float maximumTerrainGradient)
    {
        if (!float.IsFinite(maximumTerrainGradient) || maximumTerrainGradient < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumTerrainGradient));
        double bound = GeometryRippleSlopeBound + GeometryRippleHeightBound * (1.5 / TidalCoveScene.FullWaveDepth) * maximumTerrainGradient;
        if (bound >= float.MaxValue) throw new ArgumentOutOfRangeException(nameof(maximumTerrainGradient));
        return MathF.BitIncrement((float)bound);
    }

    private static (WaterCausticsSurfaceSample Surface, float Rate) EvaluateGeometryRippleWithRate(Vector2 worldXZ, float time)
    {
        // Reuse the shared CPU query's finite coordinate, clock and footprint contract.
        _ = EvaluateRippleSurface(worldXZ, time, GeometryRippleSigma);
        bool legacy = ReadFineWaveQuality() == TidalCoveFineWaveQuality.Legacy;
        double h = 0, dx = 0, dz = 0, xx = 0, xz = 0, zz = 0, rate = 0;
        var spectrum = ActiveRippleSpectrum;
        for (int i = 0; i < spectrum.Length; i++)
        {
            var wave = spectrum[i]; double gain = GeometryWaveGain(wave);
            if (gain == 0) continue;
            double amplitude = wave.W * gain / Math.Sqrt(GeometryWaveNumberSquared(wave));
            double phase = (double)worldXZ.X * wave.X + (double)worldXZ.Y * wave.Y - (double)wave.Z * time
                + (legacy ? wave.X * .71 + wave.Y * .29 : RipplePhases[i]);
            double sine = amplitude * Math.Sin(phase), cosine = amplitude * Math.Cos(phase);
            h += sine; dx += cosine * wave.X; dz += cosine * wave.Y; rate -= cosine * wave.Z;
            xx -= sine * wave.X * wave.X; xz -= sine * wave.X * wave.Y; zz -= sine * wave.Y * wave.Y;
        }
        return (new((float)h, new((float)dx, (float)dz), new((float)xx, (float)xz), new((float)xz, (float)zz)), (float)rate);
    }

    internal static WaterCausticsSurfaceSample EvaluateGeometryRipple(Vector2 worldXZ, float time)
        => EvaluateGeometryRippleWithRate(worldXZ, time).Surface;
    internal static float EvaluateGeometryRippleHeightRate(Vector2 worldXZ, float time)
        => EvaluateGeometryRippleWithRate(worldXZ, time).Rate;

    private static (double Value, double First, double Second) GeometryEnvelopeDerivatives(WorldTerrainHeightSample ground)
    {
        if (!float.IsFinite(ground.Height) || !float.IsFinite(ground.WorldGradient.X)
            || !float.IsFinite(ground.WorldGradient.Y) || !float.IsFinite(ground.WorldGradient.Z))
            throw new ArgumentOutOfRangeException(nameof(ground));
        double depth = TidalCoveScene.FullWaveDepth, s = Math.Clamp(-ground.Height / depth, 0, 1);
        bool interior = s > 0 && s < 1;
        return (s * s * (3 - 2 * s), interior ? -6 * s * (1 - s) / depth : 0,
            interior ? 6 * (1 - 2 * s) / (depth * depth) : 0);
    }

    /// <summary>CPU counterpart on a locally affine terrain triangle. Terrain Hessian is zero inside
    /// that triangle; its edge and smoothstep endpoint second derivatives are not globally continuous.</summary>
    internal static WaterCausticsSurfaceSample EvaluateGeometryEnvelope(Vector2 worldXZ, float time, WorldTerrainHeightSample ground)
    {
        var envelope = GeometryEnvelopeDerivatives(ground); var r = EvaluateGeometryRipple(worldXZ, time);
        double gx = ground.WorldGradient.X, gz = ground.WorldGradient.Z;
        double ax = envelope.First * gx, az = envelope.First * gz;
        double xx = envelope.Value * r.DerivativeX.X + 2 * ax * r.Slope.X + r.Height * envelope.Second * gx * gx;
        double xz = envelope.Value * r.DerivativeX.Y + ax * r.Slope.Y + az * r.Slope.X + r.Height * envelope.Second * gx * gz;
        double zz = envelope.Value * r.DerivativeZ.Y + 2 * az * r.Slope.Y + r.Height * envelope.Second * gz * gz;
        return new((float)(envelope.Value * r.Height),
            new((float)(envelope.Value * r.Slope.X + r.Height * ax), (float)(envelope.Value * r.Slope.Y + r.Height * az)),
            new((float)xx, (float)xz), new((float)xz, (float)zz));
    }

    internal static float EvaluateGeometryEnvelopeHeightRate(Vector2 worldXZ, float time, WorldTerrainHeightSample ground)
        => (float)(GeometryEnvelopeDerivatives(ground).Value * EvaluateGeometryRippleHeightRate(worldXZ, time));

    // Same signed residual as the Shader: the requested surface retains its own footprint,
    // and only the Geometry contribution carries the shore envelope. Do not clamp P-A*G.
    internal static WaterCausticsSurfaceSample EvaluateGeometryResidual(Vector2 worldXZ, float time, float footprint,
        WorldTerrainHeightSample ground)
    {
        var requested = EvaluateRippleSurface(worldXZ, time, footprint);
        var represented = EvaluateGeometryEnvelope(worldXZ, time, ground);
        return new(requested.Height - represented.Height, requested.Slope - represented.Slope,
            requested.DerivativeX - represented.DerivativeX, requested.DerivativeZ - represented.DerivativeZ);
    }

    internal static float EvaluateGeometryResidualHeightRate(Vector2 worldXZ, float time, float footprint,
        WorldTerrainHeightSample ground)
        => EvaluateRippleHeightRate(worldXZ, time, footprint) - EvaluateGeometryEnvelopeHeightRate(worldXZ, time, ground);
}

internal sealed partial class TidalCovePipeline
{
    // This sample composes a finite analytic band filter through public typed C#.
    // FFT remains the common 4m band. Actual accepted corner supplies every reader.
    private readonly Dictionary<RenderShaderBuilder, ShaderExpr<ShaderFloat3>> localGeometryCorners = [];
    internal static readonly Vector2 LocalGeometryNearInner = new(4, 3.5f), LocalGeometryNearOuter = new(8, 7);
    internal static readonly Vector2 LocalGeometryMiddleInner = new(8, 7), LocalGeometryMiddleOuter = new(16, 14);
    internal static Vector2 LocalGeometryNearCell => GeometryRippleCell * .5f;

    internal static double LocalGeometryGain(Vector4 wave, Vector2 cell)
    {
        double k2 = GeometryWaveNumberSquared(wave);
        if (Math.Abs((double)wave.X) * GeometryRippleNyquistMargin > Math.PI / cell.X
            || Math.Abs((double)wave.Y) * GeometryRippleNyquistMargin > Math.PI / cell.Y) return 0;
        double sigma = Math.Max(cell.X, cell.Y) / Math.Sqrt(12);
        return Math.Exp(-.5 * k2 * sigma * sigma);
    }

    private ShaderExpr<ShaderFloat3> AcceptedLocalCorner(RenderShaderBuilder b)
    {
        if (localGeometryCorners.TryGetValue(b, out var corner)) return corner;
        if (scene.ContinuousCrest) return b.Graph.Constant(new Vector3(-35, 0, -29.5f), ShaderSemantic.WorldPosition);
        if (cameraLattice is null) throw new InvalidOperationException("Local Geometry filter requires the accepted camera lattice.");
        var record = b.Graph.LoadBufferTexel(b.Buffer("tidalLocalGeometryOrigin", cameraLattice.Geometry.Vertices,
            TextureFilter.Nearest), b.Graph.Constant(Vector2.Zero));
        corner = b.Graph.Components<ShaderFloat3>(record, 0, 1, 2);
        localGeometryCorners.Add(b, corner); return corner;
    }

    private static ShaderExpr<ShaderFloat3> LocalWindow(RenderShaderBuilder b, ShaderExpr<ShaderFloat3> world,
        ShaderExpr<ShaderFloat3> corner, Vector2 inner, Vector2 outer)
    {
        var g = b.Graph;
        (ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative) Axis(Vector3 axis3, float half,
            float inside, float outside)
        {
            var q = g.Subtract(g.Dot(world, g.Constant(axis3)), g.Add(g.Dot(corner, g.Constant(axis3)), g.Constant(half)));
            float reciprocal = 1f / (outside * outside - inside * inside);
            var s = g.Saturate(g.Scale(g.Subtract(g.Constant(outside * outside), g.Multiply(q, q)), g.Constant(reciprocal)));
            var s2 = g.Multiply(s, s); var s3 = g.Multiply(s2, s);
            var value = g.Multiply(s3, g.Add(g.Constant(10f), g.Multiply(s,
                g.Subtract(g.Scale(s, g.Constant(6f)), g.Constant(15f)))));
            var oneMinus = g.Subtract(g.Constant(1f), s);
            var derivative = g.Scale(g.Multiply(g.Multiply(s2, g.Multiply(oneMinus, oneMinus)), q), g.Constant(-60f * reciprocal));
            return (value, derivative);
        }
        var x = Axis(Vector3.UnitX, 32, inner.X, outer.X);
        var z = Axis(Vector3.UnitZ, 28, inner.Y, outer.Y);
        return g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), g.Multiply(x.Value, z.Value)),
            g.Scale(g.Constant(Vector3.UnitY), g.Multiply(x.Derivative, z.Value))),
            g.Scale(g.Constant(Vector3.UnitZ), g.Multiply(x.Value, z.Derivative)));
    }

    private ShaderExpr<ShaderFloat4> SampleLocalGeometryRippleTemporal(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> clock, bool includeRate)
    {
        if (ReadFineWaveQuality() != TidalCoveFineWaveQuality.Bands)
            throw new InvalidOperationException("Local Geometry bands require the Bands spectrum.");
        var g = b.Graph; var corner = AcceptedLocalCorner(b);
        var near = LocalWindow(b, point, corner, LocalGeometryNearInner,
            scene.ContinuousCrest ? new(8, 6.5f) : LocalGeometryNearOuter);
        var middle = LocalWindow(b, point, corner, scene.ContinuousCrest ? new(8, 5) : LocalGeometryMiddleInner,
            scene.ContinuousCrest ? new(12, 6.5f) : LocalGeometryMiddleOuter);
        ShaderNativeParameter[] parameters = [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
            new("time", ShaderValueType.Float), new("wave", ShaderValueType.Float4), new("footprint", ShaderValueType.Float),
            new("phaseOffset", ShaderValueType.Float)];
        const string phase = "(dot(p.xz,wave.xy)-wave.z*time+phaseOffset)";
        const string amplitude = "(wave.w/max(length(wave.xy),1e-6)*exp(-0.5*dot(wave.xy,wave.xy)*footprint*footprint))";
        if (includeRate) Native(g, "tidalGeometryRippleTemporal", ShaderValueType.Float4, ShaderSemantic.None, parameters,
            amplitude + "*float4(sin(" + phase + "),wave.xy*cos(" + phase + "),-wave.z*cos(" + phase + "))");
        else Native(g, "tidalRippleHeightGradient", ShaderValueType.Float3, ShaderSemantic.None, parameters, RippleCode.HeightGradient,
            [ShaderStage.Compute, ShaderStage.Fragment]);
        var result = g.Constant(Vector4.Zero); var spectrum = ActiveRippleSpectrum;
        for (int i = 0; i < spectrum.Length; i++)
        {
            double gn = LocalGeometryGain(spectrum[i], scene.ContinuousCrest ? ContinuousCrestRecipe.NearCell : LocalGeometryNearCell),
                gm = LocalGeometryGain(spectrum[i], GeometryRippleCell);
            if (gn == 0 && gm == 0) continue;
            var coefficient = g.Add(g.Scale(middle, g.Constant((float)gm)), g.Scale(near, g.Constant((float)(gn - gm))));
            ShaderValue[] arguments = [ShaderValue.From(point), ShaderValue.From(clock), ShaderValue.From(g.Constant(spectrum[i])),
                ShaderValue.From(g.Constant(0f)), ShaderValue.From(g.Constant(RipplePhases[i]))];
            var packet = includeRate ? g.Call<ShaderFloat4>("tidalGeometryRippleTemporal", null, arguments)
                : g.Compose(g.Call<ShaderFloat3>("tidalRippleHeightGradient", null, arguments), g.Constant(0f));
            var height = g.Multiply(g.Component(packet, 0), g.Dot(coefficient, g.Constant(Vector3.UnitX)));
            var dx = g.Add(g.Multiply(g.Component(packet, 1), g.Dot(coefficient, g.Constant(Vector3.UnitX))),
                g.Multiply(g.Component(packet, 0), g.Dot(coefficient, g.Constant(Vector3.UnitY))));
            var dz = g.Add(g.Multiply(g.Component(packet, 2), g.Dot(coefficient, g.Constant(Vector3.UnitX))),
                g.Multiply(g.Component(packet, 0), g.Dot(coefficient, g.Constant(Vector3.UnitZ))));
            var rate = g.Multiply(g.Component(packet, 3), g.Dot(coefficient, g.Constant(Vector3.UnitX)));
            var packed = g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), height), g.Scale(g.Constant(Vector3.UnitY), dx)),
                g.Scale(g.Constant(Vector3.UnitZ), dz));
            result = g.Add(result, g.Compose(packed, rate));
        }
        return result;
    }

    private ShaderExpr<ShaderFloat3> SampleRepresentedGeometryRipple(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> clock)
        => scene.GeometryGrid is TidalCoveGeometryGrid.CameraLod or TidalCoveGeometryGrid.CoastalParametric
            ? b.Graph.Components<ShaderFloat3>(SampleLocalGeometryRippleTemporal(b, point, clock, false), 0, 1, 2)
            : SampleGeometryRipple(b, point, clock);
    private ShaderExpr<ShaderFloat4> SampleRepresentedGeometryRippleTemporal(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> point, ShaderExpr<ShaderFloat> clock)
        => scene.GeometryGrid is TidalCoveGeometryGrid.CameraLod or TidalCoveGeometryGrid.CoastalParametric ? SampleLocalGeometryRippleTemporal(b, point, clock, true)
            : SampleGeometryRippleTemporal(b, point, clock);

    private static (double Value, double First, double Second) LocalWindowAxis(double q, double inner, double outer)
    {
        double reciprocal = 1 / (outer * outer - inner * inner), raw = (outer * outer - q * q) * reciprocal;
        if (raw >= 1) return (1, 0, 0);
        if (raw <= 0) return (0, 0, 0);
        double s = raw, ds = -2 * q * reciprocal, dds = -2 * reciprocal;
        double first = 30 * s * s * (1 - s) * (1 - s), second = 60 * s * (1 - s) * (1 - 2 * s);
        return (s * s * s * (10 + s * (-15 + 6 * s)), first * ds, second * ds * ds + first * dds);
    }
    private static (double Value, double X, double Z, double XX, double XZ, double ZZ) LocalWindowCpu(Vector2 world,
        Vector2 corner, Vector2 inner, Vector2 outer)
    {
        var x = LocalWindowAxis((double)world.X - corner.X - 32, inner.X, outer.X);
        var z = LocalWindowAxis((double)world.Y - corner.Y - 28, inner.Y, outer.Y);
        return (x.Value * z.Value, x.First * z.Value, x.Value * z.First, x.Second * z.Value,
            x.First * z.First, x.Value * z.Second);
    }

    private static (WaterCausticsSurfaceSample Surface, float Rate) EvaluateLocalGeometryWithRate(Vector2 world, float time, Vector2 corner)
    {
        if (ReadFineWaveQuality() != TidalCoveFineWaveQuality.Bands)
            throw new InvalidOperationException("Local Geometry bands require the Bands spectrum.");
        _ = EvaluateRippleSurface(world, time);
        if (!float.IsFinite(corner.X) || !float.IsFinite(corner.Y) || corner.X is < -40 or > -24 || corner.Y is < -48 or > -32)
            throw new ArgumentOutOfRangeException(nameof(corner));
        var n = LocalWindowCpu(world, corner, LocalGeometryNearInner, LocalGeometryNearOuter);
        var m = LocalWindowCpu(world, corner, LocalGeometryMiddleInner, LocalGeometryMiddleOuter);
        double height = 0, x = 0, z = 0, xx = 0, xz = 0, zz = 0, rate = 0;
        var spectrum = ActiveRippleSpectrum;
        for (int i = 0; i < spectrum.Length; i++)
        {
            var w = spectrum[i]; double gm = LocalGeometryGain(w, GeometryRippleCell), d = LocalGeometryGain(w, LocalGeometryNearCell) - gm;
            double v = gm * m.Value + d * n.Value, vx = gm * m.X + d * n.X, vz = gm * m.Z + d * n.Z;
            double vxx = gm * m.XX + d * n.XX, vxz = gm * m.XZ + d * n.XZ, vzz = gm * m.ZZ + d * n.ZZ;
            double a = w.W / Math.Sqrt(GeometryWaveNumberSquared(w));
            double phase = (double)world.X * w.X + (double)world.Y * w.Y - (double)w.Z * time + RipplePhases[i];
            double h = a * Math.Sin(phase), c = a * Math.Cos(phase);
            height += v * h; x += v * c * w.X + h * vx; z += v * c * w.Y + h * vz;
            xx += -v * h * w.X * w.X + 2 * vx * c * w.X + h * vxx;
            xz += -v * h * w.X * w.Y + vx * c * w.Y + vz * c * w.X + h * vxz;
            zz += -v * h * w.Y * w.Y + 2 * vz * c * w.Y + h * vzz;
            rate -= v * c * w.Z;
        }
        return (new((float)height, new((float)x, (float)z), new((float)xx, (float)xz), new((float)xz, (float)zz)), (float)rate);
    }
    internal static WaterCausticsSurfaceSample EvaluateLocalGeometryRipple(Vector2 world, float time, Vector2 corner)
        => EvaluateLocalGeometryWithRate(world, time, corner).Surface;
    internal static float EvaluateLocalGeometryRippleHeightRate(Vector2 world, float time, Vector2 corner)
        => EvaluateLocalGeometryWithRate(world, time, corner).Rate;
    internal static WaterCausticsSurfaceSample EvaluateLocalGeometryEnvelope(Vector2 world, float time, Vector2 corner, WorldTerrainHeightSample ground)
    {
        var a = GeometryEnvelopeDerivatives(ground); var r = EvaluateLocalGeometryRipple(world, time, corner);
        double gx = ground.WorldGradient.X, gz = ground.WorldGradient.Z, ax = a.First * gx, az = a.First * gz;
        return new((float)(a.Value * r.Height), new((float)(a.Value * r.Slope.X + r.Height * ax), (float)(a.Value * r.Slope.Y + r.Height * az)),
            new((float)(a.Value * r.DerivativeX.X + 2 * ax * r.Slope.X + r.Height * a.Second * gx * gx),
                (float)(a.Value * r.DerivativeX.Y + ax * r.Slope.Y + az * r.Slope.X + r.Height * a.Second * gx * gz)),
            new((float)(a.Value * r.DerivativeZ.X + ax * r.Slope.Y + az * r.Slope.X + r.Height * a.Second * gx * gz),
                (float)(a.Value * r.DerivativeZ.Y + 2 * az * r.Slope.Y + r.Height * a.Second * gz * gz)));
    }
    internal static WaterCausticsSurfaceSample EvaluateLocalGeometryResidual(Vector2 world, float time, float footprint, Vector2 corner, WorldTerrainHeightSample ground)
    {
        var p = EvaluateRippleSurface(world, time, footprint); var r = EvaluateLocalGeometryEnvelope(world, time, corner, ground);
        return new(p.Height - r.Height, p.Slope - r.Slope, p.DerivativeX - r.DerivativeX, p.DerivativeZ - r.DerivativeZ);
    }
    internal static float LocalGeometryHeightBound => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        Math.Abs((double)w.W) * LocalGeometryGain(w, LocalGeometryNearCell) / Math.Sqrt(GeometryWaveNumberSquared(w))));
    internal static float LocalGeometryRateBound => MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
        Math.Abs((double)w.W * w.Z) * LocalGeometryGain(w, LocalGeometryNearCell) / Math.Sqrt(GeometryWaveNumberSquared(w))));
    internal static float LocalGeometrySlopeBound
    {
        get
        {
            static double WindowBound(Vector2 inner, Vector2 outer)
            {
                double x = 3.75 * outer.X / (outer.X * outer.X - inner.X * inner.X);
                double z = 3.75 * outer.Y / (outer.Y * outer.Y - inner.Y * inner.Y);
                return Math.Sqrt(x * x + z * z);
            }
            double n = WindowBound(LocalGeometryNearInner, LocalGeometryNearOuter), m = WindowBound(LocalGeometryMiddleInner, LocalGeometryMiddleOuter);
            return MathF.BitIncrement((float)ActiveRippleSpectrum.Sum(w =>
            {
                double gn = LocalGeometryGain(w, LocalGeometryNearCell), gm = LocalGeometryGain(w, GeometryRippleCell);
                return Math.Abs((double)w.W) * (gn + (gm * m + Math.Abs(gn - gm) * n) / Math.Sqrt(GeometryWaveNumberSquared(w)));
            }));
        }
    }
}
