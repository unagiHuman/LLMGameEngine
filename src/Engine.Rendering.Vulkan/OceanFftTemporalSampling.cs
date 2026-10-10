using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Explicit periodic reconstruction of the two-slot temporal FFT atlas. Integer knots wrap
/// inside each individual N by N slot; whole-atlas repeat or linear addressing is never used.</summary>
public static class OceanFftTemporalSampling
{
    private const string Invalid = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<OceanFftTemporalSampling>");
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private sealed record FieldBinding(RenderStorageBuffer Field, ShaderSampled2D Resource);
    // Inverse iterations share one declaration per explicit prefix. Weak owner keys do not retain
    // completed authoring graphs; the ordinary graph itself remains a single-owner build-time object.
    private static readonly ConditionalWeakTable<RenderShaderBuilder, Dictionary<string, FieldBinding>> Bindings = new();
    private static ShaderSampled2D Bind(RenderShaderBuilder shader, RenderStorageBuffer field, string prefix)
    {
        var bindings = Bindings.GetOrCreateValue(shader);
        if (bindings.TryGetValue(prefix, out var existing))
        {
            if (!ReferenceEquals(existing.Field, field)) throw new RenderContractException("OCEAN_FFT_TEMPORAL_BINDING_CONFLICT");
            return existing.Resource;
        }
        var resource = shader.Buffer(prefix + "Spatial", field, TextureFilter.Nearest, TextureAddress.Clamp);
        bindings.Add(prefix, new(field, resource)); return resource;
    }

    private sealed class SamplingContext
    {
        private readonly ShaderExpr<ShaderFloat2> uv;
        private readonly ShaderSampled2D input;
        private readonly string prefix;
        private readonly OceanFftSettings settings;
        private readonly ShaderExpr<ShaderFloat> lambda;
        internal ShaderGraphBuilder Graph { get; }
        internal int Resolution => settings.Resolution;
        internal Vector2 Size => settings.Size;
        internal bool Choppy => settings.Choppiness != 0;

