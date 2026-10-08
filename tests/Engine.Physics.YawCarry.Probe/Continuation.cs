using System.Globalization;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.YawCarry.Probe;

internal static partial class Program
{
    // No Runtime, PID, allocation or timing enters the authoritative raw trace.
    private sealed class RawTrace : IDisposable
    {
        private readonly StreamWriter states;
        private readonly BinaryWriter events;
        internal RawTrace(string directory, string prefix)
        {
            string stem = prefix.Length == 0 ? "" : prefix + ".";
            states = new(Path.Combine(directory, stem + "states.tsv"), false, new UTF8Encoding(false));
            events = new(File.Create(Path.Combine(directory, stem + "events.bin")), new UTF8Encoding(false));
            events.Write("YAWTRACE1"u8); events.Write(1u);
        }
        internal void Record(YawBoxCarryWorld owner, YawBoxCarryStepResult result)
        {
            var world = owner.QueryWorld; byte[] saved = owner.Save(), query = world.Save();
            var state = owner.State;
            states.Write(I(owner.Tick)); states.Write('\t'); states.Write(Hash(saved)); states.Write('\t'); states.Write(Convert.ToBase64String(saved));
            states.Write('\t'); states.Write(Hash(query)); states.Write('\t'); states.Write(Convert.ToBase64String(query));
            states.Write('\t'); states.Write(I(state.GroundId) + "," + V(state.GroundNormal) + "," + Q(state.FloorOrientation)
                + "," + V(state.ActorPosition) + "," + V(state.Carry));
            states.Write('\t'); states.Write(owner.PendingTarget is { } pending ? Q(pending.Orientation) + "," + I(pending.DurationTicks) : "none");
            states.Write('\t'); states.Write(owner.Plan is { } plan ? Q(plan.Source) + "," + Q(plan.Target) + "," + I(plan.StartedTick) + "," + I(plan.DurationTicks) : "none");
            states.Write('\t'); states.Write(owner.SceneSha256); states.Write('\n');
            events.Write(owner.Tick); events.Write(result.Tick); State(result.State); Vector(owner.FloorCenter);
            Bounds(owner.ActorOrbitBounds); Bounds(owner.FloorOrbitBounds); events.Write(owner.SceneSha256);
            events.Write(world.Tick); events.Write(query.Length); events.Write(query);
            events.Write(world.Bodies.Length);
            foreach (var b in world.Bodies)
            {
                events.Write(b.State.Definition.Id); events.Write((uint)b.State.Definition.Shape); events.Write(b.State.Definition.MassRaw);
                Vector(b.State.Definition.Dimensions); Vector(b.State.Position); Quaternion(b.State.Orientation);
                Vector(b.State.Velocity); Vector(b.State.AngularMomentum); events.Write(b.IsStatic); events.Write(b.IsKinematic);
                events.Write(b.Geometry is null ? 0u : (uint)b.Geometry.ShapeKind);
            }
            Hits(result.SupportHits);
            var actor = world.Bodies.Single(b => b.State.Definition.Id == ActorId);
            var floor = world.Bodies.Single(b => b.State.Definition.Id == FloorId);
            var geometry = actor.Geometry ?? throw new InvalidOperationException("Missing actor geometry.");
            var bottom = state.ActorPosition - new PhysicsVector3(0, geometry.Dimensions.YRaw + geometry.Dimensions.XRaw, 0);
            Hits(world.Raycast(bottom, -PhysicsVector3.UnitY, owner.Settings.SkinRaw + 1, new(1, uint.MaxValue, ActorId, false)));
            Hits(world.Overlap(actor, new(1, uint.MaxValue, ActorId, false)));
            Hits(world.Overlap(floor, new(1, uint.MaxValue, FloorId, false)));
        }
        private void State(YawBoxCarryState state)
        { events.Write(state.GroundId); Vector(state.GroundNormal); Quaternion(state.FloorOrientation); Vector(state.ActorPosition); Vector(state.Carry); }
        private void Quaternion(PhysicsQuaternion q) { events.Write(q.XRaw); events.Write(q.YRaw); events.Write(q.ZRaw); events.Write(q.WRaw); }
        private void Vector(PhysicsVector3 v) { events.Write(v.XRaw); events.Write(v.YRaw); events.Write(v.ZRaw); }
        private void Bounds(PhysicsAabb bounds) { Vector(bounds.Min); Vector(bounds.Max); }
        private void Hits(RigidQueryHit[] hits)
        {
            events.Write(hits.Length);
            foreach (var h in hits)
            {
                events.Write(h.TargetId); events.Write(h.ChildId); events.Write(h.TriangleId); events.Write(h.SourceChildId); events.Write(h.FeatureId);
                events.Write(h.FractionRaw); events.Write(h.DistanceRaw); Vector(h.Point); Vector(h.Normal); events.Write(h.StartedInside); events.Write(h.ProximityBand);
            }
        }
        public void Dispose() { states.Dispose(); events.Dispose(); }
    }
    private static bool SameResult(YawBoxCarryStepResult first, YawBoxCarryStepResult second)
        => first.Tick == second.Tick && first.State == second.State && first.SupportHits.AsSpan().SequenceEqual(second.SupportHits);
    private static void ResumeProducer()
    {
        ProduceSuffix("pending", duration: 128, prelude: 0);
        ProduceSuffix("mid", duration: 192, prelude: 64);
    }
    private static void ProduceSuffix(string name, int duration, int prelude)
    {
        var owner = Owner("resume-" + name, anchor: new(S / 2 + 23, 0, -S / 4 - 37));
        owner.SetTarget(new(Quarter, duration));
        if (prelude != 0)
        {
            using var before = new RawTrace(output, "resume-" + name + "-prelude");
            for (int i = 0; i < prelude; i++) Advance("resume-" + name + "-prelude-" + i, owner, before);
        }
        Check("resume-" + name + "-snapshot-phase", name == "pending" ? owner.PendingTarget is not null && owner.Plan is null
            : owner.PendingTarget is null && owner.Plan is { } plan && owner.Tick - plan.StartedTick == prelude);
        string directory = Path.Combine(output, name); Directory.CreateDirectory(directory);
        byte[] snapshot = owner.Save(); File.WriteAllBytes(Path.Combine(directory, "pending.bin"), snapshot);
        var replay = YawBoxCarryWorld.Load(snapshot);
        Equal("resume-" + name + "-full-snapshot-canonical", snapshot, replay.Save());
        long start = owner.Tick; var watch = Stopwatch.StartNew(); bool statesEqual = true, resultsEqual = true;
        using (var expected = new RawTrace(directory, ""))
        using (var local = new RawTrace(output, "resume-" + name + "-local"))
        {
            for (int i = 0; i < 128; i++)
            {
                var result = Advance("resume-" + name + "-expected-" + i, owner, expected);
                var other = Advance("resume-" + name + "-local-" + i, replay, local);
                statesEqual &= owner.Save().AsSpan().SequenceEqual(replay.Save()); resultsEqual &= SameResult(result, other);
            }
        }
        watch.Stop(); byte[] final = owner.Save(); File.WriteAllBytes(Path.Combine(directory, "final.bin"), final);
        Check("resume-" + name + "-128tick-full-state", statesEqual && owner.Tick == start + 128 && replay.Tick == owner.Tick);
        Check("resume-" + name + "-full-support-results", resultsEqual);
        Check("resume-" + name + "-terminal-authored-endpoint-and-carry", owner.State.FloorOrientation == Quarter
            && owner.Plan is { } complete && owner.Tick == complete.StartedTick + complete.DurationTicks && owner.State.Carry != default);
        Equal("resume-" + name + "-local-all-states", File.ReadAllBytes(Path.Combine(directory, "states.tsv")),
            File.ReadAllBytes(Path.Combine(output, "resume-" + name + "-local.states.tsv")));
        Equal("resume-" + name + "-local-all-events", File.ReadAllBytes(Path.Combine(directory, "events.bin")),
            File.ReadAllBytes(Path.Combine(output, "resume-" + name + "-local.events.bin")));
        var receipt = new ContinuationReceipt(Environment.ProcessId, Runtime, "producer", start, owner.Tick, 128,
            Hash(snapshot), Hash(final), watch.Elapsed.TotalMilliseconds, null);
        File.WriteAllText(Path.Combine(directory, "producer.json"), JsonSerializer.Serialize(receipt, ProbeJson.Default.ContinuationReceipt), new UTF8Encoding(false));
    }
    private static void ResumeConsumer(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var producer = JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(directory, "producer.json")), ProbeJson.Default.ContinuationReceipt)
            ?? throw new InvalidDataException("Missing producer metadata.");
        byte[] snapshot = File.ReadAllBytes(path); var owner = YawBoxCarryWorld.Load(snapshot); long start = owner.Tick;
        Check("consumer-distinct-real-pid", producer.Pid != Environment.ProcessId && producer.Mode == "producer");
        Check("consumer-hash-bound-complete-input", producer.InputSha256 == Hash(snapshot) && producer.StartTick == start
            && producer.Ticks == 128 && producer.EndTick == start + 128);
        Equal("consumer-full-input-canonical", snapshot, owner.Save());
        Check("consumer-pending-or-mid-plan-restored", owner.PendingTarget is not null || owner.Plan is { } plan && start < plan.StartedTick + plan.DurationTicks);
        var watch = Stopwatch.StartNew();
        using (var raw = new RawTrace(output, "")) for (int i = 0; i < 128; i++) Advance("consumer-" + i, owner, raw);
        watch.Stop(); byte[] final = owner.Save(); File.WriteAllBytes(Path.Combine(output, "final.bin"), final);
        Check("consumer-128tick-suffix-completed", owner.Tick == producer.EndTick);
        Equal("consumer-all-state-query-save-bytes", File.ReadAllBytes(Path.Combine(directory, "states.tsv")), File.ReadAllBytes(Path.Combine(output, "states.tsv")));
        Equal("consumer-all-pose-and-query-event-bytes", File.ReadAllBytes(Path.Combine(directory, "events.bin")), File.ReadAllBytes(Path.Combine(output, "events.bin")));
        Equal("consumer-full-final-bytes", File.ReadAllBytes(Path.Combine(directory, "final.bin")), final);
        Check("consumer-final-hash-bound-to-producer", Hash(final) == producer.FinalSha256);
        var receipt = new ContinuationReceipt(Environment.ProcessId, Runtime, "consumer", start, owner.Tick, 128,
            Hash(snapshot), Hash(final), watch.Elapsed.TotalMilliseconds, producer.Pid);
        File.WriteAllText(Path.Combine(output, "consumer.json"), JsonSerializer.Serialize(receipt, ProbeJson.Default.ContinuationReceipt), new UTF8Encoding(false));
    }
}
