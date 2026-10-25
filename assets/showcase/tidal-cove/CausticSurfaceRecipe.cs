using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal enum TidalCoveCausticSurface { Legacy, Rendered }

internal sealed partial class TidalCovePipeline
{
    internal static TidalCoveCausticSurface ReadCausticSurface() => Environment.GetEnvironmentVariable("TIDAL_CAUSTIC_SURFACE") switch
    {
        null or "" or "Rendered" => TidalCoveCausticSurface.Rendered,
        "Legacy" => TidalCoveCausticSurface.Legacy,
        _ => throw new InvalidOperationException("TIDAL_CAUSTIC_SURFACE: Expected Legacy or Rendered.")
    };

    // Same generated triangles as the draw. Detail is a filtered virtual micro-surface,
    // evaluated once at the horizontally displaced world point, not an inverse-world query.
    private (ShaderExpr<ShaderFloat3> Point, ShaderExpr<ShaderFloat3> Normal) CausticSourceSurface(
        RenderShaderBuilder b, OceanGeometryComposition geometry, ShaderExpr<ShaderFloat3> rest,
        Func<ShaderExpr<ShaderFloat3>, ShaderExpr<ShaderFloat>, ShaderExpr<ShaderFloat3>> detail)
    {
        var g=b.Graph;
        if(ReadCausticSurface()==TidalCoveCausticSurface.Rendered)
        {
            // The source/receiver atlas remains fixed in world space when the camera's
            // rendering lattice moves. Read its actual current origin before mapping UV.
            var triangle=cameraLattice is not null
                ? cameraLattice.SampleRenderedSurfaceAtWorldRest(b,rest,"causticGeometry")
                : geometry.SampleRenderedSurface(b,scene.ContinuousCrest ? ContinuousCrestRecipe.Parameter(b, rest) : WorldUv(b,rest),
                    "causticGeometry",OceanGeometrySampleSpace.IdentityWorld);
            // Preserve the actual generated resource and the query domain. A camera lattice
            // takes world-rest coordinates; metadata never creates an extra UV reconstruction.
            var query = OceanSurfaceQuery.WorldRest(rest);
            var surface=OceanSurfaceData.FromRendered(b,"tidal-caustic-source",geometry,query,triangle).RequireRendered(b);
            var renderedClock=SampleCoastMaterialRecord(b,rest).Clock;
            var ripple=GeometryResidual(b,surface.Position,renderedClock,detail(surface.Position,renderedClock));
            var optical=CausticMicroSurface.Compose(g,new(surface.Position,surface.Normal,ripple));
            return (optical.Position,optical.Normal);
        }
        // Explicit baseline retains the old independent FFT-height reconstruction.
        var fft=b.Buffer("tidalCausticWaves",waves!.SpatialBuffer,TextureFilter.Linear,TextureAddress.Repeat);
        Native(g,"tidalCausticWaveUv",ShaderValueType.Float2,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "(p.xz-float2(0.0,-12.0))/float2(64.0,56.0)+0.5+float2(0.0078125)",[ShaderStage.Compute]);
        var patch=WaterCausticsAuthoring.SampleHeightPatch(b,rest,1,(shader,p)=>
            g.Component(g.Sample(fft,g.Call<ShaderFloat2>("tidalCausticWaveUv",null,ShaderValue.From(p)),g.Constant(0f)),0));
        var clock=SampleCoastMaterialRecord(b,rest).Clock;
        var legacyRipple=detail(rest,clock);
        Native(g,"tidalCausticSurface",ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("h",ShaderValueType.Float),new("r",ShaderValueType.Float3)],
            "float3(p.x,h+r.x,p.z)",[ShaderStage.Compute]);
        Native(g,"tidalCausticNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [new("s",ShaderValueType.Float2),new("r",ShaderValueType.Float3)],
            "normalize(float3(-s.x-r.y,1.0,-s.y-r.z))",[ShaderStage.Compute]);
        return (g.Call<ShaderFloat3>("tidalCausticSurface",null,ShaderValue.From(rest),ShaderValue.From(patch.Height),ShaderValue.From(legacyRipple)),
            g.Call<ShaderFloat3>("tidalCausticNormal",null,ShaderValue.From(patch.Slope),ShaderValue.From(legacyRipple)));
    }

    // Ordinary typed C# component, with every external expression projected as an explicit port.
    // It uses the existing residual model and adds no Native, resource or sampling operation.
    private static readonly ShaderComponent<OceanOpticalMicroSurfaceInput,ShaderOceanRenderedSurfaceSample> CausticMicroSurface
        = OceanShaderComponents.CreateOpticalMicroSurface();
}
