using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal sealed partial class TidalCovePipeline
{
    // Lens replaces optional Target bloom explicitly; Tone and FXAA retain their normal contracts.
    internal static RenderTargetProfile SurfaceProfile => ShadowDiagnostic || ReadDiagnostic() != WaterSurfaceDiagnosticView.None
        ? RenderTargetProfile.WindowsDeferred
        : new("windows-tidal-lens", 1, "windows", ["deferred-surface-v1", "fxaa-v1"], requiredFeatures:
            Environment.GetEnvironmentVariable("TIDAL_SURF_PACKET") == "Continuous"
            && Environment.GetEnvironmentVariable("TIDAL_SHORE_FOAM_INTEGRATION") is not ("0" or "Off")
                ? [RenderPremultipliedLayerDefinition.Capability]
                : []);
    private VolumeTransportComposition? visibleCloudTransport;
    internal static bool PsfLensEnabled => Environment.GetEnvironmentVariable("TIDAL_LENS_MODE") switch
    {
        null or "" or "Legacy" => false,
        "Psf" => true,
        _ => throw new InvalidOperationException("TIDAL_LENS_MODE: Expected Legacy or Psf.")
    };
    internal static LensPsfQuality ReadLensQuality() => Environment.GetEnvironmentVariable("TIDAL_LENS_QUALITY") switch
    {
        null or "" or "Balanced" => LensPsfQuality.Balanced,
        "Low" => LensPsfQuality.Low,
        "High" => LensPsfQuality.High,
        _ => throw new InvalidOperationException("TIDAL_LENS_QUALITY: Expected Low, Balanced or High.")
    };

    // Replace the optional Target bloom with this single HDR Color Pass after Temporal.
    // The physical Sun, reflection/IBL energy, and completed world History stay unchanged.
    private RenderColor ApplyLensGlare(RenderAuthoringComposer composer, IRenderScreenOutputs source,
        RenderColor input, VolumeTransportComposition clouds)
    {
        ArgumentNullException.ThrowIfNull(clouds);
        // Explicit alternate lens recipe: every current HDR glint supplies the response,
        // including water, beacons and the visible Sun. The finite PSF redistributes bright
        // radiance in the same single Pass; it does not change Scene light or world History.
        if (PsfLensEnabled)
            return LensPsfAuthoring.Build(composer, "tidal-lens", input,
                LensPsfKernel.FromPupil(ReadLensQuality()), new() { Threshold = new(.65f), ScatteredFraction = .32f });
        var b = new RenderShaderBuilder(); var g = b.Graph;
        g.OutlineComputeValidation();
        var uv = g.Input<ShaderFloat2>("uv");
        var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var texel = RenderViewShader.TexelSize(g);
        var hdr = b.Color("tidalLensHdr", input);
        var threshold = g.Constant(new Vector3(.65f), ShaderSemantic.LinearColor);
        var zero = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor);

        // Nine bounded Gaussian taps retain the current .65/.32 artistic bloom settings.
        // The centre already arrives through the Color input; only eight extra HDR reads.
        var bright = g.Scale(g.Max(g.Subtract(g.Rgb(incoming), threshold), zero), g.Constant(4f / 16f));
        for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++)
        {
            if (x == 0 && y == 0) continue;
            var tapUv = g.Add(uv, g.Multiply(texel, g.Constant(new Vector2(x * 2f, y * 2f))));
            var tap = g.Rgb(g.Sample(hdr, tapUv, g.Constant(0f)));
            float weight = x == 0 || y == 0 ? 2f / 16f : 1f / 16f;
            bright = g.Add(bright, g.Scale(g.Max(g.Subtract(tap, threshold), zero), g.Constant(weight)));
        }
        // Keep this kernel compact: isolated distant taps repeat the high-radiance
        // solar disk after tone mapping. The smooth projected Sun response below
        // provides the horizontal streak without displaced copies of the source.
        bright = g.Scale(bright, g.Constant(.32f));

        // Public View operations use the final runtime Camera, including host movement.
        // This sample's perspective far plane is 250m; the 100m directional point stays
        // inside it. Project explicitly rejects a behind-camera or off-screen Sun.
        var sunPoint = g.Add(RenderViewShader.Eye(g),
            g.Constant(scene.Sky.Model.Parameters.SunDirection * 100f));
        var projectedSun = RenderViewShader.Project(g, sunPoint);
        var sourceDepth = b.Depth("tidalLensSourceDepth", source.Depth);
        var visible = g.Constant(0f);
        var one = g.Constant(1f);
        foreach (var offset in new Vector2[] { new(-6, -6), new(6, -6), new(-6, 6), new(6, 6) })
        {
            // A small four-tap source test softens partial opaque cover. It does not
            // clip the optical halo against the destination pixel's foreground Depth.
            var tapUv = g.Saturate(g.Add(projectedSun.Uv, g.Multiply(texel, g.Constant(offset))));
            var depth = g.SampleDepth(sourceDepth, tapUv);
            visible = g.Add(visible, g.Select(g.Less(depth, one), g.Constant(0f), g.Constant(.25f)));
        }

        // Reuse the already produced same-view cloud S-depth/T, with the public
        // depth-aware four-tap reconstruction and its finite/unit transmission checks.
        // Passing no transport is an error; no silent unoccluded cloud fallback.
        var cloud = VolumeTransportShader.Upsample(g,
            b.Buffer("tidalLensCloudScattering", clouds.ScatteringDepth, TextureFilter.Nearest),
            b.Buffer("tidalLensCloudTransmission", clouds.Transmittance, TextureFilter.Nearest),
            projectedSun.Uv, one, clouds.Options);
        var solar = g.Multiply(g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor),
            cloud.Transport.Transmittance);
        // The general volume helper uses identity transport for an unmatched surface.
        // A lens source with no matching clear-sky donor instead contributes no glare.
        var opticalVisibility = g.Select(cloud.Valid, visible, g.Constant(0f));

        // An authored camera response: compact halo, broad faint aureole, horizontal
        // streak. Radius is a fraction of screen height, so aspect does not stretch it.
        // This adds no light to the Scene/cube and preserves the incoming HDR alpha.
        // settings = radius, intensity, streak fraction, source screen-edge fade.
        g.EnsureNative(new("tidalLensComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("source", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("bright", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("solar", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("uv", ShaderValueType.Float2), new("lightUv", ShaderValueType.Float2),
             new("texel", ShaderValueType.Float2), new("visible", ShaderValueType.Float),
             new("settings", ShaderValueType.Float4)],
            "float4(source.rgb+bright+solar*visible*settings.y"
            + "*(exp(-pow(length((uv-lightUv)*float2(texel.y/texel.x,1.0))/settings.x,2.0)*4.0)"
            + "+0.18*exp(-pow(length((uv-lightUv)*float2(texel.y/texel.x,1.0))/settings.x,2.0)*0.4)"
            + "+settings.z*exp(-pow((uv.x-lightUv.x)*(texel.y/texel.x)/(settings.x*2.0),2.0)"
            + "-pow((uv.y-lightUv.y)/(settings.x*0.075),2.0)))"
            + "*saturate(min(min(lightUv.x,1.0-lightUv.x),min(lightUv.y,1.0-lightUv.y))/settings.w),source.a)",
            [ShaderStage.Compute], ["float32"])
            { Source = new("<TidalCove.GlareRecipe>", Symbol: "LensComposite") });
        var output = g.Call<ShaderFloat4>("tidalLensComposite", null,
            ShaderValue.From(incoming), ShaderValue.From(bright), ShaderValue.From(solar),
            ShaderValue.From(uv), ShaderValue.From(projectedSun.Uv), ShaderValue.From(texel),
            ShaderValue.From(g.Select(projectedSun.Valid, opticalVisibility, g.Constant(0f))),
            ShaderValue.From(g.Constant(new Vector4(.075f, .14f, .12f, .035f))));
        return composer.Color("tidal-lens", input, b.Build("tidalLensGlare", output));
    }
}
