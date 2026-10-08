using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Static coastal cumulus density shared by the view, reflected rays and solar lighting LUT.</summary>
internal static class AtmosphereAppearance
{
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
    internal static VolumetricCloudDensityFactory CreateDensity(VolumetricCloudParameters medium)
    {
        ArgumentNullException.ThrowIfNull(medium);
        medium.Validate();
        Vector3 minimum = medium.LayerMinimum, maximum = medium.LayerMaximum;
        var graphs = new ConditionalWeakTable<ShaderGraphBuilder, DensityGraph>();
        return shader => graphs.GetValue(shader.Graph, graph => new(graph, minimum, maximum)).Sample;
    }

    private sealed class DensityGraph
    {
        private readonly ShaderGraphBuilder graph;
        private readonly (ShaderExpr<ShaderFloat> Frequency, ShaderExpr<ShaderFloat3> Offset)[] lattices;
        private readonly (ShaderExpr<ShaderFloat3> Center, ShaderExpr<ShaderFloat3> InverseRadius)[] lobes;
        private readonly ShaderExpr<ShaderFloat> lowerSlice, upperSlice;

        internal DensityGraph(ShaderGraphBuilder graph, Vector3 minimum, Vector3 maximum)
        {
            this.graph = graph;
            // Four corners of one z plane are hashed together. Fuse seed and hash declarations to keep
            // room for an explicit lobe function in the existing four-function density budget.
            const string seed = "frac(dot(floor(p*frequency+offset),float3(0.1031,0.11369,0.13787))"
                + "+float4(0.0,0.1031,0.11369,0.21679)+slice*0.13787)";
            Native(graph, "tidalCloudAppearanceHashPlane", ShaderValueType.Float4,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3),
                    new("slice", ShaderValueType.Float)],
                "frac(" + seed + "*(" + seed + "+33.33)*(" + seed + "+71.71))");

            static string Weight(string axis)
                => "smoothstep(0.0,1.0,frac((p*frequency+offset)." + axis + "))";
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
                "max(max(1.0-dot((p-center0)*inverseRadius0,(p-center0)*inverseRadius0),"
                    + "1.0-dot((p-center1)*inverseRadius1,(p-center1)*inverseRadius1)),"
                    + "1.0-dot((p-center2)*inverseRadius2,(p-center2)*inverseRadius2))");

            Vector3 size = maximum - minimum;
            (ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat3>) Puff(Vector3 center, Vector3 radius)
            {
                Vector3 worldCenter = minimum + size * center, worldRadius = size * radius;
                return (graph.Constant(worldCenter), graph.Constant(Vector3.One / worldRadius));
            }
            // One lower lobe and two offset towers retain each weather group. Packing each triplet into
            // one native evaluation bounds the unrolled view/LUT graph without adding native functions.
            // These are overlapping three-dimensional puffs, with vertical radii comparable to their
            // horizontal radii. An optically dense core and eroded edge replace the thin oval patches.
            lobes =
            [
                Puff(new(.32f, .30f, .56f), new(.105f, .24f, .105f)),
                Puff(new(.29f, .49f, .54f), new(.070f, .265f, .085f)),
                Puff(new(.35f, .65f, .51f), new(.074f, .255f, .087f)),
                Puff(new(.73f, .30f, .36f), new(.110f, .24f, .105f)),
                Puff(new(.69f, .50f, .35f), new(.075f, .270f, .085f)),
                Puff(new(.75f, .72f, .32f), new(.072f, .260f, .085f)),
                Puff(new(.52f, .30f, .14f), new(.110f, .230f, .090f)),
                Puff(new(.47f, .49f, .145f), new(.080f, .265f, .075f)),
                Puff(new(.55f, .65f, .12f), new(.075f, .250f, .075f))
            ];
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
            Native(graph, "tidalCloudAppearanceDensity", ShaderValueType.Float,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
                    new("shape", ShaderValueType.Float),
                    new("low", ShaderValueType.Float), new("medium", ShaderValueType.Float),
                    new("high", ShaderValueType.Float)],
                "(all(abs(p)<=1000000.0)?smoothstep(0.0,1.0,shape*2.0+low*0.90+medium*0.50+high*0.30-1.65-"
                    + bottomFray + ")*"
                    + baseProfile + "*" + topProfile + "*" + Edge("x", minimum.X, maximum.X)
                    + "*" + Edge("z", minimum.Z, maximum.Z) + ":asfloat(2143289344))");

            // Fine erosion now affects the visible edge and the low fringes. Existing ray/LUT step
            // counts are unchanged; their ability to resolve these smaller lobes needs GPU comparison.
            lattices =
            [
                (graph.Constant(.034f), graph.Constant(new Vector3(3.1f, 1.7f, 7.3f))),
                (graph.Constant(.10f), graph.Constant(new Vector3(1.2f, 6.3f, 2.4f))),
                (graph.Constant(.19f), graph.Constant(new Vector3(5.8f, 3.2f, 8.6f)))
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
            return graph.Call<ShaderFloat>("tidalCloudAppearanceDensity", null, ShaderValue.From(point), ShaderValue.From(shape),
                ShaderValue.From(Noise(0)), ShaderValue.From(Noise(1)), ShaderValue.From(Noise(2)));
        }
    }

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static void Native(ShaderGraphBuilder graph, string name, ShaderValueType type,
        ShaderNativeParameter[] parameters, string expression)
        => graph.RegisterNative(new(name, type, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute], ["float32"])
        { Source = new("assets/showcase/tidal-cove/AtmosphereAppearance.cs", Symbol: name) });
}
