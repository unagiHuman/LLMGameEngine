namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    public const string StraightAlphaSurfaceBindingAbi="engine-straight-alpha-surface-v1";
    private const string StraightAlphaPrefix="engineStraightAlpha_";
    /// <summary>Owned Surface IR marker for straight RGB and unit coverage in HDR Forward or a Deferred sorted layer.</summary>
    public static string StraightAlphaEntryPoint(string entry)
    {if(!ShaderTypes.Identifier(entry))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_ENTRY");return StraightAlphaPrefix+entry;}
    internal static bool IsStraightAlphaEntry(string entry)=>entry.StartsWith(StraightAlphaPrefix,StringComparison.Ordinal);
    public static bool IsStraightAlpha(ShaderProgram program)=>program.SurfaceOutputs is not null&&IsStraightAlphaEntry(program.EntryPoint);
    public static ShaderProgram StraightAlphaFragment()
    {
        var b=new ShaderGraphBuilder();
        var color=b.Multiply(b.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),b.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        return b.BuildSurface(StraightAlphaEntryPoint("surface"),new ShaderMaterialSurface(color,b.Uniform<ShaderFloat>("metallic"),b.Uniform<ShaderFloat>("roughness"),b.Constant(System.Numerics.Vector3.Zero,ShaderSemantic.LinearColor),b.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));
    }
}

public sealed partial class ShaderGraphBuilder
{
    /// <summary>Build a straight-alpha Surface with optional authored nonnegative LinearColor radiance.
    /// Coverage is BaseColor.W; emission is added once and the raster blend applies coverage once.
    /// The identity vertex and instance inputs are supported; external resources and temporal inputs are rejected.</summary>
    public ShaderProgram BuildStraightAlphaSurface(string entry,ShaderMaterialSurface surface)
    {
        var program=BuildSurface(MaterialShaderAuthoring.StraightAlphaEntryPoint(entry),surface);
        if(MaterialShaderAuthoring.IsBound(program))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_DEFAULT_INPUTS_REQUIRED");
        MaterialShaderAuthoring.Validate(program,MaterialShaderAuthoring.Vertex());
        return program;
    }
    /// <summary>Build an explicitly bound identity-vertex straight-alpha Surface. Register this exact program
    /// with the sorted layer ID and bind every selected Material to it. Texture2D, user Uniforms and one
    /// non-cascaded owned directional Shadow are supported; no implicit Scene Light table is inherited.</summary>
    public ShaderProgram BuildBoundStraightAlphaSurface(string entry,ShaderMaterialSurface surface)
    {
        var program=BuildSurface(MaterialShaderAuthoring.StraightAlphaEntryPoint(entry),surface);
        MaterialShaderAuthoring.Validate(program,MaterialShaderAuthoring.Vertex());
        if(!MaterialShaderAuthoring.IsBound(program))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_BINDING_REQUIRED");
        return program;
    }
}
