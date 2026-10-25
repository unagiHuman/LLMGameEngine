using Engine.Contracts;
using Engine.Simulation.Authoring;

namespace Engine.Gameplay.Scene;

/// <summary>Pure rule factories connecting pulse-producing modules to request-consuming modules.
/// Run after the producer and before the consumer. UUID selectors resolve within each current LogicFrame.</summary>
public static class GameplayLinks
{
    public static ILogicRule AddWhen(LogicField<bool> signal, LogicField<long> request, long amount = 1,
        EntityId? source = null, EntityId? target = null, LogicField<EntityId?>? recipient = null)
        => Add(signal, request, null, amount, source, target, recipient);
    public static ILogicRule AddValueWhen(LogicField<bool> signal, LogicField<long> value, LogicField<long> request,
        EntityId? source = null, EntityId? target = null, LogicField<EntityId?>? recipient = null)
    { ArgumentNullException.ThrowIfNull(value); return Add(signal, request, value, 0, source, target, recipient); }
    private static ILogicRule Add(LogicField<bool> signal, LogicField<long> request, LogicField<long>? value, long amount, EntityId? source, EntityId? target, LogicField<EntityId?>? recipient)
    {
        ArgumentNullException.ThrowIfNull(signal); ArgumentNullException.ThrowIfNull(request); Selectors(source, target);
        if (target is not null && recipient is not null) throw new GameException("GAMEPLAY_LINK_ENTITY");
        var sourceStates = new[] { signal.State, value?.State, recipient?.State }.OfType<LogicState>().Distinct().ToArray();
        var reads = sourceStates.Append(request.State).Distinct().ToArray();
        string config = Signature(signal, request, source, target) + ":" + (value is null ? amount.ToString(System.Globalization.CultureInfo.InvariantCulture) : value.State.Key + "/" + value.Key)
            + ";recipient=" + (recipient is null ? "none" : recipient.State.Key + "/" + recipient.Key);
        return new LogicRule(new("engine.gameplay.add-when", 1, reads, [request.State], GameplayEventFilter.Hash(config)), frame =>
        {
            var targets = frame.Query(request.State).ToDictionary(e => e.Id);
            foreach (var e in frame.Query(sourceStates))
            {
                if (source is { } id && e.Id != id || !e.Read(signal)) continue;
                EntityId destination = recipient is null ? target ?? e.Id : e.Read(recipient) ?? throw new GameException("GAMEPLAY_LINK_TARGET");
                if (!targets.TryGetValue(destination, out var receiver)) throw new GameException("GAMEPLAY_LINK_TARGET");
                receiver.Write(request, checked(receiver.Read(request) + (value is null ? amount : e.Read(value))));
            }
        });
    }
    public static ILogicRule RequestWhen(LogicField<bool> signal, LogicField<bool> request, EntityId? source = null, EntityId? target = null)
    {
        ArgumentNullException.ThrowIfNull(signal); ArgumentNullException.ThrowIfNull(request); Selectors(source, target);
        return new LogicRule(new("engine.gameplay.request-when", 1, new[] { signal.State, request.State }.Distinct(), [request.State],
            GameplayEventFilter.Hash(Signature(signal, request, source, target))), frame =>
        {
            var targets = frame.Query(request.State).ToDictionary(e => e.Id);
            foreach (var e in frame.Query(signal.State))
            {
                if (source is { } id && e.Id != id || !e.Read(signal)) continue;
                if (!targets.TryGetValue(target ?? e.Id, out var recipient)) throw new GameException("GAMEPLAY_LINK_TARGET"); recipient.Write(request, true);
            }
        });
    }
    private static void Selectors(EntityId? source, EntityId? target)
    { if (source is { IsValid: false } || target is { IsValid: false }) throw new GameException("GAMEPLAY_LINK_ENTITY"); }
    private static string Signature<T>(LogicField<bool> signal, LogicField<T> targetField, EntityId? source, EntityId? target)
        => signal.State.Key + "/" + signal.Key + "->" + targetField.State.Key + "/" + targetField.Key + ";source=" + (source?.ToString() ?? "*") + ";target=" + (target?.ToString() ?? "same-actor");
}
