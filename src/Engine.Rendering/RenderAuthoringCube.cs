namespace Engine.Rendering;

/// <summary>Immutable owned HDR RGBA32F Cube with the exact authored mip chain.</summary>
public sealed class RenderAuthoringCube
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id { get; }
    public string ResourceId => "user-cube-" + Id;
    public TextureCubeAsset Asset { get; }
    internal RenderAuthoringCube(RenderAuthoringBuilder owner, string id, TextureCubeAsset asset) { Owner = owner; Id = id; Asset = asset; }
}

public sealed record RenderAuthoringCubeInspection(string Id, string ResourceId, TextureCubeAsset Asset);

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringCubeInspection[] cubes;
    public RenderAuthoringCubeInspection[] InspectCubes() => cubes.ToArray();
}

public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumCubes = 4;
    private readonly Dictionary<string, RenderAuthoringCube> cubes = new(StringComparer.Ordinal);
    public RenderAuthoringCube Cube(string id, TextureCubeAsset asset)
    {
        Identifier(id); ArgumentNullException.ThrowIfNull(asset);
        if (cubes.ContainsKey(id)) throw new RenderContractException("AUTHORING_CUBE_DUPLICATE");
        if (cubes.Count >= MaximumCubes) throw new RenderContractException("AUTHORING_CUBE_CAPACITY");
        var cube = new RenderAuthoringCube(this, id, asset); cubes.Add(id, cube); return cube;
    }
}

public sealed partial class RenderAuthoringSample
{
    public static RenderAuthoringSample Cube(RenderAuthoringCube cube)
    {
        ArgumentNullException.ThrowIfNull(cube);
        return new(cube.Owner, "textureCube", cube.ResourceId, ShaderSemantic.LinearColor, TextureFilter.Linear, TextureAddress.Clamp);
    }
}
