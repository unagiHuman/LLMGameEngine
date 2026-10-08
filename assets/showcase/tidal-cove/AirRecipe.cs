using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

internal enum TidalCoveAirMode { Off, Physical, Coastal }

/// <summary>One public same-View HDR pass for ordinary air and an explicitly authored coastal mist look.</summary>
internal sealed partial class TidalCovePipeline
{
    internal const string AirModeEnvironment = "TIDAL_AIR_MODE";
    internal const int AirSteps = 8;
    internal const float AirMaxDistance = 180f, MarineMaxDistance = 96f;
    internal const float MarineExtinction = .0045f, MarineScaleHeight = 5f;
    internal const float MarineTopStart = 8f, MarineTopEnd = 14f;
    internal const float MarineAmbientScale = .65f, MarineAnisotropy = .55f;

    internal static TidalCoveAirMode ReadAirMode()
    {
        string? value = Environment.GetEnvironmentVariable(AirModeEnvironment);
        if (string.IsNullOrWhiteSpace(value)) return TidalCoveAirMode.Coastal;
        return value switch
        {
            "Off" => TidalCoveAirMode.Off, "Physical" => TidalCoveAirMode.Physical, "Coastal" => TidalCoveAirMode.Coastal,
            _ => throw new InvalidOperationException("TIDAL_AIR_MODE: Expected Off, Physical or Coastal.")
        };
    }

    internal RenderColor ApplyAir(RenderAuthoringComposer c, IRenderScreenOutputs view, RenderColor input)
    {
        var mode = ReadAirMode();
        if (mode == TidalCoveAirMode.Off) return input;
        var b = new RenderShaderBuilder(RenderShaderKind.Color); var g = b.Graph;
        var uv = g.Input<ShaderFloat2>("uv");
        var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        // Use the nearest actual geometry, including the displaced water. The water-excluded donor Depth
        // would wrongly count an air path behind the front water surface.
        var depth = g.SampleDepth(b.Depth("tidalAirDepth", view.Depth), uv);
        var ray = VolumeFogShader.Ray(g, uv, depth, g.Constant(0f), g.Constant(AirMaxDistance));
        var model = scene.Sky.Model;
        // The model's observer is at this fixed world reference, so world Y=0 is sea level while the
        // runtime View supplies the moving Eye. No atmosphere rebuild occurs as the camera moves.
        var reference = new AtmosphereAerialReference(model, new(0, model.Parameters.ObserverAltitudeMetres, 0), AirSteps);
        var air = AtmosphereShader.Integrate(g, ray, reference);
        var color = AtmosphereShader.CompositeGeometry(g, incoming, depth, air);

        if (mode == TidalCoveAirMode.Coastal)
        {
            // This is an additional authored low coastal droplet medium, not a claim that normal clear
            // physical air is this dense. Fog both foreground and clear Sky through the same local layer.
            var mistRay = VolumeFogShader.Ray(g, uv, depth, g.Constant(0f), g.Constant(MarineMaxDistance));
            var diffuseUp = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
            // Upward diffuse irradiance/pi is an explicit lookdev ambient approximation, not the sphere
            // mean Sky radiance. Its source remains the same atmosphere used by the Scene's IBL.
            var ambientDiffuseUp = g.Constant(new Vector3(diffuseUp.X, diffuseUp.Y, diffuseUp.Z) * MarineAmbientScale,
                ShaderSemantic.LinearColor);
            var solar = g.Constant(model.DirectSunIrradiance, ShaderSemantic.LinearColor);
            var sun = g.Constant(model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
            var shadow = b.Shadow("tidalAirSunDepth", scene.SunShadow);
            Native(g, "tidalAirMistPhase", ShaderValueType.Float, ShaderSemantic.None,
                [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("anisotropy", ShaderValueType.Float)],
                "(1.0-anisotropy*anisotropy)/(12.566370614359172*pow(1.0+anisotropy*anisotropy-2.0*anisotropy*clamp(dot(direction,sun),-1.0,1.0),1.5))");
            var phase = g.Call<ShaderFloat>("tidalAirMistPhase", null, ShaderValue.From(mistRay.Direction),
                ShaderValue.From(sun), ShaderValue.From(g.Constant(MarineAnisotropy)));
            Native(g, "tidalAirMistHeightFade", ShaderValueType.Float, ShaderSemantic.None,
                [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("start", ShaderValueType.Float), new("end", ShaderValueType.Float)],
                "1.0-smoothstep(start,end,position.y)");
            var mist = VolumeFogShader.Integrate(g, mistRay, point =>
            {
                // HeightExtinction clamps the exponent below sea level: underwater points never increase
                // the declared maximum density. The separate water-view recipe handles submersion.
                var extinction = VolumeFogShader.HeightExtinction(g, point.WorldPosition,
                    g.Constant(MarineExtinction), g.Constant(0f), g.Constant(1f / MarineScaleHeight));
                var fade = g.Call<ShaderFloat>("tidalAirMistHeightFade", null, ShaderValue.From(point.WorldPosition),
                    ShaderValue.From(g.Constant(MarineTopStart)), ShaderValue.From(g.Constant(MarineTopEnd)));
                var visibility = g.ShadowVisibility(shadow, point.WorldPosition);
                var radiance = g.Add(ambientDiffuseUp, g.Scale(solar, g.Multiply(phase, visibility)));
                return new ShaderVolumeFogSample(g.Multiply(extinction, fade), radiance);
            }, AirSteps);
            // Near-camera air only. The separate water reflection recipe's surface-to-donor path is not
            // mist-integrated here; it keeps the accepted same-View SSR/Sky/Cloud contract.
            color = VolumeFogShader.Composite(g, color, mist.Record);
        }
        return c.Color("tidal-coastal-air", input, b.Build("tidalCoastalAir", color));
    }
}
