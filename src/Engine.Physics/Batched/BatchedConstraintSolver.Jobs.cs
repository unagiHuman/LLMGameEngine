using Engine.Core.Jobs;
using System.Runtime.ExceptionServices;

namespace Engine.Physics.Batched;

internal sealed partial class BatchedConstraintSolver
{
    private const int ScheduledRangeSize = 16, MinimumScheduledGroups = 16;
    private enum ScheduledKind : byte { Contact, Ball, Hinge }
    private readonly record struct ScheduledConstraint(ScheduledKind Kind, int Index, int A, int B,
        int RowStart, int RowCount, uint JointId, int Color = 0);

    // A plan holds integer slots, keys and delegates capturing only this solver. The numerical
    // candidate is selected for one submitted run and cleared only after every worker drains.
    private ScheduledConstraint[] _scheduleConstraints = [];
    private ContactKey[] _scheduleContactKeys = [];
    private uint[] _scheduleBodyIds = [];
    private bool[] _scheduleDynamic = [];
    private HashSet<int>?[] _scheduleUsedColors = [];
    private int[] _scheduleFirstFree = [], _scheduleProofMarks = [];
    private int[] _scheduleOrder = [], _scheduleStarts = [], _scheduleWidths = [], _scheduleCursors = [];
    private ExceptionDispatchInfo?[] _scheduleFailures = [];
    private int _scheduleGroupCount, _scheduleBodyCount, _scheduleContactCount, _schedulePlanColorCount;
    private bool _scheduleValid, _schedulePreparedColored;
    private JobGraph? _scheduleGraph;
    private int _scheduleGraphIterations;
    private BatchedBodyStore? _scheduledStore;
    private ExceptionDispatchInfo? _scheduledFailure;
    private bool _legacyColorGraphForProbe;

    internal void SetLegacyColorGraphForProbe(bool legacy)
    {
        if (_scheduledStore is not null) throw new RigidBodyException("BATCHED_COLOR_ACTIVE");
        if (_legacyColorGraphForProbe == legacy) return;
        _legacyColorGraphForProbe = legacy;
        _scheduleGraph = null; _scheduleGraphIterations = 0;
    }

    internal int ColorCount { get; private set; }
    internal int MaximumColorWidth { get; private set; }
    internal int ScheduledJobCount { get; private set; }
    internal bool ScheduleReused { get; private set; }
    // Actual dynamic endpoint ownership checks, not inferred pairwise comparison counts.
    internal int NonconflictProofCount { get; private set; }

    internal void PrepareSchedule(BatchedBodyStore store, BatchedSolverSettings settings)
    {
        ColorCount = MaximumColorWidth = ScheduledJobCount = NonconflictProofCount = 0;
        ScheduleReused = false;
        SchedulePreparationDiagnosticsForProbe = default;
        _schedulePreparedColored = settings.ConstraintSchedule == BatchedConstraintSchedule.Colored;
        if (!_schedulePreparedColored) return;
        if (_scheduledStore is not null) throw new RigidBodyException("BATCHED_COLOR_ACTIVE");
        int groups = checked(ContactGroupCount + BallBlockCount + HingeBlockCount);
        EnsureScheduleBuffers(groups, store.Count, ContactCount);
        bool hadGraph = _scheduleGraph is not null;
        if (ScheduleMatches(store, groups, out int changedKeys, out bool featureOnlyChange))
        {
            ScheduleReused = true;
            // Keep observations relative to the previous Prepare, rather than the last rebuild.
            if (changedKeys != 0)
                for (int i = 0; i < ContactCount; i++) _scheduleContactKeys[i] = _warm[i].Key;
        }
        else BuildSchedule(store, groups);
        SchedulePreparationDiagnosticsForProbe = new(true, ScheduleReused, !ScheduleReused,
            featureOnlyChange, changedKeys, ScheduleReused && hadGraph);
        ColorCount = _schedulePlanColorCount;
        for (int color = 0; color < ColorCount; color++)
            MaximumColorWidth = Math.Max(MaximumColorWidth, _scheduleWidths[color]);
        ProveSchedule(store.Count);
        PrepareScheduledFaultForProbe();
    }

