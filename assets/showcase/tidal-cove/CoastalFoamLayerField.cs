using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Independent current render field in REST metres. RGBA stores density,
/// thickness in metres, pore drainage and optical wet support. The transported
/// material chart supplies motion and mean age; this field owns no History,
/// velocity estimate, water displacement or contact witness.</summary>
internal sealed class CoastalFoamLayerField
{
    internal const string PassId = "coastal-foam-layer-field";
    // c.Compute adds the user- pass prefix. Material Fields bind this ResourceId.
    internal const string FieldId = "coastal-foam-layer";
    internal const string ResourceId = "user-buffer-coastal-foam-layer";
    internal const float MaximumThickness = .030f;
    internal const float OpticalExtinctionPerMetre=220f;
    internal static readonly RenderBufferExtent Extent = new(512, 128);
    internal static readonly Vector2 Origin = new(-11, -1);
    internal static readonly Vector2 Size = new(16, 6);

    private readonly RenderShaderDefinition shader;
    private readonly RenderShaderParameter<ShaderFloat> time;
    private readonly Dictionary<RenderShaderBuilder, ShaderSampled2D> bindings = [];
    internal RenderStorageBuffer Field { get; }

    private static string Finite(string value)
        => "all((asuint(" + value + ")&2139095040)!=2139095040)";

