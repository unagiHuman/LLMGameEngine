using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Last accepted tick only. Counts distinct bodies and individual reductions separately.
/// The maximum is zero when no angular momentum was reduced. Not part of a snapshot.</summary>
public readonly record struct RigidStepStatistics(int AngularClampedBodyCount, int AngularClampCount,
    long MaximumPreClampAngularSpeedRaw);

internal sealed class AngularClampTracker
{
    private HashSet<uint>? _ids;
    private int _count;
    private long _peak;
    internal RigidStepStatistics Result => new(_ids?.Count ?? 0, _count, _peak);

    internal void Reset()
    {
        _ids?.Clear();
        _count = 0;
        _peak = 0;
    }

    internal void Record(uint id, long speed)
    {
        // Independent islands may finish in any order. No worker publishes state.
        lock (this)
        {
            (_ids ??= []).Add(id);
            _count = checked(_count + 1);
            _peak = Math.Max(_peak, speed);
        }
    }
}

internal static class RigidAngularLimit
{
    private const long Limit = 16 * Fix64.Scale;

    private static UInt128 Square(PhysicsVector3 v) => checked((UInt128)((Int128)v.XRaw * v.XRaw) +
        (UInt128)((Int128)v.YRaw * v.YRaw) + (UInt128)((Int128)v.ZRaw * v.ZRaw));

    // Exact existing nearest-integer sqrt test, including the last accepted raw unit.
    internal static bool Exceeds(PhysicsVector3 omega) => Square(omega) > (UInt128)Limit * Limit + Limit;

    internal static bool Exceeds(ContactBody body) => !body.IsStatic && body.State.AngularMomentum != default &&
        Exceeds(RigidContactSolver.AngularVelocity(body));

    // Only the owner of a completed solve/integration calls this. Raw momentum,
    // velocity, pose and arithmetic limits are enforced even for private rows.
    internal static ContactBody Finish(ContactBody body, AngularClampTracker? tracker)
    {
        if (body.IsStatic || body.State.AngularMomentum == default) return body;
        var omega = RigidContactSolver.AngularVelocity(body);
        if (!Exceeds(omega)) return body;
        RigidContactSolver.Validate(body, false);
        long speed = omega.LengthRaw();
        long denominator = Square(omega) > (UInt128)speed * (ulong)speed ? checked(speed + 1) : speed;
        var l = body.State.AngularMomentum;
        // Common rational scale, division toward zero. Inertia transforms round
        // independently. Re-test the real omega and back off from the original L
        // by exponentially increasing raw units, never by repeatedly rounding L.
        for (long backoff = 0; ; backoff = backoff == 0 ? 1 : checked(backoff * 2))
        {
            long numerator = Math.Max(0, Limit - backoff);
            long Scale(long raw) => checked((long)((Int128)raw * numerator / denominator));
            var reduced = body with { State = body.State with
                { AngularMomentum = new(Scale(l.XRaw), Scale(l.YRaw), Scale(l.ZRaw)) } };
            if (Exceeds(reduced)) continue;
            RigidContactSolver.Validate(reduced);
            tracker?.Record(body.State.Definition.Id, speed);
            return reduced;
        }
    }

    // Authored kicks have already passed the strict entrance test. Probe the
    // torque on that isolated state, without contact impulses or warm history.
    // The same four Q32 steps and orientation rounding are used by the worlds.
    internal static void ValidateTorque(ContactBody body, PhysicsVector3 torque)
    {
        if (torque == default) return;
        var h = Fix64.FromRaw(Fix64.Scale / 256);
        for (int i = 0; i < 4; i++)
        {
            var state = body.State with { AngularMomentum = body.State.AngularMomentum + torque * h };
            body = body with { State = state };
            RigidContactSolver.Validate(body);
            var omega = RigidContactSolver.AngularVelocity(body);
            var derivative = new PhysicsQuaternion(omega.XRaw, omega.YRaw, omega.ZRaw, 0) * state.Orientation;
            var q = state.Orientation + derivative * Fix64.FromRaw(Fix64.Scale / 512);
            if (!q.TryNormalize(out q)) throw new RigidBodyException("RIGID_ORIENTATION");
            body = body with { State = state with { Orientation = q.Canonicalize() } };
        }
    }
}
