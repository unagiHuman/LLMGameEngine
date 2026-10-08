using System.Diagnostics;

namespace Engine.Physics;

/// <summary>Optional successful Step CPU observations. Not simulation authority or snapshot data.</summary>
public readonly record struct RigidStepTiming(double PreparationMilliseconds, double VelocityMilliseconds,
    double DriftMilliseconds, double PositionMilliseconds, double ValidationMilliseconds, double TotalMilliseconds)
{
    public double PositionJointMilliseconds { get; init; }
    public double PositionGeometryMilliseconds { get; init; }
    public double PositionCorrectionMilliseconds { get; init; }
    public double CapsuleBoxMilliseconds { get; init; }
    public double CapsuleCapsuleMilliseconds { get; init; }
    public double CapsuleSphereMilliseconds { get; init; }
    public double PlaneMilliseconds { get; init; }
    public double ShapeBoundsMilliseconds { get; init; }
}

public sealed partial class RigidDynamicsWorld
{
    private bool _stepTimingEnabled;
    private long _positionJointTicks, _positionGeometryTicks, _positionCorrectionTicks;
    public RigidStepTiming LastStepTiming { get; private set; }
    /// <summary>Opt-in diagnostic timing; clock observations never affect the solver or saved state.</summary>
    public void EnableStepTiming(bool enabled = true) => _stepTimingEnabled = enabled;

    private long StartPositionTiming() => _stepTimingEnabled ? Stopwatch.GetTimestamp() : 0;
    private void FinishPositionTiming(long started, ref long accumulated)
    { if (started != 0) Interlocked.Add(ref accumulated, Stopwatch.GetTimestamp() - started); }

    private enum StepTimingPhase { Preparation, Velocity, Drift, Position, Validation }
    private sealed class StepTimingBuilder
    {
        private readonly long _started = Stopwatch.GetTimestamp();
        private long _boundary = Stopwatch.GetTimestamp();
        private readonly long[] _elapsed = new long[5];
        internal void Boundary(StepTimingPhase phase)
        {
            long now = Stopwatch.GetTimestamp(); _elapsed[(int)phase] += now - _boundary; _boundary = now;
        }
        internal RigidStepTiming Complete()
        {
            double scale = 1000.0 / Stopwatch.Frequency;
            return new(_elapsed[0] * scale, _elapsed[1] * scale, _elapsed[2] * scale,
                _elapsed[3] * scale, _elapsed[4] * scale, (Stopwatch.GetTimestamp() - _started) * scale);
        }
    }
}

// A process-fixed comparison path for the existing preparation, not a changed numeric profile.
internal static class RigidSolverPreparationPolicy
{
    internal static readonly bool Legacy = Environment.GetEnvironmentVariable("ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION") == "1";
}
