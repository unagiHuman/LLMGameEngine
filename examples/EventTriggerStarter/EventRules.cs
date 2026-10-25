using System.Buffers.Binary;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Simulation.Authoring;

internal sealed class EventRules
{
    public LogicWorld World { get; }
    private readonly LogicActor actor;
    private readonly LogicEventBindings bindings;
    private readonly LogicEventTrigger pickup, door;
    private readonly LogicField<long> score, contacts;
    private readonly GameplayEventEntity sensor;
    private readonly bool recording;
    private readonly List<byte[]> history = [];
    public long Score => actor.Read(score);
    public long Pickups => actor.Read(pickup.Total);
    public long Doors => actor.Read(door.Total);
    public long Contacts => actor.Read(contacts);
    public bool DoorJustOpened => actor.Read(door.Fired);
    public EventRules(GameplayEventEntity sensor, bool record = false)
    {
        this.sensor = sensor; recording = record;
        var enter = new GameplayEventFilter(GameplayEventCategory.PhysicsTrigger, phase: "enter", involves: sensor);
        var inside = GameplayEventFilter.Any(enter, new(GameplayEventCategory.PhysicsTrigger, phase: "stay", involves: sensor));
        pickup = new("demo.pickup", new(enter), once: true);
        door = new("demo.door", GameplayEventCondition.All(new(inside), new(new(GameplayEventCategory.InputAction, "interact", "pressed"))), once: true);
        var input = new LogicState("demo.input"); var clicks = input.Int64("clicks", minimum: 0); var impacts = input.Int64("impacts", minimum: 0);
        var progress = new LogicState("demo.progress"); score = progress.Int64("score", minimum: 0); contacts = progress.Int64("contacts", minimum: 0);
        World = new LogicRecipe(pickup.State, door.State, input, progress).Use("pickup", pickup.Rule).Use("door", door.Rule)
            .Use("progress", new LogicRule(new("demo.event-progress", 1, [pickup.State, door.State, input, progress], [input, progress]), frame =>
            {
                foreach (var e in frame.Query(pickup.State, door.State, input, progress))
                {
                    e.Write(score, checked(e.Read(score) + e.Read(clicks) + (e.Read(pickup.Fired) ? 10 : 0) + (e.Read(door.Fired) ? 100 : 0)));
                    e.Write(contacts, checked(e.Read(contacts) + e.Read(impacts))); e.Write(clicks, 0L); e.Write(impacts, 0L);
                }
            }), ["pickup", "door"]).Build(seed: 42);
        actor = World.Spawn("player", "Player", pickup.State.Create(), door.State.Create(), input.Create(), progress.Create());
        bindings = new LogicEventBindings(World, "event-demo").Bind(pickup, actor).Bind(door, actor)
            .BindCount(GameplayEventFilter.Any(new(GameplayEventCategory.Ui, "score", "activated"), new(GameplayEventCategory.Pointer, phase: "click")), actor, clicks)
            .BindCount(new(GameplayEventCategory.PhysicsContact), actor, impacts);
    }
    public void Step(GameplayEventBatch events)
    {
        if (recording && history.Count >= 4096) throw new GameException("EVENT_DEMO_HISTORY_LIMIT");
        byte[]? encoded = recording ? events.ToBytes() : null; World.Step(bindings.CreateInput(events)); if (encoded is not null) history.Add(encoded);
    }
    public bool VerifyReplay()
    {
        var replay = new EventRules(sensor); foreach (var bytes in history) replay.Step(GameplayEventBatch.FromBytes(bytes));
        return replay.World.Save().SequenceEqual(World.Save());
    }
    public void SaveHistory(string path)
    {
        using var file = File.Create(path); Span<byte> size = stackalloc byte[4];
        foreach (var bytes in history) { BinaryPrimitives.WriteInt32LittleEndian(size, bytes.Length); file.Write(size); file.Write(bytes); }
    }
}
