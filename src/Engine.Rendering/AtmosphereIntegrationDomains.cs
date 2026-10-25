using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit target-owned domains for the analytic atmosphere. The spherical interval is
/// still validated eagerly; this does not infer an occupancy hierarchy from an arbitrary callback.</summary>
internal static class AtmosphereIntegrationDomains
{
    private static readonly ShaderSourceSpan Source = new("<AtmosphereGpuShader>", Symbol: "AtmosphereGpuShader");

    internal static (ShaderExpr<ShaderFloat3> Scattering, ShaderExpr<ShaderFloat3> Transmission) Integrate(
        ShaderGraphBuilder g, ShaderVolumeFogRay ray, ShaderExpr<ShaderBool> background,
        AtmosphereParameters p, ShaderAtmosphereGpuFrame frame, AtmosphereGpuLightingBuilder lighting, int steps,
        ShaderExpr<ShaderFloat3> origin, ShaderExpr<ShaderFloat> radius, ShaderExpr<ShaderFloat> top,
        ShaderExpr<ShaderFloat> scale, ShaderExpr<ShaderFloat> distance, ShaderExpr<ShaderFloat2> phase,
        ShaderExpr<ShaderFloat3> betaR, ShaderExpr<ShaderFloat3> betaM,
        ShaderExpr<ShaderFloat3> absorbM, ShaderExpr<ShaderFloat3> absorbO,
        ShaderExpr<ShaderFloat> closest, ShaderExpr<ShaderFloat> count, ShaderExpr<ShaderFloat> left,
        ShaderExpr<ShaderFloat3> scattering, ShaderExpr<ShaderFloat3> transmission)
    {
        bool skipSpace = RenderBuildConfiguration.UseVolumeSpatialSkipping;
        float cutoff = RenderBuildConfiguration.VolumeTransmittanceCutoff;
        // Retain guarded helper calls for this explicit conditional Compute policy, as
        // the cloud integration path does. Numeric and division checks are not removed.
        g.OutlineComputeValidation();
        // The eager implementation validates the unit sun direction at every sample. Keep
        // that frame contract even when all sample-local lighting callbacks are skipped.
        var originAltitude = Call<ShaderFloat>(g, "atmosphereAerialAltitude", origin, radius, frame.ObserverAltitudeMetres);
        _ = Call<ShaderFloat>(g, "atmosGpuRadialCos", origin, frame.SunDirection, radius, originAltitude, frame.ObserverAltitudeMetres);
        for (int i = 0; i < steps; i++)
        {
            var segment = Call<ShaderFloat2>(g, "atmosGpuSegment", distance, closest, g.Constant((float)i), count, left);
            var midpoint = g.Select(background, Call<ShaderFloat>(g, "atmosGpuX", segment), g.Scale(distance, g.Constant((i + .5f) / steps)));
            var length = g.Select(background, Call<ShaderFloat>(g, "atmosGpuY", segment), g.Scale(distance, g.Constant(1f / steps)));
            var enabled = ActiveTransmission(g, transmission, cutoff);
            if (skipSpace) enabled = g.Select(g.Less(g.Constant(0f), length), enabled, g.Constant(false));

            // One returned record keeps density and altitude in the same lexical domain.
            // All frame/ray inputs, the spherical interval and segment lengths remain eager.
            var densityAltitude = g.When(enabled, g.Constant(Vector4.Zero), () =>
            {
                var point = Call<ShaderFloat3>(g, "atmosphereAerialPoint", origin, ray.Direction, midpoint);
                var altitude = Call<ShaderFloat>(g, "atmosphereAerialAltitude", point, radius, frame.ObserverAltitudeMetres);
                var density = Call<ShaderFloat3>(g, "atmosphereAerialDensity", altitude, top, g.Constant(p.RayleighScaleHeightMetres),
                    g.Constant(p.MieScaleHeightMetres), g.Constant(p.OzoneCentreAltitudeMetres), g.Constant(p.OzoneHalfWidthMetres));
                return g.Compose(density, altitude);
            }, Source);
            var densityValue = g.Rgb(densityAltitude);
            var extinction = Call<ShaderFloat3>(g, "atmosphereAerialExtinction", densityValue, betaR, betaM, absorbM, absorbO);
            var participating = enabled;
            if (skipSpace)
                participating = g.Select(g.Less(g.Constant(0f), LargestComponent(g, extinction)), enabled, g.Constant(false));
            var scatteringActive = participating;
            if (skipSpace)
            {
                var coefficients = g.Add(g.Scale(betaR, g.Component(densityAltitude, 0)), g.Scale(betaM, g.Component(densityAltitude, 1)));
                scatteringActive = g.Select(g.Less(g.Constant(0f), LargestComponent(g, coefficients)), participating, g.Constant(false));
            }
            var tau = g.Scale(extinction, length);
            var previousScattering = scattering;
            var previousTransmission = transmission;
            scattering = g.When(scatteringActive, previousScattering, () =>
            {
                var point = Call<ShaderFloat3>(g, "atmosphereAerialPoint", origin, ray.Direction, midpoint);
                var altitude = g.Component(densityAltitude, 3);
                var sunMu = Call<ShaderFloat>(g, "atmosGpuRadialCos", point, frame.SunDirection, radius, altitude, frame.ObserverAltitudeMetres);
                var world = Call<ShaderFloat3>(g, "atmosGpuWorld", point, frame.ReferenceWorldPosition, scale);
                var incident = lighting(new(world, altitude, sunMu));
                var source = Call<ShaderFloat3>(g, "atmosphereAerialSource", densityValue, betaR, betaM, phase, incident.DirectSolarIrradiance);
                var isotropic = Call<ShaderFloat3>(g, "atmosGpuIsotropicSource", densityValue, betaR, betaM, incident.IsotropicRadiance);
                var integral = Call<ShaderFloat3>(g, "atmosphereAerialSegment", tau, length);
                return g.Add(previousScattering, g.Multiply(g.Multiply(g.Add(source, isotropic), integral), previousTransmission));
            }, Source);
            // A skipped density record is exactly zero, so tau is zero and attenuation
            // is one. Keep this cheap guarded update eager instead of a third dependent
            // conditional accumulator. Pure absorption still advances transmission.
            transmission = g.Multiply(previousTransmission, Call<ShaderFloat3>(g, "atmosphereAerialAttenuation", tau));
        }
        return (scattering, transmission);
    }

