namespace Engine.Rendering;

/// <summary>Carry a repair diagnostic through an existing recoverable build boundary without losing its original code or source.</summary>
public sealed class RenderingAuthoringFailure : InvalidOperationException
{
    private readonly RenderingAuthoringDiagnostic diagnostic;
    public RenderingAuthoringDiagnostic Diagnostic => diagnostic with { ConnectionPath = (string[])diagnostic.ConnectionPath.Clone() };
    public RenderingAuthoringFailure(RenderingAuthoringDiagnostic diagnostic, Exception? inner = null)
        : base(diagnostic?.Message, inner)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        ArgumentNullException.ThrowIfNull(diagnostic.ConnectionPath);
        this.diagnostic = diagnostic with
        {
            ConnectionPath = diagnostic.ConnectionPath.Take(RenderingAuthoringDiagnostics.MaximumPathEntries).ToArray()
        };
    }
}