        internal SamplingContext(OceanFftTemporalFieldComposition field, RenderShaderBuilder shader,
            ShaderExpr<ShaderFloat2> paramUv, string bindingPrefix)
        {
            ArgumentNullException.ThrowIfNull(field); OceanSurfaceAuthoring.RequireCompute(shader);
            OceanSurfaceAuthoring.RequireExpression(shader, paramUv, ShaderSemantic.None);
            if (bindingPrefix is not { Length: > 0 and <= 24 } || !(char.IsAsciiLetter(bindingPrefix[0]) || bindingPrefix[0] == '_')
                || !bindingPrefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                throw new RenderContractException("OCEAN_SURFACE_BINDING_PREFIX");
            settings = field.Recipe.Settings; int n = settings.Resolution;
            if (field.SpatialBuffer.Format != RenderBufferFormat.Rgba32Float
                || field.SpatialBuffer.Extent != new RenderBufferExtent(2 * n, n)
                || field.SpatialBuffer.Lifetime != RenderResourceLifetime.Retained)
                throw new RenderContractException("OCEAN_FFT_TEMPORAL_BUFFER_LAYOUT");
            Graph = shader.Graph; uv = paramUv; prefix = "oceanTemporal_" + bindingPrefix + "_";
            input = Bind(shader, field.SpatialBuffer, bindingPrefix); lambda = Graph.Constant(settings.Choppiness);
            Native("meta", ShaderValueType.Float4,
                [new("uv", ShaderValueType.Float2), new("offset", ShaderValueType.Float2), new("slot", ShaderValueType.Float), new("n", ShaderValueType.Float)],
                "(" + Finite("uv") + "?float4(frac((floor(frac(uv.x)*n)+offset.x)/n)*n+slot*n,"
                + "frac((floor(frac(uv.y)*n)+offset.y)/n)*n,frac(frac(uv)*n)):float4(" + Invalid + "))");
            Native("position", ShaderValueType.Float3,
                [new("uv", ShaderValueType.Float2), new("v", ShaderValueType.Float4), new("origin", ShaderValueType.Float3), new("size", ShaderValueType.Float2), new("lambda", ShaderValueType.Float)],
                "(" + Finite("uv") + "&&" + Finite("v") + "?origin+float3((uv.x-0.5)*size.x"
                + (Choppy ? "+lambda*v.y" : "") + ",v.x,(uv.y-0.5)*size.y" + (Choppy ? "+lambda*v.z" : "") + "):float3(" + Invalid + "))");
        }

        private void Native(string suffix, ShaderValueType result, ShaderNativeParameter[] parameters, string expression)
            => Graph.EnsureNative(new(prefix + suffix, result, ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"])
            { Source = Source with { Symbol = prefix + suffix } });
        private ShaderExpr<ShaderFloat4> Meta(int slot, Vector2 offset)
            => Graph.Call<ShaderFloat4>(prefix + "meta", Source, ShaderValue.From(uv), ShaderValue.From(Graph.Constant(offset)),
                ShaderValue.From(Graph.Constant((float)slot)), ShaderValue.From(Graph.Constant((float)Resolution)));
        private ShaderExpr<ShaderFloat4> Read(ShaderExpr<ShaderFloat4> meta)
            => Graph.LoadBufferTexel(input, Graph.Components<ShaderFloat2>(meta, 0, 1), Source);
        internal ShaderExpr<ShaderFloat4>[] ReadPatch(int slot)
            => [Read(Meta(slot, Vector2.Zero)), Read(Meta(slot, Vector2.UnitX)), Read(Meta(slot, Vector2.UnitY)), Read(Meta(slot, Vector2.One))];
        internal (ShaderExpr<ShaderFloat4>[] Taps, ShaderExpr<ShaderFloat> X, ShaderExpr<ShaderFloat> Z) CurrentPatch()
        {
            var meta = Meta(0, Vector2.Zero);
            return ([Read(meta), Read(Meta(0, Vector2.UnitX)), Read(Meta(0, Vector2.UnitY)), Read(Meta(0, Vector2.One))],
                Graph.Component(meta, 2), Graph.Component(meta, 3));
        }
        internal ShaderExpr<ShaderFloat4> Interpolate(ShaderExpr<ShaderFloat4>[] taps,
            ShaderExpr<ShaderFloat> x, ShaderExpr<ShaderFloat> z)
            => Graph.Lerp(Graph.Lerp(taps[0], taps[1], x), Graph.Lerp(taps[2], taps[3], x), z);
        internal ShaderExpr<ShaderFloat3> Position(ShaderExpr<ShaderFloat4> data)
            => Graph.Call<ShaderFloat3>(prefix + "position", Source, ShaderValue.From(uv), ShaderValue.From(data),
                ShaderValue.From(Graph.Constant(settings.Origin)), ShaderValue.From(Graph.Constant(settings.Size)), ShaderValue.From(lambda));
        internal ShaderExpr<ShaderFloat3> Tangent(ShaderExpr<ShaderFloat4> difference, Vector3 basis)
        {
            Native("tangent", ShaderValueType.Float3,
                [new("v", ShaderValueType.Float4), new("axis", ShaderValueType.Float3), new("lambda", ShaderValueType.Float)],
                "(" + Finite("v") + "?float3(axis.x" + (Choppy ? "+lambda*v.y" : "")
                + ",v.x,axis.z" + (Choppy ? "+lambda*v.z" : "") + "):float3(" + Invalid + "))");
            return Graph.Call<ShaderFloat3>(prefix + "tangent", Source, ShaderValue.From(difference),
                ShaderValue.From(Graph.Constant(basis)), ShaderValue.From(lambda));
        }
    }

    /// <summary>Current Position only, with four current-slot knots and the same bilinear reconstruction
    /// as SampleTemporalSurface. Bounded inverse iterations share two Native declarations and one
    /// Binding per same-shader/same-prefix; another field under that prefix is rejected. No derivative
    /// slot or tangent is read. The ordinary typed Lerp operations retain built-in finite validation.</summary>
    public static ShaderExpr<ShaderFloat3> SampleParameterPosition(this OceanFftTemporalFieldComposition field,
        RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> paramUv, string bindingPrefix = "fftTemporal")
    {
        var context = new SamplingContext(field, shader, paramUv, bindingPrefix);
        var patch = context.CurrentPatch();
        return context.Position(context.Interpolate(patch.Taps, patch.X, patch.Z));
    }

    /// <summary>Return Position, exact derivatives of the same bilinear Position and dPosition/dTime
    /// at fixed periodic parameter UV. A lattice knot selects the right/upper cell's one-sided spatial
    /// derivative. Unlike legacy SampleSurface, central-difference tangents are not substituted for
    /// derivatives of this reconstruction. Both slots use the same completed clock. This is rendering
    /// data, not physical water-particle velocity. Three Native declarations and one Buffer binding
    /// suffice; interpolation, finite-checked differences and rate packing use ordinary typed operations.</summary>
    public static OceanSurfaceTemporalExpressions SampleTemporalSurface(this OceanFftTemporalFieldComposition field,
        RenderShaderBuilder shader, ShaderExpr<ShaderFloat2> paramUv, string bindingPrefix = "fftTemporal")
    {
        var context = new SamplingContext(field, shader, paramUv, bindingPrefix); var g = context.Graph;
        var patch = context.CurrentPatch(); var p = patch.Taps;
        var data = context.Interpolate(p, patch.X, patch.Z);
        var rateData = context.Interpolate(context.ReadPatch(1), patch.X, patch.Z);
        var dx = g.Scale(g.Lerp(g.Subtract(p[1], p[0]), g.Subtract(p[3], p[2]), patch.Z), g.Constant(context.Resolution / context.Size.X));
        var dz = g.Scale(g.Lerp(g.Subtract(p[2], p[0]), g.Subtract(p[3], p[1]), patch.X), g.Constant(context.Resolution / context.Size.Y));
        var rate = context.Choppy
            ? g.Multiply(g.Components<ShaderFloat3>(rateData, 1, 0, 2), g.Constant(new Vector3(field.Recipe.Settings.Choppiness, 1f, field.Recipe.Settings.Choppiness)))
            : g.Scale(g.Constant(Vector3.UnitY), g.Component(rateData, 0));
        return new(new(context.Position(data), context.Tangent(dx, Vector3.UnitX), context.Tangent(dz, Vector3.UnitZ)), rate);
    }
}
