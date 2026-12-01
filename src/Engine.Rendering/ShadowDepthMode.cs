namespace Engine.Rendering;

/// <summary>Cook policy for the depth pass of an authored cutout material.</summary>
public enum ShadowDepthMode
{
    /// <summary>Use the existing Surface validation and sampling rules.</summary>
    Legacy,
    /// <summary>Evaluate coverage and the vertex outputs consumed by the depth pass.</summary>
    Coverage,
    /// <summary>Evaluate coverage and use shadow-projected mip selection for eligible LOD-zero image reads.</summary>
    CoverageProjectedMip
}
