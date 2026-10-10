using System.Diagnostics;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Engine.Physics.BatchedProbe")]

namespace Engine.Physics.Batched;

// These clocks and execution controls are probe-only derived state: never Snapshot authority.
internal enum BatchedMeasuredPhase { InputAndCopy, Broadphase, BodyPreparation, Collision,
    ConstraintPreparation, Solver, IntegrationAndValidation, FinalQuality }

internal sealed class BatchedPhaseClock
{
    private readonly long[] _ticks = new long[8];
    internal long TotalTicks { get; private set; }
    internal long Start() => Stopwatch.GetTimestamp();
    internal void Clear() { Array.Clear(_ticks); TotalTicks = 0; }
    internal void Record(BatchedMeasuredPhase phase, long start) =>
        _ticks[(int)phase] += Stopwatch.GetTimestamp() - start;
    internal void Finish(long start) => TotalTicks = Stopwatch.GetTimestamp() - start;
    internal double Milliseconds(BatchedMeasuredPhase phase) => _ticks[(int)phase] * (1000d / Stopwatch.Frequency);
    internal double TotalMilliseconds => TotalTicks * (1000d / Stopwatch.Frequency);
}

public sealed partial class BatchedRigidWorld
{
    private BatchedPhaseClock? _phaseClockForProbe;
    private bool _forceSurfaceFallbackForProbe;
    private bool _legacyBoxCollisionForProbe;
    private int _contactBufferLimitForProbe = MaximumContacts;
    internal BatchedPhaseClock? PhaseClockForProbe => _phaseClockForProbe;
    internal void EnablePhaseClockForProbe()
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _phaseClockForProbe ??= new();
    }
    internal void SetLegacySurfaceBodyAccessForProbe(bool legacy)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _acceptedSolver.LegacySurfaceBodyAccess = legacy;
        _candidateSolver.LegacySurfaceBodyAccess = legacy;
    }
    internal void SetLegacySurfaceDiagonalForProbe(bool legacy)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _acceptedSolver.LegacySurfaceDiagonalPreparation = legacy;
        _candidateSolver.LegacySurfaceDiagonalPreparation = legacy;
    }
    // Last accepted Prepare phase only; not all substeps or rejected/retry work.
    internal int SurfaceDiagonalReuseCountForProbe => _acceptedSolver.SurfaceDiagonalReuseCountForProbe;
    internal int SurfaceDiagonalLegacyMetricCountForProbe => _acceptedSolver.SurfaceDiagonalLegacyMetricCountForProbe;
    internal void ForceSurfaceFallbackForProbe()
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _forceSurfaceFallbackForProbe = true;
    }
    internal void SetLegacyBoxCollisionForProbe(bool legacy)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _legacyBoxCollisionForProbe = legacy;
    }
    internal void SetContactBufferLimitForProbe(int limit)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        if (limit < 0 || limit > MaximumContacts) throw new ArgumentOutOfRangeException(nameof(limit));
        _contactBufferLimitForProbe = limit;
    }
    internal void SetLegacyPreparationAndJobsForProbe(bool legacyFrames, bool legacyGraph)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _acceptedSolver.LegacyLocalFramePreparation = legacyFrames;
        _candidateSolver.LegacyLocalFramePreparation = legacyFrames;
        _acceptedSolver.SetLegacyColorGraphForProbe(legacyGraph);
        _candidateSolver.SetLegacyColorGraphForProbe(legacyGraph);
    }
    internal void SetScheduledFaultColorForProbe(int minimumWidth, int maximumWidth)
    {
        if (_stepping) throw new RigidBodyException("BATCHED_REENTRANT");
        _acceptedSolver.SetScheduledFaultColorForProbe(minimumWidth, maximumWidth);
        _candidateSolver.SetScheduledFaultColorForProbe(minimumWidth, maximumWidth);
    }
    internal string? ScheduledFaultExpectedCodeForProbe => _candidateSolver.ScheduledFaultExpectedCodeForProbe;
    internal int ScheduledFaultWidthForProbe => _candidateSolver.ScheduledFaultWidthForProbe;
}

internal sealed partial class BatchedConstraintSolver
{
    private int _probeFaultMinimumWidth, _probeFaultMaximumWidth;
    private int _probeFaultFirstOrdinal = -1, _probeFaultLastOrdinal = -1;
    private int _probeFaultWidth;
    internal string? ScheduledFaultExpectedCodeForProbe => _probeFaultFirstOrdinal < 0 ? null : ScheduledFaultCode(_probeFaultFirstOrdinal);
    internal int ScheduledFaultWidthForProbe => _probeFaultWidth;
    internal void SetScheduledFaultColorForProbe(int minimumWidth, int maximumWidth)
    {
        if (_scheduledStore is not null) throw new RigidBodyException("BATCHED_COLOR_ACTIVE");
        if (!(minimumWidth == 0 && maximumWidth == 0)
            && (minimumWidth < 2 || maximumWidth < minimumWidth
                || maximumWidth > BatchedRigidWorld.MaximumContacts + BatchedRigidWorld.MaximumJoints))
            throw new ArgumentOutOfRangeException(nameof(minimumWidth));
        _probeFaultMinimumWidth = minimumWidth; _probeFaultMaximumWidth = maximumWidth;
        _probeFaultFirstOrdinal = _probeFaultLastOrdinal = -1;
        _probeFaultWidth = 0;
    }
    private void PrepareScheduledFaultForProbe()
    {
        _probeFaultFirstOrdinal = _probeFaultLastOrdinal = -1;
        _probeFaultWidth = 0;
        if (_probeFaultMinimumWidth == 0) return;
        for (int color = 0; color < ColorCount; color++)
            if (_scheduleWidths[color] >= _probeFaultMinimumWidth && _scheduleWidths[color] <= _probeFaultMaximumWidth)
            {
                _probeFaultFirstOrdinal = _scheduleOrder[_scheduleStarts[color]];
                _probeFaultLastOrdinal = _scheduleOrder[_scheduleStarts[color + 1] - 1];
                _probeFaultWidth = _scheduleWidths[color];
                return;
            }
        throw new RigidBodyException("BATCHED_PROBE_COLOR_MISSING");
    }
    private void ThrowScheduledFaultForProbe(int ordinal)
    {
        if (ordinal == _probeFaultFirstOrdinal || ordinal == _probeFaultLastOrdinal)
            throw new RigidBodyException(ScheduledFaultCode(ordinal));
    }
    private static string ScheduledFaultCode(int ordinal) => "BATCHED_PROBE_SCHEDULED_FAILURE_" + ordinal;

    internal void ForcePreparedSurfaceFallbackForProbe()
    {
        for (int i = 0; i < ContactManifoldCount; i++)
            if (_surfaces[i].Coupled)
            {
                _surfaces[i].Coupled = false;
                SurfaceFrictionFallbackCount++;
            }
    }
}
