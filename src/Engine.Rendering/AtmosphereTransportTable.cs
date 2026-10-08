using System.Numerics;

namespace Engine.Rendering;

/// <summary>Creation-time linear RGBA32F transport tables. The existing owned CUB1 container stores two
/// 2D tables on separate faces; this is a data container, not an environment or sky Cube.</summary>
public sealed class AtmosphereTransportTable
{
    public AtmosphereModel Model { get; }
    public TextureCubeAsset Data { get; }
    public int Size => Data.Size;
    public string SourceHash => Model.SourceHash;
    private AtmosphereTransportTable(AtmosphereModel model, TextureCubeAsset data) { Model = model; Data = data; }

    public static AtmosphereTransportTable Create(AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        int width = model.Settings.MultipleScattering.SunZenithSamples;
        int height = model.MultipleScattering?.Height ?? 1;
        int size = Math.Max(width, height);
        var faces = Enumerable.Range(0, 6).Select(_ => new float[size * size * 4]).ToArray();
        var ground = new Vector3[width];
        for (int x = 0; x < width; x++) ground[x] = model.GroundRadiancePerUnitAtSunZenith(-1f + 2f * x / (width - 1));
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            Vector3 multiple = x < width && y < height && model.MultipleScattering is not null
                ? model.MultipleScattering.GetTexel(x, y).IsotropicRadiance : Vector3.Zero;
            Put(faces[0], (y * size + x) * 4, multiple); Put(faces[1], (y * size + x) * 4, x < width ? ground[x] : Vector3.Zero);
            for (int face = 2; face < 6; face++) faces[face][(y * size + x) * 4 + 3] = 1f;
        }
        return new(model, new TextureCubeAsset(size, faces));
    }
    private static void Put(float[] values, int offset, Vector3 rgb)
    { values[offset] = rgb.X; values[offset + 1] = rgb.Y; values[offset + 2] = rgb.Z; values[offset + 3] = 1f; }

    /// <summary>Read per-unit solar radiance. Solar energy and multiple scale are applied by the caller exactly once.</summary>
    public ShaderExpr<ShaderFloat3> IsotropicRadiance(ShaderGraphBuilder graph, ShaderSampledCube data,
        ShaderExpr<ShaderFloat> altitudeMetres, ShaderExpr<ShaderFloat> solarCosine)
        => graph.Rgb(graph.SampleCube(data, Direction(graph, altitudeMetres, solarCosine, ground: false), graph.Constant(0f)));

    public ShaderExpr<ShaderFloat3> GroundRadiance(ShaderGraphBuilder graph, ShaderSampledCube data, ShaderExpr<ShaderFloat> solarCosine)
        => graph.Rgb(graph.SampleCube(data, Direction(graph, graph.Constant(0f), solarCosine, ground: true), graph.Constant(0f)));

    private ShaderExpr<ShaderFloat3> Direction(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> altitude,
        ShaderExpr<ShaderFloat> cosine, bool ground)
    {
        string name = ground ? "atmosphereGroundTableDirection" : "atmosphereMultipleTableDirection";
        const string u = "(2.0*(((cosine+1.0)*0.5*(extent.x-1.0)+0.5)/size)-1.0)";
        const string v = "(2.0*((sqrt(height/top)*(extent.y-1.0)+0.5)/size)-1.0)";
        string direction = ground ? "float3(-1.0,0.0," + u + ")" : "float3(1.0,-" + v + ",-" + u + ")";
        var source = new ShaderSourceSpan("<AtmosphereTransportTable>", Symbol: name);
        graph.EnsureNative(new(name, ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("height", ShaderValueType.Float), new("cosine", ShaderValueType.Float), new("top", ShaderValueType.Float), new("size", ShaderValueType.Float), new("extent", ShaderValueType.Float2)],
            "(all((asuint(float2(height,cosine))&2139095040)!=2139095040)&&height>=0.0&&height<=top&&abs(cosine)<=1.0?normalize(" + direction + "):float3(asfloat(2143289344)))",
            [ShaderStage.Compute], ["float32"]) { Source = source });
        return graph.Call<ShaderFloat3>(name, source, ShaderValue.From(altitude), ShaderValue.From(cosine),
            ShaderValue.From(graph.Constant(Model.Parameters.AtmosphereRadiusMetres - Model.Parameters.PlanetRadiusMetres)), ShaderValue.From(graph.Constant((float)Size)),
            ShaderValue.From(graph.Constant(new Vector2(Model.Settings.MultipleScattering.SunZenithSamples, Model.MultipleScattering?.Height ?? 1))));
    }
}
