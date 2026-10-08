namespace Engine.Rendering;

/// <summary>One prepared atmosphere source shared by background, solar lighting and environment convolution.</summary>
public sealed class AtmosphereSky
{
    public AtmosphereModel Model { get; }
    public TextureCubeAsset Radiance { get; }
    public string SourceHash => Model.SourceHash;
    private AtmosphereSky(AtmosphereModel model, TextureCubeAsset radiance)
    { Model = model; Radiance = radiance; }

    /// <summary>Explicit creation job, never implicit per-frame work. The solar disc is excluded from the owned HDR Cube.</summary>
    public static AtmosphereSky Create(AtmosphereModel model, int faceSize = 32)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new(model, model.BakeSkyRadiance(faceSize));
    }

    /// <summary>Convolve precisely the same HDR sky displayed in the background. Direct solar irradiance remains separate.</summary>
    public EnvironmentLighting BakeEnvironment(int diffuseSize = 4, int specularSize = 16, int samples = 64)
        => EnvironmentLighting.Bake(Radiance, diffuseSize, specularSize, samples);
}
