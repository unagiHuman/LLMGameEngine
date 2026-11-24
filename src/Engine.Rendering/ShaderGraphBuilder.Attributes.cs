namespace Engine.Rendering;

public sealed partial class ShaderGraphBuilder
{
    /// <summary>Read one named mesh attribute as a local vertex input. The material and mesh must declare the same type.</summary>
    public ShaderExpr<T> VertexAttribute<T>(string name) where T : struct => Attribute<T>(name, false);

    /// <summary>Read one named scalar or vector belonging to the current instance.</summary>
    public ShaderExpr<T> InstanceAttribute<T>(string name) where T : struct => Attribute<T>(name, true);

    /// <summary>Read the linear RGBA stream in a vertex program.</summary>
    public ShaderExpr<ShaderFloat4> VertexColor() => ReuseInput<ShaderFloat4>(MaterialAttributeInputs.VertexColor, ShaderSemantic.None);

    private ShaderExpr<T> Attribute<T>(string name, bool perInstance) where T : struct
    {
        ForwardAttribute.ValidateName(name);
        if (ShaderTypes.Type<T>() is not (ShaderValueType.Float or ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4))
            throw new RenderContractException("FORWARD_ATTRIBUTE_TYPE", $"Attribute '{name}' must be a scalar or vector float.");
        return ReuseInput<T>(MaterialAttributeInputs.ParameterName(name, perInstance), ShaderSemantic.None);
    }
}
