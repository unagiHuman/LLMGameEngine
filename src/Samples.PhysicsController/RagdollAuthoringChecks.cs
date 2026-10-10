using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

internal static class RagdollAuthoringChecks
{
    private const long S = Fix64.Scale;
    public static IReadOnlyList<string> Run(string? evidenceDirectory = null)
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
        bool Refused(Action action, string? code = null)
        { try { action(); return false; } catch (RigidBodyException e) { return code is null || e.Code == code; } }
        bool Near(PhysicsVector3 a, PhysicsVector3 b, long tolerance = 8)
            => Int128.Abs((Int128)a.XRaw - b.XRaw) <= tolerance && Int128.Abs((Int128)a.YRaw - b.YRaw) <= tolerance
                && Int128.Abs((Int128)a.ZRaw - b.ZRaw) <= tolerance;

        var recipe = HumanoidRagdollRecipe.Create(100, 1000, new(new(0, 2 * S, 0), PhysicsQuaternion.Identity), 77);
        Check(recipe.Bodies.Length == 15 && recipe.Joints.Length == 14 && recipe.BoneBindings.Length == 15
            && recipe.Bodies.Sum(b => b.State.Definition.MassRaw) == 63 * S
            && recipe.Joints.Count(j => j.Kind == JointKind.Hinge && j.LimitEnabled) == 4
            && recipe.CollisionConfiguration.DisabledPairs.Length == 14, "ragdoll-public-human15-inspect-mass-limits-adjacency");
        Check(recipe.Bodies.All(b => b.Geometry is not null && b.Geometry.UnitInertia.M11Raw > 0)
            && recipe.BindWorldBoneStates.Single(b => b.BoneId == (uint)HumanoidRagdollBone.Pelvis).WorldPose == recipe.RootWorldPose,
            "ragdoll-human-full-inertia-and-explicit-root-world-frame");
        var ownedBodies = recipe.Bodies; ownedBodies[0] = default;
        var ownedBindings = recipe.BoneBindings; ownedBindings[0] = default;
        Check(recipe.Bodies[0].State.Definition.Id == 100 && recipe.BoneBindings[0].BoneId == 1, "ragdoll-recipe-public-arrays-isolated");
        Check(Refused(() => HumanoidRagdollRecipe.Create(0, 1, FixedBonePose.Identity), "RAGDOLL_RECIPE_ID")
            && Refused(() => HumanoidRagdollRecipe.Create(uint.MaxValue, 1, FixedBonePose.Identity), "RAGDOLL_RECIPE_ID")
            && Refused(() => HumanoidRagdollRecipe.Create(1, 1, default), "RAGDOLL_FIXED_ORIENTATION"), "ragdoll-authoring-zero-overflow-and-invalid-fixed-root-refused");

        var human = recipe.CreateBridge(new(new(0, -2 * S, 0), 0, S / 2, true), [new(10000, PhysicsVector3.UnitY, 0)]);
        var humanReordered = new RagdollPoseBridge(recipe.CreateWorld(new(new(0, -2 * S, 0), 0, S / 2, true), [new(10000, PhysicsVector3.UnitY, 0)]),
            recipe.BoneBindings.Reverse(), recipe.InstanceId);
        Check(human.Save().AsSpan().SequenceEqual(humanReordered.Save()), "ragdoll-mapping-order-canonical-owned-fullsave");
        human.EnterPhysics(recipe.BindWorldBoneStates.Reverse()); humanReordered.EnterPhysics(recipe.BindWorldBoneStates);
        for (int i = 0; i < 16; i++) { human.Step(); humanReordered.Step(); }
        var humanWorld = human.Physics;
        Check(human.Tick == 16 && humanWorld.ContinuousBodies.Length == 0 && !humanWorld.ContactManifoldCcdProfile
            && humanWorld.JointDiagnostics.All(j => j.AnchorErrorRaw <= S / 1024 && j.AxisErrorRaw <= S / 1024)
            && human.Save().AsSpan().SequenceEqual(humanReordered.Save()), "ragdoll-human15-discrete-42plusrow-fallback-freefall-fixed-budgets");
        var humanCheckpoint = human.Save(); var humanResume = RagdollPoseBridge.Load(humanCheckpoint);
        for (int i = 0; i < 8; i++) { human.Step(); humanResume.Step(); }
        Check(human.Save().AsSpan().SequenceEqual(humanResume.Save()), "ragdoll-human-complete-eight-tick-resume-exact");

