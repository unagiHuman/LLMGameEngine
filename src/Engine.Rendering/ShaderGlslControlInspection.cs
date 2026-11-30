namespace Engine.Rendering;

public sealed record ShaderGlslEagerSite(ShaderSourceSpan? Source, string Reason);

/// <summary>Generated GPU control and source-level fallbacks. Fallback locations are available from fresh authoring.</summary>
public sealed record ShaderGlslControlInspection(int Branches, int Loops, ShaderGlslEagerSite[] EagerSites)
{
    public ShaderGlslEagerSite[] LegacyDerivativeSites { get; init; } = [];
}

public static partial class ShaderAuthoringInspection
{
    public static ShaderGlslControlInspection? InspectGlslControl(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (!program.UsesGlslRuntimeControl && !program.AuthoringWarnings.Any(IsEager)) return null;
        int branches = 0, loops = 0;
        void Count(ReadOnlySpan<ShaderNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (!ShaderGlslControl.IsOperation(node)) continue;
                if (node.Name == "if") branches++;
                if (node.Name == "loop") loops++;
            }
        }
        Count(program.NodeData);
        foreach (var function in program.GraphFunctionData) Count(function.NodeData);
        ShaderGlslEagerSite[] Sites(string code) => program.AuthoringWarnings.Where(site => site.Code == code)
            .Select(site => new ShaderGlslEagerSite(site.Source, site.Actual ?? site.Message)).Distinct().ToArray();
        return new(branches, loops, Sites("SHADER_GLSL_CONTROL_EAGER"))
        { LegacyDerivativeSites = Sites("SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE") };
    }

    internal static bool IsEager(ShaderDiagnostic diagnostic) => diagnostic.Code == "SHADER_GLSL_CONTROL_EAGER";
    internal static bool IsControlDiagnostic(ShaderDiagnostic diagnostic)
        => IsEager(diagnostic) || diagnostic.Code == "SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE";
}

public sealed partial class ShaderGraphBuilder
{
    private readonly List<ShaderDiagnostic> glslControlDiagnostics = [];
    internal void NoteGlslControlDiagnostics(IEnumerable<ShaderDiagnostic> diagnostics)
        => glslControlDiagnostics.AddRange(diagnostics.Where(ShaderAuthoringInspection.IsControlDiagnostic));
}
