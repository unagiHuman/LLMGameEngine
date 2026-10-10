using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>
/// A sparse current-layer spray recipe over eight authored shoreline supports. The current
/// Coast atlas supplies coverage, mass-mean age and completed clock. There are no retained
/// particles, crest-ejection trajectories, droplet identities or new History/Pass resources.
/// </summary>
internal sealed partial class TidalCovePipeline
{
    internal const int CoastalSprayCount = 8;
    internal const float CoastalSprayPeriodSeconds = 1.65f;
    internal const float CoastalSprayExtinction = 1.8f;
    internal const float CoastalSprayAmbientScale = .35f, CoastalSprayAlbedo = .97f;
    internal static readonly Vector3 CoastalSprayRadii = new(.14f, .07f, .09f);
    private const string SprayInvalid = "asfloat(2143289344)";

    private static string SprayFinite(string value)
        => "all((asuint(" + value + ")&2139095040)!=2139095040)";

    // Same triangle-interpolated Ground used by water and its optical contacts. Author eight
    // fixed near-shore supports; this searches only at candidate creation, not per Tick.
    private Vector3 CoastalSpraySupport(int index)
    {
        float x = -8.4f + index * 2.4f;
        float low = -8f, high = 12f;
        for (int step = 0; step < 24; step++)
        {
            float z = (low + high) * .5f;
            if (scene.Ground.Sample(new(x, 0, z)) < -.12f) low = z; else high = z;
        }
        return new(x, Runup.MeanWaterHeight, (low + high) * .5f);
    }

