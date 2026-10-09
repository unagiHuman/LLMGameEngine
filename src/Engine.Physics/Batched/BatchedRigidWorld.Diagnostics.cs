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
}

internal sealed partial class BatchedConstraintSolver
{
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