        var landingRecipe = HumanoidRagdollRecipe.Create(200, 2000, new(new(0, 3 * S / 2, 0), PhysicsQuaternion.Identity), 78);
        var profiledWorld = landingRecipe.CreateWorld(); var profileBytes = profiledWorld.Save();
        var legacyWorld = landingRecipe.CreateWorld(discreteJointPosition64: false); var legacyBytes = legacyWorld.Save();
        Check(profileBytes.AsSpan(0, 8).SequenceEqual("PHYJP641"u8) && RigidDynamicsWorld.Load(profileBytes).DiscreteJointPosition64Enabled
            && RigidDynamicsWorld.Load(profileBytes).Save().AsSpan().SequenceEqual(profileBytes)
            && !legacyWorld.DiscreteJointPosition64Enabled, "ragdoll-explicit64-world-profile-canonical-and-legacy16-default");
        Check(Refused(() => legacyWorld.Restore(profileBytes), "DYNAMICS_SNAPSHOT_TOPOLOGY")
            && legacyBytes.AsSpan().SequenceEqual(legacyWorld.Save())
            && Refused(() => profiledWorld.Restore(legacyBytes), "DYNAMICS_SNAPSHOT_TOPOLOGY")
            && profileBytes.AsSpan().SequenceEqual(profiledWorld.Save()), "ragdoll-position-profile-restore-mismatch-keeps-complete-state");
        var profileCorrupt = (byte[])profileBytes.Clone(); profileCorrupt[50] ^= 1;
        Check(Refused(() => RigidDynamicsWorld.Load(profileCorrupt), "JOINT_POSITION64_SNAPSHOT_HASH"), "ragdoll-position-profile-hash-corruption-refused");
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            { writer.Write(profileBytes.AsSpan(0, 44)); writer.Write(profileBytes.Length); writer.Write(profileBytes); }
            var payload = stream.ToArray(); byte[] nested = [.. payload, .. SHA256.HashData(payload)];
            Check(Refused(() => RigidDynamicsWorld.Load(nested), "JOINT_POSITION64_SNAPSHOT_NESTED"), "ragdoll-position-profile-authenticated-self-nesting-refused");
        }
        var legacyLanding = landingRecipe.CreateBridge(new(new(0, -2 * S, 0), 0, S / 2, true),
            [new(10000, PhysicsVector3.UnitY, 0)], discreteJointPosition64: false);
        legacyLanding.EnterPhysics(landingRecipe.BindWorldBoneStates); bool legacyRefused = false;
        for (int i = 0; i < 32; i++)
        {
            var prior = legacyLanding.Save();
            try
            {
                BodyImpulse[]? push = i == 0 ? landingRecipe.Bodies.Select(b => new BodyImpulse(b.State.Definition.Id,
                    new((Fix64.FromRaw(b.State.Definition.MassRaw) * Fix64.FromRaw(S / 64)).Raw, 0, 0), default)).ToArray() : null;
                legacyLanding.Step(impulses: push);
            }
            catch (RigidBodyException e) when (e.Code == "DYNAMICS_JOINT_RESIDUAL")
            {
                legacyRefused = legacyLanding.Tick == 26 && prior.AsSpan().SequenceEqual(legacyLanding.Save()); break;
            }
        }
        Check(legacyRefused && !legacyLanding.Physics.DiscreteJointPosition64Enabled,
            "ragdoll-legacy16-floor-refusal-keeps-complete-tick26-authority");
        var landing = landingRecipe.CreateBridge(new(new(0, -2 * S, 0), 0, S / 2, true), [new(10000, PhysicsVector3.UnitY, 0)]);
        landing.EnterPhysics(landingRecipe.BindWorldBoneStates); RagdollPoseBridge? landingResume = null; bool touchedFloor = false;
        for (int i = 0; i < 128; i++)
        {
            if (i == 64)
            {
                var midpoint = landing.Save(); landingResume = RagdollPoseBridge.Load(midpoint);
                if (evidenceDirectory is not null) File.WriteAllBytes(Path.Combine(evidenceDirectory, "ragdoll-landing-midpoint.state"), midpoint);
            }
            try
            {
                // A common 1/64m/s initial horizontal impulse avoids imposing an artificial joint kick.
                BodyImpulse[]? push = i == 0 ? landingRecipe.Bodies.Select(b => new BodyImpulse(b.State.Definition.Id,
                    new((Fix64.FromRaw(b.State.Definition.MassRaw) * Fix64.FromRaw(S / 64)).Raw, 0, 0), default)).ToArray() : null;
                landing.Step(impulses: push); landingResume?.Step();
            }
            catch (RigidBodyException e)
            {
                if (evidenceDirectory is not null) File.WriteAllBytes(Path.Combine(evidenceDirectory, "ragdoll-landing-first-failure.state"), landing.Save());
                throw new InvalidOperationException($"ragdoll-human15-floor-first-failure Tick={landing.Tick}, next={i + 1}, code={e.Code}: {e.Message}", e);
            }
            touchedFloor |= landing.Physics.ContactCache.Any(c => c.BodyB == 10000 && c.NormalImpulseRaw > 0);
        }
        var landedWorld = landing.Physics;
        Check(touchedFloor && landing.Tick == 128 && landedWorld.DiscreteJointPosition64Enabled
            && landedWorld.Bodies.Single(b => b.State.Definition.Id == 200).State.Position.YRaw < 3 * S / 2,
            "ragdoll-human15-gravity-floor128-and-controlled-small-impulse");
        Check(landedWorld.JointDiagnostics.All(j => j.AnchorErrorRaw <= S / 1024 && j.AxisErrorRaw <= S / 1024)
            && landing.Save().AsSpan().SequenceEqual(landingResume!.Save()), "ragdoll-human15-floor-midrun64-resume-exact-with-fixed-residual-budgets");
        if (evidenceDirectory is not null) File.WriteAllBytes(Path.Combine(evidenceDirectory, "ragdoll-landing-final.state"), landing.Save());

        var body = RigidShapeMassProperties.CreateBody(1, 2 * S, RigidGeometry.Box(new(S / 4, S / 2, S / 4)), new(2 * S, 2 * S, 0));
        var quarter = new PhysicsQuaternion(0, 0, 3_037_000_500, 3_037_000_500);
        var binding = new RagdollBoneBinding(10, 0, 1, new(new(S / 4, 0, 0), quarter));
        var bridge = new RagdollPoseBridge(new([body], materials: []), [binding], 99);
        var pose = new FixedBoneState(10, new(new(9 * S / 4, 2 * S, 0), quarter), new(S / 2, S / 16, 0), new(0, 0, S / 4));
        var animation = bridge.Save(); var wrongPose = pose with { WorldPose = default };
        Check(Refused(() => bridge.EnterPhysics([wrongPose]), "RAGDOLL_FIXED_ORIENTATION") && animation.AsSpan().SequenceEqual(bridge.Save())
            && Refused(() => bridge.EnterPhysics([]), "RAGDOLL_POSE_COVERAGE") && animation.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-invalid-fixed-input-retains-mode-generation-and-world");
        bridge.EnterPhysics([pose]); var converted = bridge.Physics.Bodies.Single(); var omega = RigidContactSolver.AngularVelocity(converted);
        Check(bridge.SimulationGeneration == 1 && bridge.Mode == RagdollPoseMode.Physics
            && Near(converted.State.Position, body.State.Position) && Near(converted.State.Velocity, new(S / 2, 0, 0))
            && Near(omega, pose.WorldAngularVelocity)
            && Near(converted.State.AngularMomentum, RigidShapeMassProperties.BodyInertia(body).Transform(pose.WorldAngularVelocity)),
            "ragdoll-fixed-offset-omega-cross-to-com-and-full-world-inertia-momentum");
        var read = bridge.ReadPhysics().Single();
        Check(Near(read.WorldPose.Position, pose.WorldPose.Position) && Near(read.WorldLinearVelocity, pose.WorldLinearVelocity)
            && Near(read.WorldAngularVelocity, pose.WorldAngularVelocity), "ragdoll-physics-read-restores-bone-origin-fixed-velocity");
        var privateBefore = bridge.Save(); var independent = bridge.Physics; independent.Step();
        Check(privateBefore.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-public-physics-clone-does-not-alter-owner-lifetime");
        Check(Refused(() => bridge.Step(impulses: [new(1, new(128 * S, 0, 0), default)]))
            && privateBefore.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-invalid-physical-input-keeps-complete-owner");
        bridge.Step(); var warm = bridge.Save(); var restored = RagdollPoseBridge.Load(warm); bridge.Step(); restored.Step();
        Check(bridge.Save().AsSpan().SequenceEqual(restored.Save()) && restored.Physics.MaterialProfileEnabled,
            "ragdoll-complete-bridge-and-material-world-resume-exact");

        bridge.BeginRecovery(); long freezeTick = bridge.Tick; var frozen = bridge.Physics.Save(); var source = bridge.WorldBoneStates;
        var target = source.Select(s => s with { WorldPose = new(s.WorldPose.Position + new PhysicsVector3(S / 8, 0, 0), new(0, 0, S, 0)),
            WorldLinearVelocity = default, WorldAngularVelocity = default }).ToArray();
        Check(bridge.BlendRecovery(target, Fix64.Zero).SequenceEqual(source), "ragdoll-recovery-alpha-zero-exact-source");
        _ = bridge.BlendRecovery(target, Fix64.FromRaw(S / 2)); var halfway = bridge.Save(); var recoveryResume = RagdollPoseBridge.Load(halfway);
        Check(recoveryResume.Save().AsSpan().SequenceEqual(halfway) && recoveryResume.WorldBoneStates.SequenceEqual(bridge.WorldBoneStates)
            && bridge.WorldBoneStates.All(s => Int128.Abs((Int128)s.WorldPose.Orientation.SquaredNormRaw() - S) <= 64),
            "ragdoll-recovery-fixed-nlerp-full-state-roundtrip");
        Check(bridge.Tick == freezeTick && frozen.AsSpan().SequenceEqual(bridge.Physics.Save())
            && Refused(() => bridge.Step(), "RAGDOLL_MODE") && Refused(() => bridge.FinishRecovery(), "RAGDOLL_RECOVERY_INCOMPLETE")
            && halfway.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-recovery-presentation-only-and-incomplete-refusal-keeps-state");
        Check(bridge.BlendRecovery(target, Fix64.One).SequenceEqual(target), "ragdoll-recovery-alpha-one-exact-target");
        bridge.FinishRecovery(); Check(bridge.Mode == RagdollPoseMode.Animation && bridge.WorldBoneStates.SequenceEqual(target), "ragdoll-recovery-finishes-to-owned-fixed-animation");
        bridge.EnterPhysics(target); Check(bridge.SimulationGeneration == 2 && bridge.Tick == 0, "ragdoll-reenter-starts-explicit-new-cold-physics-generation");
        var final = bridge.Save(); var corrupt = (byte[])final.Clone(); corrupt[60] ^= 1;
        Check(Refused(() => bridge.Restore(corrupt), "RAGDOLL_SNAPSHOT_HASH") && final.AsSpan().SequenceEqual(bridge.Save()), "ragdoll-hash-corruption-retains-all-owned-state");
        var otherInstance = new RagdollPoseBridge(new([body], materials: []), [binding], 100);
        Check(Refused(() => bridge.Restore(otherInstance.Save()), "RAGDOLL_RESTORE_IDENTITY") && final.AsSpan().SequenceEqual(bridge.Save()),
            "ragdoll-other-instance-restore-refused-before-publication");

        var two = new RigidDynamicsWorld([body, RigidShapeMassProperties.CreateBody(2, S, RigidGeometry.Sphere(S / 8), new(3 * S, 2 * S, 0))]);
        var chain = new RagdollPoseBridge(two, [new(10, 0, 1, FixedBonePose.Identity), new(20, 10, 2, FixedBonePose.Identity)]);
        var local = chain.ReadLocalPoses();
        Check(local[0].ParentBoneId == 0 && local[0].ParentLocalPose.Position == body.State.Position
            && local[1].ParentBoneId == 10 && local[1].ParentLocalPose.Position == new PhysicsVector3(S, 0, 0), "ragdoll-explicit-root-world-and-child-parent-local-frames");
        Check(Refused(() => new RagdollPoseBridge(two, [new(10, 0, 1, FixedBonePose.Identity)]), "RAGDOLL_MAPPING_COVERAGE")
            && Refused(() => new RagdollPoseBridge(two, [new(10, 0, 1, FixedBonePose.Identity), new(20, 20, 2, FixedBonePose.Identity)]), "RAGDOLL_PARENT_TREE"),
            "ragdoll-unmapped-body-and-parent-cycle-explicitly-refused");
        Check(Refused(() => new RagdollPoseBridge(new([body], continuousBodies: [1]), [binding]), "RAGDOLL_WORLD_PROFILE_UNSUPPORTED")
            && Refused(() => new RagdollPoseBridge(new([body], sleep: new()), [binding]), "RAGDOLL_WORLD_PROFILE_UNSUPPORTED"),
            "ragdoll-ccd-and-sleep-outside-discrete-bridge-profile-refused");
        return checks;
    }
}