    internal static ShaderExpr<ShaderFloat3> AddGround(ShaderGraphBuilder g, ShaderExpr<ShaderBool> background,
        ShaderExpr<ShaderFloat2> interval, ShaderExpr<ShaderFloat3> terminal,
        ShaderExpr<ShaderFloat> terminalAltitude, ShaderExpr<ShaderFloat> terminalMu,
        ShaderAtmosphereGpuFrame frame, ShaderExpr<ShaderFloat> scale, AtmosphereGpuGroundBuilder ground,
        ShaderExpr<ShaderFloat3> scattering, ShaderExpr<ShaderFloat3> transmission)
    {
        var hit = g.Select(background, g.Less(g.Constant(.5f), Call<ShaderFloat>(g, "atmosGpuY", interval)), g.Constant(false));
        var enabled = g.Select(hit, ActiveTransmission(g, transmission, RenderBuildConfiguration.VolumeTransmittanceCutoff), g.Constant(false));
        return g.When(enabled, scattering, () =>
        {
            var value = ground(new(Call<ShaderFloat3>(g, "atmosGpuWorld", terminal, frame.ReferenceWorldPosition, scale), terminalAltitude, terminalMu));
            return g.Add(scattering, g.Multiply(value, transmission));
        }, Source);
    }

    // The whole RGB path must be attenuated. A single extinguished colour channel cannot
    // terminate the other channels; equality with the explicit cutoff terminates as well.
    private static ShaderExpr<ShaderBool> ActiveTransmission(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat3> transmission, float cutoff)
        => AtmosphereIntegrationTransmission.Active(g, transmission, cutoff);

    private static ShaderExpr<ShaderFloat> LargestComponent(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> value)
    {
        var record = g.Compose(value, g.Constant(0f));
        return g.Max(g.Component(record, 0), g.Max(g.Component(record, 1), g.Component(record, 2)));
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

/// <summary>One pure bounded RGB predicate shared by both atmosphere integration APIs.
/// Transmission is an already eagerly checked numeric node; no numeric check is omitted.</summary>
internal static class AtmosphereIntegrationTransmission
{
    private static readonly ShaderSourceSpan Source = new("<AtmosphereIntegrationTransmission>", Symbol: "AtmosphereIntegrationTransmission");

    internal static ShaderExpr<ShaderBool> Active(ShaderGraphBuilder g,
        ShaderExpr<ShaderFloat3> transmission, float cutoff)
    {
        if (cutoff == 0f) return g.Constant(true);
        const string name = "atmosphereIntegrationContinueRgb";
        g.EnsureNative(new(name, ShaderValueType.Bool, ShaderSemantic.None,
            [new("transmission", ShaderValueType.Float3), new("epsilon", ShaderValueType.Float)],
            "(transmission.x>epsilon||transmission.y>epsilon||transmission.z>epsilon)",
            [ShaderStage.Compute], ["float32"]) { Source = Source });
        return g.Call<ShaderBool>(name, Source, ShaderValue.From(transmission), ShaderValue.From(g.Constant(cutoff, Source)));
    }
}
