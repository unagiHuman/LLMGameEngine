using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;

namespace Samples.GravityGate;

/// <summary>Game rules use only the public Engine.Gameplay API. Rendering and OS adapters remain outside this module.</summary>
public class GravityGateModule : IGameModule
{
    public const string DefaultGameId = "gravity-gate", GateId = "65000000-0000-4000-8000-000000000002", SceneId = "65000000-0000-4000-8000-000000000003", SphereId = "65000000-0000-4000-8000-000000000004";
    private readonly string contentRoot;
    public GravityGateModule(string? contentRoot = null) { this.contentRoot = contentRoot ?? Path.Combine(AppContext.BaseDirectory, "Content"); }
    public virtual string GameId => DefaultGameId;
    public virtual string LogicId => "gravity-gate-module-v1";
    public JsonTypeInfo<GameState> StateJson => GameJson.Default.GameState;
    public string ContentRoot => contentRoot;
    public string ContentHash
    {
        get
        {
            string[] names = ["gravity-gate-material.gltf", "gravity-gate-prefab.json", "manifest.json", "sound-cues.json"];
            return GameFormat.Hash(string.Join("\n", names.Select(name => name + "=" + GameFormat.Hash(File.ReadAllBytes(AssetCache.SafePath(contentRoot, name))))));
        }
    }
    public GameScene CreateScene()
    {
        byte[] bytes = File.ReadAllBytes(AssetCache.SafePath(contentRoot, "gravity-gate-prefab.json")); using var strict = GameFormat.ParseStrict(bytes);
        var prefab = JsonSerializer.Deserialize(bytes, GameJson.Default.GamePrefab) ?? throw new GameException("GAME_PREFAB");
        return ScenePrefab.Instantiate(prefab, SceneId, ContentHash, []);
    }
    public StaticBox[] Colliders(GameScene scene, GameState state) => scene.Boxes.Select(box => box.Id == GateId ? box with { Enabled = box.Enabled && !state.GateOpen } : box).ToArray();
    public bool IsGoal(in SphereBody body) =>
#if ENABLE_GAME_DEVELOPMENT
        DevelopmentRuleDispatcher.IsGoalX(body.Position.XRaw) &&
#else
        body.Position.XRaw >= 3 * Fix64.Scale &&
#endif
        body.Position.YRaw >= Fix64.Scale / 4 && body.Position.YRaw <= Fix64.Scale / 2 && Int128.Abs(body.Position.ZRaw) <= Fix64.Scale / 2;
    public UiElement[] DescribeUi(GameState state) => state.Phase switch
    {
        "title" => [new(101, "button", "Start", "start"), new(102, "button", "Options", "options"), new(108, "button", "Load save", "load")],
        "playing" => [new(103, "button", "Pause", "pause"), new(107, "button", "Save", "save"), new(108, "button", "Load save", "load"), new(109, "button", "Restart", "reset")],
        "paused" => [new(104, "button", "Resume", "resume"), new(102, "button", "Options", "options"), new(107, "button", "Save", "save"), new(108, "button", "Load save", "load"), new(109, "button", "Restart", "reset")],
        "options" => [new(105, "button", "Back", "back"), new(110, "button", "Volume 25%", "volume", 250), new(111, "button", "Volume 75%", "volume", 750), new(112, "button", state.Settings.Muted ? "Unmute" : "Mute", "mute"), new(113, "button", "Desktop quality", "quality", 0), new(114, "button", "Mobile preview", "quality", 1), new(115, "button", "Remap move: D / Right", "remap")],
        "goal" => [new(107, "button", "Save cleared game", "save"), new(108, "button", "Load save", "load"), new(109, "button", "Play again", "reset")],
        _ => throw new GameException("GAME_UI_PHASE")
    };
    public static InputTape Tape(string variant, int ticks = 160)
    {
        var profile = InputRouter.Default; var router = new InputRouter(profile); var raw = new List<RawInputPacket>(); var frames = new List<InputFrame>(); long sequence = 0;
        for (int tick = 1; tick <= ticks; tick++)
        {
            var events = new List<ActionEvent>();
            void Add(string control, int value, string edge) { var packet = new RawInputPacket(++sequence, tick, "keyboard", "recorded-synthetic-fixture", control, value, edge); raw.Add(packet); var action = router.Route(packet); if (action is not null) events.Add(action); }
            if (variant != "freefall" && tick == 1) Add("right", 1, "down");
            if (variant == "open" && tick == 48) Add("gate", 1, "down");
            if (variant != "freefall" && tick == 113) Add("right", 0, "up");
            frames.Add(new(tick, [..events]));
        }
        var tape = new InputTape(1, profile, router.BindingSha256, [..raw], [..frames]); InputRouter.ValidateTape(tape); return tape;
    }
}
