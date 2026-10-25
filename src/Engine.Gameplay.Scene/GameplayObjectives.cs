using Engine.Contracts;
using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

/// <summary>One owned pickup state per actor. Availability and optional respawn countdown persist in the ECS.</summary>
public sealed class GameplayPickup
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<long> Reward { get; }
    public LogicField<long> Total { get; }
    public LogicField<long> RespawnRemaining { get; }
    public LogicField<EntityId?> Recipient { get; }
    public LogicField<bool> Available { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> Allowed { get; }
    public LogicField<bool> CollectRequest { get; }
    public LogicField<bool> Collected { get; }
    public LogicField<bool> Respawned { get; }
    public GameplayPickup(string key, long reward = 1, long respawnTicks = 0)
    {
        if (reward < 0 || respawnTicks < 0) throw new GameException("GAMEPLAY_PICKUP_SETTINGS");
        State = new(key); Reward = State.Int64("reward", reward, minimum: 0); Total = State.Int64("total", minimum: 0);
        RespawnRemaining = State.Int64("respawn", minimum: 0, unit: "ticks"); Recipient = State.Reference("recipient");
        Available = State.Boolean("available", true); Enabled = State.Boolean("enabled", true); Allowed = State.Boolean("allowed", true);
        CollectRequest = State.Boolean("collect"); Collected = State.Boolean("collected"); Respawned = State.Boolean("respawned");
        Rule = new LogicRule(new("engine.gameplay.pickup", 1, [State], [State], "respawn=" + respawnTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                bool available = e.Read(Available), collected = false, respawned = false; long remaining = e.Read(RespawnRemaining);
                if (e.Read(Enabled))
                {
                    if (!available && remaining > 0) { remaining--; if (remaining == 0) { available = true; respawned = true; } }
                    if (available && e.Read(Allowed) && e.Read(CollectRequest)) { collected = true; available = false; remaining = respawnTicks; e.Write(Total, checked(e.Read(Total) + 1)); }
                }
                e.Write(Available, available); e.Write(RespawnRemaining, remaining); e.Write(Collected, collected); e.Write(Respawned, respawned); e.Write(CollectRequest, false);
            }
        });
    }
}

/// <summary>Saved door intent/state. Close wins over Open, then Toggle. Lock prevents opening, not closing.</summary>
public sealed class GameplayDoor
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<bool> Open { get; }
    public LogicField<bool> Locked { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> OpenRequest { get; }
    public LogicField<bool> CloseRequest { get; }
    public LogicField<bool> ToggleRequest { get; }
    public LogicField<bool> Opened { get; }
    public LogicField<bool> Closed { get; }
    public LogicField<bool> Denied { get; }
    public LogicField<long> AutoCloseTicks { get; }
    public LogicField<long> Remaining { get; }
    public LogicField<long> OpenCount { get; }
    public LogicField<long> LastChangedTick { get; }
    public GameplayDoor(string key, bool initiallyOpen = false, bool locked = false, long autoCloseTicks = 0)
    {
        if (autoCloseTicks < 0) throw new GameException("GAMEPLAY_DOOR_SETTINGS");
        State = new(key); Open = State.Boolean("open", initiallyOpen); Locked = State.Boolean("locked", locked); Enabled = State.Boolean("enabled", true);
        OpenRequest = State.Boolean("request-open"); CloseRequest = State.Boolean("request-close"); ToggleRequest = State.Boolean("request-toggle");
        Opened = State.Boolean("opened"); Closed = State.Boolean("closed"); Denied = State.Boolean("denied");
        AutoCloseTicks = State.Int64("auto-close", autoCloseTicks, minimum: 0, unit: "ticks"); Remaining = State.Int64("remaining", initiallyOpen ? autoCloseTicks : 0, minimum: 0, unit: "ticks");
        OpenCount = State.Int64("open-count", minimum: 0); LastChangedTick = State.Int64("changed-tick", -1, minimum: -1, unit: "ticks");
        Rule = new LogicRule(new("engine.gameplay.door", 1, [State], [State], "auto-close-then-close-open-toggle"), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                bool before = e.Read(Open), open = before, denied = false; long duration = e.Read(AutoCloseTicks), remaining = Math.Min(e.Read(Remaining), duration);
                if (e.Read(Enabled))
                {
                    if (open && remaining > 0) { remaining--; if (remaining == 0) open = false; }
                    bool wantsOpen = false;
                    if (e.Read(CloseRequest)) open = false;
                    else if (e.Read(OpenRequest)) wantsOpen = true;
                    else if (e.Read(ToggleRequest)) { if (open) open = false; else wantsOpen = true; }
                    if (wantsOpen) { if (e.Read(Locked)) denied = true; else { open = true; remaining = duration; } }
                }
                if (!open) remaining = 0;
                e.Write(Open, open); e.Write(Remaining, remaining); e.Write(Opened, !before && open); e.Write(Closed, before && !open); e.Write(Denied, denied);
                if (before != open) e.Write(LastChangedTick, frame.Tick);
                if (!before && open) e.Write(OpenCount, checked(e.Read(OpenCount) + 1));
                e.Write(OpenRequest, false); e.Write(CloseRequest, false); e.Write(ToggleRequest, false);
            }
        });
    }
}

/// <summary>One completion per arm, with consumed requests and a saved completion tick. Reset explicitly re-arms it.</summary>
public sealed class GameplayGoal
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> Allowed { get; }
    public LogicField<bool> CompleteRequest { get; }
    public LogicField<bool> ResetRequest { get; }
    public LogicField<bool> Completed { get; }
    public LogicField<bool> JustCompleted { get; }
    public LogicField<long> CompletedTick { get; }
    public LogicField<long> Total { get; }
    public GameplayGoal(string key)
    {
        State = new(key); Enabled = State.Boolean("enabled", true); Allowed = State.Boolean("allowed", true); CompleteRequest = State.Boolean("request"); ResetRequest = State.Boolean("reset");
        Completed = State.Boolean("completed"); JustCompleted = State.Boolean("just-completed"); CompletedTick = State.Int64("completed-tick", -1, minimum: -1, unit: "ticks"); Total = State.Int64("total", minimum: 0);
        Rule = new LogicRule(new("engine.gameplay.goal", 1, [State], [State], "reset-then-request"), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                bool completed = e.Read(Completed), fire = false;
                if (e.Read(Enabled))
                {
                    if (e.Read(ResetRequest)) { completed = false; e.Write(CompletedTick, -1L); }
                    if (!completed && e.Read(Allowed) && e.Read(CompleteRequest)) { completed = true; fire = true; e.Write(CompletedTick, frame.Tick); e.Write(Total, checked(e.Read(Total) + 1)); }
                }
                e.Write(Completed, completed); e.Write(JustCompleted, fire); e.Write(CompleteRequest, false); e.Write(ResetRequest, false);
            }
        });
    }
}
