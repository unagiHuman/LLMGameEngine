#if BOX_FACE_CHECKS
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.WorldProbe;

internal static class BoxFaceChecks
{
    private const long S = Fix64.Scale;
    internal static void Verify(Utf8JsonWriter writer)
    {
        var floor = new RigidPlane(99, PhysicsVector3.UnitY, 0);
        var settings = new DynamicsSettings(new(0, -5 * S, 0), 0, 0, WarmStart: false);
        ContactBody Box(uint id, long y, long vy) => new(new(new(id, RigidShape.Box, S, new(S / 5, S / 5, S / 5)),
            new(0, y, 0), new(0, vy, 0), PhysicsQuaternion.Identity, default));
        static void Reject(RigidDynamicsWorld world, string code, bool faces)
        {
            var saved = world.Save();
            try
            {
                if (faces) world.StepWithBoxFaces(); else world.Step();
                throw new InvalidOperationException("Expected " + code);
            }
            catch (RigidBodyException error) when (error.Code == code)
            {
                if (!saved.AsSpan().SequenceEqual(world.Save())) throw new InvalidOperationException("Failure changed Save");
            }
        }
        // X-/X+ and Z-/Z+ side bits must survive the coincident face shortcut.
        var lower = Box(1, S / 5, 0);
        var upper = Box(2, 3 * (S / 5), 0);
        var corners = RigidCollision.Between(lower.State, upper.State);
        if (!corners.Select(c => c.FeatureId & 15).SequenceEqual(new ulong[] { 5, 6, 9, 10 }))
            throw new InvalidOperationException("Missing clip boundary provenance");
        // External torque and kicks still reject at entry, and a failed
        // input does not publish diagnostics.
        var tiny = new ContactBody(new(new(1, RigidShape.Sphere, S, new(S / 8, 0, 0)),
            default, default, PhysicsQuaternion.Identity, default));
        foreach (var authored in new[] { tiny, RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Sphere(S / 8), default) })
        {
            var input = new RigidDynamicsWorld([authored]);
            var initial = input.Save();
            foreach (bool kick in new[] { false, true })
            {
                try
                {
                    if (kick) input.Step(impulses: [new(1, PhysicsVector3.UnitY, PhysicsVector3.UnitX)]);
                    else input.Step([new(1, default, new(0, 0, 128 * S))]);
                    throw new InvalidOperationException("Accepted authored angular overspeed");
                }
                catch (RigidBodyException e) when (e.Code == "RIGID_ANGULAR_SPEED")
                {
                    if (input.LastStatistics != default || !input.Save().AsSpan().SequenceEqual(initial))
                        throw new InvalidOperationException("Failed input was published");
                }
            }
        }
        // Torque-free asymmetric box. Rotating its inertia under fixed L
        // crosses 16 even though the initial |omega| is only 295*sqrt(3)/32.
        const long w = 295 * S / 32;
        var spin = new FreeRigidBody(new(1, RigidShape.Box, 3 * S, new(S / 2, S, 2 * S)),
            default, default, PhysicsQuaternion.Identity, new(5 * w, 17 * w / 4, 5 * w / 4));
        var other = spin with { Definition = spin.Definition with { Id = 2 }, Position = new(8 * S, 0, 0) };
        var free = new FreeRigidBodyWorld([spin, other]);
        var dynamics = new RigidDynamicsWorld([new(spin), new(other)], settings: settings with { Gravity = default });
        free.Step(); dynamics.Step();
        var limited = free.LastStatistics;
        if (limited.AngularClampedBodyCount != 2 || limited.AngularClampCount < 2 ||
            limited.MaximumPreClampAngularSpeedRaw <= 16 * S || limited != dynamics.LastStatistics ||
            !free.Bodies.SequenceEqual(dynamics.Bodies.Select(b => b.State)) ||
            free.Bodies.Any(b => RigidContactSolver.AngularVelocity(new(b)).LengthRaw() > 16 * S))
            throw new InvalidOperationException("Integration limit or counters");
        var accepted = dynamics.Save();
        try
        {
            dynamics.Step(impulses: [new(1, new(0, 32 * S, 0), PhysicsVector3.UnitX)]);
            throw new InvalidOperationException("Overspeed after a successful tick");
        }
        catch (RigidBodyException e) when (e.Code == "RIGID_ANGULAR_SPEED")
        {
            if (dynamics.LastStatistics != limited || !dynamics.Save().AsSpan().SequenceEqual(accepted) ||
                RigidDynamicsWorld.Load(accepted).LastStatistics != default)
                throw new InvalidOperationException("Clamp counters escaped their accepted tick");
        }
        // A successful restore has no saved counters, even on a reused instance.
        var contact = new RigidContactWorld([new(spin), new(other)]);
        contact.Step();
        if (contact.LastStatistics != limited) throw new InvalidOperationException("Contact integration counters");
        contact.Restore(contact.Save());
        free.Restore(free.Save());
        dynamics.Restore(accepted);
        if (contact.LastStatistics != default || free.LastStatistics != default || dynamics.LastStatistics != default ||
            !accepted.AsSpan().SequenceEqual(dynamics.Save()))
            throw new InvalidOperationException("Restore retained transient counters");
        writer.WriteNumber("integrationClamps", limited.AngularClampCount);
        writer.WriteNumber("integrationPeakRaw", limited.MaximumPreClampAngularSpeedRaw);
        var hit = Box(1, S / 5, -8 * S);
        var world = new RigidDynamicsWorld([hit], [floor], settings);
        // J11b: the transient first-corner spike is private to the sweep.
        var ordinary = world.Fork();
        ordinary.Step();
        if (ordinary.Tick != 1 || RigidContactSolver.AngularVelocity(ordinary.Bodies[0]).LengthRaw() > 16 * S)
            throw new InvalidOperationException("Invalid completed face impact");
        Reject(new([hit], [floor], settings with { WarmStart = true }), "DYNAMICS_BOX_FACE_PROFILE", true);
        world.StepWithBoxFaces();
        if (world.Bodies[0].State.AngularMomentum != default) throw new InvalidOperationException("Spurious torque");

        // Deliberate initial compression. Even though angular speed is zero,
        // the original 16 point-position passes leave an excessive depth.
        var stack = Enumerable.Range(1, 4).Select(i => Box((uint)i, (2 * i - 1) * (S / 5) - i * (S / 64), 0)).ToArray();
        world = new(stack, [floor], settings, scaleProfile: RigidWorldScaleProfile.Test4096);
        Reject(world, "DYNAMICS_CONTACT_RESIDUAL", false);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int tick = 1; tick <= 64; tick++)
        {
            world.StepWithBoxFaces();
            if (world.Contacts.Any(c => c.PenetrationRaw > RigidContactWorld.MaximumResidualRaw) ||
                world.Bodies.Any(b => b.State.AngularMomentum != default)) throw new InvalidOperationException("Stack drift");
            var saved = world.Save();
            digest.AppendData(saved);
            if (tick == 32) world = RigidDynamicsWorld.Load(saved);
        }
        writer.WriteString("saveSequenceSha256", Convert.ToHexStringLower(digest.GetHashAndReset()));
    }
}
#endif
