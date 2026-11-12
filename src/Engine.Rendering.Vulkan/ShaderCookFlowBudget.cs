using System.Globalization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class ShaderDevelopmentCooker
{
    // A caller may opt in for an existing game-owned Cook without rewriting its
    // source. An explicit constructor budget always takes precedence.
    private static ShaderCookCacheBudget? ResolveFlowCacheBudget(ShaderCookCacheBudget? explicitBudget,string? persistentDirectory)
    {
        if(explicitBudget is not null||persistentDirectory is null)return explicitBudget;
        string? value=Environment.GetEnvironmentVariable("ENGINE_SHADER_CACHE_FILE_BYTES");
        if(value is null)return null;
        if(!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int fileBytes))throw new RenderContractException("AUTHORING_CACHE_BUDGET_POLICY");
        var b=ShaderCookCacheBudget.Compatibility;
        var selected=new ShaderCookCacheBudget(fileBytes,b.EntryBytes,b.MemoryBytes,b.PersistentBytes,b.MemoryEntries,b.PersistentEntries);
        Console.Error.WriteLine($"GAME_SHADER_CACHE_EXPLICIT_BUDGET: fileBytes={fileBytes}");
        return selected;
    }
}
