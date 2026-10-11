using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Static coastal cumulus density shared by the view, reflected rays and solar lighting LUT.</summary>
internal static class AtmosphereAppearance
{
    internal static readonly Vector3 CloudShapeMinimum = new(-80,16,-180), CloudShapeMaximum = new(80,56,-20);
    // Immutable normalized shape, independent of the integration/LUT box.
    private static readonly (Vector3 Center, Vector3 Radius)[] CloudPuffs =
    [
        (new(.32f,.31f,.56f),new(.125f,.270f,.120f)),
        (new(.30f,.46f,.55f),new(.105f,.290f,.105f)),
        (new(.35f,.60f,.52f),new(.095f,.280f,.100f)),
        (new(.73f,.31f,.36f),new(.130f,.270f,.120f)),
        (new(.70f,.48f,.35f),new(.110f,.290f,.105f)),
        (new(.75f,.64f,.33f),new(.100f,.280f,.100f)),
        (new(.52f,.31f,.14f),new(.130f,.260f,.110f)),
        (new(.48f,.47f,.145f),new(.110f,.285f,.100f)),
        (new(.55f,.61f,.13f),new(.105f,.280f,.100f))
    ];
    internal static VolumetricCloudParameters TightCloudMedium(VolumetricCloudParameters medium)
    {
        var size=CloudShapeMaximum-CloudShapeMinimum;
        var lo=CloudShapeMaximum; var hi=CloudShapeMinimum;
        foreach(var puff in CloudPuffs)
        {
            var center=CloudShapeMinimum+size*puff.Center; var radius=size*puff.Radius;
            lo=Vector3.Min(lo,center-radius); hi=Vector3.Max(hi,center+radius);
        }
        // Small conservative margin around the ellipsoid support. Empty original
        // box space is omitted; authoring coordinates and all puffs stay fixed.
        return medium with { LayerMinimum=lo-new Vector3(.05f), LayerMaximum=hi+new Vector3(.05f) };
    }
    /// <summary>Explicit daytime lookdev of the physical sky's HDR radiance, before display and IBL.
    /// Preserve angular luminance before the declared gain; retain the physical ground hemisphere
    /// and a smooth horizon transition. This is an artistic chromaticity choice, not extra scattering.</summary>
    internal static TextureCubeAsset ClearDayRadiance(TextureCubeAsset physical, float blueWeight, float gain)
    {
        var luminanceWeights = new Vector3(.2126f, .7152f, .0722f);
        var blueChromaticity = new Vector3(.025f, .18f, 1f);
        blueChromaticity /= Vector3.Dot(blueChromaticity, luminanceWeights);
        var faces = new float[6][];
        for (int face = 0; face < 6; face++)
        {
            var values = faces[face] = physical.CopyFace(face);
            for (int y = 0; y < physical.Size; y++) for (int x = 0; x < physical.Size; x++)
            {
                var direction = Cube.Direction((CubeFace)face, 2f * (x + .5f) / physical.Size - 1,
                    2f * (y + .5f) / physical.Size - 1);
                float heightFade = Math.Clamp(direction.Y / .12f, 0f, 1f);
                heightFade *= heightFade * (3f - 2f * heightFade);
                int i = (y * physical.Size + x) * 4;
                var raw = new Vector3(values[i], values[i + 1], values[i + 2]);
                var blue = blueChromaticity * Vector3.Dot(raw, luminanceWeights);
                var radiance = Vector3.Lerp(raw, blue, blueWeight * heightFade) * (1f + (gain - 1f) * heightFade);
                values[i] = radiance.X; values[i + 1] = radiance.Y; values[i + 2] = radiance.Z;
            }
        }
        return new(physical.Size, faces);
    }

