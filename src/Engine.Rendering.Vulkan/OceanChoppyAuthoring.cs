using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Independent double-DFT diagnostic at a parametric point. Tangents use periodic central differences on the FFT lattice.
/// HorizontalDisplacement includes the declared Choppiness; Metrics are det(J),Jxx,Jzz,Jxz*Jzx.</summary>
public readonly record struct OceanChoppyEvaluation(ForwardVertex Vertex, Vector2 HorizontalDisplacement,
    Vector3 TangentX, Vector3 TangentZ, Vector4 Metrics)
{
    /// <summary>Raw height before Origin.Y is added, retaining the float precision of the FFT field.</summary>
    public float Height { get; init; }
}

public sealed partial class OceanFftDefinition
{
    public Vector4 EvaluateMetrics(Vector2 uv, float seconds) => EvaluateChoppy(uv, seconds).Metrics;

    /// <summary>Independent double-DFT height before Origin.Y is added. Applies to height-only and choppy recipes;
    /// diagnostics combining bands use this value to avoid subtracting a large rounded world origin.</summary>
    public float EvaluateHeight(Vector2 uv, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_GRID_UV");
        int n = Settings.Resolution; double height = 0;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            int sx = Signed(x, n), sz = Signed(y, n);
            double kx = 2 * Math.PI * sx / Settings.Size.X, kz = 2 * Math.PI * sz / Settings.Size.Y;
            float omega = MathF.Sqrt(9.81f * MathF.Sqrt((float)(kx * kx + kz * kz))) * Settings.TimeScale;
            var phase = Complex.FromPolarCoordinates(1, omega * (double)seconds);
            var h = coefficients[y * n + x] * phase
                + Complex.Conjugate(coefficients[((n - y) % n) * n + (n - x) % n]) * Complex.Conjugate(phase);
            height += (h * Complex.FromPolarCoordinates(1, 2 * Math.PI * (sx * (double)uv.X + sz * (double)uv.Y))).Real;
        }
        return (float)(height * (1d / (n * n)));
    }

    /// <summary>Diagnostic only. Runtime animation uses the public inverse FFT and GPU periodic neighbour reads.</summary>
    public OceanChoppyEvaluation EvaluateChoppy(Vector2 uv, float seconds)
    {
        OceanWaveAuthoring.ValidateTime(seconds);
        if (Settings.Choppiness == 0) throw new RenderContractException("OCEAN_CHOPPY_NOT_CONFIGURED");
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X is < 0 or > 1 || uv.Y is < 0 or > 1)
            throw new RenderContractException("OCEAN_GRID_UV");
        int n = Settings.Resolution;
        (double Height, double X, double Z) Raw(double u, double v)
        {
            double height = 0, displacementX = 0, displacementZ = 0;
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                int sx = Signed(x, n), sz = Signed(y, n);
                double kx = 2 * Math.PI * sx / Settings.Size.X, kz = 2 * Math.PI * sz / Settings.Size.Y;
                double length = Math.Sqrt(kx * kx + kz * kz);
                if (length == 0) continue;
                float omega = MathF.Sqrt(9.81f * MathF.Sqrt((float)(kx * kx + kz * kz))) * Settings.TimeScale;
                var phase = Complex.FromPolarCoordinates(1, omega * (double)seconds);
                var h = coefficients[y * n + x] * phase
                    + Complex.Conjugate(coefficients[((n - y) % n) * n + (n - x) % n]) * Complex.Conjugate(phase);
                var spatial = h * Complex.FromPolarCoordinates(1, 2 * Math.PI * (sx * u + sz * v));
                height += spatial.Real;
                displacementX -= kx / length * spatial.Imaginary;
                displacementZ -= kz / length * spatial.Imaginary;
            }
            double scale = 1d / (n * n);
            return (height * scale, displacementX * scale, displacementZ * scale);
        }
        var center = Raw(uv.X, uv.Y); double step = 1d / n;
        var xp = Raw(uv.X + step, uv.Y); var xm = Raw(uv.X - step, uv.Y);
        var zp = Raw(uv.X, uv.Y + step); var zm = Raw(uv.X, uv.Y - step);
        double dx = n / (2d * Settings.Size.X), dz = n / (2d * Settings.Size.Y), lambda = Settings.Choppiness;
        double ax = 1 + lambda * (xp.X - xm.X) * dx, bx = lambda * (zp.X - zm.X) * dz;
        double az = 1 + lambda * (zp.Z - zm.Z) * dz, bz = lambda * (xp.Z - xm.Z) * dx;
        double hx = (xp.Height - xm.Height) * dx, hz = (zp.Height - zm.Height) * dz;
        double crossX = hz * bz - az * hx, crossY = az * ax - bx * bz, crossZ = bx * hx - hz * ax;
        double lengthSquared = crossX * crossX + crossY * crossY + crossZ * crossZ;
        if (!double.IsFinite(lengthSquared) || lengthSquared <= 1e-12) throw new RenderContractException("OCEAN_CHOPPY_TANGENT");
        double reciprocalLength = 1 / Math.Sqrt(lengthSquared);
        var normal = new Vector3((float)(crossX * reciprocalLength), (float)(crossY * reciprocalLength), (float)(crossZ * reciprocalLength));
        var displacement = new Vector2((float)(lambda * center.X), (float)(lambda * center.Z));
        var vertex = new ForwardVertex(new(Settings.Origin.X + (uv.X - .5f) * Settings.Size.X + displacement.X,
            Settings.Origin.Y + (float)center.Height, Settings.Origin.Z + (uv.Y - .5f) * Settings.Size.Y + displacement.Y), normal, uv);
        return new(vertex, displacement, new((float)ax, (float)hx, (float)bz), new((float)bx, (float)hz, (float)az),
            new((float)crossY, (float)ax, (float)az, (float)(bx * bz))) { Height = (float)center.Height };
    }
}

