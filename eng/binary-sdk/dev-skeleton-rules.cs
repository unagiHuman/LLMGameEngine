// Compiled only by the CoreCLR development service alongside the game's rules.
// It is not a source file in a generated game or a Release/AOT dependency.
using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Engine.Gameplay.Scene;

public sealed class SkeletonDevelopmentRulesAdapter : ISkeletonDevelopmentRules
#if SKELETON_HOST_POLICY
    , ISkeletonDevelopmentHostPolicy
#endif
{
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };
    private readonly GameRules rules = new();
    public PrimitiveScene? Physics { get => rules.Physics; set => rules.Physics = value; }
    public void Step(in Input input) => rules.Step(input);
    public void Describe(SceneDraw draw) => rules.Describe(draw);
#if SKELETON_RETAINED_SCENE
    public IRetainedSceneRules? RetainedScene => (object)rules as IRetainedSceneRules;
#endif
#if SKELETON_PRODUCT_VIEWS
    public ISkeletonProductOptions? ProductOptions => (object)rules as ISkeletonProductOptions;
#endif
    public void Hud(HudLines hud) => rules.Hud(hud);
    public void Inspect(JsonFields fields) => rules.Inspect(fields);
    public PrimitiveScene CreatePhysics() => rules.CreatePhysics();
#if SKELETON_HOST_POLICY
    public Input Accumulate(Input pending, Input input) => SkeletonShellPolicy.Accumulate(pending, input);
    public Input Edges(Input previous, Input input) => SkeletonShellPolicy.Edges(previous, input);
    public Input MapInput(Input input) => SkeletonProgramPolicy.MapInput(input);
#endif
    public JsonElement SaveState() => JsonSerializer.SerializeToElement(rules.State, Options);
    public void LoadState(JsonElement state) => rules.State = DeserializeState(state, rules.State);
    private static T DeserializeState<T>(JsonElement state, T previous)
    {
        var value = state.Deserialize<T>(Options);
        return value is null ? throw new InvalidOperationException("SKELETON_SAVE_STATE") : value;
    }
}
