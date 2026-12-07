#if SHADER_DEVELOPMENT_WORKER
namespace Engine.Rendering.Vulkan;

/// <summary>Opt-in iteration compiler transport. The ordinary package, provenance and product checks still run.</summary>
public interface IShaderDevelopmentCompiler
{
    ShaderDevelopmentCompilerOutput Compile(string compiler, string source, string entry, string stage,
        int productMaximum, CancellationToken cancellation, Action? processStarted);
}

public sealed record ShaderDevelopmentCompilerOutput(bool Success, string Diagnostic, byte[] Binary, byte[] Reflection)
{
    internal int? ProcessExitCode { get; init; }
}

/// <summary>Explicit opt-in for independent concurrent Compile calls.</summary>
public interface IParallelShaderDevelopmentCompiler : IShaderDevelopmentCompiler { }

#endif