/// <summary>Pure typed expressions on ordinary resources. One packed inverse transform carries three real fields;
/// no direct-DFT Shader, new resource ABI or hidden native FFT is used.</summary>
internal static class OceanChoppyAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<OceanChoppyAuthoring>");
    private static void Native(ShaderGraphBuilder g, string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression)
        => g.RegisterNative(new(name, type, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
        { Source = Source with { Symbol = name } });

    internal static ShaderExpr<ShaderFloat4> Spectrum(ShaderGraphBuilder g, ShaderExpr<ShaderFloat2> h,
        ShaderExpr<ShaderFloat2> k, ShaderExpr<ShaderFloat2> index, int resolution)
    {
        Native(g, "oceanChoppySpectrum", ShaderValueType.Float4,
            [new("h", ShaderValueType.Float2), new("k", ShaderValueType.Float2), new("index", ShaderValueType.Float2), new("n", ShaderValueType.Float)],
            "(index.x==n*0.5||index.y==n*0.5||(index.x==0.0&&index.y==0.0))?float4(0.0):"
            + "float4(h*(1.0-k.x/max(length(k),1e-20)),-k.y*h.y/max(length(k),1e-20),k.y*h.x/max(length(k),1e-20))");
        return g.Call<ShaderFloat4>("oceanChoppySpectrum", Source, ShaderValue.From(h), ShaderValue.From(k), ShaderValue.From(index), ShaderValue.From(g.Constant((float)resolution)));
    }

    private static (ShaderExpr<ShaderFloat4> Center, ShaderExpr<ShaderFloat3> X, ShaderExpr<ShaderFloat3> Z) Neighborhood(
        RenderShaderBuilder b, RenderStorageBuffer spatial, ShaderExpr<ShaderFloat2> tap, int n, Vector2 size, float choppiness)
    {
        var g = b.Graph; var input = b.Buffer("choppySpatial", spatial, TextureFilter.Nearest, TextureAddress.Repeat);
        Native(g, "oceanChoppyOffset", ShaderValueType.Float2, [new("uv", ShaderValueType.Float2), new("delta", ShaderValueType.Float2)], "uv+delta");
        ShaderExpr<ShaderFloat4> Read(Vector2 offset) => g.Sample(input, g.Call<ShaderFloat2>("oceanChoppyOffset", Source,
            ShaderValue.From(tap), ShaderValue.From(g.Constant(offset))), g.Constant(0f));
        var center = g.Sample(input, tap, g.Constant(0f));
        Native(g, "oceanChoppyDifference", ShaderValueType.Float4,
            [new("plus", ShaderValueType.Float4), new("minus", ShaderValueType.Float4), new("scale", ShaderValueType.Float)], "(plus-minus)*scale");
        var dx = g.Call<ShaderFloat4>("oceanChoppyDifference", Source, ShaderValue.From(Read(new(1f / n, 0))), ShaderValue.From(Read(new(-1f / n, 0))), ShaderValue.From(g.Constant(n / (2f * size.X))));
        var dz = g.Call<ShaderFloat4>("oceanChoppyDifference", Source, ShaderValue.From(Read(new(0, 1f / n))), ShaderValue.From(Read(new(0, -1f / n))), ShaderValue.From(g.Constant(n / (2f * size.Y))));
        Native(g, "oceanChoppyTangentX", ShaderValueType.Float3,
            [new("delta", ShaderValueType.Float4), new("lambda", ShaderValueType.Float)], "float3(1.0+lambda*delta.y,delta.x,lambda*delta.z)");
        Native(g, "oceanChoppyTangentZ", ShaderValueType.Float3,
            [new("delta", ShaderValueType.Float4), new("lambda", ShaderValueType.Float)], "float3(lambda*delta.y,delta.x,1.0+lambda*delta.z)");
        return (center,
            g.Call<ShaderFloat3>("oceanChoppyTangentX", Source, ShaderValue.From(dx), ShaderValue.From(g.Constant(choppiness))),
            g.Call<ShaderFloat3>("oceanChoppyTangentZ", Source, ShaderValue.From(dz), ShaderValue.From(g.Constant(choppiness))));
    }

    internal static RenderShaderDefinition Metrics(RenderStorageBuffer spatial, int n, Vector2 size, float choppiness, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        var values = Neighborhood(b, spatial, g.Input<ShaderFloat2>("uv"), n, size, choppiness);
        Native(g, "oceanChoppyJacobian", ShaderValueType.Float4,
            [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)], "float4(tx.x*tz.z-tz.x*tx.z,tx.x,tz.z,tz.x*tx.z)");
        return b.Build("oceanChoppyMetrics", g.Call<ShaderFloat4>("oceanChoppyJacobian", Source, ShaderValue.From(values.X), ShaderValue.From(values.Z)));
    }

    internal static RenderShaderDefinition Pack(RenderStorageBuffer spatial, OceanGridDefinition grid, int n, float choppiness, RenderAuthoringComposer composer, string passId)
    {
        var b = composer.CreateShaderBuilder(RenderShaderKind.Compute, passId); var g = b.Graph;
        var invocation = g.Input<ShaderFloat2>("uv");
        Native(g, "oceanChoppyGridUv", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("grid", ShaderValueType.Float2)], "float2(floor(floor(uv.x*grid.x*2.0)*0.5)/(grid.x-1.0),floor(uv.y*grid.y)/(grid.y-1.0))");
        var uv = g.Call<ShaderFloat2>("oceanChoppyGridUv", Source, ShaderValue.From(invocation), ShaderValue.From(g.Constant(new Vector2(grid.Width, grid.Height))));
        Native(g, "oceanChoppyKnotTap", ShaderValueType.Float2,
            [new("uv", ShaderValueType.Float2), new("n", ShaderValueType.Float)], "(floor(frac(uv)*n)+0.5)/n");
        var tap = g.Call<ShaderFloat2>("oceanChoppyKnotTap", Source, ShaderValue.From(uv), ShaderValue.From(g.Constant((float)n)));
        var values = Neighborhood(b, spatial, tap, n, grid.Size, choppiness);
        Native(g, "oceanChoppyNormal", ShaderValueType.Float3, [new("tx", ShaderValueType.Float3), new("tz", ShaderValueType.Float3)],
            "dot(cross(tz,tx),cross(tz,tx))>1e-12?normalize(cross(tz,tx)):float3(asfloat(2143289344))");
        var normal = g.Call<ShaderFloat3>("oceanChoppyNormal", Source, ShaderValue.From(values.X), ShaderValue.From(values.Z));
        Native(g, "oceanChoppyVertexPack", ShaderValueType.Float4,
            [new("invocation", ShaderValueType.Float2), new("uv", ShaderValueType.Float2), new("data", ShaderValueType.Float4), new("normal", ShaderValueType.Float3),
                new("size", ShaderValueType.Float2), new("origin", ShaderValueType.Float3), new("width", ShaderValueType.Float), new("lambda", ShaderValueType.Float)],
            "frac(floor(invocation.x*width*2.0)*0.5)<0.25?float4(origin.x+(uv.x-0.5)*size.x+lambda*data.y,origin.y+data.x,origin.z+(uv.y-0.5)*size.y+lambda*data.z,normal.x):float4(normal.yz,uv)");
        return b.Build("oceanChoppyVertices", g.Call<ShaderFloat4>("oceanChoppyVertexPack", Source, ShaderValue.From(invocation), ShaderValue.From(uv),
            ShaderValue.From(values.Center), ShaderValue.From(normal), ShaderValue.From(g.Constant(grid.Size)), ShaderValue.From(g.Constant(grid.Origin)),
            ShaderValue.From(g.Constant((float)grid.Width)), ShaderValue.From(g.Constant(choppiness))));
    }
}
