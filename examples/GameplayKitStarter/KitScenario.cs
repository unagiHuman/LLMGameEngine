using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Simulation.Authoring;

/// <summary>Game-owned composition of reusable modules. Its event history replays Logic, not the physics/UI host.</summary>
internal sealed class KitScenario
{
    public LogicWorld World { get; }
    public GameplayHealth Health { get; } = new("kit.health");
    public GameplayScore ScoreModule { get; } = new("kit.score");
    public GameplayTimer Timer { get; } = new("kit.timer", 36, autoStart: true);
    public GameplayPickup Pickup { get; } = new("kit.pickup", 10);
    public GameplayDoor Door { get; } = new("kit.door");
    public GameplayGoal Goal { get; } = new("kit.goal");
    private readonly LogicEventTrigger impact, heal;
    public LogicActor Player { get; private set; }
    public LogicActor Item { get; private set; }
    public LogicActor DoorActor { get; private set; }
    public LogicActor Mission { get; private set; }
    private LogicEventBindings bindings = null!;
    private readonly GameplayEventEntity sensor;
    private readonly bool recording;
    private readonly List<byte[]> history = [];
    public long Score => Player.Read(ScoreModule.Value);
    public long Hp => Player.Read(Health.Value);
    public long Pickups => Item.Read(Pickup.Total);
    public long Doors => DoorActor.Read(Door.OpenCount);
    public bool DoorJustOpened => DoorActor.Read(Door.Opened);
    public bool GoalDone => Mission.Read(Goal.Completed);
    public long TimeLeft => Mission.Read(Timer.Remaining);
    public KitScenario(GameplayEventEntity sensor, bool record = false)
    {
        this.sensor = sensor; recording = record;
        impact = new("kit.impact", new(new(GameplayEventCategory.PhysicsContact, minimumRaw: 1)));
        heal = new("kit.heal", new(new(GameplayEventCategory.Ui, "heal", "activated")));
        World = new LogicRecipe(Health.State, ScoreModule.State, Timer.State, Pickup.State, Door.State, Goal.State, impact.State, heal.State)
            .Use("impact", impact.Rule).Use("heal", heal.Rule)
            .Use("damage", GameplayLinks.AddWhen(impact.Fired, Health.DamageRequest, 25), ["impact"])
            .Use("healing", GameplayLinks.AddWhen(heal.Fired, Health.HealRequest, 10), ["heal", "damage"])
            .Use("health", Health.Rule, ["damage", "healing"])
            .Use("pickup", Pickup.Rule)
            .Use("award", GameplayLinks.AddValueWhen(Pickup.Collected, Pickup.Reward, ScoreModule.AddRequest, recipient: Pickup.Recipient), ["pickup"])
            .Use("score", ScoreModule.Rule, ["award"])
            .Use("door", Door.Rule)
            .Use("timer", Timer.Rule)
            .Use("request-goal", GameplayLinks.RequestWhen(Timer.Expired, Goal.CompleteRequest), ["timer"])
            .Use("eligible", new LogicRule(new("demo.kit-eligibility", 1, [Health.State, Door.State, Goal.State], [Goal.State]), frame =>
            {
                bool allowed = frame.Query(Health.State).Any(e => e.Read(Health.Value) > 0) && frame.Query(Door.State).Any(e => e.Read(Door.Open));
                foreach (var e in frame.Query(Goal.State)) e.Write(Goal.Allowed, allowed);
            }), ["health", "door", "request-goal"])
            .Use("goal", Goal.Rule, ["eligible", "request-goal"]).Build(seed: 42);
        Player = World.Spawn("player", "Player", Health.State.Create(), ScoreModule.State.Create(), impact.State.Create(), heal.State.Create());
        Item = World.Spawn("item", "Coin", Pickup.State.Create(Pickup.Recipient.Value(Player.Id)));
        DoorActor = World.Spawn("door", "Door", Door.State.Create()); Mission = World.Spawn("mission", "Mission", Timer.State.Create(), Goal.State.Create()); Bind();
    }
    private void Bind()
    {
        var enter = new GameplayEventFilter(GameplayEventCategory.PhysicsTrigger, phase: "enter", involves: sensor);
        var inside = GameplayEventFilter.Any(enter, new(GameplayEventCategory.PhysicsTrigger, phase: "stay", involves: sensor));
        bindings = new LogicEventBindings(World, "kit-demo").Bind(impact, Player).Bind(heal, Player)
            .BindAny(enter, Item, Pickup.CollectRequest)
            .BindCondition(GameplayEventCondition.All(new(inside), new(new(GameplayEventCategory.InputAction, "interact", "pressed"))), DoorActor, Door.OpenRequest)
            .BindCount(GameplayEventFilter.Any(new(GameplayEventCategory.Ui, "score", "activated"), new(GameplayEventCategory.Pointer, phase: "click")), Player, ScoreModule.AddRequest);
    }
    public void Step(GameplayEventBatch events)
    {
        if (recording && history.Count >= 4096) throw new GameException("KIT_DEMO_HISTORY_LIMIT");
        byte[]? bytes = recording ? events.ToBytes() : null; World.Step(bindings.CreateInput(events)); if (bytes is not null) history.Add(bytes);
    }
    public void Restore(byte[] bytes)
    { World.Restore(bytes); Player = World.Resolve("player"); Item = World.Resolve("item"); DoorActor = World.Resolve("door"); Mission = World.Resolve("mission"); Bind(); }
    public bool VerifyReplay()
    {
        var replay = new KitScenario(sensor); foreach (var bytes in history) replay.Step(GameplayEventBatch.FromBytes(bytes));
        return replay.World.Save().SequenceEqual(World.Save());
    }
    public void SaveHistory(string path)
    {
        using var file = File.Create(path); Span<byte> length = stackalloc byte[4];
        foreach (var bytes in history) { BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length); file.Write(length); file.Write(bytes); }
    }
}
