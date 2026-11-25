namespace Engine.Rendering;

/// <summary>A complete prefiltered source for the standard Forward material lighting of a scene.</summary>
public sealed record ForwardEnvironment(EnvironmentLighting Lighting, float Intensity = 1, float WorldToEnvironmentYaw = 0)
{
    private static readonly Lazy<EnvironmentLighting> EmptyCaptureLighting = new(() =>
    {
        var source = new TextureCubeAsset(1, Enumerable.Range(0, 6).Select(_ => new float[] { 0, 0, 0, 1 }).ToArray());
        return EnvironmentLighting.FromBaked(source, source, source.ContentSha256, 1);
    });

    /// <summary>Identifier of an in-frame cube with a GPU prefilter.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ViewCaptureId { get; private init; }

    /// <summary>Read diffuse and GGX lighting from the GPU-produced scene capture.</summary>
    public static ForwardEnvironment FromScene(string captureId, float intensity = 1, float worldToEnvironmentYaw = 0)
    {
        RenderLight.ValidateId(captureId);
        var environment = new ForwardEnvironment(EmptyCaptureLighting.Value, intensity, worldToEnvironmentYaw) { ViewCaptureId = captureId };
        environment.Validate();
        return environment;
    }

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
