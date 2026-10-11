namespace Engine.Rendering;

/// <summary>Owned source-game configuration for a static build. Without an explicit scope, desktop callers retain normal environment behavior.</summary>
public static class RenderBuildConfiguration
{
    [ThreadStatic] private static IReadOnlyDictionary<string,string?>? values;
    public static string? GetEnvironmentVariable(string name) => values is {} owned?owned.GetValueOrDefault(name):Environment.GetEnvironmentVariable(name);
    public static IDisposable Own(IReadOnlyDictionary<string,string?> configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);var previous=values;
        values=configuration.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        return new Scope(previous,Environment.CurrentManagedThreadId);
    }
    private sealed class Scope(IReadOnlyDictionary<string,string?>? previous,int thread):IDisposable
    {
        private bool disposed;
        public void Dispose()
        {if(disposed)return;if(thread!=Environment.CurrentManagedThreadId)throw new RenderContractException("BUILD_CONFIGURATION_THREAD");values=previous;disposed=true;}
    }
}
