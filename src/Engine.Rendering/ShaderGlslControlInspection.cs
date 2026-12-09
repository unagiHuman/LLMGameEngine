namespace Engine.Rendering;

public sealed record ShaderGlslEagerSite(ShaderSourceSpan? Source, string Reason)
{
    public string? Hint { get; init; }
}

/// <summary>Generated GPU control and source-level fallbacks. Fallback locations are available from fresh authoring.</summary>
public sealed record ShaderGlslControlInspection(int Branches, int Loops, ShaderGlslEagerSite[] EagerSites)
{
    public ShaderGlslEagerSite[] LegacyDerivativeSites { get; init; } = [];
    public int Eager => EagerSites.Length;
    public string OptIn => "glsl." + nameof(ShaderGlslCompiler.PreferRuntimeBranches);
    public bool? PreferRuntimeBranches { get; init; }
}

public static partial class ShaderAuthoringInspection
{
    public static ShaderGlslControlInspection? InspectGlslControl(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        var diagnostics = program.AuthoringDiagnostics;
        var preference = diagnostics.FirstOrDefault(d => d.Code == GlslPreference);
        if (!program.UsesGlslRuntimeControl && preference is null && !diagnostics.Any(IsEager)) return null;
        int branches = 0, loops = 0;
        void Count(ReadOnlySpan<ShaderNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (!ShaderGlslControl.IsOperation(node)) continue;
                if (node.Name is "if" or "discard-coverage") branches++;
                if (node.Name is "loop" or "fixed-loop") loops++;
            }
        }
        Count(program.NodeData);
        foreach (var function in program.GraphFunctionData) Count(function.NodeData);
        ShaderGlslEagerSite[] Sites(string code) => diagnostics.Where(site => site.Code == code)
            .GroupBy(site => site.Source).Select(group => group.FirstOrDefault(site => site.Hint is not null) ?? group.First())
            .Select(site => new ShaderGlslEagerSite(site.Source, site.Actual ?? site.Message) { Hint = site.Hint }).ToArray();
        return new(branches, loops, Sites("SHADER_GLSL_CONTROL_EAGER"))
        {
            LegacyDerivativeSites = Sites("SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE"),
            PreferRuntimeBranches = preference is null ? null : preference.Actual == "true"
        };
    }

    internal const string GlslPreference = nameof(ShaderGlslCompiler.PreferRuntimeBranches);
    internal static bool IsEager(ShaderDiagnostic diagnostic) => diagnostic.Code == "SHADER_GLSL_CONTROL_EAGER";
    internal static bool IsControlDiagnostic(ShaderDiagnostic diagnostic)
        => IsEager(diagnostic) || diagnostic.Code is "SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE" or "SHADER_GLSL_DISCARD_DEFERRED";
}

public sealed partial class ShaderGraphBuilder
{
    private readonly List<ShaderDiagnostic> glslControlDiagnostics = [];
    internal void NoteGlslControlDiagnostics(IEnumerable<ShaderDiagnostic> diagnostics, bool? preferRuntimeBranches = null)
    {
        if (preferRuntimeBranches is { } enabled)
            glslControlDiagnostics.Add(new(ShaderAuthoringInspection.GlslPreference, "info", "GLSL branch preference.",
                Actual: enabled ? "true" : "false"));
        glslControlDiagnostics.AddRange(diagnostics.Where(ShaderAuthoringInspection.IsControlDiagnostic));
    }
}
