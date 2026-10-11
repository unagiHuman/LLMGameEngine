using System.Text.Json;

namespace Engine.Rendering;

/// <summary>An owned Cube connection to one logical deferred texture slot. Aliases retain distinct slots.</summary>
public sealed record RenderAuthoringCubeBindingInspection(string PassId, string Name, string ResourceId);

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringCubeBindingInspection[] cubeBindings;
    public RenderAuthoringCubeBindingInspection[] InspectCubeBindings() => cubeBindings.ToArray();
}

public sealed partial class RenderAuthoringBuilder
{
    private readonly List<RenderAuthoringCubeBindingInspection> cubeBindings = [];
    private void ValidateOwnedCubeBindings(RenderGBufferLightingBinding binding, IReadOnlyDictionary<string, RenderAuthoringCube>? handles)
    {
        if ((handles?.Count ?? 0) != binding.Cubes.Count || binding.Cubes.Keys.Any(name => handles is null || !handles.ContainsKey(name)))
            throw new RenderContractException("AUTHORING_LIGHTING_CUBE_BINDINGS");
        foreach (var pair in handles ?? new Dictionary<string, RenderAuthoringCube>())
        {
            Identifier(pair.Key);
            if (pair.Value is null || !ReferenceEquals(pair.Value.Owner, this)) throw new RenderContractException("AUTHORING_CUBE_OWNER");
            if (binding.Cubes[pair.Key].ContentSha256 != pair.Value.Asset.ContentSha256) throw new RenderContractException("AUTHORING_LIGHTING_CUBE_ASSET");
        }
    }
    private void CaptureCubes(string id, IReadOnlyDictionary<string, RenderAuthoringCube>? handles)
    {
        if (handles is not null) foreach (var pair in handles.OrderBy(p => p.Key, StringComparer.Ordinal)) cubeBindings.Add(new(id, pair.Key, pair.Value.ResourceId));
    }
}

public static partial class RenderAuthoringPlanJson
{
    private static void WriteCubeBindings(Utf8JsonWriter writer, RenderAuthoringPlan plan)
    {
        if (plan.InspectCubeBindings().Length == 0) return;
        writer.WriteStartArray("cubeBindings");
        foreach (var binding in plan.InspectCubeBindings())
        { writer.WriteStartObject(); writer.WriteString("passId", binding.PassId); writer.WriteString("name", binding.Name); writer.WriteString("resource", binding.ResourceId); writer.WriteEndObject(); }
        writer.WriteEndArray();
    }
    private static Dictionary<string, Dictionary<string, RenderAuthoringCube>> ReadCubeBindings(JsonElement root, Dictionary<string, RenderAuthoringCube> cubes)
    {
        var result = new Dictionary<string, Dictionary<string, RenderAuthoringCube>>(StringComparer.Ordinal);
        if (!root.TryGetProperty("cubeBindings", out var array)) return result;
        int passCapacity = Text(root, "resourceProfile") == nameof(RenderAuthoringResourceProfile.BoundedComposition) ? RenderAuthoringBuilder.MaximumCompositionPasses : RenderAuthoringBuilder.MaximumExtendedPasses;
        Array(array, passCapacity * MaterialProgramBinding.MaximumTextures);
        if (array.GetArrayLength() == 0) throw new RenderContractException("AUTHORING_PLAN_JSON_VERSION");
        foreach (var entry in array.EnumerateArray())
        {
            Keys(entry, "passId", "name", "resource"); string pass = Text(entry, "passId"), name = Text(entry, "name"), resource = Text(entry, "resource");
            RenderAuthoringBuilder.Identifier(pass); RenderAuthoringBuilder.Identifier(name);
            if (!cubes.TryGetValue(resource, out var cube)) throw new RenderContractException("AUTHORING_PLAN_CUBE_BINDING_RESOURCE");
            if (!result.TryGetValue(pass, out var handles)) { handles = new(StringComparer.Ordinal); result.Add(pass, handles); }
            if (!handles.TryAdd(name, cube)) throw new RenderContractException("AUTHORING_PLAN_CUBE_BINDING_DUPLICATE");
        }
        return result;
    }
}
