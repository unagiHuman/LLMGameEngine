using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit target-owned evaluation domains for the bounded immutable aerial source.
/// Midpoint positions, spherical altitude and ray/local range validation retain their original lattice.</summary>
internal static class AtmosphereAerialIntegrationDomains
{
    private static readonly ShaderSourceSpan Source = new("<AtmosphereShader>", Symbol: "AtmosphereShader");

    internal static (ShaderExpr<ShaderFloat3> Scattering, ShaderExpr<ShaderFloat3> Transmission) Integrate(
        ShaderGraphBuilder g, ShaderVolumeFogRay ray, int steps, string[] solarFunctions,
        ShaderExpr<ShaderFloat3> origin, ShaderExpr<ShaderFloat> step,
        ShaderExpr<ShaderFloat> radius, ShaderExpr<ShaderFloat> observerAltitude,
        ShaderExpr<ShaderFloat> top, ShaderExpr<ShaderFloat> scaleR, ShaderExpr<ShaderFloat> scaleM,
        ShaderExpr<ShaderFloat> ozoneCentre, ShaderExpr<ShaderFloat> ozoneWidth,
        ShaderExpr<ShaderFloat3> betaR, ShaderExpr<ShaderFloat3> betaM,
        ShaderExpr<ShaderFloat3> absorbM, ShaderExpr<ShaderFloat3> absorbO, ShaderExpr<ShaderFloat2> phase,
        ShaderExpr<ShaderFloat> solarBoundary1, ShaderExpr<ShaderFloat> solarBoundary2, ShaderExpr<ShaderFloat> solarBoundary3,
        ShaderExpr<ShaderFloat3> scattering, ShaderExpr<ShaderFloat3> transmission)
    {
        bool skipSpace = RenderBuildConfiguration.UseVolumeSpatialSkipping;
        float cutoff = RenderBuildConfiguration.VolumeTransmittanceCutoff;
        // Keep the guarded Compute helpers as calls through the conditional accumulator
        // chain. This affects only the explicitly selected target-owned policy.
        g.OutlineComputeValidation();
        for (int i = 0; i < steps; i++)
        {
            var midpoint = g.Scale(step, g.Constant(i + .5f, Source), Source);
            var point = Call<ShaderFloat3>(g, "atmosphereAerialPoint", origin, ray.Direction, midpoint);
            var altitude = Call<ShaderFloat>(g, "atmosphereAerialAltitude", point, radius, observerAltitude);
            // Altitude is still eagerly validated at every original midpoint. No coarse
            // march changes the sample lattice or invents density bounds for this source.
            var enabled = ActiveTransmission(g, transmission, cutoff);
            if (skipSpace)
            {
                var inAltitudeDomain = g.Select(g.Less(altitude, g.Constant(0f, Source), Source), g.Constant(false),
                    g.Select(g.Less(top, altitude, Source), g.Constant(false), g.Constant(true), Source), Source);
                enabled = g.Select(g.Less(g.Constant(0f, Source), step, Source),
                    g.Select(inAltitudeDomain, enabled, g.Constant(false), Source), g.Constant(false), Source);
            }
            var density = g.When(enabled, g.Constant(Vector3.Zero, source: Source),
                () => Call<ShaderFloat3>(g, "atmosphereAerialDensity", altitude, top, scaleR, scaleM, ozoneCentre, ozoneWidth), Source);
            var extinction = Call<ShaderFloat3>(g, "atmosphereAerialExtinction", density, betaR, betaM, absorbM, absorbO);
            var participating = enabled;
            var scatteringActive = enabled;
            if (skipSpace)
            {
                participating = g.Select(g.Less(g.Constant(0f, Source), LargestComponent(g, extinction), Source), enabled, g.Constant(false), Source);
                var record = g.Compose(density, g.Constant(0f, Source), Source);
                var coefficients = g.Add(g.Scale(betaR, g.Component(record, 0), Source), g.Scale(betaM, g.Component(record, 1), Source), Source);
                scatteringActive = g.Select(g.Less(g.Constant(0f, Source), LargestComponent(g, coefficients), Source), participating, g.Constant(false), Source);
            }
            var tau = g.Scale(extinction, step, Source);
            var previousScattering = scattering;
            var previousTransmission = transmission;
            scattering = g.When(scatteringActive, previousScattering, () =>
            {
                var solar = Solar(g, altitude, solarFunctions, solarBoundary1, solarBoundary2, solarBoundary3);
                var source = Call<ShaderFloat3>(g, "atmosphereAerialSource", density, betaR, betaM, phase, solar);
                var integral = Call<ShaderFloat3>(g, "atmosphereAerialSegment", tau, step);
                return g.Add(previousScattering, g.Multiply(g.Multiply(source, integral, Source), previousTransmission, Source), Source);
            }, Source);
            // Zero fallback density makes tau zero and attenuation exactly one. The
            // guarded cheap transmission update stays eager, matching the cloud path;
            // absorption advances T even when no scattering illumination is needed.
            transmission = g.Multiply(previousTransmission, Call<ShaderFloat3>(g, "atmosphereAerialAttenuation", tau), Source);
        }
        return (scattering, transmission);
    }

    private static ShaderExpr<ShaderFloat3> Solar(ShaderGraphBuilder g, ShaderExpr<ShaderFloat> altitude,
        string[] names, ShaderExpr<ShaderFloat> boundary1, ShaderExpr<ShaderFloat> boundary2, ShaderExpr<ShaderFloat> boundary3)
    {
        var below1 = g.Less(altitude, boundary1, Source);
        var below2 = g.Less(altitude, boundary2, Source);
        var below3 = g.Less(altitude, boundary3, Source);
        var empty = g.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Source);
        var solar0 = g.When(below1, empty, () => Call<ShaderFloat3>(g, names[0], altitude), Source);
        var solar1 = g.When(g.Select(below1, g.Constant(false), below2, Source), empty,
            () => Call<ShaderFloat3>(g, names[1], altitude), Source);
        var solar2 = g.When(g.Select(below2, g.Constant(false), below3, Source), empty,
            () => Call<ShaderFloat3>(g, names[2], altitude), Source);
        var solar3 = g.When(g.Select(below3, g.Constant(false), g.Constant(true), Source), empty,
            () => Call<ShaderFloat3>(g, names[3], altitude), Source);
        return g.Select(below1, solar0, g.Select(below2, solar1, g.Select(below3, solar2, solar3, Source), Source), Source);
    }

    private static ShaderExpr<ShaderBool> ActiveTransmission(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> transmission, float cutoff)
        => AtmosphereIntegrationTransmission.Active(g, transmission, cutoff);

    private static ShaderExpr<ShaderFloat> LargestComponent(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> value)
    {
        var record = g.Compose(value, g.Constant(0f, Source), Source);
        return g.Max(g.Component(record, 0), g.Max(g.Component(record, 1), g.Component(record, 2), Source), Source);
    }

    private static ShaderExpr<T> Call<T>(ShaderGraphBuilder g, string name, params object[] values) where T : struct
        => g.Call<T>(name, Source, values.Select(value => value switch
        {
            ShaderExpr<ShaderFloat> x => ShaderValue.From(x),
            ShaderExpr<ShaderFloat2> x => ShaderValue.From(x),
            ShaderExpr<ShaderFloat3> x => ShaderValue.From(x),
            _ => throw new RenderContractException("ATMOSPHERE_SHADER_ARGUMENT")
        }).ToArray());
}
