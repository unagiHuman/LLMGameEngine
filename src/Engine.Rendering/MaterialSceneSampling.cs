namespace Engine.Rendering;

internal static class MaterialSceneSampling
{
    internal const string Color = "opaqueColor";
    internal const string Depth = "opaqueViewDepth";
    internal const string ScreenUv = "screenUv";
    internal const string FragmentDepth = "fragmentViewDepth";
    internal const string TranslucentRequired = "MATERIAL_SCENE_READ_TRANSLUCENT_REQUIRED";
    internal const string ForwardSupport = "Opaque scene reads require a non-temporal Forward premultiplied surface. Use CompileTranslucentMaterial and GlslOutputs.TranslucentMaterial in GLSL, or BuildPremultipliedSurface in C#.";
    internal const int ColorBinding = 5;
    internal const int FrameBytes = 80;

    internal static bool IsResource(string kind) => kind is Color or Depth;
    internal static bool IsGlslInput(string name) => name is Color or Depth or "vScreenUv" or "vViewDepth";
    internal static bool ReadsColor(ShaderProgram program) => HasResource(program, Color);
    internal static bool ReadsDepth(ShaderProgram program) => HasResource(program, Depth);
    internal static bool UsesScreenUv(ShaderProgram program) => HasInput(program, ScreenUv);
    internal static bool UsesFragmentDepth(ShaderProgram program) => HasInput(program, FragmentDepth);
    internal static bool UsesFrame(ShaderProgram program) => ReadsDepth(program) || UsesScreenUv(program);
    internal static bool UsesScene(ShaderProgram program)
        => ReadsColor(program) || ReadsDepth(program) || UsesScreenUv(program) || UsesFragmentDepth(program);

    internal static bool HasUserResources(ShaderProgram program)
    {
        foreach(var resource in program.ResourceData)
            if(!IsResource(resource.Kind))return true;
        return false;
    }

    private static bool HasResource(ShaderProgram program,string kind)
    {
        foreach(var resource in program.ResourceData)
            if(resource.Kind==kind)return true;
        return false;
    }

    private static bool HasInput(ShaderProgram program,string name)
    {
        if(program.SurfaceOutputs is null)return false;
        foreach(var node in program.NodeData)
            if(node.Operation==ShaderOperation.Input&&node.Name==name)return true;
        return false;
    }
}
