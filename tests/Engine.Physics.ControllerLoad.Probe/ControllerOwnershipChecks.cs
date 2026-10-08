using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutableController;

namespace Engine.Physics.ControllerLoad.Probe;

internal static class ControllerOwnershipChecks
{
    private const long S = Fix64.Scale;
    private static long Add(long state, long delta) => checked(state + delta);
    private static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static DevelopmentCommand Command(string action, params string[] arguments) => new(action, arguments);
    private static PhysicsMutableControllerGame Copy(PhysicsMutableControllerGame game) => (PhysicsMutableControllerGame)game.Fork();
    private static void Execute(PhysicsMutableControllerGame game, DevelopmentCommand command) => game.Execute(command, Add);
    private static void Equal(Action<string, bool> check, string name, byte[] expected, byte[] actual)
        => check(name, expected.AsSpan().SequenceEqual(actual));

    public static void Run(byte[] stageDevhost, Action<string, bool> check)
    {
        ArgumentNullException.ThrowIfNull(stageDevhost); ArgumentNullException.ThrowIfNull(check);
        _ = DevelopmentOwner.ControlOf(stageDevhost); // Strict header/hash/metadata before slicing the fixture.
        int metadataLength = BinaryPrimitives.ReadInt32LittleEndian(stageDevhost.AsSpan(12));
        int gameLength = BinaryPrimitives.ReadInt32LittleEndian(stageDevhost.AsSpan(16));
        byte[] gameBytes = stageDevhost.AsSpan(24 + metadataLength, gameLength).ToArray();
        var stageGame = PhysicsMutableControllerGame.FromSave(gameBytes);
        var stage = stageGame.Session;
        check("ownership-fixed-staged-owner", stage.State.StepProgress is not null && stage.StepTarget is not null);
        Equal(check, "ownership-fixed-game-canonical", gameBytes, stageGame.Save());

        GameIsolation(stageGame, check);
        var grounded = MutableControllerScene.CreateSession();
        check("ownership-fresh-grounded", grounded.State.Grounded && grounded.Ground is not null);
        SessionIsolation("grounded", grounded, check);
        SessionIsolation("stage", stage.Fork(), check);
        var mixed = stage.Fork();
        mixed.SetInput(mixed.ControllerHandle, new(new(S / 256, 0, 0), true));
        var platform = mixed.Physics.Bodies.Single(body => body.State.Definition.Id == MutableControllerScene.PlatformId);
        mixed.SetKinematicTargets([new(MutableControllerScene.PlatformEntity,
            mixed.Get(MutableControllerScene.PlatformEntity).Handle,
            platform.State.Position + new PhysicsVector3(S / 256, 0, 0), platform.State.Orientation)]);
        mixed.QueueCreate(new(MutableControllerScene.Entity(940), "mixed-pending"));
        check("ownership-mixed-three-pending-kinds", mixed.PendingInput?.Jump == true
            && mixed.PendingCount == 1 && mixed.PendingKinematicTargets.Length == 1);
        SessionIsolation("mixed-pending", mixed, check);

        CapsuleTopologyIsolation(stage, check);
        CapsuleForcedReprobe(stage, check);
        StrictSnapshots(stage, MutableControllerScene.CreateSession(), gameBytes, check);
        LateFailures(stageGame, check);
        StrictBranch(check);
        Equal(check, "ownership-original-stage-game-held-after-all-checks", gameBytes, stageGame.Save());
    }

    private static CapsuleControllerWorld PendingStageController(MutableControllerSession stage)
    {
        // Use the strict staged fixture already decoded by Run. Pending values are
        // authored through public setters, never by editing its snapshot fields.
        var controller = stage.Controller;
        controller.SetInput(new(new(S / 256, 0, 0)));
        var platform = controller.World.Bodies.Single(body => body.State.Definition.Id == MutableControllerScene.PlatformId);
        controller.SetKinematicTargets([new(platform.State.Definition.Id,
            platform.State.Position + new PhysicsVector3(S / 256, 0, 0), platform.State.Orientation)]);
        return controller;
    }

