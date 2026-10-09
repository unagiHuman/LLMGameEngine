using Engine.Contracts;
using Engine.Core.Jobs;

namespace Engine.Simulation;

public readonly record struct EcsEntityLifetime(EntityId EntityId, EcsEntityHandle Handle);
public readonly record struct EcsComponentChange(EntityId EntityId, EcsEntityHandle Handle,
    ComponentId ComponentId, EcsComponent? Component);
public sealed record EcsStepChangesResult(long Tick, EcsEntityState[] CreatedEntities,
    EcsEntityLifetime[] DestroyedEntities, EcsComponentChange[] ComponentChanges);

public sealed partial class EcsWorld
{
    internal long StepWithoutResultCapture(IEnumerable<EcsSystemInvocation>? invocations, JobScheduler? scheduler)
    {
        Outside(); var plan = scheduler is null ? null : BuildJobPlan(); _executing = true;
        try
        {
            return scheduler is null ? StepGuarded(invocations, ownsCandidate: false, candidate => candidate.Tick)
                : StepJobsGuarded(scheduler, invocations, plan!, ownsCandidate: false, candidate => candidate.Tick);
        }
        finally { _executing = false; }
    }
    internal EcsStepChangesResult ChangesFromAccepted(EcsWorld prior)
    {
        Outside(); prior.Outside();
        if (_scaleProfile != prior._scaleProfile || !_registryBytes.AsSpan().SequenceEqual(prior._registryBytes) || _state.Seed != prior._state.Seed)
            throw new EcsException("ECS_RESTORE_SCHEMA");
        return CaptureChanges(prior._state, _state);
    }

    /// <summary>Executes the same transaction as Step and returns only final accepted
    /// lifetime/component changes. A null component denotes removal. This is a final
    /// state difference, rather than a log of intermediate structural commands.</summary>
    public EcsStepChangesResult StepChanges(IEnumerable<EcsSystemInvocation>? invocations = null)
    {
        Outside(); _executing = true;
        try
        {
            var prior = _state;
            return StepGuarded(invocations, ownsCandidate: false, candidate => CaptureChanges(prior, candidate));
        }
        finally { _executing = false; }
    }

    /// <summary>Runs the same guarded Jobs transaction with a compact final state difference.</summary>
    public EcsStepChangesResult StepChangesJobs(JobScheduler scheduler, IEnumerable<EcsSystemInvocation>? invocations = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(scheduler); var plan = DescribeJobs(); _executing = true;
        try
        {
            var prior = _state;
            return StepJobsGuarded(scheduler, invocations, plan, ownsCandidate: false,
                candidate => CaptureChanges(prior, candidate));
        }
        finally { _executing = false; }
    }

    private EcsStepChangesResult CaptureChanges(Storage prior, Storage candidate)
    {
        bool sameLifetimes = ReferenceEquals(prior.Identities, candidate.Identities)
            && ReferenceEquals(prior.Generations, candidate.Generations);
        if (sameLifetimes && prior.Components.Count == candidate.Components.Count
            && prior.Components.All(set => candidate.Components.TryGetValue(set.Key, out var current) && set.Value.SharesAllPages(current)))
            return new(candidate.Tick, [], [], []);
        var created = new List<EcsEntityState>(); var destroyed = new List<EcsEntityLifetime>();
        var changes = new List<EcsComponentChange>();
        if (!sameLifetimes)
        foreach (var old in prior.Identities.OrderBy(p => p.Value.Id))
            if (!SameLifetime(prior, candidate, old.Key, old.Value.Id))
                destroyed.Add(new(old.Value.Id, new(old.Key, prior.Generations[old.Key])));
        foreach (var current in candidate.Identities.OrderBy(p => p.Value.Id))
        {
            int index = current.Key; var id = current.Value.Id;
            if (!SameLifetime(candidate, prior, index, id)) { created.Add(CaptureEntity(candidate, index)); continue; }
            foreach (var schema in _schemas)
            {
                prior.Components.TryGetValue(schema.Id, out var oldSet);
                candidate.Components.TryGetValue(schema.Id, out var newSet);
                if (oldSet is not null && newSet is not null && (oldSet.SharesPage(newSet, index) || oldSet.SameValue(newSet, index))) continue;
                EcsComponent? oldValue = null, newValue = null;
                if (oldSet is not null && oldSet.TryGetValue(index, out var oldFound)) oldValue = oldFound;
                if (newSet is not null && newSet.TryGetValue(index, out var newFound)) newValue = newFound;
                if (oldValue is null ? newValue is null : oldValue.Equals(newValue)) continue;
                changes.Add(new(id, new(index, candidate.Generations[index]), schema.Id, newValue));
            }
        }
        return new(candidate.Tick, created.ToArray(), destroyed.ToArray(), changes.ToArray());
    }
    private static bool SameLifetime(Storage source, Storage other, int index, EntityId id)
        => other.Identities.TryGetValue(index, out var entity) && entity.Id == id
            && source.Generations[index] == other.Generations[index];
}
