using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Engine.Physics;

// Canonical row order is preserved separately for every writable endpoint.
// A callback must publish a row only after all of that row's calculations pass.
internal sealed class RigidConstraintWaves
{
    private const int RowsPerRange = 3;
    private readonly List<List<int>> _waves = [];
    private readonly ExceptionDispatchInfo?[] _failures;
    private readonly JobScheduler? _scheduler;
    private readonly JobGraph? _graph;
    private Action<int>? _execute;
    private int _cutoff;
    internal int ParallelWaveCount => _graph is null ? 0 : _waves.Count;
    internal int JobRanges { get; }

    internal RigidConstraintWaves((int A, int B)[] endpoints, bool[] writable, JobScheduler? scheduler, int minimumParallelWidth = 16)
    {
        _failures = new ExceptionDispatchInfo?[endpoints.Length]; _cutoff = endpoints.Length;
        var last = new int[writable.Length]; Array.Fill(last, -1);
        for (int row = 0; row < endpoints.Length; row++)
        {
            var (a, b) = endpoints[row];
            int phase = 1 + Math.Max(writable[a] ? last[a] : -1, writable[b] ? last[b] : -1);
            while (_waves.Count <= phase) _waves.Add([]); _waves[phase].Add(row);
            if (writable[a]) last[a] = phase; if (writable[b]) last[b] = phase;
        }
        if (scheduler is not { WorkerCount: > 1 } || endpoints.Length < 64
            || !_waves.Any(w => w.Count >= minimumParallelWidth)) return;
        var stages = new List<(int First, int End, int Ranges)>();
        for (int first = 0; first < _waves.Count;)
        {
            if (_waves[first].Count >= minimumParallelWidth)
            {
                int jobs = Math.Min(scheduler.WorkerCount, (_waves[first].Count + RowsPerRange - 1) / RowsPerRange);
                stages.Add((first, first + 1, jobs)); first++;
            }
            else
            {
                int end = first + 1;
                while (end < _waves.Count && _waves[end].Count < minimumParallelWidth) end++;
                stages.Add((first, end, 1)); first = end;
            }
        }
        // Consecutive thin dependency waves execute in one serial graph node.
        // Keep their individual failure cutoffs without a queue/join per row.
        int nodeBudget = stages.Sum(s => s.Ranges == 1 ? 1 : s.Ranges + 1);
        if (nodeBudget > JobGraph.MaximumJobs) return;
        _scheduler = scheduler; _graph = new(); JobHandle[] previous = [];
        foreach (var stage in stages)
        {
            int jobs = stage.Ranges;
            if (jobs == 1)
            {
                previous = [_graph.Add(() =>
                {
                    for (int i = stage.First; i < stage.End; i++)
                    { var rows = _waves[i]; foreach (int row in rows) Row(row); FinishWave(rows); }
                }, previous)];
                JobRanges++; continue;
            }
            var wave = _waves[stage.First];
            var handles = new JobHandle[jobs];
            for (int r = 0; r < jobs; r++)
            {
                int begin = r * wave.Count / jobs, end = (r + 1) * wave.Count / jobs;
                handles[r] = _graph.Add(() => { for (int i = begin; i < end; i++) Row(wave[i]); }, previous);
            }
            previous = [_graph.Add(() => FinishWave(wave), handles)]; JobRanges += jobs;
        }
    }

    internal void Execute(Action<int> execute)
    {
        _execute = execute;
        try
        {
            if (_graph is not null)
            {
                try { _scheduler!.Schedule(_graph).Complete(); }
                catch (JobExecutionException error) when (error.InnerException is not null)
                { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            }
            else foreach (var wave in _waves) { foreach (int row in wave) Row(row); FinishWave(wave); }
            if (_cutoff < _failures.Length) _failures[_cutoff]!.Throw();
        }
        finally { _execute = null; }
    }
    private void Row(int row)
    {
        if (row >= _cutoff) return;
        try { _execute!(row); }
        catch (Exception error) { _failures[row] = ExceptionDispatchInfo.Capture(error); }
    }
    private void FinishWave(List<int> rows)
    {
        // A later canonical row can fail in an earlier wave. Continue later
        // waves below this cutoff so the earliest canonical failure still wins.
        foreach (int row in rows) if (_failures[row] is not null) _cutoff = Math.Min(_cutoff, row);
    }
}