    private static void CapsuleTopologyIsolation(MutableControllerSession stage, Action<string, bool> check)
    {
        var original = PendingStageController(stage);
        byte[] originalSave = original.Save();
        var originalState = original.State; var originalInput = original.PendingInput;
        var originalTargets = original.World.PendingKinematicTargets;
        check("ownership-capsule-topology-fixture-stage-and-pending", originalState.StepProgress is not null
            && originalState.Stepped && originalInput is not null && originalTargets.Length == 1
            && originalTargets[0].BodyId != original.Settings.BodyId);

        var copy = original.WithTopologyChanges(original.World);
        Equal(check, "ownership-capsule-topology-exact-world-complete-save", originalSave, copy.Save());
        check("ownership-capsule-topology-stage-and-pending-retained", copy.State == originalState
            && copy.PendingInput == originalInput
            && copy.World.PendingKinematicTargets.AsSpan().SequenceEqual(originalTargets));

        copy.SetInput(new(new(-S / 256, 0, 0), true));
        check("ownership-capsule-topology-copy-input-changed", copy.PendingInput != originalInput);
        Equal(check, "ownership-capsule-topology-copy-input-original-held", originalSave, original.Save());

        byte[] copySave = copy.Save();
        var platform = original.World.Bodies.Single(body => body.State.Definition.Id == MutableControllerScene.PlatformId);
        original.SetKinematicTargets([new(platform.State.Definition.Id,
            platform.State.Position + new PhysicsVector3(0, 0, S / 128), platform.State.Orientation)]);
        check("ownership-capsule-topology-original-targets-changed", !original.World.PendingKinematicTargets
            .AsSpan().SequenceEqual(originalTargets));
        Equal(check, "ownership-capsule-topology-original-targets-copy-held", copySave, copy.Save());
        check("ownership-capsule-topology-independent-pending-and-state", original.State == originalState
            && original.PendingInput == originalInput && copy.State == originalState
            && copy.World.PendingKinematicTargets.AsSpan().SequenceEqual(originalTargets));
    }

    private static void CapsuleForcedReprobe(MutableControllerSession stage, Action<string, bool> check)
    {
        var original = PendingStageController(stage);
        byte[] originalSave = original.Save(); var originalState = original.State;
        var input = original.PendingInput; var exactWorld = original.World;
        var targets = exactWorld.PendingKinematicTargets;
        check("ownership-capsule-force-reprobe-fixture-stage", originalState.StepProgress is not null && originalState.Stepped);
        Equal(check, "ownership-capsule-force-reprobe-world-exact", original.World.Save(), exactWorld.Save());

        var reprobed = original.WithTopologyChanges(exactWorld, forceReprobe: true);
        check("ownership-capsule-force-reprobe-clears-step", reprobed.State.StepProgress is null && !reprobed.State.Stepped);
        check("ownership-capsule-force-reprobe-pending-retained", reprobed.PendingInput == input
            && reprobed.World.PendingKinematicTargets.AsSpan().SequenceEqual(targets));
        check("ownership-capsule-force-reprobe-original-state-held", original.State == originalState);
        Equal(check, "ownership-capsule-force-reprobe-original-save-held", originalSave, original.Save());
    }

