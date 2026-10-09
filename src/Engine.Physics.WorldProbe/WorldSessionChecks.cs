#if WORLD_SESSION_CHECKS
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Jobs;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.WorldProbe;

// CoreCLR-only five-engine-project closure. This is MutableRigidSession's
// actual physics.StepJobs + ECS.StepJobs transaction, not the Controller bridge.
internal static class WorldSessionChecks
{
    private static EntityId Entity(uint id) => EntityId.Parse($"a7130000-0000-4000-8000-{id:x12}");
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static EcsSystemInvocation[] Good() => [new("rng", context => _ = context.NextRandomUInt32()), new("drain", _ => { })];

    internal static void Verify(Utf8JsonWriter writer)
    {
        var world = Program.Fixture("dense64");
        var bindings = world.Bodies.Select(body => new PhysicsEntityBinding(Entity(body.State.Definition.Id), body.State.Definition.Id))
            .Concat(world.Planes.Select(plane => new PhysicsEntityBinding(Entity(plane.Id), plane.Id))).ToArray();
        var session = new MutableRigidSession(world, bindings, seed: 0x713ec5,
            systems: [new("rng", usesRandom: true), new("drain")]);
        session.QueueCreate(new(Entity(2_000_000), "stage13-pending-note"));
        byte[] pending = session.Save(); ulong cursor = session.World.RngCursor; int drains = 0;
        using var scheduler = new JobScheduler(4); string? failure = null;
        try
        {
            session.StepChangesJobs(scheduler, systems: [new("rng", context =>
            { _ = context.NextRandomUInt32(); throw new InvalidOperationException("stage13-late-ecs"); }),
                new("drain", _ => Interlocked.Increment(ref drains))]);
        }
        catch (Exception error)
        {
            while (error is JobExecutionException && error.InnerException is not null) error = error.InnerException;
            failure = error.Message;
        }
        var checks = new List<string>();
        void Check(bool condition, string name)
        { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
        Check(failure == "stage13-late-ecs" && drains == 1 && session.Tick == 0 && session.PendingCount == 1
            && session.World.RngCursor == cursor && pending.AsSpan().SequenceEqual(session.Save()), "late-ecs-drained-full-physics-ecs-fifo-rng-held");
        var reference = MutableRigidSession.Load(pending); var expected = reference.StepChanges(systems: Good());
        var actual = session.StepChangesJobs(scheduler, systems: Good());
        Check(reference.Save().AsSpan().SequenceEqual(session.Save()) && ResultHash(expected) == ResultHash(actual)
            && session.PendingCount == 0 && session.World.RngCursor == cursor + 1, "retry-actual-physics-jobs4-full-save-compact-delta-and-events");
        byte[] midpoint = session.Save(); var resume = MutableRigidSession.Load(midpoint);
        var second = session.StepChanges(systems: Good()); var resumed = resume.StepChangesJobs(scheduler, systems: Good());
        Check(session.Save().AsSpan().SequenceEqual(resume.Save()) && ResultHash(second) == ResultHash(resumed), "midpoint-load-one-tick-jobs4-suffix-full-save-and-events");
        writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartObject("authorityHashes"); writer.WriteString("pending", Hash(pending)); writer.WriteString("retry-save", Hash(midpoint));
        writer.WriteString("retry-result", ResultHash(actual)); writer.WriteString("suffix-save", Hash(session.Save())); writer.WriteString("suffix-result", ResultHash(second));
        writer.WriteString("failure", failure); writer.WriteEndObject();
        writer.WriteString("scope", "CoreCLR only: actual MutableRigidSession.StepChangesJobs uses physics.StepJobs before mirrored ECS jobs. Connected64 GeometryBox/Plane1096 contacts plus one queued Entity. Late ECS RNG callback failure drains its same-wave peer, keeps full accepted physics/ECS/pending/RNG, then jobs4 retry and one midpoint-Load suffix match serial full snapshots, compact Entity/component changes and all events. Generic ECS storage/SoA was not changed. No Sample/Game/host, private reflection, long trace, or NativeAOT Session closure.");
    }

    internal static string ResultHash(MutableRigidStepChangesResult result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        void Handle(EcsEntityHandle handle) { writer.Write(handle.Index); writer.Write(handle.Generation); }
        void Component(EcsComponent component)
        {
            writer.Write(component.ComponentId.ToString()); var fields = component.Fields; writer.Write(fields.Length);
            foreach (var field in fields)
            {
                writer.Write(field.FieldId.ToString()); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw); writer.Write(field.Value.Text ?? "");
                writer.Write(field.Value.Reference is { }); if (field.Value.Reference is { } target) writer.Write(target.ToString());
            }
        }
        byte[] dynamics = Program.Events(result.Dynamics); writer.Write(dynamics.Length); writer.Write(dynamics);
        writer.Write(result.TopologyEvents.Length);
        foreach (var topology in result.TopologyEvents)
        {
            writer.Write(topology.Physics.Tick); writer.Write(topology.Physics.Pair.ColliderA); writer.Write(topology.Physics.Pair.ColliderB); writer.Write((uint)topology.Physics.Kind);
            writer.Write(topology.EntityA.ToString()); Handle(topology.HandleA); writer.Write(topology.EntityB.ToString()); Handle(topology.HandleB);
        }
        writer.Write(result.Ecs.Tick); writer.Write(result.Ecs.CreatedEntities.Length);
        foreach (var entity in result.Ecs.CreatedEntities)
        { writer.Write(entity.Id.ToString()); writer.Write(entity.Name); Handle(entity.Handle); writer.Write(entity.Components.Length); foreach (var component in entity.Components) Component(component); }
        writer.Write(result.Ecs.DestroyedEntities.Length);
        foreach (var entity in result.Ecs.DestroyedEntities) { writer.Write(entity.EntityId.ToString()); Handle(entity.Handle); }
        writer.Write(result.Ecs.ComponentChanges.Length);
        foreach (var change in result.Ecs.ComponentChanges)
        { writer.Write(change.EntityId.ToString()); Handle(change.Handle); writer.Write(change.ComponentId.ToString()); writer.Write(change.Component is not null); if (change.Component is { } component) Component(component); }
        writer.Flush(); return Hash(stream.ToArray());
    }
}
#endif