    private void EnsureScheduleBuffers(int groups, int bodies, int contacts)
    {
        if (groups < 0 || groups > BatchedRigidWorld.MaximumContacts + BatchedRigidWorld.MaximumJoints)
            throw new RigidBodyException("BATCHED_COLOR_COUNT");
        if (_scheduleConstraints.Length < groups)
        {
            int capacity = Math.Min(BatchedRigidWorld.MaximumContacts + BatchedRigidWorld.MaximumJoints,
                Math.Max(groups, Math.Max(16, _scheduleConstraints.Length * 2)));
            Array.Resize(ref _scheduleConstraints, capacity); Array.Resize(ref _scheduleOrder, capacity);
            Array.Resize(ref _scheduleWidths, capacity); Array.Resize(ref _scheduleCursors, capacity);
            Array.Resize(ref _scheduleStarts, capacity + 1); Array.Resize(ref _scheduleFailures, capacity);
        }
        if (_scheduleStarts.Length == 0) _scheduleStarts = new int[1];
        if (_scheduleContactKeys.Length < contacts) Array.Resize(ref _scheduleContactKeys, contacts);
        if (_scheduleBodyIds.Length < bodies)
        {
            Array.Resize(ref _scheduleBodyIds, bodies); Array.Resize(ref _scheduleDynamic, bodies);
            Array.Resize(ref _scheduleUsedColors, bodies); Array.Resize(ref _scheduleFirstFree, bodies);
            Array.Resize(ref _scheduleProofMarks, bodies);
        }
    }

    private ScheduledConstraint CurrentScheduledConstraint(BatchedBodyStore store, int ordinal)
    {
        ScheduledKind kind; int index, start, count; ScalarRow row;
        if (ordinal < ContactGroupCount)
        {
            kind = ScheduledKind.Contact; index = ordinal;
            if (_contactSolveMode == BatchedContactSolveMode.SurfaceManifolds)
            {
                start = _surfaces[index].Start; count = _surfaces[index].Count + (_surfaces[index].EligibleMask == 0 ? 0 : 3);
            }
            else { start = ordinal; count = 3; }
            row = _contacts[start].Normal;
        }
        else if (ordinal < ContactGroupCount + BallBlockCount)
        {
            kind = ScheduledKind.Ball; index = ordinal - ContactGroupCount;
            start = BallBlockRowStart(index); count = 3; row = _ballRows[start];
        }
        else
        {
            kind = ScheduledKind.Hinge; index = ordinal - ContactGroupCount - BallBlockCount;
            start = HingeBlockRowStart(index); count = HingeBlockRowCount(index); row = _hingeRows[start];
        }
        int a = row.A < 0 || store.Templates[row.A].IsStatic ? -1 : row.A;
        int b = row.B < 0 || store.Templates[row.B].IsStatic ? -1 : row.B;
        uint jointId = kind == ScheduledKind.Contact ? 0 : _joints[row.ImpulseSlot / JointLanes].Id;
        return new(kind, index, a, b, start, count, jointId);
    }