    private static void GameIsolation(PhysicsMutableControllerGame original, Action<string, bool> check)
    {
        byte[] originalSave = original.Save(), originalState = original.StateBytes;
        var observation = original.Observe(); var support = observation.StepTarget;
        byte[] observedPhysics = observation.Physics.Save();
        var actor = observation.Get(MutableControllerScene.ActorEntity);
        var originalComponents = actor.Components.ToArray();
        var originalBindings = observation.PhysicsBindings;
        var escapedSave = original.Save(); escapedSave[0] ^= 1;
        var escapedState = original.StateBytes; escapedState[0] ^= 1;
        var escapedBindings = observation.PhysicsBindings; escapedBindings[0] = default;
        var escapedEntities = observation.Entities;
        escapedEntities.Single(entity => entity.Id == MutableControllerScene.ActorEntity).Components[0]
            = PhysicsMutableControllerGame.GameSchemas[0].DefaultComponent();
        actor.Components[0] = PhysicsMutableControllerGame.GameSchemas[0].DefaultComponent();
        var escapedFields = originalComponents[0].Fields; escapedFields[0] = default;
        var escapedPhysics = observation.Physics; _ = escapedPhysics.Step();
        var escapedSession = original.Session; _ = escapedSession.NextRandomUInt32();
        Equal(check, "ownership-game-public-save-copy", originalSave, original.Save());
        Equal(check, "ownership-game-state-copy", originalState, original.StateBytes);
        Equal(check, "ownership-observation-physics-copy", observedPhysics, observation.Physics.Save());
        check("ownership-observation-nested-entity-copy", observation.Get(MutableControllerScene.ActorEntity).Components
            .AsSpan().SequenceEqual(originalComponents));
        check("ownership-observation-binding-copy", observation.PhysicsBindings.AsSpan().SequenceEqual(originalBindings));

        var left = Copy(original); var right = Copy(original);
        Equal(check, "ownership-game-fork-initial-identity", originalSave, left.Save());
        Execute(left, left.InputCommand(new(new(S / 256, 0, 0), true)));
        Execute(left, Command("rng"));
        var oldDefinition = left.BodyDefinition(MutableControllerScene.ActorEntity);
        var edited = oldDefinition with { MassRaw = checked(oldDefinition.MassRaw + S) };
        Execute(left, left.BodyEditCommand(MutableControllerScene.ActorEntity, edited));
        var planeEntity = MutableControllerScene.Entity(930);
        var plane = PhysicsMutableControllerGame.CreatePlaneCommand(planeEntity, new(930, PhysicsVector3.UnitX, -4 * S));
        Execute(left, plane); Execute(left, Command("step"));
        var oldHandle = left.Handle(planeEntity);
        Execute(left, left.TerrainDestroyCommand(planeEntity)); Execute(left, Command("step"));
        Execute(left, plane); Execute(left, Command("step"));
        check("ownership-game-terrain-reuse-new-lifetime", left.Handle(planeEntity) != oldHandle);
        check("ownership-game-capsule-cas-committed", left.BodyDefinition(MutableControllerScene.ActorEntity) == edited);
        Equal(check, "ownership-game-left-mutations-isolate-right", originalSave, right.Save());
        Equal(check, "ownership-game-left-mutations-isolate-original", originalSave, original.Save());
        check("ownership-original-stage-support-pending-held", original.Observe().StepTarget == support
            && original.Observe().State == observation.State && original.Observe().PendingInput == observation.PendingInput
            && original.PendingCount == observation.PendingCount);

        byte[] leftSave = left.Save();
        Execute(right, right.InputCommand(new(new(-S / 256, 0, 0))));
        var note = MutableControllerScene.Entity(931);
        Execute(right, Command("entity-spawn", note.ToString(), "isolated-note"));
        Execute(right, Command("rng")); Execute(right, Command("step"));
        Execute(right, Command("set-field", note.ToString(), PhysicsMutableControllerGame.LabelId.ToString(),
            PhysicsMutableControllerGame.NameId.ToString(), "独立😀")); Execute(right, Command("step"));
        check("ownership-game-right-nonphysics-field-rng-committed", right.Observe().GetComponent(note,
            PhysicsMutableControllerGame.LabelId).Get(PhysicsMutableControllerGame.NameId).Text == "独立😀"
            && right.Session.World.RngCursor == 1);
        Equal(check, "ownership-game-right-mutations-isolate-left", leftSave, left.Save());
        Equal(check, "ownership-game-both-mutations-isolate-original", originalSave, original.Save());
        Reject(check, "ownership-old-terrain-fullhandle-rejected", () => Execute(left,
            Command("terrain-destroy", planeEntity.ToString(), Raw(oldHandle.Index), Raw(oldHandle.Generation))),
            "MUTCGAME_STALE_HANDLE");
        Equal(check, "ownership-game-stale-rejection-cache-held", leftSave, left.Save());
    }

