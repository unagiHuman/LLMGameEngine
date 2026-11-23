namespace Engine.Rendering;

/// <summary>A complete prefiltered source for the standard Forward material lighting of a scene.</summary>
public sealed record ForwardEnvironment(EnvironmentLighting Lighting, float Intensity = 1, float WorldToEnvironmentYaw = 0)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Lighting);
        ValidateIntensity(Intensity);
        if (!float.IsFinite(WorldToEnvironmentYaw)) throw new RenderContractException("ENVIRONMENT_YAW");
    }

    internal static void ValidateIntensity(float intensity)
    {
        if (!float.IsFinite(intensity) || intensity is < 0 or > 10000)
            throw new RenderContractException("ENVIRONMENT_INTENSITY");
    }
}

/// <summary>Independent cube background. Blurriness selects a fractional GGX mip.</summary>
public sealed record ForwardEnvironmentBackground(TextureCubeAsset Cube, float Blurriness = 0,
    float Intensity = 1, float WorldToEnvironmentYaw = 0)
{
    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Cube);
        ForwardEnvironment.ValidateIntensity(Intensity);
        if (!float.IsFinite(WorldToEnvironmentYaw)) throw new RenderContractException("ENVIRONMENT_YAW");
        if (!float.IsFinite(Blurriness) || Blurriness is < 0 or > 1)
            throw new RenderContractException("ENVIRONMENT_BACKGROUND_BLURRINESS");
    }
}
