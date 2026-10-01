namespace Engine.Core.Numerics.Prototypes;

/// <summary>W2 prototype sphere state for analytic motion along one axis, without collision.</summary>
/// <param name="Position">Position along the candidate axis.</param>
/// <param name="Velocity">Velocity along the candidate axis.</param>
/// <param name="Radius">Positive radius retained by the motion step.</param>
public readonly record struct SphereState(Fix64 Position, Fix64 Velocity, Fix64 Radius);

/// <summary>
/// W2 prototype for one-dimensional constant-acceleration analytic motion, without collision.
/// It is a numeric candidate exercise, not a collision solver or an adopted integration contract.
/// </summary>
public static class SphereMotion
{
    /// <summary>Advances position and velocity by a positive time step, retaining the radius.</summary>
    /// <remarks>
    /// Evaluation order is <c>x + v * dt + (a * dt * dt) / 2</c> and <c>v + a * dt</c>.
    /// Each multiplication and division uses the Fix64 prototype's quantization; arithmetic
    /// overflow propagates. This step performs no contact, bounds, or collision processing.
    /// </remarks>
    public static SphereState Step(SphereState state, Fix64 acceleration, Fix64 dt)
    {
        if (dt <= Fix64.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dt), "The time step must be positive.");
        }

        if (state.Radius <= Fix64.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(state), "The sphere radius must be positive.");
        }

        var position = state.Position + state.Velocity * dt +
            (acceleration * dt * dt) / Fix64.FromInt64(2);
        var velocity = state.Velocity + acceleration * dt;
        return new SphereState(position, velocity, state.Radius);
    }
}