    private static void SessionIsolation(string label, MutableControllerSession original, Action<string, bool> check)
    {
        string name = "ownership-session-" + label;
        byte[] originalSave = original.Save(); var state = original.State; var ground = original.Ground;
        var target = original.StepTarget; var input = original.PendingInput;
        int pending = original.PendingCount; ulong cursor = original.World.RngCursor;
        var originalTargets = original.PendingKinematicTargets;
        foreach (var invalid in new[] { new PhysicsVector3(0, 1, 0), new PhysicsVector3(long.MinValue, 0, 0), new PhysicsVector3(0, 0, S / 32 + 1) })
        {
            Reject(check, name + "-owned-invalid-input-" + invalid, () => original.SetInput(original.ControllerHandle, new(invalid)), "CONTROLLER_INPUT");
            Equal(check, name + "-invalid-input-all-cache-held-" + invalid, originalSave, original.Save());
        }
        Reject(check, name + "-owned-stale-input-rejected", () => original.SetInput(new(original.ControllerHandle.Index,
            checked(original.ControllerHandle.Generation + 1)), new(default)), "MUTCTL_INPUT_OWNER");
        Reject(check, name + "-owned-pinned-destroy-rejected", () => original.QueueDestroy(original.ControllerHandle), "MUTCTL_PINNED_CONTROLLER");
        Equal(check, name + "-invalid-owned-edit-all-cache-held", originalSave, original.Save());
        var fork = original.Fork(); Equal(check, name + "-initial-identity", originalSave, fork.Save());
        fork.SetInput(fork.ControllerHandle, new(new(S / 256, 0, 0), true));
        _ = fork.NextRandomUInt32(); fork.QueueCreate(new(MutableControllerScene.Entity(950), "fork-note"));
        var body = fork.Physics.Bodies.Single(value => value.State.Definition.Id == MutableControllerScene.PlatformId);
        fork.SetKinematicTargets([new(MutableControllerScene.PlatformEntity,
            fork.Get(MutableControllerScene.PlatformEntity).Handle,
            body.State.Position + new PhysicsVector3(S / 128, 0, 0), body.State.Orientation)]);
        Equal(check, name + "-fork-mutations-original-full-bytes-held", originalSave, original.Save());
        check(name + "-original-state-and-pending-held", original.State == state && original.Ground == ground
            && original.StepTarget == target && original.PendingInput == input && original.PendingCount == pending
            && original.World.RngCursor == cursor && original.PendingKinematicTargets.AsSpan().SequenceEqual(originalTargets));
        byte[] forkSave = fork.Save();
        original.SetInput(original.ControllerHandle, new(new(0, 0, S / 256)));
        original.QueueCreate(new(MutableControllerScene.Entity(951), "original-note"));
        Equal(check, name + "-original-mutations-fork-full-bytes-held", forkSave, fork.Save());
        var leaked = fork.Save(); leaked[0] ^= 1;
        _ = fork.World.NextRandomUInt32();
        var sessionCopy = fork.Session; _ = sessionCopy.NextRandomUInt32(); sessionCopy.ClearPending();
        var targetsCopy = fork.PendingKinematicTargets; targetsCopy[0] = default;
        Equal(check, name + "-public-copies-cannot-poison-cache", forkSave, fork.Save());
        byte[] originalEdited = original.Save(); long tick = fork.Tick;
        _ = fork.Step();
        check(name + "-fork-input-fifo-target-single-step", fork.Tick == tick + 1 && fork.PendingCount == 0
            && fork.PendingInput is null && fork.PendingKinematicTargets.Length == 0
            && fork.Get(MutableControllerScene.Entity(950)).Name == "fork-note");
        Equal(check, name + "-fork-step-original-cache-held", originalEdited, original.Save());
        byte[] forkApplied = fork.Save(); _ = original.Step();
        Equal(check, name + "-original-step-fork-cache-held", forkApplied, fork.Save());
    }

