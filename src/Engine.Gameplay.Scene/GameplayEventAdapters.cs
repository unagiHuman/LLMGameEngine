using System.Globalization;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

/// <summary>Captures existing observations as bounded ordered facts. Conversion is pure with respect to simulation.
/// Category/phase identify the source; ValueRaw retains that source's units. No contact-enter inference is invented.</summary>
public static class GameplayEventAdapters
{
    public const int MaximumSourceEvents = 65_536;
    public static GameplayEvent[] Actions(InputActionSnapshot snapshot, GameplayEventEntity? source = null, GameplayEventFilter? include = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot); var events = new List<GameplayEvent>();
        foreach (var (name, value) in snapshot.Actions.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (value.Active) Add("active"); if (value.Pressed) Add("pressed"); if (value.Released) Add("released"); if (value.Cancelled) Add("cancelled");
            void Add(string phase) => AddEvent(events, new(GameplayEventCategory.InputAction, name, phase, value.ValueRaw, snapshot.Frame, source), include);
        }
        return events.ToArray();
    }
    public static GameplayEvent[] Pointer(IEnumerable<PointerInteractionEvent> samples, long sourceTick,
        Func<RenderPickIdentity, GameplayEventEntity?>? resolve = null, string name = "world.pointer", GameplayEventFilter? include = null)
    {
        ArgumentNullException.ThrowIfNull(samples); var events = new List<GameplayEvent>(); int visited = 0;
        foreach (var e in samples)
        {
            if (++visited > MaximumSourceEvents) throw new GameException("EVENT_SOURCE_CAPACITY");
            if (!Enum.IsDefined(e.Kind)) throw new GameException("EVENT_POINTER_KIND");
            AddEvent(events, new(GameplayEventCategory.Pointer, name, e.Kind.ToString().ToLowerInvariant(), 1, sourceTick, Target: resolve?.Invoke(e.Target)), include);
        }
        return events.ToArray();
    }
    public static GameplayEvent[] Ui(IEnumerable<UiEvent> samples, long sourceTick,
        Func<UiWidgetHandle, GameplayEventEntity?>? resolve = null, GameplayEventFilter? include = null)
    {
        ArgumentNullException.ThrowIfNull(samples); var events = new List<GameplayEvent>(); int visited = 0;
        foreach (var e in samples)
        {
            if (++visited > MaximumSourceEvents) throw new GameException("EVENT_SOURCE_CAPACITY");
            if (!Enum.IsDefined(e.Kind)) throw new GameException("EVENT_UI_KIND");
            AddEvent(events, new(GameplayEventCategory.Ui, e.Target.Name, e.Kind.ToString().ToLowerInvariant(), 1, sourceTick, Target: resolve?.Invoke(e.Target)), include);
        }
        return events.ToArray();
    }
    public static GameplayEvent[] Physics(MutableRigidSession session, MutableRigidStepResult result, bool includeContacts = true, GameplayEventFilter? include = null)
    {
        ArgumentNullException.ThrowIfNull(session); ArgumentNullException.ThrowIfNull(result);
        if (session.Tick != result.Ecs.Tick) throw new GameException("EVENT_PHYSICS_TICK");
        var events = new List<GameplayEvent>();
        var owners = session.PhysicsBindings.ToDictionary(b => b.ColliderId, b =>
        {
            if (!session.TryGetHandle(b.EntityId, out var h)) throw new GameException("EVENT_PHYSICS_ENTITY");
            return new GameplayEventEntity(b.EntityId, h);
        });
        // Structural Exit events carry the pre-removal lifetime, even when its UUID/collider was recreated.
        foreach (var e in result.TopologyEvents)
            Trigger(e.Physics, new(e.EntityA, e.HandleA), new(e.EntityB, e.HandleB));
        foreach (var e in result.Dynamics.TriggerEvents) Trigger(e, Owner(e.Pair.ColliderA), Owner(e.Pair.ColliderB));
        if (includeContacts) foreach (var e in result.Dynamics.Events)
        {
            if (e.NormalImpulseRaw <= 0) continue;
            AddEvent(events, new(GameplayEventCategory.PhysicsContact, "physics.contact", "impulse", e.NormalImpulseRaw, session.Tick,
                Owner(e.Contact.BodyA), Owner(e.Contact.BodyB)), include);
        }
        return events.ToArray();
        GameplayEventEntity Owner(uint id) => owners.TryGetValue(id, out var found) ? found : throw new GameException("EVENT_PHYSICS_ENTITY");
        void Trigger(TriggerEvent e, GameplayEventEntity a, GameplayEventEntity b)
        {
            if (!Enum.IsDefined(e.Kind) || e.Tick > session.Tick) throw new GameException("EVENT_PHYSICS_TICK");
            AddEvent(events, new(GameplayEventCategory.PhysicsTrigger, "physics.trigger", e.Kind.ToString().ToLowerInvariant(), 1, e.Tick, a, b), include);
        }
    }
    private static void AddEvent(List<GameplayEvent> events, GameplayEvent value, GameplayEventFilter? include)
    {
        value.Validate(); if (include is not null && !include.Matches(value)) return;
        if (events.Count >= GameplayEventBatch.MaximumEvents) throw new GameException("EVENT_CAPACITY"); events.Add(value);
    }
    /// <summary>Current 2D trigger facts use the same category/name/phase and full ECS lifetime as the 3D adapter.</summary>
    public static GameplayEvent[] Physics2D(Physics2DScene scene, Physics2DStep result, GameplayEventFilter? include = null)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(result);
        if(scene.Tick!=result.Tick)throw new GameException("EVENT_PHYSICS_TICK");
        var events=new List<GameplayEvent>();int visited=0;
        foreach(var e in result.Triggers)
        {
            if(++visited>MaximumSourceEvents)throw new GameException("EVENT_SOURCE_CAPACITY");
            if(e.Tick!=result.Tick||!Enum.IsDefined(e.Kind))throw new GameException("EVENT_PHYSICS_TICK");
            var a=scene.Get(e.A).Handle;var b=scene.Get(e.B).Handle;
            AddEvent(events,new(GameplayEventCategory.PhysicsTrigger,"physics.trigger",e.Kind.ToString().ToLowerInvariant(),1,e.Tick,
                new(a.Entity,a.Lifetime),new(b.Entity,b.Lifetime)),include);
        }
        return events.ToArray();
    }
}