    private bool ScheduleMatches(BatchedBodyStore store, int groups, out int changedKeys, out bool featureOnlyChange)
    {
        changedKeys = 0; featureOnlyChange = false;
        if (!_scheduleValid || groups != _scheduleGroupCount || store.Count != _scheduleBodyCount
            || ContactCount != _scheduleContactCount) return false;
        for (int i = 0; i < store.Count; i++)
            if (_scheduleBodyIds[i] != store.Templates[i].State.Definition.Id
                || _scheduleDynamic[i] != !store.Templates[i].IsStatic) return false;
        // The stable coloring and graph depend on this complete ordered ownership/layout signature,
        // not on numerical contact values or clip feature identity. All callbacks read the new rows.
        for (int i = 0; i < groups; i++)
            if ((_scheduleConstraints[i] with { Color = 0 }) != CurrentScheduledConstraint(store, i)) return false;
        bool onlyFeatures = true;
        for (int i = 0; i < ContactCount; i++)
        {
            var oldKey = _scheduleContactKeys[i]; var newKey = _warm[i].Key;
            if (oldKey == newKey) continue;
            changedKeys++;
            onlyFeatures &= oldKey.BodyA == newKey.BodyA && oldKey.BodyB == newKey.BodyB
                && oldKey.ChildA == newKey.ChildA && oldKey.ChildB == newKey.ChildB;
        }
        featureOnlyChange = changedKeys != 0 && onlyFeatures;
        return !_legacyFeatureScheduleForProbe || changedKeys == 0;
    }

    private void BuildSchedule(BatchedBodyStore store, int groups)
    {
        _scheduleValid = false; _scheduleGraph = null; _scheduleGraphIterations = 0;
        for (int i = 0; i < store.Count; i++)
        {
            _scheduleUsedColors[i]?.Clear(); _scheduleFirstFree[i] = 0;
        }
        Array.Clear(_scheduleWidths, 0, groups);
        int colors = 0;
        for (int ordinal = 0; ordinal < groups; ordinal++)
        {
            var constraint = CurrentScheduledConstraint(store, ordinal);
            var usedA = constraint.A < 0 ? null : (_scheduleUsedColors[constraint.A] ??= new());
            var usedB = constraint.B < 0 ? null : (_scheduleUsedColors[constraint.B] ??= new());
            int color = Math.Max(constraint.A < 0 ? 0 : _scheduleFirstFree[constraint.A],
                constraint.B < 0 ? 0 : _scheduleFirstFree[constraint.B]);
            while (usedA?.Contains(color) == true || usedB?.Contains(color) == true) color++;
            _scheduleConstraints[ordinal] = constraint with { Color = color };
            MarkColor(constraint.A, usedA, color); MarkColor(constraint.B, usedB, color);
            _scheduleWidths[color]++; colors = Math.Max(colors, color + 1);
        }
        _scheduleStarts[0] = 0;
        for (int color = 0; color < colors; color++)
        {
            _scheduleStarts[color + 1] = checked(_scheduleStarts[color] + _scheduleWidths[color]);
            _scheduleCursors[color] = _scheduleStarts[color];
        }
        // Canonical contacts, then whole Ball groups, then whole Hinge groups retain their
        // relative order within every color. Static and plane endpoints never reserve a color.
        for (int ordinal = 0; ordinal < groups; ordinal++)
            _scheduleOrder[_scheduleCursors[_scheduleConstraints[ordinal].Color]++] = ordinal;
        for (int i = 0; i < store.Count; i++)
        {
            _scheduleBodyIds[i] = store.Templates[i].State.Definition.Id;
            _scheduleDynamic[i] = !store.Templates[i].IsStatic;
        }
        for (int i = 0; i < ContactCount; i++) _scheduleContactKeys[i] = _warm[i].Key;
        _scheduleGroupCount = groups; _scheduleBodyCount = store.Count; _scheduleContactCount = ContactCount;
        _schedulePlanColorCount = colors; _scheduleValid = true;
    }

    private void MarkColor(int body, HashSet<int>? used, int color)
    {
        if (body < 0) return;
        if (used is null || !used.Add(color)) throw new RigidBodyException("BATCHED_COLOR_CONFLICT");
        int free = _scheduleFirstFree[body];
        while (used.Contains(free)) free++;
        _scheduleFirstFree[body] = free;
    }

