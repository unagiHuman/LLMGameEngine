using System.Diagnostics;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class RagdollMixedChecks
{
    private const long S = Fix64.Scale;
    private sealed record Measurement(string Name, double MedianMs, double MaximumMs, long? AllThreadAllocatedBytes, int SampleCount);
    internal static int Run(string[] args)
    {
        string output = args.SkipWhile(a => a != "--output").Skip(1).First();
        if (Path.Exists(output)) throw new ArgumentException("Output must be new."); Directory.CreateDirectory(output);
        bool converged = args.Contains("--verify-ragdoll-mixed-converged", StringComparer.Ordinal);
        var checks = new List<string>(); var measurements = new List<Measurement>(); var tickHashes = new List<(long Tick, string State, string Events)>();
        long positionIterations = 0; int maximumPositionIterations = 0;
        var sceneSerialTimes = new List<double>(); var sceneJobTimes = new List<double>();
        var scenePositionIterations = new List<int>();
        byte[]? accepted = null, midpoint = null; string stage = "initial"; long lastAcceptedTick = 0;
        int boxContacts = 0, floorContacts = 0; long maximumAnchorErrorRaw = 0, maximumAxisErrorRaw = 0, sceneTick = 0, pelvisUpDotRaw = 0;
        PhysicsVector3 pelvisPosition = default; PhysicsQuaternion pelvisOrientation = default;
        void Check(string name, bool valid) { if (!valid) throw new DevelopmentException(name); checks.Add(name); }
        void Same(string name, byte[] a, byte[] b) => Check(name, a.AsSpan().SequenceEqual(b));
        string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
        long Logic(long score, long delta) => checked(score + delta);
        try
        {
            using var scheduler = new JobScheduler(4);
            var serial = RagdollMixedScene.Create(converged); serial.EnterPhysics(serial.WorldBoneStates);
            if (converged)
            {
                var currentPhysics = serial.Physics; byte[] physicsBytes = currentPhysics.Save();
                Check("converged-profile-explicit-and-canonical", currentPhysics.ConvergedJointPosition64Enabled
                    && physicsBytes.AsSpan(0, 8).SequenceEqual("PHYJP642"u8)
                    && RigidDynamicsWorld.Load(physicsBytes).Save().AsSpan().SequenceEqual(physicsBytes));
                byte[] invalid = (byte[])physicsBytes.Clone(); invalid[12] ^= 1;
                SHA256.HashData(invalid.AsSpan(0, invalid.Length - 32)).CopyTo(invalid.AsSpan(invalid.Length - 32));
                bool formatRejected = false;
                try { _ = RigidDynamicsWorld.Load(invalid); } catch (RigidBodyException e) when (e.Code == "JOINT_POSITION64_SNAPSHOT_FORMAT") { formatRejected = true; }
                Check("converged-profile-authenticated-unknown-fingerprint-refused", formatRejected);
                byte[] nested = new byte[checked(80 + physicsBytes.Length)]; physicsBytes.AsSpan(0, 44).CopyTo(nested);
                BinaryPrimitives.WriteInt32LittleEndian(nested.AsSpan(44), physicsBytes.Length); physicsBytes.CopyTo(nested, 48);
                SHA256.HashData(nested.AsSpan(0, nested.Length - 32)).CopyTo(nested.AsSpan(nested.Length - 32));
                formatRejected = false;
                try { _ = RigidDynamicsWorld.Load(nested); } catch (RigidBodyException e) when (e.Code == "JOINT_POSITION64_SNAPSHOT_NESTED") { formatRejected = true; }
                Check("converged-profile-authenticated-nested-profile-refused", formatRejected);
                var original = RagdollMixedScene.Create(); byte[] held = original.Save(); bool rejected = false;
                try { original.Restore(serial.Save()); } catch (Exception e) when (e is EcsException or RigidBodyException or InvalidDataException) { rejected = true; }
                Check("solver-profile-restore-mismatch-keeps-original-pair", rejected && held.AsSpan().SequenceEqual(original.Save()));
                currentPhysics.Step(); rejected = false;
                try { _ = currentPhysics.WithConvergedJointPosition64(); } catch (RigidBodyException e) when (e.Code == "JOINT_POSITION64_INITIAL_TICK") { rejected = true; }
                Check("solver-profile-only-selected-at-initial-tick", rejected);
            }
            accepted = serial.Save(); var parallel = RagdollEcsSession.Load(accepted);
            Check("mapped-bones-discoverable-as-15-ecs-entities", serial.Query(RagdollEcsSession.BoneBindingComponentId).Length == 15);
            Check("all-18-bodies-one-pose-mirror-and-19-fixed-colliders", serial.Query(EcsPhysicsSession.PoseComponentId).Length == 18 && serial.Entities.Length == 19);
            Check("two-gameplay-systems-independent", serial.World.DescribeJobs().All(p => p.Wave == 0));
            var initialBoneBodies = serial.Physics.Bodies.Where(b => RagdollMixedScene.IsBone(b.State.Definition.Id)).ToArray();
            RagdollEcsSession? resumed = null; ContactBody[] finalBodies = [];
            stage = "mixed-128-serial-workers4-midpoint-suffix";
            for (int tick = 1; tick <= 128; tick++)
            {
                if (tick == 65) { midpoint = serial.Save(); resumed = RagdollEcsSession.Load(midpoint); }
                BodyImpulse[] impulses = tick == 1 ? [RagdollMixedScene.BoxHit] : [];
                long started = Stopwatch.GetTimestamp();
                var expected = serial.Step(impulses: impulses, systems: RagdollMixedScene.Systems());
                sceneSerialTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                started = Stopwatch.GetTimestamp();
                var actual = parallel.StepJobs(scheduler, impulses: impulses, systems: RagdollMixedScene.Systems());
                sceneJobTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                byte[] bytes = serial.Save(), events = Events(expected.Dynamics);
                Same($"tick-{tick}-serial-workers4-complete-pair", bytes, parallel.Save());
                Same($"tick-{tick}-serial-workers4-full-events", events, Events(actual.Dynamics));
                if (resumed is not null)
                {
                    var replay = resumed.Step(systems: RagdollMixedScene.Systems());
                    Same($"tick-{tick}-restored-midpoint-complete-pair", bytes, resumed.Save());
                    Same($"tick-{tick}-restored-midpoint-full-events", events, Events(replay.Dynamics));
                }
                boxContacts += expected.Dynamics.Events.Count(e => IsBoxBone(e.Contact));
                floorContacts += expected.Dynamics.Events.Count(e => e.Contact.BodyB == 10000 && e.NormalImpulseRaw > 0);
                var tickPhysics = serial.Physics; finalBodies = tickPhysics.Bodies;
                if (converged)
                {
                    Check($"tick-{tick}-exact-certificate-within-fixed-256-iteration-cap",
                        tickPhysics.ConvergedJointPosition64Enabled && tickPhysics.LastConvergedPositionIterationCount is >= 4 and <= 256
                        && tickPhysics.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)
                        && tickPhysics.JointDiagnostics.All(d => d.AnchorErrorRaw <= S / 1024 && d.AxisErrorRaw <= S / 1024));
                    positionIterations += tickPhysics.LastConvergedPositionIterationCount;
                    scenePositionIterations.Add(tickPhysics.LastConvergedPositionIterationCount);
                    maximumPositionIterations = Math.Max(maximumPositionIterations, tickPhysics.LastConvergedPositionIterationCount);
                }
                foreach (var joint in tickPhysics.JointDiagnostics)
                {
                    maximumAnchorErrorRaw = Math.Max(maximumAnchorErrorRaw, joint.AnchorErrorRaw);
                    maximumAxisErrorRaw = Math.Max(maximumAxisErrorRaw, joint.AxisErrorRaw);
                }
                var pelvis = finalBodies.Single(b => b.State.Definition.Id == 100).State;
                sceneTick = tick; pelvisPosition = pelvis.Position; pelvisOrientation = pelvis.Orientation;
                pelvisUpDotRaw = pelvis.Orientation.Rotate(PhysicsVector3.UnitY).YRaw;
                tickHashes.Add((tick, Hash(bytes), Hash(events))); accepted = bytes; lastAcceptedTick = tick;
                if (converged && tick == 112) File.WriteAllBytes(Path.Combine(output, "late-midpoint.ragecs"), bytes);
            }
            Check("real-box-ragdoll-contact", boxContacts > 0); Check("real-shared-floor-contact", floorContacts > 0);
            Check("ragdoll-actually-falls", finalBodies.Any(b => RagdollMixedScene.IsBone(b.State.Definition.Id)
                && b.State.Position.YRaw < initialBoneBodies.Single(old => old.State.Definition.Id == b.State.Definition.Id).State.Position.YRaw - S / 64));
            Check("physics-ecs-one-common-128-tick", serial.Tick == 128 && serial.EcsTick == 128);
            Check("gameplay-observer-sees-current-mirrored-tick", serial.Query(RagdollMixedScene.CounterComponent).All(e =>
                e.Components.Single(c => c.ComponentId == RagdollMixedScene.CounterComponent).Get(RagdollMixedScene.CounterField).Raw == 128));
            Check("shared-solver-used-island-jobs", parallel.LastSolverJobStatistics.VelocityIslandJobs > 0);
            stage = "shared-recovery-and-reentry";
            serial.BeginRecovery(); var displayed = serial.WorldBoneStates;
            var boxBefore = serial.Physics.Bodies.Single(b => b.State.Definition.Id == 2);
            serial.StepJobs(scheduler, impulses: [new(2, new(0, S / 2, 0), default)], systems: RagdollMixedScene.Systems());
            var physicsAfter = serial.Physics;
            Check("recovery-keeps-presentation-source", displayed.SequenceEqual(serial.WorldBoneStates));
            Check("recovery-shared-numeric-world-continues", serial.Tick == 129 && serial.EcsTick == 129
                && physicsAfter.Bodies.Single(b => b.State.Definition.Id == 2).State != boxBefore.State);
            Check("recovery-mapped-bodies-remain-dynamic", physicsAfter.Bodies.Where(b => RagdollMixedScene.IsBone(b.State.Definition.Id)).All(b => !b.IsStatic));
            Same("recovery-full-save-roundtrip", serial.Save(), RagdollEcsSession.Load(serial.Save()).Save());
            serial.BlendRecovery(RagdollMixedScene.Recipe.BindWorldBoneStates, Fix64.One); serial.FinishRecovery();
            var unmapped = serial.Physics.Bodies.Where(b => !RagdollMixedScene.IsBone(b.State.Definition.Id)).ToArray();
            var unrelatedWarm = serial.Physics.ContactCache.Where(c => !RagdollMixedScene.IsBone(c.BodyA) && !RagdollMixedScene.IsBone(c.BodyB)).ToArray();
            long tickBeforeEntry = serial.Tick; ulong generation = serial.SimulationGeneration;
            serial.EnterPhysics(serial.WorldBoneStates);
            Check("reentry-keeps-common-clock-and-unmapped-raw-state", serial.Tick == tickBeforeEntry && serial.EcsTick == tickBeforeEntry
                && unmapped.SequenceEqual(serial.Physics.Bodies.Where(b => !RagdollMixedScene.IsBone(b.State.Definition.Id))));
            Check("reentry-keeps-unrelated-warm-state", unrelatedWarm.SequenceEqual(serial.Physics.ContactCache.Where(c => !RagdollMixedScene.IsBone(c.BodyA) && !RagdollMixedScene.IsBone(c.BodyB))));
            Check("reentry-generation-and-mapped-cold-constraints", serial.SimulationGeneration == generation + 1
                && serial.Physics.JointStates.All(j => j.LinearImpulse == default && j.AlignmentImpulse == default && j.LimitImpulseRaw == 0 && j.MotorImpulseRaw == 0));
            accepted = serial.Save(); lastAcceptedTick = serial.Tick;

            stage = "ownership-pending-game-rollback";
            byte[] ownerBytes = serial.Save(); var external = serial.World; external.NextRandomUInt32();
            Same("public-world-copy-has-no-authority", ownerBytes, serial.Save());
            var fork = serial.Fork(); fork.QueueSet(fork.Get(RagdollMixedScene.Entity(1)).Handle,
                new(RagdollMixedScene.CounterComponent, [new(RagdollMixedScene.CounterField, EcsValue.FromInt64(-1))]));
            Same("session-fork-pending-is-independent", ownerBytes, serial.Save());
            bool denied = false;
            try { serial.QueueSet(serial.Get(RagdollMixedScene.Entity(100)).Handle, serial.GetComponent(RagdollMixedScene.Entity(100), RagdollEcsSession.BoneBindingComponentId)); }
            catch (EcsException e) when (e.Code == "RAGDOLL_ECS_PROTECTED_COMPONENT") { denied = true; }
            Check("bone-binding-is-protected", denied); Same("protected-write-owner-held", ownerBytes, serial.Save());
            var forged = serial.World; var root = forged.Get(RagdollMixedScene.Entity(100));
            forged.QueueSet(root.Handle, forged.GetComponent(root.Id, EcsPhysicsSession.PoseComponentId));
            bool pendingDenied = false;
            try { _ = RagdollEcsSession.Load(ReplaceEcs(ownerBytes, forged.Save())); }
            catch (EcsException e) when (e.Code == "RAGDOLL_ECS_PROTECTED_COMPONENT") { pendingDenied = true; }
            Check("decoded-protected-pending-rejected", pendingDenied);
            forged = serial.World; forged.QueueDestroy(root.Handle); pendingDenied = false;
            try { _ = RagdollEcsSession.Load(ReplaceEcs(ownerBytes, forged.Save())); }
            catch (EcsException e) when (e.Code == "RAGDOLL_ECS_PENDING_STRUCTURE") { pendingDenied = true; }
            Check("decoded-root-destroy-pending-rejected", pendingDenied);

            stage = "postphysics-ecs-pair-rollback";
            var failedPair = RagdollMixedScene.Create(converged); failedPair.EnterPhysics(failedPair.WorldBoneStates);
            byte[] pairBeforeFailure = failedPair.Save(); var regularSystems = RagdollMixedScene.Systems(); int drainedSystems = 0;
            EcsSystemInvocation[] failingSystems = [
                new(regularSystems[0].Name, c => { regularSystems[0].Execute(c); Interlocked.Increment(ref drainedSystems); }),
                new(regularSystems[1].Name, c => { regularSystems[1].Execute(c); throw new InvalidOperationException("test ECS failure"); })];
            bool ecsFailed = false;
            try { failedPair.StepJobs(scheduler, impulses: [RagdollMixedScene.BoxHit], systems: failingSystems); }
            catch (InvalidOperationException e) when (e.Message == "test ECS failure") { ecsFailed = true; }
            Check("postphysics-ecs-failure-drains-independent-system", ecsFailed && Volatile.Read(ref drainedSystems) == 1);
            Same("postphysics-ecs-failure-keeps-complete-pair-and-pending", pairBeforeFailure, failedPair.Save());
            var pairReference = RagdollEcsSession.Load(pairBeforeFailure);
            var pairExpected = pairReference.Step(impulses: [RagdollMixedScene.BoxHit], systems: RagdollMixedScene.Systems());
            var pairRetry = failedPair.StepJobs(scheduler, impulses: [RagdollMixedScene.BoxHit], systems: RagdollMixedScene.Systems());
            Same("postphysics-ecs-failed-pair-retry-serial-save", pairReference.Save(), failedPair.Save());
            Same("postphysics-ecs-failed-pair-retry-serial-events", Events(pairExpected.Dynamics), Events(pairRetry.Dynamics));

            stage = "ownership-pending-game-rollback";
            var game = new RagdollGame(mixed: true, converged: converged); game.UseJobs(scheduler); game.Execute(new("ragdoll-physics", []), Logic);
            game.Execute(new("box-hit", []), Logic); byte[] onePending = game.Save(); bool duplicateHitDenied = false;
            try { game.Execute(new("box-hit", []), Logic); }
            catch (DevelopmentException e) when (e.Message == "RAGDOLL_MIXED_PENDING_DUPLICATE") { duplicateHitDenied = true; }
            Check("same-body-pending-hit-duplicate-rejected", duplicateHitDenied);
            Same("same-body-pending-hit-duplicate-keeps-full-game", onePending, game.Save());
            game.Execute(new("ragdoll-hit", []), Logic); byte[] pending = game.Save();
            var loaded = RagdollGame.FromSave(pending); loaded.UseJobs(scheduler);
            if (converged)
            {
                Check("converged-game-load-profile-and-inspect", loaded.Converged
                    && loaded.Profile == "physics-ragdoll-mixed-converged-v1" && loaded.Physics.ConvergedJointPosition64Enabled);
                var reset = RagdollGame.FromSave(pending); reset.Execute(new("reset", []), Logic);
                Check("converged-game-reset-retains-solver", reset.Converged && reset.PhysicsTick == 0);
            }
            Check("mixed-game-pending-hit-fullsave", game.PendingImpulseCount == 2 && loaded.PendingImpulseCount == 2 && pending.AsSpan(0, 8).SequenceEqual("RAGGAME2"u8));
            Same("mixed-game-pending-canonical-roundtrip", pending, loaded.Save());
            bool logicFailed = false; try { game.Execute(new("step", []), (_, _) => throw new InvalidOperationException("test logic failure")); }
            catch (InvalidOperationException e) when (e.Message == "test logic failure") { logicFailed = true; }
            Check("postphysics-game-logic-failure", logicFailed); Same("postphysics-game-logic-keeps-all-pending-and-world", pending, game.Save());
            game.Execute(new("step", []), Logic); loaded.Execute(new("step", []), Logic);
            Same("pending-hit-retry-replay-exact", game.Save(), loaded.Save());
            Check("mixed-game-one-tick-consumes-pending", game.Tick == 1 && game.PhysicsTick == 1 && game.EcsTick == 1 && game.PendingImpulseCount == 0);
            var old = new RagdollGame(); byte[] oldBytes = old.Save();
            Check("old-game-header-kept", oldBytes.AsSpan(0, 8).SequenceEqual("RAGGAME1"u8)); Same("old-default-game-roundtrip", oldBytes, RagdollGame.FromSave(oldBytes).Save());
            old.Execute(new("ragdoll-physics", []), Logic); old.Execute(new("step", []), Logic);
            Same("old-default-warm-roundtrip", old.Save(), RagdollGame.FromSave(old.Save()).Save());

            stage = "batch-ecs-and-short-cost"; Batch(serial.World, Check, Same, measurements);
            if (converged)
            {
                AddMeasurement("converged collision-scene serial; ticks33-128; 32 warm scene ticks", sceneSerialTimes.Skip(32).ToArray(), null, measurements);
                AddMeasurement("converged collision-scene workers4; ticks33-128; 32 warm scene ticks", sceneJobTimes.Skip(32).ToArray(), null, measurements);
            }
            PhysicalCost(midpoint!, Check, Same, measurements);
            File.WriteAllBytes(Path.Combine(output, "midpoint.ragecs"), midpoint!); File.WriteAllBytes(Path.Combine(output, "final.ragecs"), accepted);
            File.WriteAllBytes(Path.Combine(output, "pending-hit.game"), pending);
            Report("passed", null); return 0;
        }
        catch (Exception error)
        {
            if (accepted is not null) File.WriteAllBytes(Path.Combine(output, "last-accepted.ragecs"), accepted);
            Report("failed", error); return 1;
        }
        void Report(string status, Exception? error)
        {
            using var stream = File.Create(Path.Combine(output, "report.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("status", status); writer.WriteString("contract", RagdollEcsSession.ContractId); writer.WriteNumber("count", checks.Count);
            writer.WriteBoolean("convergedJointPosition64", converged);
            writer.WriteString("tieredCompilationEnvironment", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"));
            if (converged) { writer.WriteNumber("positionIterationsAcross128Ticks", positionIterations); writer.WriteNumber("maximumPositionIterationsPerTick", maximumPositionIterations); }
            writer.WriteString("stage", stage); writer.WriteNumber("lastAcceptedTick", lastAcceptedTick); if (accepted is not null) writer.WriteString("lastAcceptedStateHash", Hash(accepted));
            writer.WriteStartObject("mixedSceneEvidence"); writer.WriteNumber("physicsTick", sceneTick);
            writer.WriteNumber("boxRagdollContactEvents", boxContacts); writer.WriteNumber("floorImpulseEvents", floorContacts);
            writer.WriteStartArray("pelvisPositionRaw"); writer.WriteNumberValue(pelvisPosition.XRaw); writer.WriteNumberValue(pelvisPosition.YRaw); writer.WriteNumberValue(pelvisPosition.ZRaw); writer.WriteEndArray();
            writer.WriteStartArray("pelvisOrientationRaw"); writer.WriteNumberValue(pelvisOrientation.XRaw); writer.WriteNumberValue(pelvisOrientation.YRaw); writer.WriteNumberValue(pelvisOrientation.ZRaw); writer.WriteNumberValue(pelvisOrientation.WRaw); writer.WriteEndArray();
            writer.WriteNumber("pelvisHeightMeters", pelvisPosition.YRaw / (double)S); writer.WriteNumber("pelvisWorldUpDotRaw", pelvisUpDotRaw);
            writer.WriteNumber("pelvisWorldUpDot", pelvisUpDotRaw / (double)S); writer.WriteBoolean("pelvisTiltPast60Degrees", sceneTick > 0 && pelvisUpDotRaw <= S / 2);
            writer.WriteNumber("maximumJointAnchorErrorRaw", maximumAnchorErrorRaw); writer.WriteNumber("maximumJointAxisErrorRaw", maximumAxisErrorRaw);
            writer.WriteString("fallCheckScope", "Downward movement is required; complete toppling is observed separately from pelvis tilt."); writer.WriteEndObject();
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartArray("ticks"); foreach (var tick in tickHashes) { writer.WriteStartObject(); writer.WriteNumber("tick", tick.Tick); writer.WriteString("stateHash", tick.State); writer.WriteString("eventHash", tick.Events); writer.WriteEndObject(); } writer.WriteEndArray();
            if (converged)
            {
                writer.WriteString("sceneTimingScope", "Step CPU only; per-tick observation includes Physics/mirror/ECS/validation/encode and system invocation construction. All Save/event hash/resume checks are outside timing. Workers4 follows serial per tick; other checks occur between ticks. First32 are warm scene ticks, not a cold/startup or long realtime certification. Scene allocation is unmeasured.");
                writer.WriteStartArray("sceneStepTiming");
                for (int i = 0; i < scenePositionIterations.Count; i++)
                {
                    writer.WriteStartObject(); writer.WriteNumber("tick", i+1); writer.WriteNumber("serialMilliseconds", sceneSerialTimes[i]);
                    writer.WriteNumber("workers4Milliseconds", sceneJobTimes[i]); writer.WriteNumber("positionIterations", scenePositionIterations[i]); writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteStartArray("cost"); foreach (var measurement in measurements)
            {
                writer.WriteStartObject(); writer.WriteString("name", measurement.Name); writer.WriteNumber("medianMs", measurement.MedianMs); writer.WriteNumber("maximumMs", measurement.MaximumMs);
                writer.WriteNumber("sampleCount", measurement.SampleCount);
                if (measurement.AllThreadAllocatedBytes is { } allocated) writer.WriteNumber("allThreadAllocatedBytes", allocated);
                else writer.WriteNull("allThreadAllocatedBytes");
                writer.WriteEndObject();
            }
            writer.WriteEndArray(); if (error is not null) { writer.WriteString("errorType", error.GetType().FullName); writer.WriteString("error", error.Message); }
            writer.WriteEndObject(); writer.Flush();
        }
    }
    private static bool IsBoxBone(RigidContact c) => RagdollMixedScene.IsBox(c.BodyA) && RagdollMixedScene.IsBone(c.BodyB)
        || RagdollMixedScene.IsBone(c.BodyA) && RagdollMixedScene.IsBox(c.BodyB);
    private static byte[] ReplaceEcs(byte[] session, byte[] ecs)
    {
        int offset = checked(56 + 40 * BinaryPrimitives.ReadInt32LittleEndian(session.AsSpan(44)) + BinaryPrimitives.ReadInt32LittleEndian(session.AsSpan(48)));
        var bytes = new byte[checked(offset + ecs.Length + 32)]; session.AsSpan(0, offset).CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(52), ecs.Length); ecs.CopyTo(bytes, offset);
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32)); return bytes;
    }
    private static byte[] Events(DynamicsStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(result.WarmContactCount); writer.Write(result.ContinuousImpactCount); writer.Write(result.DiscardedJointWarmStartCount); writer.Write(result.DiscardedContactWarmStartCount);
        writer.Write(result.Events.Length); foreach (var e in result.Events)
        {
            writer.Write(e.Substep); var c = e.Contact; writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(c.FeatureId);
            Vector(writer, c.Point); Vector(writer, c.Normal); writer.Write(c.PenetrationRaw); writer.Write(e.NormalImpulseRaw); Vector(writer, e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
        }
        writer.Write(result.TriggerEvents.Length); foreach (var e in result.TriggerEvents) { writer.Write(e.Tick); writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB); writer.Write((uint)e.Kind); }
        return stream.ToArray();
    }
    private static void Vector(BinaryWriter writer, PhysicsVector3 v) { writer.Write(v.XRaw); writer.Write(v.YRaw); writer.Write(v.ZRaw); }
    private static void AddMeasurement(string name, double[] samples, long? allocated, List<Measurement> measurements)
    { var sorted = samples.Order().ToArray(); measurements.Add(new(name, (sorted[(sorted.Length-1)/2] + sorted[sorted.Length/2]) / 2, sorted[^1], allocated, sorted.Length)); }
    private static void Batch(EcsWorld initial, Action<string, bool> check, Action<string, byte[], byte[]> same, List<Measurement> measurements)
    {
        var updates = initial.Query(EcsPhysicsSession.PoseComponentId).Select((e, i) => new EcsComponentUpdate(e.Handle,
            new(EcsPhysicsSession.PoseComponentId, e.Components.Single(c => c.ComponentId == EcsPhysicsSession.PoseComponentId).Fields.Select(f =>
                f.FieldId == EcsPhysicsSession.PositionXField ? f with { Value = EcsValue.FromInt64(f.Value.Raw + i + 1) } : f)))).ToArray();
        var perSet = initial.Fork(); foreach (var update in updates) perSet.Set(update.Handle, update.Component);
        var batch = initial.Fork(); batch.SetComponents(updates); same("batch-mirror-identical-to-per-component-set", perSet.Save(), batch.Save());
        byte[] before = batch.Save(); bool duplicate = false, stale = false;
        try { batch.SetComponents([updates[0], updates[0]]); } catch (EcsException e) when (e.Code == "ECS_UPDATE_DUPLICATE") { duplicate = true; }
        check("batch-duplicate-rejected", duplicate); same("batch-duplicate-keeps-all-old-state", before, batch.Save());
        var changed = updates[0] with { Component = new(EcsPhysicsSession.PoseComponentId, updates[0].Component.Fields.Select(f =>
            f.FieldId == EcsPhysicsSession.PositionXField ? f with { Value = EcsValue.FromInt64(f.Value.Raw + 7) } : f)) };
        try { batch.SetComponents([changed, updates[1] with { Handle = updates[1].Handle with { Generation = updates[1].Handle.Generation + 1 } }]); }
        catch (EcsException e) when (e.Code == "ECS_HANDLE_STALE") { stale = true; }
        check("batch-late-stale-full-handle-rejected", stale); same("batch-late-error-rolls-back-earlier-update", before, batch.Save());
        var fork = initial.Fork(); fork.NextRandomUInt32(); check("ecs-fork-rng-owned", initial.RngCursor != fork.RngCursor);
        foreach (bool useBatch in new[] { false, true })
        {
            var times = new double[8]; long allocated = 0;
            for (int i = 0; i < times.Length; i++)
            {
                var candidate = initial.Fork(); long beforeAlloc = GC.GetTotalAllocatedBytes(precise: true), began = Stopwatch.GetTimestamp();
                if (useBatch) candidate.SetComponents(updates); else foreach (var update in updates) candidate.Set(update.Handle, update.Component);
                times[i] = Stopwatch.GetElapsedTime(began).TotalMilliseconds; allocated += GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;
                same($"batch-cost-{useBatch}-sample-{i}-complete-state", batch.Save(), candidate.Save());
            }
            AddMeasurement(useBatch ? "18 Pose updates: one atomic batch; 8 samples" : "18 Pose updates: individual Set; 8 samples", times, allocated, measurements);
        }
    }
    private static void PhysicalCost(byte[] midpoint, Action<string, bool> check, Action<string, byte[], byte[]> same, List<Measurement> measurements)
    {
        byte[]? referenceState = null, referenceEvents = null;
        foreach (int workers in new[] { 0, 4 })
        {
            using var scheduler = workers == 0 ? null : new JobScheduler(workers); var session = RagdollEcsSession.Load(midpoint);
            for (int warm = 0; warm < 2; warm++) if (scheduler is null) session.Step(systems: RagdollMixedScene.Systems()); else session.StepJobs(scheduler, systems: RagdollMixedScene.Systems());
            var times = new double[8]; var results = new RagdollEcsStepResult[8]; long beforeAlloc = GC.GetTotalAllocatedBytes(precise: true);
            for (int i = 0; i < times.Length; i++)
            {
                var systems = RagdollMixedScene.Systems(); long began = Stopwatch.GetTimestamp();
                results[i] = scheduler is null ? session.Step(systems: systems) : session.StepJobs(scheduler, systems: systems);
                times[i] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            }
            long allocated = GC.GetTotalAllocatedBytes(precise: true) - beforeAlloc;
            byte[] state = session.Save(), allEvents = results.SelectMany(r => Events(r.Dynamics)).ToArray();
            if (referenceState is null) { referenceState = state; referenceEvents = allEvents; }
            else { same("mixed-short-cost-final-state-exact", referenceState, state); same("mixed-short-cost-full-events-exact", referenceEvents!, allEvents); }
            AddMeasurement($"mixed18 bodies + ECS; workers {workers}; warm2 + timed8", times, allocated, measurements);
        }
        check("mixed-short-cost-same-fixture", referenceState is not null);
    }
}
