using Engine.Contracts;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

/// <summary>Opaque identity of an accepted body projection. Reference identity,
/// rather than a tick or sequence, distinguishes independently advanced Forks.
/// This derived witness is never serialized and confers no authoring authority.</summary>
public sealed class LargeMutableDisplayToken
{
    internal LargeMutableDisplayToken() { }
}

public sealed partial class PhysicsLargeMutableGame
{
    private LargeMutableDisplayToken displayToken = new();
    private LargeMutableDisplayToken? displayPredecessor;
    private HashSet<uint> displaySleepingBodies = [];
    public LargeMutableDisplayToken DisplayToken { get { Outside(); return displayToken; } }
    public LargeMutableDisplayToken? DisplayPredecessorToken { get { Outside(); return displayPredecessor; } }
    private void ResetDisplayOrigin() { displayToken = new(); displayPredecessor = null; displaySleepingBodies = []; }
    private void AdvanceDisplayOrigin() { displayPredecessor = displayToken; displayToken = new(); }
    private void RefreshDisplaySleep()
    {
        displaySleepingBodies = recipe == PhysicsLargeMutableRecipe.NaturalSleep
            ? session.Physics.SleepStates.Where(s => s.BodyId != 1 && s.IsSleeping).Select(s => s.BodyId).ToHashSet() : [];
        sleepingCount = displaySleepingBodies.Count;
    }
    internal bool DisplaySleeping(uint collider) { Outside(); return displaySleepingBodies.Contains(collider); }
    internal EcsEntityState DisplayFloor() { Outside(); return session.Get(LargeMutableScene.FloorEntity(sceneEpoch, sceneStartOrdinal)); }
    internal EcsEntityState[] DisplayBootstrap() { Outside(); return session.Entities; }
    internal EcsStepChangesResult? DisplayChanges() { Outside(); return last is { } value ? CloneResult(value).Ecs : null; }
    internal LargeMutableBodyLifetime DisplayLifetime(EntityId id, EcsEntityHandle handle, uint collider)
    {
        Outside();
        if (collider < 1 || collider > BodyCapacity || !live.TryGetValue((int)collider - 1, out var body)
            || body.Entity != id || body.Handle != handle)
            throw new DevelopmentException("LARGE_MUTABLE_DISPLAY_LIFETIME");
        return body;
    }
}
