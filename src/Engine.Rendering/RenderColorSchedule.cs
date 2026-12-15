namespace Engine.Rendering;

// A frame can select among already cooked color passes and their existing buffers.
// The backend verifies this selection against the installed plan before changing descriptors.
internal sealed record RenderColorSchedule(string[] BypassedPasses, RenderColorSampleRoute[] Samples)
{
    // Sparse overrides relative to the installed pass declarations. Empty restores the cooked extents.
    internal RenderTargetExtent[] TargetExtents { get; init; } = [];
    internal string[] OmittedComputes { get; init; } = [];
    internal HeldColorPass[] HeldPasses { get; init; } = [];
}

internal readonly record struct RenderTargetExtent(string Resource, int Width, int Height);

internal readonly record struct HeldColorPass(string Id, System.Numerics.Vector4 Clear,
    string? CopyFrom = null, bool PreviousFrame = false);

internal readonly record struct RenderColorSampleRoute(string Pass, string Sampler, string? ProducerPass);

internal static class PyramidBloomPassIds
{
    internal const int Levels = 5;
    internal static string Prefilter(string id) => id + "-prefilter";
    internal static string Composite(string id) => id + "-compose";
    internal static string Blur(string id, int level, bool horizontal)
        => FormattableString.Invariant($"{id}-{(horizontal ? "h" : "v")}{level}");

    internal static IEnumerable<string> Computations(string id)
    {
        yield return Prefilter(id);
        for (int level = 1; level <= Levels; level++)
        {
            yield return Blur(id, level, horizontal: true);
            yield return Blur(id, level, horizontal: false);
        }
    }
}