    private void ProveSchedule(int bodies)
    {
        Array.Fill(_scheduleProofMarks, -1, 0, bodies);
        int checks = 0;
        for (int color = 0; color < ColorCount; color++)
            for (int position = _scheduleStarts[color]; position < _scheduleStarts[color + 1]; position++)
            {
                var constraint = _scheduleConstraints[_scheduleOrder[position]];
                ProveEndpoint(constraint.A, color, ref checks); ProveEndpoint(constraint.B, color, ref checks);
            }
        NonconflictProofCount = checks;
    }
    private void ProveEndpoint(int body, int color, ref int checks)
    {
        if (body < 0) return;
        if (_scheduleProofMarks[body] == color) throw new RigidBodyException("BATCHED_COLOR_CONFLICT");
        _scheduleProofMarks[body] = color; checks = checked(checks + 1);
    }

    internal void SolveScheduled(BatchedBodyStore store, int iterations, JobScheduler? scheduler)
    {
        if (iterations is < 1 or > 32) throw new RigidBodyException("BATCHED_ITERATIONS");
        if (!_schedulePreparedColored || !_scheduleValid || _scheduledStore is not null)
            throw new RigidBodyException("BATCHED_COLOR_NOT_PREPARED");
        ScheduledJobCount = 0;
        long nodesPerIteration = 0;
        for (int color = 0; color < ColorCount; color++)
            nodesPerIteration += (_scheduleWidths[color] + ScheduledRangeSize - 1) / ScheduledRangeSize + 1;
        if (scheduler is null || _scheduleGroupCount < MinimumScheduledGroups || MaximumColorWidth < 2
            || nodesPerIteration * iterations > JobGraph.MaximumJobs)
        {
            // This is also the graph-budget fallback. Both paths use the exact colored order;
            // no worker-count-dependent partition or canonical-order fallback changes results.
            for (int iteration = 0; iteration < iterations; iteration++)
                for (int position = 0; position < _scheduleGroupCount; position++)
                    ExecuteScheduledConstraint(store, _scheduleOrder[position]);
            return;
        }
        if (_scheduleGraph is null || _scheduleGraphIterations != iterations)
        {
            _scheduleGraph = BuildScheduledGraph(iterations); _scheduleGraphIterations = iterations;
        }
        var graph = _scheduleGraph ?? throw new RigidBodyException("BATCHED_COLOR_GRAPH");
        _scheduledStore = store; _scheduledFailure = null;
        JobCompletion? completion = null;
        try
        {
            completion = scheduler.Schedule(graph); ScheduledJobCount = graph.Count;
            try { completion.Complete(); }
            catch (JobExecutionException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            _scheduledFailure?.Throw();
        }
        finally
        {
            try { if (completion is not null) DrainScheduledRun(completion); }
            finally
            {
                _scheduledStore = null; _scheduledFailure = null;
                Array.Clear(_scheduleFailures, 0, _scheduleGroupCount);
            }
        }
    }

    private JobGraph BuildScheduledGraph(int iterations)
    {
        var graph = new JobGraph(); JobHandle[] previous = [];
        for (int iteration = 0; iteration < iterations; iteration++)
            for (int color = 0; color < ColorCount; color++)
            {
                int begin = _scheduleStarts[color], width = _scheduleWidths[color];
                int rangeCount = (width + ScheduledRangeSize - 1) / ScheduledRangeSize;
                if (!_legacyColorGraphForProbe && rangeCount == 1)
                {
                    // This color already has only one serial range. Keep its exact
                    // constraint order and canonical failure scan, using one callback
                    // rather than a range node followed by a separate finish node.
                    previous = [graph.Add(() => ExecuteScheduledSingleRangeColor(begin, width), previous)];
                    continue;
                }
                var ranges = new JobHandle[rangeCount];
                for (int range = 0; range < rangeCount; range++)
                {
                    int start = begin + range * ScheduledRangeSize;
                    int count = Math.Min(ScheduledRangeSize, begin + width - start);
                    ranges[range] = graph.Add(() => ExecuteScheduledRange(start, count), previous);
                }
                previous = [graph.Add(() => FinishScheduledColor(begin, width), ranges)];
            }
        return graph;
    }

    private void ExecuteScheduledSingleRangeColor(int start, int count)
    {
        ExecuteScheduledRange(start, count);
        FinishScheduledColor(start, count);
    }

    private void ExecuteScheduledRange(int start, int count)
    {
        if (_scheduledFailure is not null) return;
        var store = _scheduledStore ?? throw new RigidBodyException("BATCHED_COLOR_OWNER");
        for (int position = start; position < start + count; position++)
        {
            int ordinal = _scheduleOrder[position];
            try
            {
                ThrowScheduledFaultForProbe(ordinal);
                ExecuteScheduledConstraint(store, ordinal);
            }
            catch (Exception error) { _scheduleFailures[ordinal] = ExceptionDispatchInfo.Capture(error); }
        }
    }
    private void FinishScheduledColor(int start, int count)
    {
        if (_scheduledFailure is not null) return;
        // Every independent range in this color has finished. Its first failed canonical
        // ordinal wins, including when a later range happened to fail earlier in wall time.
        for (int position = start; position < start + count; position++)
            if (_scheduleFailures[_scheduleOrder[position]] is { } failure)
            { _scheduledFailure = failure; return; }
    }
    private void ExecuteScheduledConstraint(BatchedBodyStore store, int ordinal)
    {
        var constraint = _scheduleConstraints[ordinal];
        switch (constraint.Kind)
        {
            case ScheduledKind.Contact: SolveContactGroup(store, constraint.Index); break;
            case ScheduledKind.Ball: SolveBallBlock(store, constraint.Index); break;
            case ScheduledKind.Hinge: SolveHingeBlock(store, constraint.Index); break;
            default: throw new RigidBodyException("BATCHED_COLOR_KIND");
        }
    }
    private static void DrainScheduledRun(JobCompletion completion)
    {
        while (true)
        {
            try { completion.Complete(); return; }
            catch (ThreadInterruptedException) { /* Retain the candidate until the run is quiescent. */ }
            catch (JobExecutionException) { return; } // Complete reports worker failures only after drain.
        }
    }
}

// Derived cache observations for the last Prepare only. They are never Snapshot authority.
// ChangedContactKeys is counted only after the complete schedule signature matches; otherwise zero.
// GraphPreservedAtPrepare refers to the existing graph at Prepare, before Solve checks iterations.
internal readonly record struct BatchedSchedulePreparationDiagnostics(
    bool Colored, bool Reused, bool Rebuilt, bool FeatureOnlyChange, int ChangedContactKeys,
    bool GraphPreservedAtPrepare);

public sealed partial class BatchedRigidWorld
{
    internal void SetLegacyFeatureScheduleForProbe(bool legacy)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _acceptedSolver.SetLegacyFeatureScheduleForProbe(legacy);
        _candidateSolver.SetLegacyFeatureScheduleForProbe(legacy);
    }

    // Last accepted Prepare only; does not accumulate other substeps or rejected/retry work.
    internal BatchedSchedulePreparationDiagnostics SchedulePreparationDiagnosticsForProbe
        => _acceptedSolver.SchedulePreparationDiagnosticsForProbe;

    // An attempted candidate's last Prepare. Use only to inspect a rejected Step.
    internal BatchedSchedulePreparationDiagnostics CandidateSchedulePreparationDiagnosticsForProbe
        => _candidateSolver.SchedulePreparationDiagnosticsForProbe;
}

internal sealed partial class BatchedConstraintSolver
{
    private bool _legacyFeatureScheduleForProbe;
    internal BatchedSchedulePreparationDiagnostics SchedulePreparationDiagnosticsForProbe { get; private set; }

    internal void SetLegacyFeatureScheduleForProbe(bool legacy)
    {
        if (_scheduledStore is not null) throw new RigidBodyException("BATCHED_COLOR_ACTIVE");
        _legacyFeatureScheduleForProbe = legacy;
    }
}
