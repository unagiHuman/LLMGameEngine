namespace Engine.Rendering;

/// <summary>Explicit HDR Cube sampling extension for ordinary Color and numerical Compute programs.</summary>
public static class RenderCubeSampling
{
    public const string Capability = "sampled-cube-explicit-lod";
    public const int IrSchemaVersion = 18;
    private const string AbiSuffix = "-cube-v1";
    public static bool RequiresCube(ShaderProgram program) => program.Resources.Any(r => r.Kind == "textureCube");
    public static bool IsGeneric(ShaderProgram program) => program.Stage==ShaderStage.Compute&&program.SurfaceOutputs is null
        &&!RenderGBufferSampling.RequiresGBuffer(program)&&RequiresCube(program);
    public static bool UsesCubeAbi(string abi) => abi.EndsWith(AbiSuffix, StringComparison.Ordinal);
    public static string WithoutCubeAbi(string abi) => UsesCubeAbi(abi) ? abi[..^AbiSuffix.Length] : abi;
    public static string WithCubeAbi(string abi, ShaderProgram program) => RequiresCube(program)&&!UsesCubeAbi(abi) ? abi + AbiSuffix : abi;
    public static int SamplerBinding(ShaderProgram program) => 5 + program.Resources.Length
        + (RenderMotionSampling.RequiresMotion(program) ? 1 : 0) + RenderIdentitySampling.DescriptorCount(program) + (RenderShadowSampling.RequiresCascades(program) ? 3 : 0);
}