    private static void Native(RenderShaderBuilder b, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression, bool reader = false)
    {
        int depth = 0, openings = 0;
        foreach (char value in expression)
        {
            if (value == '(') { depth++; openings++; }
            else if (value == ')' && --depth < 0)
                throw new InvalidOperationException("COASTAL_FOAM_LAYER_NATIVE_PARENTHESES:" + name);
        }
        if (depth != 0 || openings > 64)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_NATIVE_BOUNDS:" + name);
        ShaderStage[] stages = reader ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute];
        b.Graph.EnsureNative(new(name, type, ShaderSemantic.None, parameters, expression,
            stages, ["float32"])
        { Source = new("<CoastalFoamLayerField>", Symbol: name) });
    }

    internal CoastalFoamLayerField(RenderAuthoringComposer c, WaterCoastMaterialComposition coast,
        FoamDetailTexture detail)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(coast);
        ArgumentNullException.ThrowIfNull(detail);
        Field = c.Resources.StorageBuffer(FieldId, Extent);
        var b = new RenderShaderBuilder(RenderShaderKind.Compute);
        var g = b.Graph;
        ShaderExpr<ShaderFloat> F(float value) => g.Constant(value);
        ShaderExpr<ShaderFloat> Scale(ShaderExpr<ShaderFloat> value, float factor)
            => g.Scale(value, F(factor));
        ShaderExpr<ShaderFloat> Smooth(ShaderExpr<ShaderFloat> value, float start, float end)
        {
            var t = g.Saturate(Scale(g.Subtract(value, F(start)), 1 / (end - start)));
            return g.Multiply(g.Multiply(t, t), g.Subtract(F(3), Scale(t, 2)));
        }
        ShaderExpr<ShaderFloat> Interval(ShaderExpr<ShaderFloat> value,
            ShaderExpr<ShaderFloat> start, float width)
        {
            var t = g.Saturate(Scale(g.Subtract(value, start), 1 / width));
            return g.Multiply(g.Multiply(t, t), g.Subtract(F(3), Scale(t, 2)));
        }

        var uv = g.Input<ShaderFloat2>("uv");
        time = b.HistoryClockUniform("coastalFoamLayerTime", 0);
        // Compute UV names texel centres. Store samples on the inclusive REST
        // node grid; Read below applies the matching half-texel address transform.
        Native(b, "coastalFoamLayerNode", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2)],
            Finite("uv") + "&&all(uv>=0.0)&&all(uv<1.0)?"
            + "float4(floor(uv*float2(512.0,128.0))/float2(511.0,127.0),0.0,0.0):float4(asfloat(2143289344))");
        var node = g.Call<ShaderFloat4>("coastalFoamLayerNode", null, ShaderValue.From(uv));
        var x = g.Add(F(Origin.X), Scale(g.Component(node, 0), Size.X));
        var z = g.Add(F(Origin.Y), Scale(g.Component(node, 1), Size.Y));
        var rest = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldPosition), x),
            g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldPosition), z));
        const string coastBinding = "coastalFoamCoast";
        var material = coast.SampleMaterial(b, rest, coastBinding);
        var record = coast.SampleRecord(b, rest, coastBinding);
        // Over elapsed [0,86400]s, allow bilinear clock roundoff up to four
        // float epsilons. This is not approval of arbitrary clock jumps.
        Native(b, "coastalFoamLayerClock", ShaderValueType.Float,
            [new("clock", ShaderValueType.Float), new("time", ShaderValueType.Float)],
            Finite("clock") + "&&" + Finite("time") + "&&time>=0.0&&time<=86400.0"
            + "&&abs(clock-time)<=max(0.0001,abs(time)*4.76837158e-7)?1.0:asfloat(2143289344)");
        var clockValid = g.Call<ShaderFloat>("coastalFoamLayerClock", null,
            ShaderValue.From(g.Component(record, 1)), ShaderValue.From(time.Expression));
        var texture = b.Texture("coastalFoamDetail", detail.Texture);
        ShaderExpr<ShaderFloat4> Sample(float scale, Vector2 phase)
        {
            // A fixed area LOD bounds frequencies that this 31x47mm grid cannot
            // represent. No moving texture clock or fabricated flow is introduced.
            float footprint = MathF.Max(Size.X / (Extent.Width - 1), Size.Y / (Extent.Height - 1));
            float lod = MathF.Log2(MathF.Max(footprint * detail.Texture.Width / scale, 1));
            return g.Sample(texture, g.Add(g.Scale(material.MaterialCoordinate, F(1 / scale)),
                g.Constant(phase)), F(lod));
        }
        var broad = Sample(1.35f, new(.173f, -.291f));
        var aperture = Sample(1.90f, new(-.317f, .137f));
        var fine = Sample(.72f, new(.419f, .263f));
        // A smooth, nonperiodic macro network in the transported material chart.
        // The small repeated atlas supplies pores, not the extent of the body.
        // Four fixed-cell hashes are C1 interpolated; time is not an input.
        Native(b,"coastalFoamLayerCellHash",ShaderValueType.Float,
            [new("p",ShaderValueType.Float2)],
            "frac(sin(dot(floor(p),float2(127.1,311.7))+7.31)*43758.5453)");
        Native(b,"coastalFoamLayerNetwork",ShaderValueType.Float,
            [new("p",ShaderValueType.Float2),new("v",ShaderValueType.Float4)],
            "lerp(lerp(v.x,v.y,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x)),"
            +"lerp(v.z,v.w,frac(p).x*frac(p).x*(3.0-2.0*frac(p).x)),frac(p).y*frac(p).y*(3.0-2.0*frac(p).y))");
        var networkUv=g.Multiply(material.MaterialCoordinate,g.Constant(new Vector2(1f/1.10f,1f/1.75f)));
        ShaderExpr<ShaderFloat> Hash(Vector2 offset)=>g.Call<ShaderFloat>("coastalFoamLayerCellHash",null,
            ShaderValue.From(g.Add(networkUv,g.Constant(offset))));
        var corners=g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX),Hash(Vector2.Zero)),
            g.Scale(g.Constant(Vector3.UnitY),Hash(Vector2.UnitX))),g.Scale(g.Constant(Vector3.UnitZ),Hash(Vector2.UnitY))),Hash(Vector2.One));
        var network=g.Call<ShaderFloat>("coastalFoamLayerNetwork",null,ShaderValue.From(networkUv),ShaderValue.From(corners));
        var patch = g.Saturate(g.Add(Scale(g.Component(broad,0),.28f),Scale(network,.72f)));
        var pore = g.Saturate(g.Component(fine, 1));
        var hole = g.Saturate(g.Component(aperture, 2));
        var relief = g.Saturate(g.Component(fine, 3));
        var drainAge = Smooth(material.Age, .35f, 4.80f);
        var envelope = g.Multiply(material.Coverage,Smooth(material.Coverage, .015f, .14f));
        // The finite authoring rectangle has a C1 thin edge too. Otherwise a
        // positive boundary texel would turn outside-domain zero into a cut wall.
        var edgeX = g.Min(g.Subtract(x, F(Origin.X)), g.Subtract(F(Origin.X + Size.X), x));
        var edgeZ = g.Min(g.Subtract(z, F(Origin.Y)), g.Subtract(F(Origin.Y + Size.Y), z));
        // A bounded layer is not a painted rectangle. Its cutoff recedes through
        // a broad, transported patch-dependent thin band; the same band reduces
        // both height and optical wet support before any fragment cutout.
        var edgeWidth=g.Add(F(.55f),Scale(g.Subtract(F(1),patch),.90f));
        var edgeT=g.Saturate(g.Divide(edgeZ,edgeWidth));
        var edgeKeep=g.Multiply(g.Multiply(edgeT,edgeT),g.Subtract(F(3),Scale(edgeT,2)));
        envelope = g.Multiply(envelope, g.Multiply(Smooth(edgeX, 0, .60f),edgeKeep));
        var patchThreshold = g.Add(F(.53f), Scale(drainAge, .13f));
        var patchKeep = Interval(patch, patchThreshold, .18f);
        // B is distance from the authored openings: lower values are holes.
        // Raising its threshold expands drainage; G remains pore attenuation.
        var holeThreshold = g.Add(F(.15f), g.Add(Scale(drainAge, .28f),
            Scale(g.Subtract(F(1), patch), .08f)));
        var holeKeep = Interval(hole, holeThreshold, .075f);
        var poreThreshold = g.Add(F(.56f), Scale(drainAge, .12f));
        var poreKeep = Interval(pore, poreThreshold, .12f);
        var poreSupport = g.Multiply(holeKeep, poreKeep);
        var density = g.Saturate(g.Multiply(g.Multiply(envelope, patchKeep),
            g.Multiply(poreSupport, g.Subtract(F(1), Scale(drainAge, .42f)))));
        // Fine atlas A is nearly constant inside a dense patch, while its pore
        // wall height loses support through the same G attenuation in density.
        // Give thickness its own nonperiodic, C1 macro relief in the existing
        // transported chart. The dominant .72/.96m cells span several vertices
        // of the near water grid; the smaller .36/.52m band has low weight.
        // Reuse the existing hash/network Native definitions, with no clock,
        // velocity, resource or new support. Density/drainage/wet stay unchanged.
        ShaderExpr<ShaderFloat> HeightNetwork(Vector2 inverseScale, Vector2 phase)
        {
            var p = g.Add(g.Multiply(material.MaterialCoordinate, g.Constant(inverseScale)),
                g.Constant(phase));
            ShaderExpr<ShaderFloat> Corner(Vector2 offset)
                => g.Call<ShaderFloat>("coastalFoamLayerCellHash", null,
                    ShaderValue.From(g.Add(p, g.Constant(offset))));
            var values = g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), Corner(Vector2.Zero)),
                g.Scale(g.Constant(Vector3.UnitY), Corner(Vector2.UnitX))),
                g.Scale(g.Constant(Vector3.UnitZ), Corner(Vector2.UnitY))), Corner(Vector2.One));
            return g.Call<ShaderFloat>("coastalFoamLayerNetwork", null,
                ShaderValue.From(p), ShaderValue.From(values));
        }
        var heightBroad = HeightNetwork(new(1f / .72f, 1f / .96f), new(1.731f, -2.417f));
        var heightMiddle = HeightNetwork(new(1f / .36f, 1f / .52f), new(-3.113f, 4.291f));
        var macroRelief = Smooth(g.Saturate(g.Add(Scale(heightBroad, .78f),
            Scale(heightMiddle, .22f))), .12f, .88f);
        var thicknessRelief = g.Saturate(g.Add(Scale(macroRelief, .90f), Scale(relief, .10f)));
        // Density squared makes a thin edge before a cell retires; an open pore
        // has exactly zero body thickness and wet support, with no height floor.
        // A convex bounded relief keeps the 6..30mm pre-density thickness and
        // feeds the same stored H to Geometry, Material and optical opacity.
        var thickness = g.Multiply(g.Multiply(density, density),
            g.Multiply(g.Add(F(.006f), Scale(thicknessRelief, .024f)),
                g.Subtract(F(1), Scale(drainAge, .55f))));
        var drainage = g.Subtract(F(1), poreSupport);
        var wet = g.Multiply(density, g.Add(F(.25f),
            Scale(g.Saturate(g.Component(record, 2)), .75f)));
        var value = g.Compose(g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), density),
            g.Scale(g.Constant(Vector3.UnitY), thickness)),
            g.Scale(g.Constant(Vector3.UnitZ), drainage)), wet);
        g.ReuseComputeConstantProofs();
        shader = b.Build("coastalFoamLayerField", g.Scale(value, clockValid));
        c.Compute(PassId, Field, shader);
    }

    /// <summary>Read the same REST node field. Finite positions outside the
    /// rectangle return zero; nonfinite coordinates or corrupt records reject.
    /// Linear interpolation is common to Geometry and optical consumers.</summary>
    internal ShaderExpr<ShaderFloat4> Read(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> restWorldPosition)
    {
        ArgumentNullException.ThrowIfNull(b);
        if (b.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Material)
            || restWorldPosition.Semantic is not (ShaderSemantic.None or ShaderSemantic.WorldPosition))
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_REST_SHADER_REQUIRED");
        var g = b.Graph;
        ShaderExpr<ShaderFloat> F(float value) => g.Constant(value);
        var x = g.Scale(g.Subtract(g.Dot(restWorldPosition, g.Constant(Vector3.UnitX)), F(Origin.X)), F(1 / Size.X));
        var z = g.Scale(g.Subtract(g.Dot(restWorldPosition, g.Constant(Vector3.UnitZ)), F(Origin.Y)), F(1 / Size.Y));
        var uv = g.Add(g.Scale(g.Constant(Vector2.UnitX), x), g.Scale(g.Constant(Vector2.UnitY), z));
        Native(b, "coastalFoamLayerCellOrValue", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), new("value", ShaderValueType.Float4), new("operation", ShaderValueType.Float)],
            "operation==0.0?(" + Finite("uv") + "?"
            + "float4((clamp(uv,float2(0.0),float2(1.0))*float2(511.0,127.0)+float2(0.5))/float2(512.0,128.0),"
            + "all(uv>=0.0)&&all(uv<=1.0)?1.0:0.0,0.0):float4(0.5,0.5,0.0,0.0)):"
            + "(" + Finite("uv") + "&&" + Finite("value")
            + "&&value.x>=0.0&&value.x<=1.0&&value.y>=0.0&&value.y<=0.030001"
            + "&&value.z>=0.0&&value.z<=1.0&&value.w>=0.0&&value.w<=1.0"
            + "&&(value.x!=0.0||(value.y==0.0&&value.w==0.0))?"
            + "(all(uv>=0.0)&&all(uv<=1.0)?value:float4(0.0)):float4(asfloat(2143289344)))", reader: true);
        var zero = g.Constant(Vector4.Zero);
        var address = g.Call<ShaderFloat4>("coastalFoamLayerCellOrValue", null,
            ShaderValue.From(uv), ShaderValue.From(zero), ShaderValue.From(F(0)));
        if (!bindings.TryGetValue(b, out var buffer))
        {
            buffer = b.Buffer("coastalFoamLayer", Field, TextureFilter.Linear, TextureAddress.Clamp);
            bindings.Add(b, buffer);
        }
        ShaderExpr<ShaderFloat4> sampled;
        if (b.Kind == RenderShaderKind.Compute)
            sampled = g.When(g.Less(F(.5f), g.Component(address, 2)), zero,
                () => g.Sample(buffer, g.Components<ShaderFloat2>(address, 0, 1), F(0)));
        else
        {
            // Components and When are Compute-only. The reader's safe address
            // permits an eager Fragment sample; its final operation returns
            // outside zero and still rejects nonfinite original coordinates.
            var rgb = g.Rgb(address);
            var safeUv = g.Add(g.Scale(g.Constant(Vector2.UnitX), g.Dot(rgb, g.Constant(Vector3.UnitX))),
                g.Scale(g.Constant(Vector2.UnitY), g.Dot(rgb, g.Constant(Vector3.UnitY))));
            sampled = g.Sample(buffer, safeUv, F(0));
        }
        return g.Call<ShaderFloat4>("coastalFoamLayerCellOrValue", null,
            ShaderValue.From(uv), ShaderValue.From(sampled), ShaderValue.From(F(1)));
    }

    internal IEnumerable<RenderLiveParameterUpdate> Parameters(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0 || elapsed > 86400)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        yield return new("user-" + PassId, shader.WithParameter(time, elapsed));
    }

    // Display optical depth, not gas-volume conservation: every consumer uses
    // this same density * metre thickness. Density alone is not opaque foam.
    internal ShaderExpr<ShaderFloat> OpticalOpacity(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> record)
    {
        Native(b,"coastalFoamLayerOpticalOpacity",ShaderValueType.Float,
            [new("v",ShaderValueType.Float4)],
            Finite("v")+"&&v.x>=0.0&&v.x<=1.0&&v.y>=0.0&&v.y<=0.030001?"
            +"1.0-exp(-220.0*v.x*v.y):asfloat(2143289344)",reader:true);
        return b.Graph.Call<ShaderFloat>("coastalFoamLayerOpticalOpacity",null,ShaderValue.From(record));
    }
}