    /// <summary>Solid-angle weighted mean of the same owned Sky cube, with its solar disk excluded.
    /// Used as an explicitly unoccluded isotropic incident-light approximation, not cloud multiple scattering.</summary>
    internal static Vector3 MeanSkyRadiance(TextureCubeAsset sky)
    {
        Vector3 sum = Vector3.Zero; double weightSum = 0;
        for (int face = 0; face < 6; face++) for (int y = 0; y < sky.Size; y++) for (int x = 0; x < sky.Size; x++)
        {
            float u = 2f * (x + .5f) / sky.Size - 1, v = 2f * (y + .5f) / sky.Size - 1;
            float weight = 1f / MathF.Pow(1 + u * u + v * v, 1.5f);
            var sample = sky.Sample(Cube.Direction((CubeFace)face, u, v));
            sum += new Vector3(sample.X, sample.Y, sample.Z) * weight; weightSum += weight;
        }
        return sum / (float)weightSum;
    }
    /// <summary>
    /// Keep the returned factory reference for every consumer of one lighting LUT. Its box is an immutable
    /// snapshot; changing the density or box requires reauthoring the complete cloud candidate.
    /// Coverage, extinction, solar energy and phase remain the existing transport recipe's responsibility.
    /// </summary>
    internal static VolumetricCloudDensityFactory CreateDensity(VolumetricCloudParameters medium, bool cumulus = false)
    {
        ArgumentNullException.ThrowIfNull(medium);
        medium.Validate();
        Vector3 minimum = cumulus ? CloudShapeMinimum : medium.LayerMinimum;
        Vector3 maximum = cumulus ? CloudShapeMaximum : medium.LayerMaximum;
        var graphs = new ConditionalWeakTable<ShaderGraphBuilder, DensityGraph>();
        return shader => graphs.GetValue(shader.Graph, graph => new(graph, minimum, maximum, cumulus)).Sample;
    }

    private sealed class DensityGraph
    {
        private readonly ShaderGraphBuilder graph;
        private readonly (ShaderExpr<ShaderFloat> Frequency, ShaderExpr<ShaderFloat3> Offset)[] lattices;
        private readonly (ShaderExpr<ShaderFloat3> Center, ShaderExpr<ShaderFloat3> InverseRadius)[] lobes;
        private readonly ShaderExpr<ShaderFloat> lowerSlice, upperSlice;

        internal DensityGraph(ShaderGraphBuilder graph, Vector3 minimum, Vector3 maximum, bool cumulus)
        {
            this.graph = graph;
            // Four corners of one z plane are hashed together. Fuse seed and hash declarations to keep
            // room for an explicit lobe function in the existing four-function density budget.
            // One fixed orthonormal world basis for every band and every consumer.
            // Keep the same static field in View, Reflection and solar LUT. Erosion inside the
            // dense body is weaker at high frequencies; fixed16/8 steps are not an alias proof.
            string address = cumulus
                ? "(float3(0.8*p.x+0.6*p.z,0.36*p.x+0.8*p.y-0.48*p.z,-0.48*p.x+0.6*p.y+0.64*p.z)*frequency+offset)"
                : "p*frequency+offset";
            string seed = "frac(dot(floor(" + address + "),float3(0.1031,0.11369,0.13787))"
                + "+float4(0.0,0.1031,0.11369,0.21679)+slice*0.13787)";
            Native(graph, "tidalCloudAppearanceHashPlane", ShaderValueType.Float4,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3),
                    new("slice", ShaderValueType.Float)],
                "frac(" + seed + "*(" + seed + "+33.33)*(" + seed + "+71.71))");

