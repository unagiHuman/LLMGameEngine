using System;
using Engine.Rendering.Vulkan;

public static class CookDiagnostics
{
    public static void Report(RenderAuthoringBuildResult result)
    {
        foreach (var diagnostic in result.Diagnostics) Console.WriteLine(diagnostic);
        Console.WriteLine($"memory hits: {result.CacheHits}; disk hits: {result.PersistentCacheHits}");
    }
}
