using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Engine.Physics;

namespace Engine.Physics.JointController.Probe;

internal static partial class Program
{
    private static bool SameDynamics(DynamicsStepResult a, DynamicsStepResult b) => a.WarmContactCount == b.WarmContactCount
        && a.ContinuousImpactCount == b.ContinuousImpactCount && a.DiscardedJointWarmStartCount == b.DiscardedJointWarmStartCount
        && a.DiscardedContactWarmStartCount == b.DiscardedContactWarmStartCount && a.Events.AsSpan().SequenceEqual(b.Events)
        && a.TriggerEvents.AsSpan().SequenceEqual(b.TriggerEvents);
    private static bool SameResult(JointCapsuleControllerStepResult a, JointCapsuleControllerStepResult b)
        => a.State == b.State && SameDynamics(a.Dynamics, b.Dynamics) && a.StaticHits.AsSpan().SequenceEqual(b.StaticHits);
    // Full owned and Physics snapshots bind every body/Joint/cache/sleep/filter/target field.
    // The binary stream additionally preserves all public current diagnostic/query/event values.
    // No PID, runtime, timing, allocation or resource receipt enters either raw stream.
    private sealed class RawTrace : IDisposable
    {
        private readonly StreamWriter states;
        private readonly BinaryWriter events;
        internal RawTrace(string directory, string prefix)
        {
            string stem = prefix.Length == 0 ? "" : prefix + ".";
            states = new(Path.Combine(directory, stem + "states.tsv"), false, new UTF8Encoding(false));
            events = new(File.Create(Path.Combine(directory, stem + "events.bin")), new UTF8Encoding(false));
            events.Write("JNTTRACE1"u8); events.Write(1u);
        }
        internal void Record(JointCapsuleControllerWorld owner, JointCapsuleControllerStepResult result)
        {
            byte[] saved = owner.Save(); var world = owner.World; byte[] physics = world.Save();
            states.Write(I(owner.Tick)); states.Write('\t'); states.Write(Hash(saved)); states.Write('\t'); states.Write(Convert.ToBase64String(saved));
            states.Write('\t'); states.Write(Hash(physics)); states.Write('\t'); states.Write(Convert.ToBase64String(physics));
            states.Write('\t'); states.Write(I(owner.State.GroundId) + "," + V(owner.State.GroundNormal) + "," + V(owner.State.Displacement));
            states.Write('\t'); states.Write(owner.PendingInput is { } input ? V(input.Translation) + "," + (input.Jump ? "1" : "0") : "none");
            states.Write('\t'); states.Write(string.Join(';', world.JointStates.Select(j => I(j.JointId) + "," + V(j.LinearImpulse)
                + "," + V(j.AlignmentImpulse) + "," + I(j.LimitImpulseRaw) + "," + I(j.MotorImpulseRaw)))); states.Write('\n');
            events.Write(owner.Tick); events.Write(saved.Length); events.Write(saved); events.Write(physics.Length); events.Write(physics);
            events.Write(result.State.GroundId); Vector(result.State.GroundNormal); Vector(result.State.Displacement);
            var dynamics = result.Dynamics;
            events.Write(dynamics.WarmContactCount); events.Write(dynamics.ContinuousImpactCount);
            events.Write(dynamics.DiscardedJointWarmStartCount); events.Write(dynamics.DiscardedContactWarmStartCount);
            events.Write(dynamics.Events.Length);
            foreach (var e in dynamics.Events)
            {
                events.Write(e.Substep); Contact(e.Contact); events.Write(e.NormalImpulseRaw); Vector(e.TangentImpulse);
                events.Write(e.Continuous); events.Write(e.ProximityBand);
            }
            events.Write(dynamics.TriggerEvents.Length);
            foreach (var e in dynamics.TriggerEvents)
            { events.Write(e.Tick); events.Write(e.Pair.ColliderA); events.Write(e.Pair.ColliderB); events.Write((uint)e.Kind); }
            Hits(result.StaticHits);
            events.Write(world.Bodies.Length);
            foreach (var b in world.Bodies)
            {
                events.Write(b.State.Definition.Id); events.Write((uint)b.State.Definition.Shape); events.Write(b.State.Definition.MassRaw);
                Vector(b.State.Definition.Dimensions); Vector(b.State.Position); Vector(b.State.Velocity);
                Quaternion(b.State.Orientation); Vector(b.State.AngularMomentum); Vector(RigidContactSolver.AngularVelocity(b));
                events.Write(b.IsStatic); events.Write(b.IsKinematic); events.Write(b.Geometry is null ? 0u : (uint)b.Geometry.ShapeKind);
            }
            events.Write(world.Joints.Length);
            foreach (var j in world.Joints)
            {
                events.Write(j.Id); events.Write((uint)j.Kind); events.Write(j.BodyA); events.Write(j.BodyB);
                Vector(j.LocalAnchorA); Vector(j.LocalAnchorB); Vector(j.LocalAxisA); Vector(j.LocalAxisB);
                Vector(j.LocalReferenceA); Vector(j.LocalReferenceB); events.Write(j.LowerAngleRaw); events.Write(j.UpperAngleRaw);
                events.Write(j.MotorSpeedRaw); events.Write(j.MaximumMotorTorqueRaw); events.Write(j.LimitEnabled); events.Write(j.MotorEnabled);
            }
            events.Write(world.JointStates.Length);
            foreach (var s in world.JointStates)
            { events.Write(s.JointId); Vector(s.LinearImpulse); Vector(s.AlignmentImpulse); events.Write(s.LimitImpulseRaw); events.Write(s.MotorImpulseRaw); }
            events.Write(world.JointDiagnostics.Length);
            foreach (var d in world.JointDiagnostics)
            { events.Write(d.JointId); events.Write(d.AnchorErrorRaw); events.Write(d.AxisErrorRaw); events.Write(d.AngleRaw); }
            var current = world.Contacts; events.Write(current.Length); foreach (var c in current) Contact(c);
            var cache = world.ContactCache; events.Write(cache.Length);
            foreach (var c in cache)
            {
                events.Write(c.BodyA); events.Write(c.BodyB); events.Write(c.ChildA); events.Write(c.ChildB); events.Write(c.FeatureId);
                Vector(c.LocalAnchorA); Vector(c.LocalAnchorB); Vector(c.Normal); events.Write(c.NormalImpulseRaw); Vector(c.TangentImpulse);
            }
            events.Write(world.SleepStates.Length);
            foreach (var s in world.SleepStates)
            { events.Write(s.BodyId); events.Write(s.IslandId); events.Write(s.QuietTicks); events.Write(s.IsSleeping); }
            events.Write(world.Islands.Length);
            foreach (var island in world.Islands)
            {
                events.Write(island.Id); events.Write(island.IsSleeping); events.Write(island.BodyIds.Length);
                foreach (uint id in island.BodyIds) events.Write(id);
                events.Write(island.JointIds.Length); foreach (uint id in island.JointIds) events.Write(id);
            }
            var actor = world.Bodies.Single(b => b.State.Definition.Id == ActorId);
            // Save the public full-scene queries separately; these do not pretend dynamic bodies are static support.
            Hits(world.Raycast(actor.State.Position, -PhysicsVector3.UnitY, S, new(1, uint.MaxValue, ActorId, false)));
            Hits(world.Overlap(actor, new(1, uint.MaxValue, ActorId, true)));
        }
        private void Contact(RigidContact c)
        {
            events.Write(c.BodyA); events.Write(c.BodyB); events.Write(c.FeatureId); events.Write(c.ChildA); events.Write(c.ChildB);
            Vector(c.Point); Vector(c.Normal); events.Write(c.PenetrationRaw);
        }
        private void Hits(RigidQueryHit[] hits)
        {
            events.Write(hits.Length);
            foreach (var h in hits)
            {
                events.Write(h.TargetId); events.Write(h.ChildId); events.Write(h.TriangleId); events.Write(h.SourceChildId); events.Write(h.FeatureId);
                events.Write(h.FractionRaw); events.Write(h.DistanceRaw); Vector(h.Point); Vector(h.Normal); events.Write(h.StartedInside); events.Write(h.ProximityBand);
            }
        }
        private void Vector(PhysicsVector3 value) { events.Write(value.XRaw); events.Write(value.YRaw); events.Write(value.ZRaw); }
        private void Quaternion(PhysicsQuaternion value) { events.Write(value.XRaw); events.Write(value.YRaw); events.Write(value.ZRaw); events.Write(value.WRaw); }
        public void Dispose() { states.Dispose(); events.Dispose(); }
    }
    private static void QueueSuffixInput(JointCapsuleControllerWorld owner, string phase)
    {
        if (owner.PendingInput is null)
            owner.SetInput(new(new(owner.Tick % 64 < 40 ? S / 128 : -S / 128, 0, phase == "pending" ? S / 256 : 0)));
    }
    private static void ResumeProducer()
    {
        ProduceSuffix("pending"); ProduceSuffix("mixed");
    }
    private static void ProduceSuffix(string phase)
    {
        var owner = Owner("resume-" + phase, phase == "pending" ? BallScene() : WarmScene());
        bool preludeJointWarm = false, preludeContactWarm = false;
        if (phase == "mixed")
        {
            using var prelude = new RawTrace(output, "resume-mixed-prelude");
            for (int i = 0; i < 4; i++)
            {
                var result = Advance(owner, default); prelude.Record(owner, result);
                preludeJointWarm |= owner.World.JointStates.Any(Nonzero);
                preludeContactWarm |= owner.World.ContactCache.Any(c => c.NormalImpulseRaw > 0);
            }
            Check("resume-mixed-real-warm-joint-contact-checkpoint", preludeJointWarm && preludeContactWarm
                && owner.World.JointStates.Any(Nonzero) && owner.World.ContactCache.Any(c => c.NormalImpulseRaw > 0));
        }
        owner.SetInput(new(new(phase == "pending" ? S / 32 : S / 128, 0, 0)));
        Check("resume-" + phase + "-owned-joint-and-pending-input", owner.World.Joints.Length > 0 && owner.PendingInput is not null);
        string directory = Path.Combine(output, phase); Directory.CreateDirectory(directory);
        byte[] snapshot = owner.Save(); File.WriteAllBytes(Path.Combine(directory, "pending.bin"), snapshot);
        var replay = JointCapsuleControllerWorld.Load(snapshot); Equal("resume-" + phase + "-canonical-full-input", snapshot, replay.Save());
        long start = owner.Tick; var watch = Stopwatch.StartNew(); bool statesEqual = true, resultsEqual = true;
        bool jointSleep = false, enterSeen = false, exitSeen = false, impactSeen = false;
        using (var expected = new RawTrace(directory, ""))
        using (var local = new RawTrace(output, "resume-" + phase + "-local"))
        {
            for (int i = 0; i < 128; i++)
            {
                QueueSuffixInput(owner, phase); QueueSuffixInput(replay, phase);
                var result = owner.Step(); var other = replay.Step(); Budget("resume-" + phase + "-" + i, owner);
                expected.Record(owner, result); local.Record(replay, other);
                statesEqual &= owner.Save().AsSpan().SequenceEqual(replay.Save()); resultsEqual &= SameResult(result, other);
                jointSleep |= owner.World.SleepStates.Where(s => s.BodyId is 2 or 3).All(s => s.IsSleeping) && owner.World.SleepStates.Length > 0;
                enterSeen |= result.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, SensorId) && e.Kind == TriggerEventKind.Enter);
                exitSeen |= result.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, SensorId) && e.Kind == TriggerEventKind.Exit);
                impactSeen |= result.Dynamics.Events.Any(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0);
            }
        }
        watch.Stop(); byte[] final = owner.Save(); File.WriteAllBytes(Path.Combine(directory, "final.bin"), final);
        Check("resume-" + phase + "-full128-state-and-events", statesEqual && resultsEqual && owner.Tick == start + 128);
        if (phase == "mixed") Check("resume-mixed-real-sleep-and-trigger-lifetime", jointSleep && enterSeen && exitSeen);
        else Check("resume-pending-real-joint-push", impactSeen);
        foreach (var extension in new[] { "states.tsv", "events.bin" })
            Equal("resume-" + phase + "-local-all-" + extension, File.ReadAllBytes(Path.Combine(directory, extension)),
                File.ReadAllBytes(Path.Combine(output, "resume-" + phase + "-local." + extension)));
        var receipt = new ContinuationReceipt(Environment.ProcessId, Runtime, "producer", phase, start, owner.Tick, 128,
            Hash(snapshot), Hash(final), watch.Elapsed.TotalMilliseconds, null);
        File.WriteAllBytes(Path.Combine(directory, "producer.json"), JsonSerializer.SerializeToUtf8Bytes(receipt, ProbeJson.Default.ContinuationReceipt));
    }
    private static void ResumeConsumer(string path)
    {
        string producerDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var producer = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(producerDirectory, "producer.json")), ProbeJson.Default.ContinuationReceipt)
            ?? throw new InvalidDataException("Missing producer receipt.");
        Check("consumer-known-phase", producer.Phase is "pending" or "mixed");
        Check("consumer-distinct-runtime-bound-producer", producer.Pid != Environment.ProcessId && producer.Runtime == Runtime
            && producer.Mode == "producer" && producer.ProducerPid is null);
        // The execution helper must also bind this receipt to the passed parent main report and actual OS launch PID.
        byte[] snapshot = File.ReadAllBytes(path); var owner = JointCapsuleControllerWorld.Load(snapshot); long start = owner.Tick;
        Check("consumer-full-input-clock-hash", Hash(snapshot) == producer.InputSha256 && producer.StartTick == start
            && producer.Ticks == 128 && producer.EndTick == start + 128 && owner.PendingInput is not null && owner.World.Joints.Length > 0);
        Equal("consumer-full-input-canonical", snapshot, owner.Save());
        if (producer.Phase == "mixed")
            Check("consumer-real-warm-fields-restored", owner.World.JointStates.Any(Nonzero) && owner.World.ContactCache.Any(c => c.NormalImpulseRaw > 0));
        var watch = Stopwatch.StartNew();
        using (var raw = new RawTrace(output, ""))
            for (int i = 0; i < 128; i++)
            {
                QueueSuffixInput(owner, producer.Phase); var result = owner.Step(); Budget("consumer-" + i, owner); raw.Record(owner, result);
            }
        watch.Stop(); byte[] final = owner.Save(); File.WriteAllBytes(Path.Combine(output, "final.bin"), final);
        Check("consumer-full128-clock-final-hash", owner.Tick == producer.EndTick && Hash(final) == producer.FinalSha256);
        foreach (var file in new[] { "states.tsv", "events.bin", "final.bin" })
            Equal("consumer-complete-" + file, File.ReadAllBytes(Path.Combine(producerDirectory, file)), File.ReadAllBytes(Path.Combine(output, file)));
        var receipt = new ContinuationReceipt(Environment.ProcessId, Runtime, "consumer", producer.Phase, start, owner.Tick, 128,
            Hash(snapshot), Hash(final), watch.Elapsed.TotalMilliseconds, producer.Pid);
        File.WriteAllBytes(Path.Combine(output, "consumer.json"), JsonSerializer.SerializeToUtf8Bytes(receipt, ProbeJson.Default.ContinuationReceipt));
    }
}