    private static void StrictSnapshots(MutableControllerSession stage, MutableControllerSession grounded,
        byte[] gameBytes, Action<string, bool> check)
    {
        byte[] stageBytes = stage.Save(), groundBytes = grounded.Save();
        var stageFields = ControllerFields(stageBytes); var groundFields = ControllerFields(groundBytes);
        check("ownership-strict-stage-binary-progress-present", stageFields.StageTargetY is not null);
        int targetY = stageFields.StageTargetY!.Value;
        int targetWitness = stageFields.TargetSupportGeneration!.Value;
        check("ownership-strict-mutation-fields-match-public-state", ReadRaw(stageBytes, targetY) == stage.State.StepProgress!.Value.Target.YRaw
            && ReadRaw(stageBytes, stageFields.DisplacementX) == stage.State.Displacement.XRaw
            && ReadRaw(groundBytes, groundFields.GroundNormalY) == grounded.State.GroundNormal.YRaw
            && BinaryPrimitives.ReadUInt32LittleEndian(stageBytes.AsSpan(stageFields.ControllerGeneration)) == stage.ControllerHandle.Generation
            && BinaryPrimitives.ReadUInt32LittleEndian(stageBytes.AsSpan(targetWitness)) == stage.StepTarget!.Value.Handle.Generation);
        Reject(check, "ownership-rehashed-stage-target-rejected", () => _ = MutableControllerSession.Load(Mutate(stageBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(targetY),
                checked(ReadRaw(bytes, targetY) + S)))), "CONTROLLER_STEP_STATE");
        Reject(check, "ownership-rehashed-stage-landing-geometry-rejected", () => _ = MutableControllerSession.Load(Mutate(stageBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(targetY),
                checked(ReadRaw(bytes, targetY) + 1)))), "CONTROLLER_STEP_GEOMETRY");
        Reject(check, "ownership-rehashed-ground-normal-rejected", () => _ = MutableControllerSession.Load(Mutate(groundBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(groundFields.GroundNormalY), 0))), "CONTROLLER_STATE_GROUND");
        Reject(check, "ownership-rehashed-controller-generation-rejected", () => _ = MutableControllerSession.Load(Mutate(stageBytes,
            bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(stageFields.ControllerGeneration),
                checked(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(stageFields.ControllerGeneration)) + 1)))), "ECS_HANDLE_STALE");
        Reject(check, "ownership-rehashed-displacement-velocity-rejected", () => _ = MutableControllerSession.Load(Mutate(stageBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(stageFields.DisplacementX),
                checked(ReadRaw(bytes, stageFields.DisplacementX) + 1)))), "CONTROLLER_STATE_VELOCITY");
        Reject(check, "ownership-rehashed-step-support-generation-rejected", () => _ = MutableControllerSession.Load(Mutate(stageBytes,
            bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(targetWitness),
                checked(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(targetWitness)) + 1)))), "MUTCTL_SUPPORT_WITNESS");
        var pending = stage.Fork(); pending.SetInput(pending.ControllerHandle, new(new(S / 256, 0, 0)));
        byte[] pendingBytes = pending.Save();
        var pendingFields = ControllerFields(pendingBytes);
        check("ownership-strict-input-binary-present", pendingFields.InputY is not null
            && ReadRaw(pendingBytes, pendingFields.InputY.Value) == pending.PendingInput!.Value.Translation.YRaw);
        int inputY = pendingFields.InputY!.Value;
        Reject(check, "ownership-rehashed-input-y-rejected", () => _ = MutableControllerSession.Load(Mutate(pendingBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(inputY), 1))), "CONTROLLER_INPUT");
        Equal(check, "ownership-strict-rejections-stage-cache-held", stageBytes, stage.Save());
        int after = FirstStepLogicAfterOffset(gameBytes);
        Reject(check, "ownership-rehashed-game-logic-ledger-rejected", () => _ = PhysicsMutableControllerGame.FromSave(Mutate(gameBytes,
            bytes => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(after),
                checked(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(after)) + 1)))), "MUTCGAME_SAVE_LOGIC_INPUT");
    }

    private static void LateFailures(PhysicsMutableControllerGame stageGame, Action<string, bool> check)
    {
        var game = Copy(stageGame); Execute(game, game.InputCommand(new(default, true)));
        byte[] gameBefore = game.Save(); var expectedGame = Copy(game); Execute(expectedGame, Command("step"));
        Reject(check, "ownership-late-logic-rejected", () => game.Execute(Command("step"),
            (_, _) => throw new DevelopmentException("OWNERSHIP_LOGIC_FAILURE")), "OWNERSHIP_LOGIC_FAILURE");
        Equal(check, "ownership-late-logic-full-cache-held", gameBefore, game.Save());
        Execute(game, Command("step")); Equal(check, "ownership-late-logic-correct-retry", expectedGame.Save(), game.Save());

        var initial = MutableControllerScene.CreateSession();
        var session = new MutableControllerSession(initial.Physics, initial.PhysicsBindings,
            initial.ControllerEntity, initial.Settings, PhysicsMutableControllerGame.GameSchemas,
            MutableControllerScene.Seed, [new("late-probe", usesRandom: true)]);
        var entity = MutableControllerScene.Entity(960);
        session.QueueCreate(new(entity, "before-late-failure"));
        session.SetInput(session.ControllerHandle, new(new(S / 256, 0, 0)));
        byte[] before = session.Save(); var expected = session.Fork();
        static EcsSystemInvocation GoodSystem() => new("late-probe", context => _ = context.NextRandomUInt32());
        _ = expected.Step([GoodSystem()]); bool busyForkRejected = false;
        Reject(check, "ownership-late-system-rejected", () => _ = session.Step([new("late-probe", context =>
        {
            _ = context.NextRandomUInt32();
            try { _ = session.Fork(); }
            catch (EcsException error) when (error.Code == "MUTCTL_REENTRANT") { busyForkRejected = true; }
            throw new EcsException("OWNERSHIP_SYSTEM_FAILURE");
        })]), "OWNERSHIP_SYSTEM_FAILURE");
        check("ownership-busy-owner-cannot-mint-fork", busyForkRejected);
        Equal(check, "ownership-late-system-all-state-cache-held", before, session.Save());
        _ = session.Step([GoodSystem()]); Equal(check, "ownership-late-system-correct-retry", expected.Save(), session.Save());
        check("ownership-late-system-fifo-rng-single-commit", session.Tick == 1 && session.World.RngCursor == 1
            && session.PendingCount == 0 && session.PendingInput is null && session.Get(entity).Id == entity);
    }

    private static void StrictBranch(Action<string, bool> check)
    {
        // A short owned fixture makes malformed host-command validation independent of long-history timing.
        var game = new PhysicsMutableControllerGame(); Execute(game, Command("step"));
        var owner = new DevelopmentOwner(game, "ownership-probe-source");
        owner = owner.Prepare(game.InputCommand(new(new(S / 256, 0, 0))), Add);
        byte[] before = owner.Save(); var control = DevelopmentOwner.ControlOf(before);
        var branches = control.Branches.ToArray(); var branch = branches[^1];
        var commands = branch.Commands.ToArray(); var arguments = commands[0].Arguments.ToArray();
        arguments[3] = Raw(S / 16); commands[0] = commands[0] with { Arguments = arguments };
        branches[^1] = branch with { Commands = commands };
        var invalidControl = control with { Branches = branches };
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(invalidControl, DevelopmentJson.Default.DevelopmentControl);
        int oldMetadataLength = BinaryPrimitives.ReadInt32LittleEndian(before.AsSpan(12));
        int gameLength = BinaryPrimitives.ReadInt32LittleEndian(before.AsSpan(16));
        byte[] changed = new byte[metadata.Length + gameLength + 56];
        before.AsSpan(0, 24).CopyTo(changed); BinaryPrimitives.WriteInt32LittleEndian(changed.AsSpan(12), metadata.Length);
        metadata.CopyTo(changed, 24); before.AsSpan(24 + oldMetadataLength, gameLength).CopyTo(changed.AsSpan(24 + metadata.Length));
        Rehash(changed);
        _ = DevelopmentOwner.ControlOf(changed); // The altered command still has a valid envelope and JSON shape.
        Reject(check, "ownership-rehashed-host-branch-input-rejected",
            () => _ = DevelopmentOwner.Load(changed, new PhysicsMutableControllerGame(), Add), "CONTROLLER_INPUT");
        Equal(check, "ownership-host-branch-rejection-original-held", before, owner.Save());
    }

    private static byte[] Mutate(byte[] accepted, Action<byte[]> edit)
    {
        var bytes = accepted.ToArray(); edit(bytes); Rehash(bytes); return bytes;
    }
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes, bytes.Length - 32);
    private static void Reject(Action<string, bool> check, string name, Action action, string? expected = null)
    {
        string? code = null;
        try { action(); }
        catch (DevelopmentException error) { code = error.Message; }
        catch (EcsException error) { code = error.Code; }
        catch (RigidBodyException error) { code = error.Code; }
        check(name, code is not null && (expected is null || code == expected));
    }
    private readonly record struct ControllerOffsets(int ControllerGeneration, int GroundNormalY,
        int DisplacementX, int? StageTargetY, int? InputY, int? TargetSupportGeneration);
    private static long ReadRaw(byte[] bytes, int offset) => BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset));
    private static ControllerOffsets ControllerFields(byte[] bytes)
    {
        // Follow the public writer's field order and sizes; nullable fields move the later witnesses.
        int offset = 0;
        int Take(int count)
        {
            if (count < 0 || offset > bytes.Length - 32 - count) throw new InvalidOperationException("Truncated controller fixture.");
            int result = offset; offset += count; return result;
        }
        bool Flag() => bytes[Take(1)] switch
        { 0 => false, 1 => true, _ => throw new InvalidOperationException("Invalid controller fixture flag.") };
        int Vector() => Take(3 * sizeof(long));
        int? SupportGeneration()
        {
            if (!Flag()) return null;
            _ = Take(36); _ = Take(sizeof(int)); int generation = Take(sizeof(uint));
            _ = Take(sizeof(uint)); _ = Take(sizeof(uint)); _ = Take(32); return generation;
        }
        if (!bytes.AsSpan(Take(8), 8).SequenceEqual("MUTCTL15"u8)) throw new InvalidOperationException("Wrong controller fixture.");
        _ = Take(sizeof(uint)); _ = Take(32); _ = Take(32); // Version, fingerprint, lineage.
        _ = Take(36); _ = Take(sizeof(int)); int controllerGeneration = Take(sizeof(uint));
        _ = Take(sizeof(uint)); // Settings.BodyId is uint; the other seven settings are raw long values.
        for (int i = 0; i < 7; i++) _ = Take(sizeof(long));
        _ = Flag(); _ = Take(sizeof(uint)); int normalY = Vector() + sizeof(long);
        _ = Take(sizeof(long)); _ = Flag(); _ = Vector(); int displacementX = Vector();
        int? targetY = null;
        if (Flag())
        {
            _ = Vector(); targetY = Vector() + sizeof(long); _ = Take(sizeof(uint));
            _ = Take(sizeof(long)); _ = Vector();
        }
        int? inputY = null;
        if (Flag()) { inputY = Vector() + sizeof(long); _ = Flag(); }
        _ = SupportGeneration(); int? targetGeneration = SupportGeneration();
        uint targets = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(Take(sizeof(uint))));
        if (targets > 64) throw new InvalidOperationException("Invalid controller fixture target count.");
        for (uint i = 0; i < targets; i++) { _ = Take(36); _ = Take(sizeof(int)); _ = Take(sizeof(uint)); _ = Take(sizeof(uint)); }
        int nested = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Take(sizeof(int))));
        _ = Take(nested);
        if (offset != bytes.Length - 32) throw new InvalidOperationException("Controller fixture trailing bytes.");
        return new(controllerGeneration, normalY, displacementX, targetY, inputY, targetGeneration);
    }
    private static int FirstStepLogicAfterOffset(byte[] bytes)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        int offset = checked(24 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16))
            + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(20)));
        for (int i = 0; i < count; i++)
        {
            int after = offset + 24; offset += 32;
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)); offset += 4;
            string action = DevelopmentFormat.Utf8.GetString(bytes.AsSpan(offset, length)); offset += length;
            int arguments = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)); offset += 4;
            for (int j = 0; j < arguments; j++)
            { int size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)); offset += 4 + size; }
            if (action == "step") return after;
        }
        throw new InvalidOperationException("Fixture needs a recorded logic step.");
    }
}
