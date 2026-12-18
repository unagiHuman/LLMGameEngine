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
        var hit = Box(1, S / 5, -8 * S);
        var world = new RigidDynamicsWorld([hit], [floor], settings);
        Reject(world, "RIGID_ANGULAR_SPEED", false);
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
