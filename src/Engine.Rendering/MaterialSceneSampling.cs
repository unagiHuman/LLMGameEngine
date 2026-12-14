namespace Engine.Rendering;

internal static class MaterialSceneSampling
{
    internal const string Color = "opaqueColor";
    internal const string Depth = "opaqueViewDepth";
    internal const float BackgroundViewDepth = 1000000f;
    internal const string ScreenUv = "screenUv";
    internal const string FragmentDepth = "fragmentViewDepth";
    internal const string TranslucentRequired = "MATERIAL_SCENE_READ_TRANSLUCENT_REQUIRED";
    internal const string ForwardSupport = "Opaque scene reads require a non-temporal Forward premultiplied surface. Use CompileTranslucentMaterial and GlslOutputs.TranslucentMaterial in GLSL, or BuildPremultipliedSurface in C#.";
    internal const int ColorBinding = 5;
    internal const int VolumeSamplerBinding = 6;
    internal const int ResolvedVolumeBinding = 7;
    internal const string VolumeScale = "threeVolumeScale";
    internal const string VolumeBlur = "threeVolumeBlur";
    internal const string VolumeRoughnessExpression = "saturate(max(rough,0.0525)+max(spread.x,max(spread.y,spread.z)))";
    internal const string VolumeBlurExpression = VolumeRoughnessExpression + "*saturate(2.0*(ior-1.0))";
    internal static bool UsesVolumeMips(ShaderProgram program) =>
        MaterialShaderAuthoring.ReadsThreeVolume(program) && program.Parameters.Any(p => p.Kind == "input" && p.Name == VolumeScale);
    internal static bool UsesResolvedVolume(ShaderProgram program) =>
        UsesVolumeMips(program) && MaterialShaderAuthoring.UsesThreePhysicalLighting(program);
    internal const int FrameBytes = 80;

    internal static bool IsResource(string kind) => kind is Color or Depth;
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