    private ShaderVolumeFogResult IntegrateCoastalSpray(RenderShaderBuilder shader, ShaderVolumeFogRay ray,
        ShaderShadowMap2D sunShadow)
    {
        if (!scene.ReferenceCoastQuality || materialCoast is null)
            throw new InvalidOperationException("TIDAL_SPRAY_REQUIRES_REFERENCE_MATERIAL_COAST");
        var g = shader.Graph;
        var composition = materialCoast;
        var foam = composition.Options.Coast.Foam;
        if (foam.Boundary != WaterFoamBoundary.Clear
            || composition.Field.Extent != new RenderBufferExtent(2 * foam.Resolution, foam.Resolution)
            || composition.Field.Format != RenderBufferFormat.Rgba32Float)
            throw new InvalidOperationException("TIDAL_SPRAY_COAST_FIELD");
        var coast = shader.Buffer("tidalSprayCoast", composition.Field, TextureFilter.Linear, TextureAddress.Clamp);
        var bounds = g.Constant(new Vector4(composition.Options.MaximumAgeSeconds,
            composition.Options.MaximumMaterialCoordinateMagnitude, composition.Options.MinimumLiveCoverage, 0));

        // Read the documented two-tile layout without declaring coordinate reader helpers.
        // Fixed supports have CPU-checked Clear-domain UVs and the same slot-local half-texel
        // clamp as SampleMaterial. Age is moments.x/coverage, never the clock channel.
        string valid = SprayFinite("meta") + "&&meta.x>=0.0&&meta.x<=1.0&&abs(meta.y)<=86400.0"
            + "&&meta.z>=0.0&&meta.z<=1.0&&(meta.w==0.0||meta.w==1.0)&&"
            + SprayFinite("moment") + "&&moment.w==0.0&&moment.x>=0.0"
            + "&&moment.x<=meta.x*(bounds.x+max(bounds.x,1.0)*0.00001)"
            + "&&all(abs(moment.yz)<=meta.x*(bounds.y+max(bounds.y,1.0)*0.00001))";
        string age = "min(moment.x/max(meta.x,1e-20),bounds.x)";
        string cycle = "frac(clock/period+phase)";
        Native(g, "tidalSprayCenter", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("support", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("clock", ShaderValueType.Float),
                new("phase", ShaderValueType.Float), new("period", ShaderValueType.Float)],
            "(" + SprayFinite("support") + "&&" + SprayFinite("clock") + "&&abs(clock)<=86400.0"
            + "&&" + SprayFinite("phase") + "&&phase>=0.0&&phase<1.0&&period==1.65?"
            + "support+float3(0.12*sin(6.283185307179586*" + cycle + "),"
            + "0.10+0.36*4.0*" + cycle + "*(1.0-" + cycle + "),0.08*sin(12.566370614359172*" + cycle + "))"
            + ":float3(" + SprayInvalid + "))");

        // Ray/ellipsoid roots are clipped to [0, same-View opaque distance]. Computing
        // the entire short chord avoids missing centimetre spray in an 8-step/180m march.
        string q = "((origin-center)/radii)", d = "(direction/radii)";
        string a = "dot(" + d + "," + d + ")", b = "dot(" + q + "," + d + ")";
        Native(g, "tidalSprayCoefficients", ShaderValueType.Float4, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("distance", ShaderValueType.Float), new("center", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("radii", ShaderValueType.Float3)],
            "(" + SprayFinite("origin") + "&&" + SprayFinite("direction") + "&&dot(direction,direction)>0.5&&dot(direction,direction)<1.5"
            + "&&" + SprayFinite("distance") + "&&distance>=0.0&&distance<=180.0&&" + SprayFinite("center")
            + "&&" + SprayFinite("radii") + "&&all(radii>=0.01)&&all(radii<=0.6)&&" + SprayFinite(q) + "&&" + SprayFinite(d)
            + "?float4(" + a + "," + b + ",dot(" + q + "," + q + ")-1.0,distance):float4(" + SprayInvalid + "))");
        string discriminant = "(coefficients.y*coefficients.y-coefficients.x*coefficients.z)";
        string root = "sqrt(max(" + discriminant + ",0.0))";
        string chord = "max(0.0,min(coefficients.w,(-coefficients.y+" + root + ")/coefficients.x)"
            + "-max(0.0,(-coefficients.y-" + root + ")/coefficients.x))";
        string pulse = "pow(sin(3.141592653589793*frac(meta.y/1.65+phase)),2.0)";
        string source = "(meta.w==1.0&&meta.x>bounds.z?smoothstep(0.08,0.4,meta.x)*(1.0-smoothstep(0.25,1.75," + age + ")):0.0)";
        Native(g, "tidalSprayChord", ShaderValueType.Float, ShaderSemantic.None,
            [new("coefficients", ShaderValueType.Float4), new("meta", ShaderValueType.Float4), new("moment", ShaderValueType.Float4),
                new("bounds", ShaderValueType.Float4), new("phase", ShaderValueType.Float), new("extinction", ShaderValueType.Float)],
            "(" + valid + "&&" + SprayFinite("coefficients") + "&&coefficients.x>0.0&&coefficients.w>=0.0&&coefficients.w<=180.0"
            + "&&" + SprayFinite("phase") + "&&phase>=0.0&&phase<1.0&&extinction==1.8&&" + SprayFinite(discriminant) + "?"
            + "(" + discriminant + ">0.0?" + chord + "*extinction*" + source + "*" + pulse + ":0.0):" + SprayInvalid + ")");

        var tau = g.Constant(0f);
        for (int index = 0; index < CoastalSprayCount; index++)
        {
            Vector3 support = CoastalSpraySupport(index);
            Vector3 relative = support - foam.Origin;
            Vector2 uv = new(Vector3.Dot(relative, foam.AxisU) / foam.Size.X,
                Vector3.Dot(relative, foam.AxisV) / foam.Size.Y);
            if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || uv.X < 0 || uv.Y < 0 || uv.X >= 1 || uv.Y >= 1)
                throw new InvalidOperationException("TIDAL_SPRAY_SUPPORT_OUTSIDE_CLEAR_FIELD");
            float half = .5f / foam.Resolution;
            uv = Vector2.Clamp(uv, new(half), new(1 - half));
            var meta = g.Sample(coast, g.Constant(new Vector2(uv.X * .5f, uv.Y)), g.Constant(0f));
            var moment = g.Sample(coast, g.Constant(new Vector2(.5f + uv.X * .5f, uv.Y)), g.Constant(0f));
            var phase = g.Constant((index * .173f) % 1f);
            var center = g.Call<ShaderFloat3>("tidalSprayCenter", null,
                ShaderValue.From(g.Constant(support, ShaderSemantic.WorldPosition)), ShaderValue.From(g.Component(meta, 1)),
                ShaderValue.From(phase), ShaderValue.From(g.Constant(CoastalSprayPeriodSeconds)));
            var coefficients = g.Call<ShaderFloat4>("tidalSprayCoefficients", null, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction),
                ShaderValue.From(ray.Distance), ShaderValue.From(center), ShaderValue.From(g.Constant(CoastalSprayRadii)));
            tau = g.Add(tau, g.Call<ShaderFloat>("tidalSprayChord", null, ShaderValue.From(coefficients), ShaderValue.From(meta),
                ShaderValue.From(moment), ShaderValue.From(bounds), ShaderValue.From(phase), ShaderValue.From(g.Constant(CoastalSprayExtinction))));
        }
        var transmission = g.Exp(g.Scale(tau, g.Constant(-1f)));
        var opacity = g.Subtract(g.Constant(1f), transmission);
        var sky = scene.Environment.DiffuseCube.Sample(Vector3.UnitY);
        var ambient = g.Constant(new Vector3(sky.X, sky.Y, sky.Z) * CoastalSprayAmbientScale, ShaderSemantic.LinearColor);
        var solar = g.Constant(scene.Sky.Model.DirectSunIrradiance, ShaderSemantic.LinearColor);
        var sun = g.Constant(scene.Sky.Model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
        // The Coastal Air branch has already declared this identical normalized HG phase.
        var phaseLight = g.Call<ShaderFloat>("tidalAirMistPhase", null, ShaderValue.From(ray.Direction),
            ShaderValue.From(sun), ShaderValue.From(g.Constant(MarineAnisotropy)));
        // One shared shadow visibility keeps this sparse, thin near-shore layer bounded in
        // cost. Local per-droplet shadow variation and physical multiple scattering are absent.
        Vector3 commonShadowPoint = (CoastalSpraySupport(3) + CoastalSpraySupport(4)) * .5f + new Vector3(0, .3f, 0);
        var visibility = g.ShadowVisibility(sunShadow, g.Constant(commonShadowPoint, ShaderSemantic.WorldPosition));
        var radiance = g.Scale(g.Add(ambient, g.Scale(solar, g.Multiply(phaseLight, visibility))), g.Constant(CoastalSprayAlbedo));
        var scattering = g.Scale(radiance, opacity);
        Native(g, "tidalSprayRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("s", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("t", ShaderValueType.Float)],
            "(" + SprayFinite("s") + "&&all(s>=0.0)&&" + SprayFinite("t") + "&&t>=0.0&&t<=1.0?float4(s,t):float4(" + SprayInvalid + "))");
        // Keep the eight analytic calls as reusable bounded Compute functions rather
        // than duplicating their root/intermediate guards in every lowered expression.
        g.OutlineComputeNativeFunctions("tidalSprayCenter", "tidalSprayCoefficients", "tidalSprayChord", "tidalSprayRecord");
        var record = g.Call<ShaderFloat4>("tidalSprayRecord", null, ShaderValue.From(scattering), ShaderValue.From(transmission));
        return new(scattering, transmission, record);
    }
}
