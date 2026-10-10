using System.Numerics;

namespace Engine.Rendering;

/// <summary>Transport-only values. Lights, shadow projection and IBL must use the same accepted frame separately.</summary>
public sealed record AtmosphereGpuFrame(Vector3 SunDirection, Vector3 SolarIrradiance,
    float ObserverAltitudeMetres, Vector3 ReferenceWorldPosition)
{
    public static AtmosphereGpuFrame FromModel(AtmosphereModel model, Vector3 referenceWorldPosition)
        => new(model.Parameters.SunDirection, model.Parameters.SolarIrradiance,
            model.Parameters.ObserverAltitudeMetres, referenceWorldPosition);

    public void Validate(AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Parameters.ValidateAltitude(ObserverAltitudeMetres);
        if (!RenderMath.Finite(SunDirection) || MathF.Abs(SunDirection.LengthSquared() - 1f) > .00001f)
            throw new RenderContractException("ATMOSPHERE_SUN_DIRECTION");
        if (!RenderMath.Finite(SolarIrradiance) || Vector3.Min(SolarIrradiance, Vector3.Zero) != Vector3.Zero
            || Vector3.Max(SolarIrradiance, new Vector3(1_000_000f)) != new Vector3(1_000_000f))
            throw new RenderContractException("ATMOSPHERE_SOLAR_IRRADIANCE");
        if (!RenderMath.Finite(ReferenceWorldPosition)) throw new RenderContractException("ATMOSPHERE_AERIAL_REFERENCE");
    }
}
