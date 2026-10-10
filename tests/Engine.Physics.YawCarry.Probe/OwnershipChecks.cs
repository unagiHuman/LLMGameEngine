using Engine.Physics;

namespace Engine.Physics.YawCarry.Probe;

internal static partial class Program
{
    private static void Ownership()
    {
        var input = Scene(); var owner = new YawBoxCarryWorld(input, new(ActorId, FloorId, new(S, 0, 0), Skin));
        byte[] initial = owner.Save(); input.Step();
        Check("ownership-constructor-input-query-independent", input.Tick == 1 && owner.QueryWorld.Tick == 0);
        Equal("ownership-constructor-input-full-owner-held", initial, owner.Save());
        var query = owner.QueryWorld; query.Step();
        Equal("ownership-query-getter-full-owner-held", initial, owner.Save());
        var bodies = owner.QueryWorld.Bodies; bodies[0] = bodies[0] with { State = bodies[0].State with { Position = default } };
        Equal("ownership-body-array-full-owner-held", initial, owner.Save());
        byte[] returned = owner.Save(); returned[116] ^= 1;
        Equal("ownership-returned-save-full-owner-held", initial, owner.Save());
        var fork = owner.Fork(); fork.SetTarget(new(Quarter, 32)); Advance("ownership-fork-step", fork);
        Equal("ownership-fork-mutation-full-original-held", initial, owner.Save());
        byte[] forkSave = fork.Save(); owner.Restore(forkSave);
        Equal("ownership-same-scene-restore-full-bytes", forkSave, owner.Save());
        Advance("ownership-original-step-after-restore", owner);
        Equal("ownership-original-step-independent-of-fork", forkSave, fork.Save());
        var result = Advance("ownership-result-array", owner); byte[] beforeArray = owner.Save();
        Check("ownership-result-has-real-support-array", result.SupportHits.Length == 1);
        result.SupportHits[0] = default;
        Equal("ownership-step-result-array-full-owner-held", beforeArray, owner.Save());
        Verify("ownership-result-new-independent-query", owner, null);
        var foreign = Owner("ownership-foreign-scene", floorHalf: 3 * S);
        File.WriteAllBytes(Path.Combine(output, "ownership-foreign.candidate.bin"), foreign.Save());
        RejectHeld("ownership-foreign-restore", owner, () => owner.Restore(foreign.Save()), "YAW_RESTORE_SCENE");
        var clear = Owner("ownership-pending-clear"); clear.SetTarget(new(Quarter, 64)); clear.ClearTarget();
        Check("ownership-clear-does-not-tick-or-activate", clear.Tick == 0 && clear.PendingTarget is null && clear.Plan is null && clear.State.Carry == default);
        Advance("ownership-after-clear-idle", clear);

        var world = Scene(); var originalBodies = world.Bodies;
        Reject("ownership-actor-position-not-snapped", () => new YawBoxCarryWorld(Scene(actorOffset: new(1, 0, 0)),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_STATE_POSE");
        Reject("ownership-nonstatic-body-profile", () =>
        {
            var dynamic = RigidShapeMassProperties.CreateBody(ObstacleId, S, RigidGeometry.Sphere(Radius), new(8 * S, 0, 0));
            _ = new YawBoxCarryWorld(new(originalBodies.Append(dynamic), settings: new(default, 0, 0, true)), new(ActorId, FloorId, new(S, 0, 0), Skin));
        }, "YAW_WORLD_PROFILE");
        Reject("ownership-plane-profile", () => new YawBoxCarryWorld(new(originalBodies, [new(200, PhysicsVector3.UnitY, -S)],
            new(default, 0, 0, true)), new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_PLANE_UNSUPPORTED");
        Reject("ownership-compound-profile", () =>
        {
            var geometry = RigidGeometry.Compound([new(1, RigidGeometry.Sphere(Radius), default, PhysicsQuaternion.Identity, S)]);
            _ = new YawBoxCarryWorld(new(originalBodies.Append(Shape(ObstacleId, geometry, new(8 * S, 0, 0))), settings: new(default, 0, 0, true)),
                new(ActorId, FloorId, new(S, 0, 0), Skin));
        }, "YAW_COMPOUND_UNSUPPORTED");
        Reject("ownership-trigger-metadata-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, true),
            collision: new([new(ActorId, 1, uint.MaxValue, true)])), new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-nontrivial-mask-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, true),
            collision: new([new(ActorId, 1, 0)])), new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-kinematic-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, true), kinematicBodies: [ActorId]),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-sleep-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, true), sleep: new()),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-manifold-ccd-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, true), contactManifoldCcd: true),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-nonzero-query-tick-profile", () => new YawBoxCarryWorld(input, new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-gravity-profile", () => new YawBoxCarryWorld(new(originalBodies, settings: new(new(0, -S, 0), 0, 0, true)),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_WORLD_PROFILE");
        Reject("ownership-body-geometry-profile", () => new YawBoxCarryWorld(new(originalBodies.Select(b => b.State.Definition.Id == FloorId ? b with { Geometry = null } : b),
            settings: new(default, 0, 0, true)), new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_BODY_GEOMETRY");
        var yawActor = originalBodies.Select(b => b.State.Definition.Id == ActorId ? b with { State = b.State with { Orientation = Quarter } } : b);
        Reject("ownership-actor-identity-profile", () => new YawBoxCarryWorld(new(yawActor, settings: new(default, 0, 0, true)),
            new(ActorId, FloorId, new(S, 0, 0), Skin)), "YAW_ACTOR_PROFILE");
        var warmOff = new YawBoxCarryWorld(new(originalBodies, settings: new(default, 0, 0, false)), new(ActorId, FloorId, new(S, 0, 0), Skin));
        warmOff.SetTarget(new(Quarter, 64)); Advance("ownership-warm-off-static-profile", warmOff);
    }
}
