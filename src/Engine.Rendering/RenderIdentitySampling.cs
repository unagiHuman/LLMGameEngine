namespace Engine.Rendering;

/// <summary>A same-frame device-depth and exact uint ObjectId pair from one declared geometry View.
/// Both attachments are borrowed; this resource has no previous-frame metadata or Motion table.</summary>
public static class RenderIdentitySampling
{
    public const string Kind = "identityDepth2D";
    public const string Capability = "surface-identity-depth-v1";
    public static bool RequiresIdentity(ShaderProgram program) => program.Resources.Any(r => r.Kind == Kind);
    public static int DescriptorCount(ShaderProgram program) => program.Resources.Count(r => r.Kind == Kind);
    public static int IdentityBinding(ShaderProgram program, string resourceName)
    {
        int index = Array.FindIndex(program.Resources.Where(r => r.Kind == Kind).ToArray(), r => r.Name == resourceName);
        if (index < 0) throw new RenderContractException("SHADER_IDENTITY_RESOURCE");
        return 5 + program.Resources.Length + (RenderMotionSampling.RequiresMotion(program) ? 1 : 0) + index;
    }
}

public sealed partial class ShaderGraphBuilder
{
    /// <summary>One declared resource permits both SampleDepth and SampleSurfaceIdentity.
    /// Sampling is nearest/clamp at LOD zero, and identities split the uint into exact low/high 16-bit components.</summary>
    public ShaderSampled2D IdentityDepth2D(string name)
        => Resource(name, RenderIdentitySampling.Kind, ShaderValueType.Float, ShaderSemantic.None);
}
