using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.MutableController.Probe;

internal static partial class Program
{
    private const long S = Fix64.Scale, Skin = S / 4096;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static readonly List<string> Cases = [];
    private static readonly ComponentId ScoreId = ComponentId.Parse("7a100000-0000-4000-8000-000000000001");
    private static readonly FieldId ScoreField = FieldId.Parse("7a110000-0000-4000-8000-000000000001");
    private const string SystemName = "mutable-controller-score";

    public static int Main(string[] args)
    {
        string? output = null, resume = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--resume" && i + 1 < args.Length) resume = Path.GetFullPath(args[++i]);
            else throw new ArgumentException("Expected --output <new> [--resume <pending>].");
        }
        if (output is null || Path.Exists(output)) throw new ArgumentException("Fresh output required.");
        Directory.CreateDirectory(output); string? failure = null;
        try
        {
            if (resume is null)
            {
                GroundLifetimeChecks(); DefinitionChecks(); StageChecks(); CarryChecks(); TriggerChecks(); FailureChecks(); SnapshotChecks(); LegacyChecks();
                Continuation(output);
            }
            else Resume128(resume, output);
        }
        catch (Exception e) { failure = e.ToString(); }
        string payload = string.Join('\n', Checks.Select(c => c.Name + "\t" + (c.Passed ? "passed" : "failed"))) + "\n";
        File.WriteAllText(Path.Combine(output, "checks.tsv"), payload, Utf8);
        if (resume is null) File.WriteAllText(Path.Combine(output, "cases.tsv"), string.Join('\n', Cases) + "\n", Utf8);
        using var stream = File.Create(Path.Combine(output, "report.json")); using var json = new Utf8JsonWriter(stream, new() { Indented = true });
        json.WriteStartObject(); json.WriteNumber("schemaVersion", 1); json.WriteString("status", failure is null ? "passed" : "failed");
        json.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT"); json.WriteNumber("processId", Environment.ProcessId);
        json.WriteString("contract", MutableControllerSession.ContractId); json.WriteNumber("checks", Checks.Count);
        json.WriteString("payloadSha256", Hash(Utf8.GetBytes(payload))); json.WriteString("failure", failure);
        json.WriteString("scope", "Mutable Controller Session CPU; exact owned state/event/save; no Lab/Game/Console/GPU/performance/other Target acceptance");
        json.WriteStartArray("results"); foreach (var c in Checks) { json.WriteStartObject(); json.WriteString("name", c.Name); json.WriteBoolean("passed", c.Passed); json.WriteEndObject(); }
        json.WriteEndArray(); json.WriteEndObject(); json.Flush();
        Console.WriteLine(failure ?? ("Mutable controller passed: " + Checks.Count)); return failure is null ? 0 : 1;
    }
    private static void Check(string name, bool value)
    { Checks.Add((name, value)); if (!value) throw new InvalidOperationException("Check failed: " + name); }
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static EntityId Entity(uint value) => EntityId.Parse("7a000000-0000-4000-8000-" + value.ToString("x12", CultureInfo.InvariantCulture));
    private static ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position, bool isStatic = true)
        => RigidShapeMassProperties.CreateBody(id, S, geometry, position, isStatic: isStatic);
    private static ContactBody Actor => Body(1, RigidGeometry.Capsule(S / 8, S / 4), new(0, 3 * S / 8 + Skin, 0));
    private static EcsComponent Score(long value) => new(ScoreId, [new(ScoreField, EcsValue.FromInt64(value))]);
    private static MutableControllerSession Fixture(bool plane = true, ContactBody[]? terrain = null,
        uint[]? kinematic = null, bool system = false, PhysicsVector3? position = null, RigidStaticMeshCollider[]? meshes = null)
    {
        var actor = position is { } p ? Actor with { State = Actor.State with { Position = p } } : Actor;
        var world = new RigidDynamicsWorld([actor, .. terrain ?? []], plane ? [new(200, PhysicsVector3.UnitY, 0)] : [],
            kinematicBodies: [1, .. kinematic ?? []], meshes: meshes);
        var ids = world.Bodies.Select(b => b.State.Definition.Id).Concat(world.Planes.Select(p => p.Id)).Concat(world.Meshes.Select(m => m.Id));
        var schema = new EcsComponentSchema(ScoreId, "controller-score", 1, [new(ScoreField, "score", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, long.MaxValue)]);
        return new(world, ids.Select(id => new PhysicsEntityBinding(Entity(id), id)), Entity(1), new(1), [schema], seed: 41,
            systems: system ? [new(SystemName, reads: [EcsPhysicsSession.PoseComponentId, ScoreId], writes: [ScoreId], usesRandom: true)] : []);
    }
    private static EcsEntityHandle Handle(MutableControllerSession session, uint entity)
    { if (!session.TryGetHandle(Entity(entity), out var h)) throw new InvalidOperationException("Missing entity " + entity); return h; }
    private static PhysicsVector3 Position(MutableControllerSession session) => session.Physics.Bodies.Single(b => b.State.Definition.Id == 1).State.Position;
    private static RigidPrimitiveDefinition Definition(MutableControllerSession session, uint id)
    { var b = session.Physics.Bodies.Single(b => b.State.Definition.Id == id); return new(b.Geometry!.ShapeKind, b.Geometry.Dimensions, b.State.Definition.MassRaw); }
    private static void Input(MutableControllerSession s, PhysicsVector3 translation = default, bool jump = false)
        => s.SetInput(s.ControllerHandle, new(translation, jump));
    private static void Record(string label, MutableControllerSession s)
    { byte[] bytes = s.Save(); Cases.Add(label + "\t" + Convert.ToBase64String(bytes)); Check(label + "-canonical", bytes.AsSpan().SequenceEqual(MutableControllerSession.Load(bytes).Save())); }
    private static void Reject(string label, MutableControllerSession s, Action action, string? expected = null)
    {
        byte[] held = s.Save(); string? code = null;
        try { action(); } catch (EcsException e) { code = e.Code; } catch (RigidBodyException e) { code = e.Code; }
        Check(label + "-refused", code is not null && (expected is null || code == expected));
        Check(label + "-all-held", held.AsSpan().SequenceEqual(s.Save())); Cases.Add(label + "\t" + Convert.ToBase64String(held));
    }
    private static void GroundLifetimeChecks()
    {
        var s = Fixture(); var old = s.Ground!.Value; var start = Position(s);
        Check("ground-initial-independent-plane", s.State.Grounded && old.Entity == Entity(200) && old.Handle == Handle(s, 200) && old.ColliderId == 200 && old.Kind == PhysicsEntityColliderKind.Plane);
        s.QueueDestroyTerrain(old.Handle); Input(s); var result = s.Step();
        Check("ground-deletion-falls-once", result.TopologyChanged && !s.State.Grounded && s.Ground is null && s.Tick == 1 && Position(s).YRaw == start.YRaw - S / 512 && s.State.VerticalSpeedRaw == -S / 8);
        Record("ground-deleted", s);
        s = Fixture(); old = s.Ground!.Value;
        s.QueueDestroyTerrain(old.Handle); s.QueueCreatePlane(new(Entity(201), "replacement"), new(new(200, PhysicsVector3.UnitY, 0))); Input(s); result = s.Step();
        Check("same-definition-new-uuid-lifetime-reprobe", result.TopologyChanged && s.State.Grounded && s.Ground!.Value.Entity == Entity(201)
            && s.Ground.Value.Handle != old.Handle && s.Ground.Value.ColliderId == old.ColliderId && s.Ground.Value.DefinitionSha256 == old.DefinitionSha256);
        Reject("old-ground-fullhandle", s, () => s.QueueDestroyTerrain(old.Handle)); Record("ground-replaced", s);
        var current = s.Ground!.Value; s.QueueDestroyTerrain(current.Handle); s.Step();
        s.QueueCreatePlane(new(Entity(201), "same-uuid-new-lifetime"), new(new(200, PhysicsVector3.UnitY, -S))); s.Step();
        Check("same-uuid-recreated-fullhandle", s.TryGetHandle(Entity(201), out var replacement) && replacement != current.Handle && !s.State.Grounded);
        Reject("old-same-uuid-fullhandle", s, () => s.QueueDestroyTerrain(current.Handle));
        s = Fixture(false, meshes: [FarMesh().Mesh with { Position = default }]);
        Check("mesh-ground-owned-cook", s.State.Grounded && s.Ground!.Value.Kind == PhysicsEntityColliderKind.Mesh && s.Ground.Value.Entity == Entity(301));
        s.QueueDestroyTerrain(Handle(s, 301)); s.Step(); Check("mesh-ground-deletion-falls", !s.State.Grounded && s.Ground is null && s.State.VerticalSpeedRaw == -S / 8); Record("mesh-ground-deleted", s);
    }
    private static void DefinitionChecks()
    {
        var floor = Body(100, RigidGeometry.Box(new(4 * S, S / 4, 4 * S)), new(0, -S / 4, 0));
        var s = Fixture(plane: false, terrain: [floor]); var old = s.Ground!.Value;
        var definition = Definition(s, 100); s.QueueEditBody(Handle(s, 100), definition, definition with { MassRaw = 2 * S }); var result = s.Step();
        Check("support-mass-reprobe-owner-held-new-hash", result.TopologyChanged && s.Ground!.Value.Handle == old.Handle && s.Ground.Value.DefinitionSha256 != old.DefinitionSha256 && s.State.Grounded);
        definition = Definition(s, 100); s.QueueEditBody(Handle(s, 100), definition, definition with { Dimensions = new(4 * S, S / 8, 4 * S) }); result = s.Step();
        Check("support-lower-than-snap-becomes-air", result.TopologyChanged && !s.State.Grounded && s.Ground is null && s.State.VerticalSpeedRaw == -S / 8); Record("support-edited", s);
        s = Fixture(); definition = Definition(s, 1); s.QueueEditBody(s.ControllerHandle, definition, definition with { Dimensions = new(S / 8, S / 8, 0), MassRaw = 2 * S }); result = s.Step();
        Check("capsule-shrink-preserves-lifetime-and-falls", result.TopologyChanged && s.ControllerHandle == Handle(s, 1) && !s.State.Grounded && Definition(s, 1).MassRaw == 2 * S); Record("capsule-shrink", s);
        s = Fixture(); definition = Definition(s, 1); s.QueueEditBody(s.ControllerHandle, definition, definition with { Dimensions = new(S / 4, S / 4, 0) }); Input(s, jump: true);
        Reject("capsule-grow-overlap-full-pending-held", s, () => s.Step(), "CONTROLLER_INITIAL_OVERLAP");
        s.ClearCommands(); Check("clear-only-fifo-keeps-input", s.PendingCount == 0 && s.PendingInput!.Value.Jump);
        Reject("actor-kind-change", s, () => s.QueueEditBody(s.ControllerHandle, definition, new(RigidGeometryKind.Sphere, new(S / 8, 0, 0), S)));
        Reject("actor-delete", s, () => s.QueueDestroy(s.ControllerHandle));
        Reject("dynamic-body-profile", s, () => s.QueueCreateBody(new(Entity(300), "dynamic"), new(Body(300, RigidGeometry.Sphere(S / 8), new(4 * S, S, 0), false))));
        Reject("foreign-actor-input", s, () => s.SetInput(Handle(s, 200), new(default)));
        Reject("external-actor-target", s, () => s.SetKinematicTargets([new(Entity(1), s.ControllerHandle, Position(s), PhysicsQuaternion.Identity)]));
    }
}
