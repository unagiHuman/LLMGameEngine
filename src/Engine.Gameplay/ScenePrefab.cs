using System.Text.Json;

namespace Engine.Gameplay;

public sealed record GamePrefab(int SchemaVersion, string Id, SphereBody Body, StaticBox[] Boxes);
public sealed record PrefabOverride(string TargetId, int FieldId, string ValueType, string? RawValue = null, bool? BoolValue = null);
public static class ScenePrefab
{
    public static string SceneHash(GameScene scene) => GameFormat.Hash(JsonSerializer.Serialize(scene with { SceneSha256 = "" }, GameJson.Default.GameScene));
    public static GameScene ValidateAndClone(GameScene scene)
    {
        if (scene is null || scene.SchemaVersion != 1 || !Guid.TryParseExact(scene.Id, "D", out _) || !Guid.TryParseExact(scene.PrefabId, "D", out _) || scene.NumericContract != Engine.Core.Numerics.Prototypes.Fix64.ContractId || scene.PhysicsContract != SpherePhysics.Contract || !GameFormat.IsHash(scene.AssetManifestSha256) || scene.SceneSha256 != SceneHash(scene) || scene.Boxes is null || scene.Boxes.Length > 32) throw new GameException("SCENE_SCHEMA");
        SpherePhysics.Validate(scene.InitialBody); string? previous = null;
        foreach (var box in scene.Boxes) { SpherePhysics.Validate(box); if (previous is not null && string.CompareOrdinal(previous, box.Id) >= 0) throw new GameException("SCENE_BOX_ORDER"); previous = box.Id; }
        return scene with { Boxes = [..scene.Boxes] };
    }
    public static GameScene Instantiate(GamePrefab prefab, string sceneId, string assetHash, ReadOnlySpan<PrefabOverride> overrides)
    {
        if (prefab is null || prefab.SchemaVersion != 1 || !Guid.TryParseExact(prefab.Id, "D", out _) || prefab.Boxes is null || overrides.Length > 32) throw new GameException("PREFAB_SCHEMA");
        foreach (var box in prefab.Boxes) SpherePhysics.Validate(box);
        SphereBody body = prefab.Body; var boxes = prefab.Boxes.ToArray(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in overrides)
        {
            if (item is null || !seen.Add(item.TargetId + ":" + item.FieldId)) throw new GameException("PREFAB_OVERRIDE");
            if (item.TargetId == "body" && item.ValueType == "q32.32" && item.RawValue is not null && item.BoolValue is null)
            {
                long raw = GameFormat.Raw(item.RawValue); body = item.FieldId switch { 1 => body with { Position = body.Position with { XRaw = raw } }, 2 => body with { Position = body.Position with { YRaw = raw } }, 3 => body with { RadiusRaw = raw }, _ => throw new GameException("PREFAB_OVERRIDE") };
            }
            else if (item.ValueType == "bool" && item.FieldId == 4 && item.RawValue is null && item.BoolValue is not null)
            {
                int index = Array.FindIndex(boxes, box => box.Id == item.TargetId); if (index < 0) throw new GameException("PREFAB_OVERRIDE"); boxes[index] = boxes[index] with { Enabled = item.BoolValue.Value };
            }
            else throw new GameException("PREFAB_OVERRIDE");
        }
        var scene = new GameScene(1, sceneId, prefab.Id, Engine.Core.Numerics.Prototypes.Fix64.ContractId, SpherePhysics.Contract, body, boxes, assetHash, "");
        return ValidateAndClone(scene with { SceneSha256 = SceneHash(scene) });
    }
}
