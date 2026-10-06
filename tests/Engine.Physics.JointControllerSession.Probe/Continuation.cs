using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.JointControllerSession.Probe;

internal static partial class Program
{
    private static void QueueResumeInput(MutableJointControllerSession session)
    { if (session.PendingInput is null) Input(session, new(session.Tick % 64 < 40 ? S / 128 : -S / 128, 0, 0)); }
    private static void RecreatePushedBody(MutableJointControllerSession session, long mass)
    {
        var body = session.Physics.Bodies.Single(b => b.State.Definition.Id == 1);
        var replacement = RigidShapeMassProperties.CreateBody(1, mass, body.Geometry!, body.State.Position,
            body.State.Velocity, body.State.Orientation, body.State.AngularMomentum);
        session.QueueDestroy(Handle(session, 1)); session.QueueCreateBody(new(Entity(1), "mixed-reused-body"), new(replacement, true));
    }
    private static void RecreateDrivenJoint(MutableJointControllerSession session)
    {
        session.QueueDestroyJoint(session.GetJointHandle(50));
        session.QueueCreateJoint(DrivenHinge, Handle(session, 10), Handle(session, 11));
    }
    private static void Continuations()
    {
        foreach (string mode in new[] { "pending", "mixed" }) RunCase("resume-" + mode, () => Produce128(mode));
    }
    private static void Produce128(string mode)
    {
        var session = JointFixture(system: true, continuation: true); session.QueueAdd(session.ControllerHandle, Score(0));
        bool impulse = false;
        using (var raw = new RawTrace(Output, mode + "-prelude"))
            for (int i = 0; i < 24; i++)
            {
                QueueResumeInput(session); var result = session.Step([ScoreSystem()]); raw.Record(session, result);
                impulse |= result.ImpulseEvents.Any(e => e.Event.NormalImpulseRaw > 0 && (e.Event.Contact.BodyA == 1 || e.Event.Contact.BodyB == 1));
            }
        Check("DS15-" + mode + "-real-push-warm-sleep-checkpoint", impulse && session.Physics.ContactCache.Any(c => c.NormalImpulseRaw > 0)
            && session.Physics.SleepStates.Single(s => s.BodyId == 2).IsSleeping);
        JointOwners("S01-S04-" + mode + "-checkpoint", session, (DrivenHinge, 1), (Ball(60, 12, 13), 2));
        Check("S02-S07-" + mode + "-real-joint-warm-and-sleep-cold", session.Physics.JointStates.Single(j => j.JointId == 50).LinearImpulse != default
            && session.Physics.SleepStates.Single(s => s.BodyId == 12).IsSleeping
            && session.Physics.SleepStates.Single(s => s.BodyId == 13).IsSleeping
            && session.Physics.JointStates.Single(j => j.JointId == 60) == new JointState(60, default, default, 0, 0));
        if (mode == "mixed")
        {
            Check("DS15-mixed-current-body-trigger-pair", session.Physics.TriggerPairs.Contains(new TriggerPair(1, TriggerId)));
            RecreatePushedBody(session, 2 * S); session.QueueCreate(new(Entity(900), "mixed-game", [Score(2)]));
            session.QueueSet(session.ControllerHandle, Score(10)); _ = session.NextRandomUInt32();
            RecreateDrivenJoint(session);
        }
        QueueResumeInput(session); byte[] pending = session.Save();
        Check("DS04-S04-" + mode + "-complete-pending-profile", session.PendingInput is not null && session.PendingCount == (mode == "mixed" ? 6 : 0));
        var badOwner = pending.ToArray(); badOwner[Fields(badOwner).GroundHash] ^= 1; Rehash(badOwner);
        File.WriteAllBytes(Path.Combine(Output, "DS11-" + mode + "-warm-owner.candidate.bin"), badOwner);
        RejectHeld("DS11-" + mode + "-warm-input-fifo-rng-owner-restore", session, () => session.Restore(badOwner), "MUTJNT_SUPPORT_WITNESS");
        string directory = Path.Combine(Output, mode); Directory.CreateDirectory(directory); File.WriteAllBytes(Path.Combine(directory, "pending.bin"), pending);
        var replay = MutableJointControllerSession.Load(pending); Equal("DS15-" + mode + "-load-full-pending", pending, replay.Save());
        long start = session.Tick; var watch = Stopwatch.StartNew();
        var (states, events) = Continue128(session, mode, directory); WriteSuffix(directory, states, events, session.Save());
        var (others, otherEvents) = Continue128(replay, mode); watch.Stop();
        File.WriteAllText(Path.Combine(Output, "resume-" + mode + "-local.states.tsv"), string.Join('\n', others) + "\n", Utf8);
        File.WriteAllBytes(Path.Combine(Output, "resume-" + mode + "-local.events.bin"), otherEvents);
        File.WriteAllBytes(Path.Combine(Output, "resume-" + mode + "-local.final.bin"), replay.Save());
        Check("DS15-" + mode + "-same-pid-all-128-states", states.SequenceEqual(others)); Equal("DS15-" + mode + "-same-pid-all-events", events, otherEvents);
        Equal("DS15-" + mode + "-same-pid-final", session.Save(), replay.Save());
        WriteSuffix(directory, states, events, session.Save()); WriteProcess(Path.Combine(directory, "producer.json"), mode, start, session.Tick, pending, session.Save(), watch.Elapsed.TotalMilliseconds);
    }
    private static (string[] States, byte[] Events) Continue128(MutableJointControllerSession session, string mode, string? retainedDirectory = null)
    {
        long start = session.Tick; ulong cursor = session.World.RngCursor, extraDraws = 0; var actor = session.ControllerHandle; var ground = session.Ground;
        var bodyHandle = Handle(session, 1); var rows = new List<string>(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        var endpointA = Handle(session, 10); var endpointB = Handle(session, 11);
        var quietA = Handle(session, 12); var quietB = Handle(session, 13);
        writer.Write("JNTJSF18"u8); writer.Write(1u); writer.Write(128);
        using var partialStates = retainedDirectory is null ? null : new StreamWriter(Path.Combine(retainedDirectory, "partial.states.tsv"), false, Utf8);
        using var partialEvents = retainedDirectory is null ? null : new BinaryWriter(File.Create(Path.Combine(retainedDirectory, "partial.events.bin")), Utf8);
        if (partialEvents is not null) { partialEvents.Write("JNTJSF18"u8); partialEvents.Write(1u); partialEvents.Write(128); }
        bool clocks = true, mirrors = true, canonical = true, pendingConsumed = true, impulseOwners = true, triggerOwners = true, structural = false, enter = false, exit = false;
        for (int i = 0; i < 128; i++)
        {
            if (mode == "mixed" && i != 0)
            {
                if (i % 32 == 0)
                {
                    RecreatePushedBody(session, i % 64 == 0 ? 2 * S : S);
                    session.QueueCreate(new(Entity((uint)(900 + i)), "mixed-game-" + I(i), [Score(i)]));
                    RecreateDrivenJoint(session);
                }
                if (i % 16 == 0) { _ = session.NextRandomUInt32(); extraDraws++; }
            }
            QueueResumeInput(session); var result = session.Step([ScoreSystem()]); var save = session.Save();
            byte[] eventBytes = EventBytes(result); rows.Add(I(session.Tick) + "\t" + Hash(save) + "\t" + Convert.ToBase64String(save) + "\t" + Convert.ToBase64String(eventBytes));
            var contacts = session.Physics.Contacts; writer.Write(eventBytes.Length); writer.Write(eventBytes); CurrentContacts(writer, contacts); CurrentAuthority(writer, session);
            partialStates?.Write(rows[^1] + "\n"); partialStates?.Flush();
            if (partialEvents is not null) { partialEvents.Write(eventBytes.Length); partialEvents.Write(eventBytes); CurrentContacts(partialEvents, contacts); CurrentAuthority(partialEvents, session); partialEvents.Flush(); }
            canonical &= save.AsSpan().SequenceEqual(MutableJointControllerSession.Load(save).Save());
            clocks &= session.Tick == start + i + 1 && session.World.Tick == session.Tick && session.Physics.Tick == session.Tick && result.Ecs.Tick == session.Tick && session.ControllerHandle == actor && session.Ground == ground;
            mirrors &= session.Physics.Bodies.All(b => session.GetComponent(session.PhysicsBindings.Single(p => p.ColliderId == b.State.Definition.Id).EntityId, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == b.State.Position.XRaw);
            pendingConsumed &= session.PendingInput is null && session.PendingCount == 0;
            impulseOwners &= result.ImpulseEvents.All(e => session.Get(e.HandleA).Id == e.BodyA && session.Get(e.HandleB).Id == e.BodyB
                && session.GetColliderId(e.BodyA) == e.Event.Contact.BodyA && session.GetColliderId(e.BodyB) == e.Event.Contact.BodyB);
            triggerOwners &= result.TriggerEvents.All(e => session.Get(e.HandleA).Id == e.EntityA && session.Get(e.HandleB).Id == e.EntityB);
            structural |= result.TopologyEvents.Any(e => e.Physics.Pair == new TriggerPair(1, TriggerId) && e.Physics.Kind == TriggerEventKind.Exit && e.HandleA == bodyHandle);
            enter |= result.Controller.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, TriggerId) && e.Kind == TriggerEventKind.Enter);
            exit |= result.Controller.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, TriggerId) && e.Kind == TriggerEventKind.Exit);
            JointOwners("S01-S04-" + mode + "-suffix-" + i, session,
                (DrivenHinge, mode == "mixed" ? (ulong)(3 + i / 32) : 1UL), (Ball(60, 12, 13), 2));
            Check("S04-" + mode + "-suffix-endpoint-full-lifetimes-" + i, Handle(session, 10) == endpointA && Handle(session, 11) == endpointB
                && Handle(session, 12) == quietA && Handle(session, 13) == quietB);
        }
        Check("DS15-" + mode + "-all128-single-clock-support-mirrors", clocks && mirrors);
        Check("DS15-" + mode + "-all128-full-canonical-pending-consumed", canonical && pendingConsumed);
        Check("DS15-" + mode + "-all128-full-current-impulse-trigger-owner", impulseOwners && triggerOwners);
        Check("DS15-" + mode + "-exact-rng-128-and-explicit-draws", session.World.RngCursor == cursor + 128 + extraDraws);
        Check("DS15-" + mode + "-actual-controller-trigger-enter-exit", enter && exit);
        if (mode == "mixed") Check("DS03-DS15-mixed-structural-old-generation-and-four-reuses", structural && Handle(session, 1).Index == bodyHandle.Index && Handle(session, 1).Generation == bodyHandle.Generation + 4);
        else Check("DS15-pending-body-lifetime-held", Handle(session, 1) == bodyHandle);
        Check("S04-" + mode + "-exact-final-global-joint-generation", session.GetJointHandle(50) == new MutableJointHandle(50, mode == "mixed" ? 6UL : 1UL)
            && session.GetJointHandle(60) == new MutableJointHandle(60, 2));
        writer.Flush(); return (rows.ToArray(), stream.ToArray());
    }
    private static void Resume128(string input)
    {
        string directory = Path.GetDirectoryName(input)!; using var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "producer.json")));
        string mode = report.RootElement.GetProperty("phase").GetString()!; int producer = report.RootElement.GetProperty("pid").GetInt32();
        Check("DS15-consumer-mode-and-real-distinct-pid", mode is "pending" or "mixed" && producer != Environment.ProcessId);
        byte[] pending = File.ReadAllBytes(input); var session = MutableJointControllerSession.Load(pending); long start = session.Tick;
        Check("S04-consumer-receipt-input-start-end-128-bound", report.RootElement.GetProperty("mode").GetString() == "producer"
            && report.RootElement.GetProperty("inputSha256").GetString() == Hash(pending)
            && report.RootElement.GetProperty("startTick").GetInt64() == start
            && report.RootElement.GetProperty("endTick").GetInt64() == start + 128
            && report.RootElement.GetProperty("ticks").GetInt32() == 128);
        Equal("DS15-consumer-pending-canonical", pending, session.Save());
        Check("DS15-S04-consumer-full-pending-mode", session.PendingInput is not null && session.PendingCount == (mode == "mixed" ? 6 : 0));
        var watch = Stopwatch.StartNew(); var (states, events) = Continue128(session, mode, Output); watch.Stop(); byte[] final = session.Save();
        string text = string.Join('\n', states) + "\n";
        Equal("DS15-consumer-128-all-state-raw", Utf8.GetBytes(text), File.ReadAllBytes(Path.Combine(directory, "states.tsv")));
        Equal("DS15-consumer-128-all-event-contact-owner-raw", events, File.ReadAllBytes(Path.Combine(directory, "events.bin")));
        Equal("DS15-consumer-128-final-full-save", final, File.ReadAllBytes(Path.Combine(directory, "final.bin")));
        Check("S04-consumer-final-sha-and-endtick-bound", Hash(final) == report.RootElement.GetProperty("finalSha256").GetString()
            && session.Tick == report.RootElement.GetProperty("endTick").GetInt64());
        WriteSuffix(Output, states, events, final); WriteProcess(Path.Combine(Output, "consumer.json"), mode, start, session.Tick, pending, final, watch.Elapsed.TotalMilliseconds, producer);
    }
    private static void WriteSuffix(string directory, string[] rows, byte[] events, byte[] final)
    { File.WriteAllText(Path.Combine(directory, "states.tsv"), string.Join('\n', rows) + "\n", Utf8); File.WriteAllBytes(Path.Combine(directory, "events.bin"), events); File.WriteAllBytes(Path.Combine(directory, "final.bin"), final); }
    private static void WriteProcess(string path, string mode, long start, long end, byte[] input, byte[] final, double elapsed, int? producer = null)
    {
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true }); writer.WriteStartObject();
        writer.WriteNumber("pid", Environment.ProcessId); writer.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT");
        writer.WriteString("mode", producer is null ? "producer" : "consumer"); writer.WriteString("phase", mode);
        writer.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
        if (producer is { } pid) writer.WriteNumber("producerPid", pid); writer.WriteNumber("startTick", start); writer.WriteNumber("endTick", end); writer.WriteNumber("ticks", 128);
        writer.WriteString("inputSha256", Hash(input)); writer.WriteString("finalSha256", Hash(final)); writer.WriteNumber("elapsedMilliseconds", elapsed);
        writer.WriteString("clockScope", "CPU validation/copy/suffix/raw IO, not TPS or UI latency; producer includes two same-PID suffixes."); writer.WriteEndObject(); writer.Flush();
    }
    private static byte[] EventBytes(MutableJointControllerStepResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true); writer.Write("JNTJEV18"u8); writer.Write(1u);
        writer.Write(result.Ecs.Tick); writer.Write(result.TopologyChanged); writer.Write(result.Controller.State.GroundId);
        Vector(writer, result.Controller.State.GroundNormal); Vector(writer, result.Controller.State.Displacement);
        var dynamics = result.Controller.Dynamics; writer.Write(dynamics.WarmContactCount); writer.Write(dynamics.ContinuousImpactCount);
        writer.Write(dynamics.DiscardedJointWarmStartCount); writer.Write(dynamics.DiscardedContactWarmStartCount); writer.Write(dynamics.Events.Length);
        foreach (var e in dynamics.Events) Impulse(writer, e);
        writer.Write(dynamics.TriggerEvents.Length); foreach (var e in dynamics.TriggerEvents) Trigger(writer, e);
        writer.Write(result.ImpulseEvents.Length); foreach (var e in result.ImpulseEvents) { Impulse(writer, e.Event); Owner(writer, e.BodyA, e.HandleA); Owner(writer, e.BodyB, e.HandleB); }
        writer.Write(result.TopologyEvents.Length); foreach (var e in result.TopologyEvents) Mapped(writer, e);
        writer.Write(result.TriggerEvents.Length); foreach (var e in result.TriggerEvents) Mapped(writer, e);
        writer.Write(result.Controller.StaticHits.Length); foreach (var h in result.Controller.StaticHits)
        { writer.Write(h.TargetId); writer.Write(h.ChildId); writer.Write(h.TriangleId); writer.Write(h.SourceChildId); writer.Write(h.FeatureId); writer.Write(h.FractionRaw); writer.Write(h.DistanceRaw); Vector(writer, h.Point); Vector(writer, h.Normal); writer.Write(h.StartedInside); writer.Write(h.ProximityBand); }
        writer.Write(result.Ecs.Entities.Length); foreach (var e in result.Ecs.Entities)
        {
            Owner(writer, e.Id, e.Handle); writer.Write(e.Name); writer.Write(e.Components.Length);
            foreach (var component in e.Components)
            {
                writer.Write(Encoding.ASCII.GetBytes(component.ComponentId.ToString())); var fields = component.Fields; writer.Write(fields.Length);
                foreach (var field in fields)
                {
                    writer.Write(Encoding.ASCII.GetBytes(field.FieldId.ToString())); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw);
                    writer.Write(field.Value.Text is not null); if (field.Value.Text is { } text) writer.Write(text);
                    writer.Write(field.Value.Reference is not null); if (field.Value.Reference is { } reference) writer.Write(Encoding.ASCII.GetBytes(reference.ToString()));
                }
            }
        }
        writer.Flush(); return stream.ToArray();
    }
    private static void Vector(BinaryWriter w, PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
    private static void Contact(BinaryWriter w, RigidContact c) { w.Write(c.BodyA); w.Write(c.BodyB); w.Write(c.FeatureId); w.Write(c.ChildA); w.Write(c.ChildB); Vector(w, c.Point); Vector(w, c.Normal); w.Write(c.PenetrationRaw); }
    private static void Impulse(BinaryWriter w, DynamicsImpulseEvent e) { w.Write(e.Substep); Contact(w, e.Contact); w.Write(e.NormalImpulseRaw); Vector(w, e.TangentImpulse); w.Write(e.Continuous); w.Write(e.ProximityBand); }
    private static void Trigger(BinaryWriter w, TriggerEvent e) { w.Write(e.Tick); w.Write(e.Pair.ColliderA); w.Write(e.Pair.ColliderB); w.Write((uint)e.Kind); }
    private static void Owner(BinaryWriter w, EntityId entity, EcsEntityHandle handle) { w.Write(Encoding.ASCII.GetBytes(entity.ToString())); w.Write(handle.Index); w.Write(handle.Generation); }
    private static void Mapped(BinaryWriter w, MutableRigidTopologyEvent e) { Trigger(w, e.Physics); Owner(w, e.EntityA, e.HandleA); Owner(w, e.EntityB, e.HandleB); }
    private static void CurrentContacts(BinaryWriter w, RigidContact[] contacts) { w.Write(contacts.Length); foreach (var c in contacts) Contact(w, c); }
    private static void Definition(BinaryWriter w, JointDefinition j)
    {
        w.Write(j.Id); w.Write((uint)j.Kind); w.Write(j.BodyA); w.Write(j.BodyB);
        Vector(w, j.LocalAnchorA); Vector(w, j.LocalAnchorB); Vector(w, j.LocalAxisA); Vector(w, j.LocalAxisB);
        Vector(w, j.LocalReferenceA); Vector(w, j.LocalReferenceB); w.Write(j.LowerAngleRaw); w.Write(j.UpperAngleRaw);
        w.Write(j.MotorSpeedRaw); w.Write(j.MaximumMotorTorqueRaw); w.Write(j.LimitEnabled); w.Write(j.MotorEnabled);
    }
    private static void CurrentAuthority(BinaryWriter w, MutableJointControllerSession session)
    {
        // Full public saves plus explicit current Joint owner/state witnesses.
        // No process metadata enters the authoritative byte stream.
        foreach (byte[] bytes in new[] { session.Physics.Save(), session.World.Save(), session.Session.Save() })
        { w.Write(bytes.Length); w.Write(bytes); }
        var bindings = session.JointBindings; w.Write(bindings.Length);
        foreach (var j in bindings)
        {
            w.Write(j.Handle.Id); w.Write(j.Handle.Generation); Definition(w, j.Definition);
            Owner(w, j.EntityA, j.HandleA); Owner(w, j.EntityB, j.HandleB);
        }
        var physics = session.Physics; var states = physics.JointStates; w.Write(states.Length);
        foreach (var j in states)
        { w.Write(j.JointId); Vector(w, j.LinearImpulse); Vector(w, j.AlignmentImpulse); w.Write(j.LimitImpulseRaw); w.Write(j.MotorImpulseRaw); }
        var sleep = physics.SleepStates; w.Write(sleep.Length);
        foreach (var s in sleep) { w.Write(s.BodyId); w.Write(s.IslandId); w.Write(s.QuietTicks); w.Write(s.IsSleeping); }
        var pairs = physics.TriggerPairs; w.Write(pairs.Length);
        foreach (var pair in pairs) { w.Write(pair.ColliderA); w.Write(pair.ColliderB); }
    }
    private sealed class RawTrace : IDisposable
    {
        private readonly StreamWriter states;
        private readonly BinaryWriter events;
        public RawTrace(string directory, string name)
        { states = new(Path.Combine(directory, name + ".states.tsv"), false, Utf8); events = new(File.Create(Path.Combine(directory, name + ".events.bin")), Utf8); events.Write("JNTTRC18"u8); events.Write(1u); }
        public void Record(MutableJointControllerSession session, MutableJointControllerStepResult result)
        {
            byte[] save = session.Save(), raw = EventBytes(result); states.Write(I(session.Tick) + "\t" + Hash(save) + "\t" + Convert.ToBase64String(save) + "\t" + Convert.ToBase64String(raw) + "\n");
            Check("S01-trace-current-result-tick", result.Ecs.Tick == session.Tick);
            events.Write(raw.Length); events.Write(raw); CurrentContacts(events, session.Physics.Contacts); CurrentAuthority(events, session);
        }
        public void Dispose() { states.Dispose(); events.Dispose(); }
    }
}
