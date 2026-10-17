using Engine.Simulation.Authoring;

namespace Samples.LanternTrail;

/// <summary>Game-owned declarations. Positions are integer millimetres; no renderer values enter simulation.</summary>
public sealed class TrailState
{
    public LogicState Pose { get; } = new("trail.pose");
    public LogicState Input { get; } = new("trail.input");
    public LogicState Item { get; } = new("trail.item");
    public LogicState Progress { get; } = new("trail.progress");
    public LogicField<long> X { get; }
    public LogicField<long> Z { get; }
    public LogicField<long> MoveX { get; }
    public LogicField<long> MoveZ { get; }
    public LogicField<bool> Dash { get; }
    public LogicField<bool> Collected { get; }
    public LogicField<long> Count { get; }
    public LogicField<bool> Open { get; }
    public LogicField<bool> Won { get; }
    public TrailState()
    {
        X = Pose.Int64("x", minimum: -4000, maximum: 4000, unit: "mm");
        Z = Pose.Int64("z", minimum: -4000, maximum: 4000, unit: "mm");
        MoveX = Input.Int64("x", minimum: -1024, maximum: 1024);
        MoveZ = Input.Int64("z", minimum: -1024, maximum: 1024);
        Dash = Input.Boolean("dash"); Collected = Item.Boolean("collected");
        Count = Progress.Int64("count", maximum: 3); Open = Progress.Boolean("open"); Won = Progress.Boolean("won");
    }
}

public readonly record struct TrailInput(int X, int Z, bool Dash = false);
public sealed class TrailGame
{
    public const ulong Seed = 42;
    public const int TicksPerSecond = 64;
    public static readonly (long X, long Z)[] ItemPositions = [(-2400, -1200), (2400, -1200), (0, 1600)];
    public TrailState State { get; } = new();
    public LogicRecipe Recipe { get; }
    public LogicWorld World { get; }
    public bool DashEnabled { get; }
    public TrailGame(bool dashEnabled = true)
    {
        DashEnabled = dashEnabled;
        var s = State;
        Recipe = new LogicRecipe(s.Pose, s.Input, s.Item, s.Progress)
            .Use("movement", new TrailMovement(s, dashEnabled))
            .Use("collection", new LogicRule(new("trail.collect", 1, reads: [s.Pose, s.Input], writes: [s.Item, s.Progress]), f =>
            {
                var p = f.Query(s.Pose, s.Input).Single();
                foreach (var item in f.Query(s.Pose, s.Item))
                {
                    long dx = item.Read(s.X) - p.Read(s.X), dz = item.Read(s.Z) - p.Read(s.Z);
                    if (!item.Read(s.Collected) && dx * dx + dz * dz <= 500L * 500) item.Write(s.Collected, true);
                }
                var progress = f.Query(s.Progress).Single();
                long count = f.Query(s.Item).Count(a => a.Read(s.Collected));
                progress.Write(s.Count, count); progress.Write(s.Open, count == 3);
            }), after: ["movement"])
            .Use("goal", new LogicRule(new("trail.goal", 1, reads: [s.Pose, s.Input], writes: [s.Progress]), f =>
            {
                var p = f.Query(s.Pose, s.Input).Single(); var progress = f.Query(s.Progress).Single();
                if (progress.Read(s.Open) && Math.Abs(p.Read(s.X)) < 650 && p.Read(s.Z) >= 3300) progress.Write(s.Won, true);
            }), after: ["collection"]);
        World = Recipe.Build(Seed);
        World.Spawn("player", "Courier", s.Pose.Create(s.Z.Value(-2500)), s.Input.Create());
        for (int i = 0; i < ItemPositions.Length; i++)
            World.Spawn("lantern-" + i, "Lantern " + (i + 1), s.Pose.Create(s.X.Value(ItemPositions[i].X), s.Z.Value(ItemPositions[i].Z)), s.Item.Create());
        World.Spawn("progress", "Gate", s.Progress.Create());
    }
    public void Step(TrailInput input)
    {
        if (input.X is < -1 or > 1 || input.Z is < -1 or > 1) throw new ArgumentOutOfRangeException(nameof(input));
        int unit = input.X != 0 && input.Z != 0 ? 724 : 1024;
        StepDirection(input.X * unit, input.Z * unit, input.Dash);
    }
    public void StepDirection(int x, int z, bool dash)
    {
        if (Math.Abs((long)x) > 1024 || Math.Abs((long)z) > 1024 || (long)x * x + (long)z * z > 1026L * 1026)
            throw new ArgumentOutOfRangeException(nameof(x));
        var player = World.Resolve("player"); // Restore invalidates live handles; stable logical identity is the input boundary.
        World.Step(World.CreateInput().With(player, State.MoveX, (long)x)
            .With(player, State.MoveZ, (long)z).With(player, State.Dash, dash));
    }
    public LogicSnapshot Capture() => World.Capture();
}

/// <summary>Replace only this recipe slot to add dash. Arena contact is a game rule, not a general physics solver.</summary>
public sealed class TrailMovement : ILogicRule
{
    private readonly TrailState s;
    private readonly bool dash;
    public LogicRuleContract Contract { get; }
    public TrailMovement(TrailState state, bool dashEnabled)
    {
        s = state; dash = dashEnabled;
        Contract = new("trail.movement", 2, reads: [s.Input, s.Progress], writes: [s.Pose], configuration: dash ? "dash-q1024-v2" : "walk-q1024-v2");
    }
    public void Execute(LogicFrame frame)
    {
        if (frame.Query(s.Progress).Single().Read(s.Won)) return;
        var p = frame.Query(s.Pose, s.Input).Single();
        long x = p.Read(s.MoveX), z = p.Read(s.MoveZ), speed = dash && p.Read(s.Dash) ? 128 : 64;
        long nextX = Math.Clamp(p.Read(s.X) + x * speed / 1024, -3600, 3600);
        if (p.Read(s.Z) > 2600) nextX = Math.Clamp(nextX, -640, 640);
        long nextZ = Math.Clamp(p.Read(s.Z) + z * speed / 1024, -3000, 3600);
        // A visible rear wall and its central door share these exact game dimensions.
        bool open = frame.Query(s.Progress).Single().Read(s.Open);
        if (nextZ > 2600 && (!open || Math.Abs(nextX) > 650)) nextZ = 2600;
        p.Write(s.X, nextX); p.Write(s.Z, nextZ);
    }
}
