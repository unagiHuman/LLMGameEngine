using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>Per-attempt input to the same production Step, at the absolute World tick.</summary>
public sealed record PhysicsPreviewInput(BodyWrench[]? Wrenches = null, BodyImpulse[]? Impulses = null);

/// <summary>Observed initial and validated solver-phase maxima. Speeds and centre-position margin use Q32.32.
/// Contact count is simultaneous geometric rows involving this body, including static counterparts.
/// Unvalidated private solver iterates and the rejected candidate are not certified.</summary>
public sealed record PhysicsPreviewBody(uint BodyId, long MaximumAngularSpeedRaw, long MaximumSpeedRaw,
    int MaximumContactCount, long MinimumBoundsMarginRaw);

/// <summary>The source World is unchanged. FailureTick is the absolute attempted tick, null on success.
/// FinalSnapshot is the last accepted state and can be resumed with RigidDynamicsWorld.Load.</summary>
public sealed record PhysicsPreviewResult(int RequestedTicks, int CompletedTicks, long StartTick,
    long? FailureTick, string? Code, string? Message, PhysicsPreviewBody[] Bodies, byte[] FinalSnapshot)
{
    public bool Succeeded => FailureTick is null;
}

/// <summary>Headless authoring preview using a canonical owned clone and the production World Step.
/// No renderer, alternate integrator, new profile or relaxed check is involved.</summary>
public static class PhysicsPreview
{
    public static PhysicsPreviewResult Run(RigidDynamicsWorld world, int ticks,
        Func<long, PhysicsPreviewInput>? input = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        var candidate = RigidDynamicsWorld.Load(world.Save());
        long start = candidate.Tick;
        var observations = new Dictionary<uint, PhysicsPreviewBody>();
        void Observe(ContactBody[] bodies, RigidContact[] contacts)
        {
            var counts = new Dictionary<uint, int>();
            foreach (var contact in contacts)
            {
                counts[contact.BodyA] = counts.GetValueOrDefault(contact.BodyA) + 1;
                counts[contact.BodyB] = counts.GetValueOrDefault(contact.BodyB) + 1;
            }
            foreach (var body in bodies)
            {
                uint id = body.State.Definition.Id;
                long omega = RigidContactSolver.AngularVelocity(body).LengthRaw();
                long speed = body.State.Velocity.LengthRaw();
                var p = body.State.Position;
                long margin = checked(1024 * Fix64.Scale - Math.Max(Math.Abs(p.XRaw), Math.Max(Math.Abs(p.YRaw), Math.Abs(p.ZRaw))));
                var old = observations.GetValueOrDefault(id);
                observations[id] = new(id, Math.Max(old?.MaximumAngularSpeedRaw ?? 0, omega),
                    Math.Max(old?.MaximumSpeedRaw ?? 0, speed), Math.Max(old?.MaximumContactCount ?? 0, counts.GetValueOrDefault(id)),
                    Math.Min(old?.MinimumBoundsMarginRaw ?? long.MaxValue, margin));
            }
        }
        PhysicsPreviewResult Result(int completed, RigidBodyException? error) => new(ticks, completed, start,
            error is null ? null : candidate.Tick, error?.Code, error?.Message,
            observations.Values.OrderBy(x => x.BodyId).ToArray(), candidate.Save());
        int completed = 0;
        try
        {
            Observe(candidate.Bodies, candidate.Contacts);
            for (; completed < ticks; completed++)
            {
                var stepInput = input?.Invoke(candidate.Tick);
                candidate.StepPreview(Observe, stepInput);
            }
            return Result(completed, null);
        }
        catch (RigidBodyException e) { return Result(completed, e); }
    }
}

public sealed partial class RigidDynamicsWorld
{
    private Action<ContactBody[], RigidContact[]>? _previewObserver;

    internal void StepPreview(Action<ContactBody[], RigidContact[]> observer, PhysicsPreviewInput? input)
    {
        _previewObserver = observer;
        try { Step(input?.Wrenches, input?.Impulses); }
        finally { _previewObserver = null; }
    }
}
