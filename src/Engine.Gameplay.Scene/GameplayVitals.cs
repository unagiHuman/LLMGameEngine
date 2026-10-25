using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

/// <summary>Integer HP with consumed damage/heal requests. Heal is applied before damage; transition pulses compare accepted endpoints.</summary>
public sealed class GameplayHealth
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<long> Maximum { get; }
    public LogicField<long> Value { get; }
    public LogicField<long> DamageRequest { get; }
    public LogicField<long> HealRequest { get; }
    public LogicField<long> LastDamage { get; }
    public LogicField<long> LastHealing { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> Invulnerable { get; }
    public LogicField<bool> Died { get; }
    public LogicField<bool> Revived { get; }
    public GameplayHealth(string key, long maximum = 100, long? initial = null, bool allowRevive = false)
    {
        long start = initial ?? maximum;
        if (maximum is < 1 or > 1_000_000_000 || start < 0 || start > maximum) throw new GameException("GAMEPLAY_HEALTH_SETTINGS");
        State = new(key); Maximum = State.Int64("maximum", maximum, 1, 1_000_000_000, "hp"); Value = State.Int64("value", start, 0, 1_000_000_000, "hp");
        DamageRequest = State.Int64("damage", minimum: 0, unit: "hp"); HealRequest = State.Int64("heal", minimum: 0, unit: "hp");
        LastDamage = State.Int64("last-damage", minimum: 0, unit: "hp"); LastHealing = State.Int64("last-heal", minimum: 0, unit: "hp");
        Enabled = State.Boolean("enabled", true); Invulnerable = State.Boolean("invulnerable"); Died = State.Boolean("died"); Revived = State.Boolean("revived");
        Rule = new LogicRule(new("engine.gameplay.health", 1, [State], [State], "heal-before-damage;revive=" + (allowRevive ? "1" : "0")), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                long before = e.Read(Value), max = e.Read(Maximum), value = Math.Min(before, max), heal = 0, damage = 0;
                if (e.Read(Enabled))
                {
                    if (value > 0 || allowRevive) { heal = Math.Min(e.Read(HealRequest), max - value); value += heal; }
                    if (!e.Read(Invulnerable)) { damage = Math.Min(e.Read(DamageRequest), value); value -= damage; }
                }
                e.Write(Value, value); e.Write(LastDamage, damage); e.Write(LastHealing, heal); e.Write(Died, before > 0 && value == 0); e.Write(Revived, before == 0 && value > 0);
                e.Write(DamageRequest, 0L); e.Write(HealRequest, 0L);
            }
        });
    }
}

/// <summary>Saturating signed score addition, with exact applied delta. Requests are cleared even while disabled.</summary>
public sealed class GameplayScore
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<long> Value { get; }
    public LogicField<long> AddRequest { get; }
    public LogicField<long> Applied { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> Changed { get; }
    public GameplayScore(string key, long initial = 0, long minimum = 0, long maximum = long.MaxValue)
    {
        if (minimum > maximum || initial < minimum || initial > maximum) throw new GameException("GAMEPLAY_SCORE_SETTINGS");
        State = new(key); Value = State.Int64("value", initial, minimum, maximum, "points"); AddRequest = State.Int64("add", unit: "points");
        Applied = State.Int64("applied", unit: "points"); Enabled = State.Boolean("enabled", true); Changed = State.Boolean("changed");
        Rule = new LogicRule(new("engine.gameplay.score", 1, [State], [State], "saturating-int128"), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                long before = e.Read(Value); Int128 sum = (Int128)before + (e.Read(Enabled) ? e.Read(AddRequest) : 0);
                long value = sum < minimum ? minimum : sum > maximum ? maximum : (long)sum;
                e.Write(Value, value); e.Write(Applied, checked(value - before)); e.Write(Changed, value != before); e.Write(AddRequest, 0L);
            }
        });
    }
}

/// <summary>Logical-tick timer: Reset, Start, Stop (Stop wins), then countdown. Starting counts the current tick.</summary>
public sealed class GameplayTimer
{
    public LogicState State { get; }
    public ILogicRule Rule { get; }
    public LogicField<long> Duration { get; }
    public LogicField<long> Remaining { get; }
    public LogicField<long> Cycles { get; }
    public LogicField<bool> Running { get; }
    public LogicField<bool> Enabled { get; }
    public LogicField<bool> StartRequest { get; }
    public LogicField<bool> StopRequest { get; }
    public LogicField<bool> ResetRequest { get; }
    public LogicField<bool> Expired { get; }
    public GameplayTimer(string key, long durationTicks, bool autoStart = false, bool loop = false)
    {
        if (durationTicks < 1) throw new GameException("GAMEPLAY_TIMER_SETTINGS");
        State = new(key); Duration = State.Int64("duration", durationTicks, 1, unit: "ticks"); Remaining = State.Int64("remaining", durationTicks, 0, unit: "ticks");
        Cycles = State.Int64("cycles", minimum: 0); Running = State.Boolean("running", autoStart); Enabled = State.Boolean("enabled", true);
        StartRequest = State.Boolean("start"); StopRequest = State.Boolean("stop"); ResetRequest = State.Boolean("reset"); Expired = State.Boolean("expired");
        Rule = new LogicRule(new("engine.gameplay.timer", 1, [State], [State], "reset-start-stop-count;loop=" + (loop ? "1" : "0")), frame =>
        {
            foreach (var e in frame.Query(State))
            {
                long duration = e.Read(Duration), remaining = Math.Min(e.Read(Remaining), duration), cycles = e.Read(Cycles); bool running = e.Read(Running), expired = false;
                if (e.Read(Enabled))
                {
                    if (e.Read(ResetRequest)) { remaining = duration; cycles = 0; }
                    if (e.Read(StartRequest)) { if (remaining == 0) remaining = duration; running = true; }
                    if (e.Read(StopRequest)) running = false;
                    if (running && remaining > 0)
                    {
                        remaining--; if (remaining == 0) { expired = true; cycles = checked(cycles + 1); if (loop) remaining = duration; else running = false; }
                    }
                }
                e.Write(Remaining, remaining); e.Write(Cycles, cycles); e.Write(Running, running); e.Write(Expired, expired);
                e.Write(StartRequest, false); e.Write(StopRequest, false); e.Write(ResetRequest, false);
            }
        });
    }
}