            string Weight(string axis)
                => "smoothstep(0.0,1.0,frac((" + address + ")." + axis + "))";
            string wx = Weight("x"), wy = Weight("y"), wz = Weight("z");
            string Plane(string name)
                => "lerp(lerp(" + name + ".x," + name + ".y," + wx + "),lerp("
                    + name + ".z," + name + ".w," + wx + ")," + wy + ")";
            Native(graph, "tidalCloudAppearanceNoise", ShaderValueType.Float,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3),
                    new("lower", ShaderValueType.Float4), new("upper", ShaderValueType.Float4)],
                "lerp(" + Plane("lower") + "," + Plane("upper") + "," + wz + ")");
            Native(graph, "tidalCloudAppearanceLobeGroup", ShaderValueType.Float,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("center0", ShaderValueType.Float3), new("inverseRadius0", ShaderValueType.Float3),
                    new("center1", ShaderValueType.Float3), new("inverseRadius1", ShaderValueType.Float3),
                    new("center2", ShaderValueType.Float3), new("inverseRadius2", ShaderValueType.Float3)],
                "max(0.0,1.0-dot((p-center0)*inverseRadius0,(p-center0)*inverseRadius0))"
                    + "+max(0.0,1.0-dot((p-center1)*inverseRadius1,(p-center1)*inverseRadius1))"
                    + "+max(0.0,1.0-dot((p-center2)*inverseRadius2,(p-center2)*inverseRadius2))");

            Vector3 size = maximum - minimum;
            (ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>) Puff(Vector3 center, Vector3 radius)
            {
                Vector3 worldCenter = minimum + size * center, worldRadius = size * radius;
                return (graph.Constant(worldCenter), graph.Constant(Vector3.One / worldRadius));
            }
            // Positive lobe sums preserve the overlapping necks of each weather group; a max plus
            // a high threshold had reduced them to disconnected spherical cores. Broader support
            // and closer, staggered towers form one body while the three noise bands erode its edge.
            // Packing each triplet into one Native keeps the same declaration and node budget.
            lobes = CloudPuffs.Select(puff => Puff(puff.Center,puff.Radius)).ToArray();
            float Height(float fraction) => minimum.Y + size.Y * fraction;
            string baseProfile = "smoothstep(" + Number(Height(.06f)) + "+medium*" + Number(size.Y * .075f)
                + "," + Number(Height(.17f)) + "+high*" + Number(size.Y * .09f) + ",p.y)";
            string topProfile = "(1.0-smoothstep(" + Number(Height(.88f)) + "+low*" + Number(size.Y * .03f)
                + "," + Number(maximum.Y) + ",p.y))";
            string bottomFray = "(1.0-smoothstep(" + Number(Height(.12f)) + ","
                + Number(Height(.42f)) + ",p.y))*(1.0-high)*0.38";
            string Edge(string axis, float lo, float hi)
            {
                float margin = (hi - lo) * .04f;
                return "smoothstep(" + Number(lo) + "," + Number(lo + margin) + ",p." + axis + ")"
                    + "*(1.0-smoothstep(" + Number(hi - margin) + "," + Number(hi) + ",p." + axis + "))";
            }
            string body = cumulus
                ? "smoothstep(0.0,0.65,min(shape,1.4)*0.70+(low-0.5)*0.45+(medium-0.5)*(0.85+0.30*(1.0-smoothstep(0.15,0.9,shape)))"
                    + "+(high-0.5)*(0.22+0.48*(1.0-smoothstep(0.15,0.9,shape)))-0.18"
                    + "-(1.0-smoothstep(0.15,0.9,shape))*(0.05+(1.0-high)*0.22))"
                : "smoothstep(0.0,1.0,min(shape,0.80)*1.45+low*0.70+medium*1.65+high*1.35-2.45-" + bottomFray + ")";
            Native(graph, "tidalCloudAppearanceDensity", ShaderValueType.Float,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("shape", ShaderValueType.Float),
                    new("low", ShaderValueType.Float), new("medium", ShaderValueType.Float),
                    new("high", ShaderValueType.Float)],
                "(all(abs(p)<=1000000.0)?smoothstep(0.0,0.22,shape)"
                    + "*" + body + "*"
                    + baseProfile + "*" + topProfile + "*" + Edge("x", minimum.X, maximum.X)
                    + "*" + Edge("z", minimum.Z, maximum.Z) + ":asfloat(2143289344))");

            // Fine erosion now affects the visible edge and the low fringes. Existing ray/LUT step
            // counts are unchanged; their ability to resolve these smaller lobes needs GPU comparison.
            lattices =
            [
                (graph.Constant(cumulus ? .024f : .034f), graph.Constant(new Vector3(3.1f, 1.7f, 7.3f))),
                (graph.Constant(cumulus ? .13f : .10f), graph.Constant(new Vector3(1.2f, 6.3f, 2.4f))),
                (graph.Constant(cumulus ? .26f : .19f), graph.Constant(new Vector3(5.8f, 3.2f, 8.6f)))
            ];
            lowerSlice = graph.Constant(0f); upperSlice = graph.Constant(1f);
        }

        internal ShaderExpr<ShaderFloat> Sample(ShaderExpr<ShaderFloat3> point)
        {
            ShaderExpr<ShaderFloat> Noise(int index)
            {
                var lattice = lattices[index];
                ShaderExpr<ShaderFloat4> Plane(ShaderExpr<ShaderFloat> slice)
                {
                    return graph.Call<ShaderFloat4>("tidalCloudAppearanceHashPlane", null,
                        ShaderValue.From(point), ShaderValue.From(lattice.Frequency),
                        ShaderValue.From(lattice.Offset), ShaderValue.From(slice));
                }
                return graph.Call<ShaderFloat>("tidalCloudAppearanceNoise", null,
                    ShaderValue.From(point), ShaderValue.From(lattice.Frequency), ShaderValue.From(lattice.Offset),
                    ShaderValue.From(Plane(lowerSlice)), ShaderValue.From(Plane(upperSlice)));
            }
            ShaderExpr<ShaderFloat> Group(int index) => graph.Call<ShaderFloat>("tidalCloudAppearanceLobeGroup", null,
                ShaderValue.From(point), ShaderValue.From(lobes[index].Center), ShaderValue.From(lobes[index].InverseRadius),
                ShaderValue.From(lobes[index + 1].Center), ShaderValue.From(lobes[index + 1].InverseRadius),
                ShaderValue.From(lobes[index + 2].Center), ShaderValue.From(lobes[index + 2].InverseRadius));
            var shape = graph.Max(graph.Max(Group(0), Group(3)), Group(6));
            // Outside every authored lobe, density is exactly zero. Keep the final point-domain
            // guard eager; only the three expensive noise bands use the lazy region.
            var hasShape = graph.Less(graph.Constant(0f), shape);
            var noNoise = graph.Constant(0f);
            var low = graph.When(hasShape, noNoise, () => Noise(0));
            var medium = graph.When(hasShape, noNoise, () => Noise(1));
            var high = graph.When(hasShape, noNoise, () => Noise(2));
            return graph.Call<ShaderFloat>("tidalCloudAppearanceDensity", null, ShaderValue.From(point), ShaderValue.From(shape),
                ShaderValue.From(low), ShaderValue.From(medium), ShaderValue.From(high));
        }
    }

    private const string CloudNaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan LightingSource = new("assets/showcase/tidal-cove/AtmosphereAppearance.cs", Symbol: "CloudLightingC1");

    /// <summary>Same eight strict taps as the public linear LUT reader, with C1 convex fraction weights.
    /// This artistic reconstruction preserves knots/range and smooths their derivative transitions;
    /// it does not reproduce affine fields between knots or increase LUT resolution.</summary>
    internal static ShaderExpr<ShaderFloat3> LightingTransmittance(ShaderGraphBuilder graph, ShaderSampled2D resource,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum,
        bool smooth, VolumetricCloudLightingLutSettings? settings = null)
    {
        if (!smooth) return VolumetricCloudLightingLutShader.Transmittance(graph, resource, worldPosition, minimum, maximum, settings);
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(resource);
        settings ??= new(); settings.Validate();
        if (resource.Kind != "storageBuffer" || resource.Type != ShaderValueType.Float4 || resource.Semantic != ShaderSemantic.None)
            throw new RenderContractException("CLOUD_LIGHTING_LUT_RESOURCE");
        RegisterLightingReader(graph);
        var counts = graph.Constant(new Vector3(settings.XSamples, settings.YSamples, settings.ZSamples), source: LightingSource);
        var grid = graph.Call<ShaderFloat3>("tidalCloudC1Grid", LightingSource, ShaderValue.From(worldPosition),
            ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(counts));
        var fraction = new ShaderExpr<ShaderFloat>[3];
        var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        for (int i = 0; i < 3; i++)
            fraction[i] = graph.Call<ShaderFloat>("tidalCloudC1Fraction", LightingSource,
                ShaderValue.From(graph.Dot(grid, graph.Constant(axes[i], source: LightingSource), LightingSource)));
        var samples = new ShaderExpr<ShaderFloat3>[8];
        var one = graph.Constant(Vector3.One, source: LightingSource);
        var tapSum = graph.Constant(Vector3.Zero, source: LightingSource);
        for (int z = 0; z < 2; z++) for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++)
        {
            var texel = graph.Call<ShaderFloat2>("tidalCloudC1TapTexel", LightingSource, ShaderValue.From(grid),
                ShaderValue.From(graph.Constant(new Vector3(x, y, z), source: LightingSource)), ShaderValue.From(counts));
            var record = graph.LoadBufferTexel(resource, texel, LightingSource);
            var value = graph.Call<ShaderFloat3>("tidalCloudC1ReadTap", LightingSource, ShaderValue.From(record));
            samples[x + 2 * y + 4 * z] = value;
            tapSum = graph.Add(tapSum, value, LightingSource);
        }
        // Every strict tap contributes independently of interpolation weight. Valid RGB sums are in
        // [0,8]; any invalid record contributes a CloudNaN. One monotonic sampled-shader Divide records that
        // fault, including zero-weight taps, without cloning its guard eight times for every ray sample.
        var checkedTapSum = graph.Divide(tapSum, one, LightingSource);
        var a = graph.Lerp(samples[0], samples[1], fraction[0], LightingSource);
        var b = graph.Lerp(samples[2], samples[3], fraction[0], LightingSource);
        var c = graph.Lerp(samples[4], samples[5], fraction[0], LightingSource);
        var d = graph.Lerp(samples[6], samples[7], fraction[0], LightingSource);
        var value3 = graph.Lerp(graph.Lerp(a, b, fraction[1], LightingSource), graph.Lerp(c, d, fraction[1], LightingSource), fraction[2], LightingSource);
        var result = graph.Call<ShaderFloat3>("tidalCloudC1ReadResult", LightingSource, ShaderValue.From(value3),
            ShaderValue.From(worldPosition), ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(checkedTapSum));
        return graph.Divide(result, one, LightingSource);
    }

    private static void RegisterLightingReader(ShaderGraphBuilder graph)
    {
        LightingFunction(graph, "tidalCloudC1Grid", ShaderValueType.Float3, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3), new("counts", ShaderValueType.Float3)],
            "(" + Finite("position") + "&&" + Bounds("minimum", "maximum")
            + "?saturate((position-minimum)/(maximum-minimum))*(counts-1.0):float3(0.0))");
        LightingFunction(graph, "tidalCloudC1Fraction", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float)], "(frac(value)*frac(value)*(3.0-2.0*frac(value)))");
        string knot = "min(floor(grid)+corner,counts-1.0)";
        LightingFunction(graph, "tidalCloudC1TapTexel", ShaderValueType.Float2, ShaderSemantic.None,
            [new("grid", ShaderValueType.Float3), new("corner", ShaderValueType.Float3), new("counts", ShaderValueType.Float3)],
            "float2(dot(" + knot + ",float3(1.0,0.0,counts.x)),dot(" + knot + ",float3(0.0,1.0,0.0)))");
        LightingFunction(graph, "tidalCloudC1ReadTap", ShaderValueType.Float3, ShaderSemantic.None,
            [new("record", ShaderValueType.Float4)],
            "(" + Finite("record") + "&&record.w==1.0&&all(record.xyz>=0.0)&&all(record.xyz<=1.0)?record.xyz:float3(" + CloudNaN + "))");
        // Unit input taps and weights form a convex combination. Close finite GPU rounding at the
        // unit boundary only after original records have independently passed their strict validation.
        LightingFunction(graph, "tidalCloudC1ReadResult", ShaderValueType.Float3, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3), new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3), new("tapSum", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)&&" + Finite("tapSum") + "&&all(tapSum>=0.0)&&all(tapSum<=8.0)&&" + Finite("position") + "&&" + Bounds("minimum", "maximum")
            + "&&all(position>=minimum)&&all(position<=maximum)?saturate(value):float3(" + CloudNaN + "))");
    }

    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static string Bounds(string minimum, string maximum) => Finite(minimum) + "&&" + Finite(maximum)
        + "&&all(" + maximum + ">" + minimum + ")&&all(abs(" + minimum + ")<=1000000.0)&&all(abs(" + maximum + ")<=1000000.0)";
    private static void LightingFunction(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = LightingSource });

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression)
        => graph.RegisterNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute], ["float32"])
        { Source = new("assets/showcase/tidal-cove/AtmosphereAppearance.cs", Symbol: name) });
}
