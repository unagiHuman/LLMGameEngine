using System.Runtime.ExceptionServices;
using Engine.Core.Jobs;

namespace Engine.Simulation;

/// <summary>Derived execution metadata. Dependencies use constructor system indices.</summary>
public sealed record EcsJobSystemPlan(int Index, string Name, int Wave, int[] Dependencies);

public sealed partial class EcsWorld
{
    /// <summary>Inspect the worker-independent read/write, RNG and structure dependency plan.</summary>
    public EcsJobSystemPlan[] DescribeJobs()
    {
        Outside(); return BuildJobPlan();
    }
    private EcsJobSystemPlan[] BuildJobPlan()
    {
        var plan = new EcsJobSystemPlan[_systems.Length];
        for (int i = 0; i < plan.Length; i++)
        {
            var dependencies = new List<int>();
            for (int j = 0; j < i; j++)
                if (Conflicts(_systems[j], _systems[i])) dependencies.Add(j);
            int wave = dependencies.Count == 0 ? 0 : dependencies.Max(j => plan[j].Wave) + 1;
            plan[i] = new(i, _systems[i].Name, wave, dependencies.ToArray());
        }
        return plan;
    }

    private static bool Conflicts(EcsSystemDefinition earlier, EcsSystemDefinition later) =>
        earlier.AllowsStructure || later.AllowsStructure || earlier.UsesRandom && later.UsesRandom
        || earlier.Writes.Any(later.CanRead) || later.Writes.Any(earlier.CanRead);

    /// <summary>
    /// Opt-in parallel systems over private candidates. Complete each wave before stable merge;
    /// callbacks must use only their context and private outputs, without external shared mutation.
    /// The scheduler belongs to the caller and is never stored in the world or its snapshot.
    /// </summary>
    public EcsStepResult StepJobs(JobScheduler scheduler, IEnumerable<EcsSystemInvocation>? invocations = null)
    {
        Outside(); ArgumentNullException.ThrowIfNull(scheduler);
        // Build before the guard because DescribeJobs is also a public inspection entry point.
        var plan = DescribeJobs();
        _executing = true;
        try { return StepJobsGuarded(scheduler, invocations, plan, ownsCandidate: false); }
        finally { _executing = false; }
    }
    private EcsStepResult StepJobsGuarded(JobScheduler scheduler, IEnumerable<EcsSystemInvocation>? invocations,
        EcsJobSystemPlan[] plan, bool ownsCandidate)
        => StepJobsGuarded(scheduler, invocations, plan, ownsCandidate,
            candidate => new EcsStepResult(candidate.Tick, CaptureEntities(candidate)));
    private TResult StepJobsGuarded<TResult>(JobScheduler scheduler, IEnumerable<EcsSystemInvocation>? invocations,
        EcsJobSystemPlan[] plan, bool ownsCandidate, Func<Storage, TResult> captureResult)
    {
        var calls = (invocations ?? []).Take(MaximumSystems + 1).ToArray();
        if (calls.Length != _systems.Length || calls.Any(c => c is null || c.Execute is null)
            || calls.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != calls.Length)
            throw new EcsException("ECS_SYSTEM_INVOCATIONS");
        var byName = calls.ToDictionary(c => c.Name, StringComparer.Ordinal);
        if (_systems.Any(s => !byName.ContainsKey(s.Name))) throw new EcsException("ECS_SYSTEM_INVOCATIONS");
        var candidate = ownsCandidate ? _state : _state.Copy();
        if (candidate.Tick == long.MaxValue) throw new EcsException("ECS_TICK");
        foreach (var wave in plan.GroupBy(p => p.Wave).OrderBy(g => g.Key))
        {
            var outputs = new Storage[_systems.Length];
            var graph = new JobGraph();
            foreach (var item in wave)
            {
                var system = _systems[item.Index];
                var output = candidate.Copy();
                outputs[item.Index] = output;
                graph.Add(() =>
                {
                    var context = new EcsSystemContext(this, output, system, threadBound: true);
                    try { byName[system.Name].Execute(context); }
                    finally { context.Close(); }
                });
            }
            try { scheduler.Schedule(graph).Complete(); }
            catch (JobExecutionException error)
            {
                // Preserve gameplay diagnostics after all active callbacks have drained.
                ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
                throw;
            }
            foreach (var item in wave)
            {
                var system = _systems[item.Index]; var output = outputs[item.Index];
                if (system.AllowsStructure) { candidate = output; continue; } // singleton barrier
                foreach (var component in system.Writes)
                    if (output.Components.TryGetValue(component, out var values)) candidate.Components[component] = values;
                if (system.UsesRandom) { candidate.RngState = output.RngState; candidate.RngCursor = output.RngCursor; }
            }
        }
        foreach (var command in candidate.Pending.ToArray()) Apply(candidate, command);
        candidate.Pending.Clear(); candidate.Tick++;
        ValidateStorage(candidate); int snapshotLength = ValidateSnapshotSize(candidate);
        var result = captureResult(candidate);
        AcceptStorage(candidate, snapshotLength); return result;
    }
}
