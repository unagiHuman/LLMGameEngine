namespace Engine.Rendering.Browser;

// The only game-specific ABI configuration. The shared bridge contains no sample types.
public static unsafe partial class BrowserExports
{
    private static partial CodeGameSession Create(string gameId,string sourceHash)
        => Samples.LanternTrail.CodeGameCatalog.Create(gameId,sourceHash);
}
