using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Physics;
using Engine.Physics.Session;

namespace Engine.Physics.MutableController.Probe;

internal static partial class Program
{
    private static MeshTopologyAddition FarMesh() => new(new(301, RigidStaticMesh.Cook([
        new(1, new(-S, 0, -S), new(-S, 0, S), new(S, 0, -S)),
        new(2, new(S, 0, -S), new(-S, 0, S), new(S, 0, S))], RigidMeshSidedness.FrontOnly), new(8 * S, 0, 0)));
    private static void Continuation(string output)
    {
        var s = PlatformFixture(system: true); s.QueueAdd(s.ControllerHandle, Score(0)); s.Step([ScoreSystem()]);
        s.QueueCreatePlane(new(Entity(300), "mixed-plane"), new(new(300, PhysicsVector3.UnitX, -8 * S)));
        s.QueueCreateMesh(new(Entity(301), "mixed-mesh"), FarMesh()); var definition = Definition(s, 1);
        s.QueueEditBody(s.ControllerHandle, definition, definition with { MassRaw = 2 * S }); s.QueueSet(s.ControllerHandle, Score(10));
        MoveFloor(s, S / 256); Input(s, new(0, 0, S / 256));
        Check("mixed-pending-complete", s.PendingCount == 4 && s.PendingInput is not null && s.PendingKinematicTargets.Length == 1);
        Produce(s, output, "mixed");
        s = StageFixture(); Input(s, new(S / 256, 0, 0));
        s.QueueCreatePlane(new(Entity(300), "stage-plane"), new(new(300, PhysicsVector3.UnitX, -8 * S)));
        Check("stage-pending-complete", s.StepTarget is not null && s.State.StepProgress is not null && s.PendingCount == 1 && s.PendingInput is not null);
        string stage = Path.Combine(output, "stage"); Directory.CreateDirectory(stage); Produce(s, stage, "stage");
    }
    private static void Produce(MutableControllerSession source, string output, string mode)
    {
        byte[] snapshot = source.Save(); long start = source.Tick; File.WriteAllBytes(Path.Combine(output, "pending.bin"), snapshot);
        var replay = MutableControllerSession.Load(snapshot); var (rows, events) = Continue128(source, mode); var (others, otherEvents) = Continue128(replay, mode);
        Check(mode + "-same-pid-128-full-states", rows.SequenceEqual(others));
        Check(mode + "-same-pid-128-all-events", events.AsSpan().SequenceEqual(otherEvents));
        Check(mode + "-same-pid-128-final", source.Save().AsSpan().SequenceEqual(replay.Save()));
        File.WriteAllText(Path.Combine(output, "states.tsv"), string.Join('\n', rows) + "\n", Utf8);
        File.WriteAllBytes(Path.Combine(output, "events.bin"), events); File.WriteAllBytes(Path.Combine(output, "final.bin"), source.Save());
        WritePid(Path.Combine(output, "producer.json"), mode, start, source.Tick, snapshot, source.Save());
    }
    private static (string[] Rows, byte[] Events) Continue128(MutableControllerSession s, string mode)
    {
        long start = s.Tick; var handle = s.ControllerHandle; var rows = new List<string>(); var results = new List<MutableControllerStepResult>();
        for (int i = 0; i < 128; i++)
        {
            if (mode == "mixed")
            {
                if (i != 0 && i % 16 == 0)
                {
                    foreach (uint id in new uint[] { 300, 301 })
                    { var owner = s.PhysicsBindings.Single(b => b.ColliderId == id).EntityId; s.QueueDestroyTerrain(s.Get(owner).Handle); }
                    s.QueueCreatePlane(new(Entity((uint)(10000 + i)), "continued-plane"), new(new(300, PhysicsVector3.UnitX, -8 * S)));
                    s.QueueCreateMesh(new(Entity((uint)(20000 + i)), "continued-mesh"), FarMesh());
                    var definition = Definition(s, 1); s.QueueEditBody(handle, definition, definition with { MassRaw = definition.MassRaw == S ? 2 * S : S });
                }
                if (i != 0) { MoveFloor(s, (i % 2 == 0 ? 1 : -1) * S / 256); Input(s, new(0, 0, (i % 2 == 0 ? 1 : -1) * S / 256), i % 32 == 0); }
            }
            else if (i != 0) Input(s, new(S / 256, 0, 0));
            var step = s.Step(mode == "mixed" ? [ScoreSystem()] : []); byte[] state = s.Save(); var eventBytes = EventBytes([step]);
            Check(mode + "-canonical-" + i, state.AsSpan().SequenceEqual(MutableControllerSession.Load(state).Save()));
            Check(mode + "-single-clock-owner-mirror-" + i, s.Tick == start + i + 1 && s.World.Tick == s.Tick && s.Physics.Tick == s.Tick
                && step.Ecs.Tick == s.Tick && s.ControllerHandle == handle && s.GetComponent(Entity(1), EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == Position(s).XRaw);
            Check(mode + "-pending-consumed-" + i, s.PendingCount == 0 && s.PendingInput is null && s.PendingKinematicTargets.Length == 0);
            rows.Add(s.Tick.ToString(CultureInfo.InvariantCulture) + "\t" + Convert.ToBase64String(state) + "\t" + Convert.ToBase64String(eventBytes)); results.Add(step);
        }
        if (mode == "mixed")
        {
            Check("mixed-final-floor-position-independent", s.Physics.Bodies.Single(b => b.State.Definition.Id == 100).State.Position == new PhysicsVector3(0, -S / 8, 0));
            Check("mixed-final-terrain-lifetimes-independent", s.GetColliderId(Entity(10112)) == 300 && s.GetColliderId(Entity(20112)) == 301 && s.Physics.Meshes.Single().Mesh.AssetHash == FarMesh().Mesh.Mesh.AssetHash);
            Check("mixed-final-rng-independent", s.World.RngCursor == 129 && s.GetComponent(Entity(1), ScoreId).Get(ScoreField).Raw >= 138);
        }
        else Check("stage-final-progress-completed-independent", s.State.StepProgress is null && s.State.Grounded && s.State.GroundId == 100 && Position(s).XRaw >= 5 * S / 8);
        return (rows.ToArray(), EventBytes(results));
    }
    private static void Resume128(string input, string output)
    {
        string directory = Path.GetDirectoryName(input)!; using var producer = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "producer.json")));
        int pid = producer.RootElement.GetProperty("pid").GetInt32(); string mode = producer.RootElement.GetProperty("mode").GetString()!;
        Check(mode + "-resume-distinct-real-pid", pid != Environment.ProcessId);
        byte[] snapshot = File.ReadAllBytes(input); var s = MutableControllerSession.Load(snapshot); long start = s.Tick;
        Check(mode + "-resume-owned-pending-canonical", snapshot.AsSpan().SequenceEqual(s.Save()) && s.PendingInput is not null && s.PendingCount > 0);
        var (rows, events) = Continue128(s, mode); string text = string.Join('\n', rows) + "\n";
        Check(mode + "-resume-128-complete-states", text == File.ReadAllText(Path.Combine(directory, "states.tsv"), Utf8));
        Check(mode + "-resume-128-complete-events", events.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory, "events.bin"))));
        Check(mode + "-resume-128-complete-final", s.Save().AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(directory, "final.bin"))));
        Check(mode + "-resume-real-tick-count", s.Tick == start + 128 && rows.Length == 128);
        File.WriteAllText(Path.Combine(output, "states.tsv"), text, Utf8); File.WriteAllBytes(Path.Combine(output, "events.bin"), events); File.WriteAllBytes(Path.Combine(output, "final.bin"), s.Save());
        WritePid(Path.Combine(output, "consumer.json"), mode, start, s.Tick, snapshot, s.Save(), pid);
    }
    private static byte[] EventBytes(IEnumerable<MutableControllerStepResult> source)
    {
        var results = source.ToArray(); using var stream = new MemoryStream(); using var w = new BinaryWriter(stream, Utf8, true);
        w.Write("MCTLEV15"u8); w.Write(1u); w.Write(results.Length);
        void Vector(PhysicsVector3 v) { w.Write(v.XRaw); w.Write(v.YRaw); w.Write(v.ZRaw); }
        void Trigger(TriggerEvent e) { w.Write(e.Tick); w.Write(e.Pair.ColliderA); w.Write(e.Pair.ColliderB); w.Write((uint)e.Kind); }
        void Owner(EntityId e, Engine.Simulation.EcsEntityHandle h) { w.Write(Encoding.ASCII.GetBytes(e.ToString())); w.Write(h.Index); w.Write(h.Generation); }
        foreach (var result in results)
        {
            var d = result.Controller.Dynamics; w.Write(result.Ecs.Tick); w.Write(result.TopologyChanged);
            w.Write(d.WarmContactCount); w.Write(d.ContinuousImpactCount); w.Write(d.DiscardedJointWarmStartCount); w.Write(d.DiscardedContactWarmStartCount); w.Write(d.Events.Length);
            foreach (var e in d.Events)
            {
                w.Write(e.Substep); var c = e.Contact; w.Write(c.BodyA); w.Write(c.BodyB); w.Write(c.FeatureId); Vector(c.Point); Vector(c.Normal);
                w.Write(c.PenetrationRaw); w.Write(c.ChildA); w.Write(c.ChildB); w.Write(e.NormalImpulseRaw); Vector(e.TangentImpulse); w.Write(e.Continuous); w.Write(e.ProximityBand);
            }
            w.Write(d.TriggerEvents.Length); foreach (var e in d.TriggerEvents) Trigger(e);
            w.Write(result.TopologyEvents.Length); foreach (var e in result.TopologyEvents) { Trigger(e.Physics); Owner(e.EntityA, e.HandleA); Owner(e.EntityB, e.HandleB); }
            w.Write(result.Controller.Hits.Length);
            foreach (var h in result.Controller.Hits)
            { w.Write(h.TargetId); w.Write(h.ChildId); w.Write(h.TriangleId); w.Write(h.SourceChildId); w.Write(h.FeatureId); w.Write(h.FractionRaw); w.Write(h.DistanceRaw); Vector(h.Point); Vector(h.Normal); w.Write(h.StartedInside); w.Write(h.ProximityBand); }
        }
        w.Flush(); return stream.ToArray();
    }
    private static void WritePid(string path, string mode, long start, long end, byte[] input, byte[] final, int? producer = null)
    {
        using var stream = new MemoryStream(); using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject(); w.WriteNumber("pid", Environment.ProcessId); w.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT");
            w.WriteString("mode", mode); if (producer is { } p) w.WriteNumber("producerPid", p); w.WriteNumber("startTick", start); w.WriteNumber("endTick", end); w.WriteNumber("ticks", 128);
            w.WriteString("inputSha256", Hash(input)); w.WriteString("finalSha256", Hash(final)); w.WriteEndObject();
        }
        File.WriteAllBytes(path, stream.ToArray());
    }
}
