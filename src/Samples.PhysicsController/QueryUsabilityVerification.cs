using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class QueryUsabilityVerification
{
    private const long S = Fix64.Scale;
    private static readonly List<string> checks = [];
    private static Fix64 F(long raw) => Fix64.FromRaw(raw);
    private static EntityId E(uint id) => ControllerScene.Entity(id);
    private static ContactBody Sphere(uint id, long x, bool isStatic = true)
        => RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Sphere(S / 4), new(x, 0, 0), isStatic: isStatic);
    private static void Check(bool condition, string name)
    { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
    private static bool Refused(Action action)
    { try { action(); return false; } catch (Exception e) when (e is RigidBodyException or EcsException or DevelopmentException or ArgumentException) { return true; } }
    private static void Step(PhysicsControllerGame game)
        => game.Execute(new("step", []), (score, delta) => checked(score + delta));
    public static int Run(string[] args)
    {
        string output = args.SkipWhile(a => a != "--output").Skip(1).First();
        if (Path.Exists(output)) throw new ArgumentException("new output required");
        Directory.CreateDirectory(output); string? failure = null;
        try { Numeric(); Shapes(); EntityOwner(); Game(output); }
        catch (Exception e) { failure = e.ToString(); }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("checks", checks.Count);
            writer.WriteStartArray("results"); foreach (var name in checks) writer.WriteStringValue(name); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteString("scope", "Targeted Windows CoreCLR Query convenience, geometry equality, source lifetimes, current owner, committed read and unchanged saves. No GPU or full old matrix.");
            writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray());
        Console.WriteLine($"Query usability: {checks.Count} checks; {failure ?? "passed"}"); return failure is null ? 0 : 1;
    }
    private static void Numeric()
    {
        var world = new RigidDynamicsWorld([Sphere(7, 4*S), Sphere(3, 2*S), Sphere(2, 2*S)],
            collision: new([new(3, 2, 1, true)], [new(2, 7)]));
        var before = world.Save(); var q = world.Queries;
        var all = q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S));
        Check(all.Select(h => h.TargetId).SequenceEqual(new uint[] { 2, 3, 7 }) && all[0].Distance.Raw == 7*S/4
            && all[0].Fraction.Raw == 7*S/32 && all[0].Point == new PhysicsVector3(7*S/4, 0, 0)
            && all[0].Normal == -PhysicsVector3.UnitX, "analytic-ray-distance-normal-fraction-id-tie");
        Check(q.TryRaycast(default, new(3*S, 0, 0), F(8*S), out var nearest) && nearest == all[0]
            && q.AnyRaycast(default, PhysicsVector3.UnitX, F(8*S)), "nearest-and-any-normalized-direction");
        Check(!q.TryRaycast(default, -PhysicsVector3.UnitX, F(S), out var absent) && absent == default
            && !q.AnyRaycast(default, -PhysicsVector3.UnitX, F(S)), "empty-nearest-clears-out-hit");
        Check(q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), RigidQueryFilter.Solid()).Select(h => h.TargetId).SequenceEqual(new uint[] { 2, 7 })
            && q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), RigidQueryFilter.IncludingTriggers(mask: 2)).Single().TargetId == 3,
            "solid-trigger-and-mutual-layer-mask-filter");
        Check(q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), RigidQueryFilter.Excluding(2, includeTriggers: true)).Single().TargetId == 3,
            "source-self-and-disabled-pair-exclusion");
        var sentinel = all[2]; var buffer = new[] { sentinel }; var counts = q.WriteRaycast(default, PhysicsVector3.UnitX, F(8*S), buffer);
        Check(counts.TotalCount == 3 && counts.WrittenCount == 1 && counts.Overflow && buffer[0] == all[0], "bounded-buffer-ordered-prefix-explicit-overflow");
        counts = q.WriteRaycast(default, PhysicsVector3.UnitX, F(8*S), Span<RigidQueryHit>.Empty);
        Check(counts.TotalCount == 3 && counts.WrittenCount == 0 && counts.Overflow, "zero-capacity-still-reports-complete-count");
        var tail = new[] { sentinel, sentinel, sentinel, sentinel };
        counts = q.WriteRaycast(default, PhysicsVector3.UnitX, F(8*S), tail);
        Check(counts.TotalCount == 3 && !counts.Overflow && tail[3] == sentinel, "buffer-tail-untouched");
        buffer[0] = sentinel;
        Check(Refused(() => q.WriteRaycast(default, default, F(S), buffer)) && buffer[0] == sentinel
            && Refused(() => q.RaycastAll(default, PhysicsVector3.UnitX, F(65*S)))
            && Refused(() => q.AnyRaycast(default, -PhysicsVector3.UnitX, F(S), new(0, uint.MaxValue)))
            && Refused(() => RigidQueryFilter.Solid(3)) && Refused(() => RigidQueryFilter.Excluding(0)),
            "invalid-input-empty-query-and-buffer-atomic-refusal");
        Check(all.SequenceEqual(world.Raycast(default, PhysicsVector3.UnitX, 8*S)) && before.AsSpan().SequenceEqual(world.Save()), "legacy-query-and-complete-world-bytes-unchanged");
        var initial = q.RaycastAll(new(2*S, 0, 0), PhysicsVector3.UnitX, F(0));
        Check(initial.Length == 2 && initial.All(h => h.StartedInside && h.Normal == default && h.Distance.Raw == 0), "inside-zero-length-ray-semantics-retained");
    }
    private static void Shapes()
    {
        var target = Sphere(2, 2*S); var world = new RigidDynamicsWorld([target]); var q = world.Queries;
        var shape = RigidQueryShape.Sphere(new(2*S, 0, 0), F(S/4));
        var overlaps = q.OverlapAll(shape);
        Check(q.CheckOverlap(shape) && overlaps.Single().StartedInside && overlaps[0].Point == default && overlaps[0].Normal == default
            && overlaps.SequenceEqual(world.Overlap(Sphere(20, 2*S))), "sphere-overlap-exact-no-surface-witness");
        var box = RigidQueryShape.Box(new(2*S, 0, 0), new(S/4, S/8, S/8), new(0, 0, S, 0));
        var capsule = RigidQueryShape.Capsule(new(2*S, 0, 0), F(S/8), F(S/4));
        Check(q.CheckOverlap(box) && q.CheckOverlap(capsule) && capsule.Dimensions == new PhysicsVector3(S/8, S/4, 0), "box-orientation-and-capsule-half-centerline-factories");
        var meaninglessResponse = target with { IsStatic = false, State = target.State with
            { Definition = target.State.Definition with { Id = 0, MassRaw = long.MinValue }, Velocity = new(long.MaxValue, 0, 0), AngularMomentum = new(0, long.MaxValue, 0) } };
        var kinematic = RigidShapeMassProperties.CreateKinematicBody(20, S, RigidGeometry.Sphere(S/4), new(2*S, 0, 0));
        Check(q.OverlapAll(RigidQueryShape.FromBody(meaninglessResponse)).SequenceEqual(overlaps)
            && q.OverlapAll(RigidQueryShape.FromBody(kinematic)).SequenceEqual(overlaps), "frombody-ignores-identity-mass-motion-response");
        var compound = RigidGeometry.Compound([new(4, RigidGeometry.Sphere(S/8), new(-S/4, 0, 0), PhysicsQuaternion.Identity, S),
            new(8, RigidGeometry.Sphere(S/8), new(S/4, 0, 0), PhysicsQuaternion.Identity, S)]);
        var compoundBody = RigidShapeMassProperties.CreateBody(20, S, compound, new(2*S, 0, 0), isStatic: true);
        Check(q.OverlapAll(RigidQueryShape.FromBody(compoundBody)).Select(h => h.SourceChildId).SequenceEqual(new uint[] { 4, 8 }), "frombody-compound-leaf-identities-preserved");
        Check(Refused(() => RigidQueryShape.Sphere(default, F(S/16))) && Refused(() => RigidQueryShape.Capsule(default, F(S/8), F(-1)))
            && Refused(() => RigidQueryShape.Box(default, new(5*S, S/4, S/4)))
            && Refused(() => RigidQueryShape.Box(default, new(S/4, S/4, S/4), default(PhysicsQuaternion)))
            && Refused(() => RigidQueryShape.Sphere(new(1025*S, 0, 0), F(S/4))), "shape-dimensions-pose-explicit-refusal");
        var castWorld = new RigidDynamicsWorld([Sphere(2, 9*S/16)]); var start = RigidQueryShape.Sphere(default, F(S/4));
        var delta = new PhysicsVector3(S/8, 0, 0); var hits = castWorld.Queries.ShapeCastAll(start, delta);
        Check(hits.Length == 1 && hits[0].ProximityBand && hits[0].FractionRaw > 0 && hits[0].FractionRaw <= S
            && castWorld.Queries.TryShapeCast(start, delta, out var first) && first == hits[0]
            && castWorld.Queries.AnyShapeCast(start, delta)
            && hits.SequenceEqual(castWorld.ShapeCast(Sphere(20, 0), delta)), "short-cast-nearest-any-and-legacy-proximity-equality");
        var castBuffer = new[] { hits[0] };
        Check(Refused(() => castWorld.Queries.WriteShapeCast(start, new(S/8+1, 0, 0), castBuffer)) && castBuffer[0] == hits[0], "cast-limit-not-silently-extended-buffer-unchanged");
        var mesh = RigidStaticMesh.Cook([new(13, new(0, -2*S, -2*S), new(0, 2*S, -2*S), new(0, 0, 2*S))], RigidMeshSidedness.TwoSided);
        var surfaces = new RigidDynamicsWorld([Sphere(1, 8*S)], [new(100, PhysicsVector3.UnitY, 0)], meshes: [new(200, mesh, new(3*S, 0, 0))]);
        Check(surfaces.Queries.RaycastAll(new(0, S/2, 0), PhysicsVector3.UnitX, F(4*S)).Single().TriangleId == 13
            && surfaces.Queries.TryRaycast(new(0, S, 0), -PhysicsVector3.UnitY, F(2*S), out var plane) && plane.TargetId == 100,
            "finite-mesh-triangle-and-plane-results");
    }
    private static void EntityOwner()
    {
        var world = new RigidDynamicsWorld([Sphere(1, 0, false), Sphere(2, 2*S)], [new(100, PhysicsVector3.UnitY, -2*S)],
            meshes: [new(200, RigidStaticMesh.Cook([new(1, new(0, -S, -S), new(0, S, -S), new(0, 0, S))]), new(6*S, 0, 0))]);
        var session = new MutableRigidSession(world, ControllerScene.Bindings(world), authoringTopology: true);
        var q = session.PhysicsQueries; var source = q.Excluding(E(1)); var owner = q.Owner(E(2));
        var hit = q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source).First();
        Check(hit.Entity == E(2) && hit.Handle == owner.Handle && hit.TargetId == 2 && hit.Tick == 0 && q.IsSameLifetime(hit.Owner), "entity-hit-uuid-fullhandle-current-binding");
        Check(q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source).Last().Entity == E(200)
            && q.TryRaycast(new(0, -S, 0), -PhysicsVector3.UnitY, F(2*S), out var terrain, source) && terrain.Entity == E(100), "body-plane-mesh-entity-owner-mapping");
        var wrongSource = new EntityQueryFilter(Source: owner with { Handle = owner.Handle with { Generation = owner.Handle.Generation + 1 } });
        var before = session.Save(); var buffer = new[] { hit };
        Check(Refused(() => q.WriteRaycast(default, PhysicsVector3.UnitX, F(8*S), buffer, wrongSource)) && buffer[0] == hit
            && Refused(() => q.AnyRaycast(default, -PhysicsVector3.UnitX, F(S), new(new(1, uint.MaxValue, 2))))
            && before.AsSpan().SequenceEqual(session.Save()), "stale-source-and-raw-source-refused-before-query-no-state-change");
        session.QueueDestroy(owner.Handle); var pending = session.Save();
        Check(q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source).First().Owner == owner && pending.AsSpan().SequenceEqual(session.Save()), "pending-destroy-not-applied-by-read");
        session.Step();
        Check(q.Tick == 1 && !q.IsSameLifetime(owner) && q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source).All(h => h.TargetId != 2), "kept-facade-follows-topology-commit");
        session.QueueCreateBody(new(E(2), "reused"), new(Sphere(2, 4*S))); session.Step(); var newer = q.Owner(E(2));
        Check(newer.Handle != owner.Handle && !q.IsSameLifetime(owner)
            && Refused(() => q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), new(Source: owner))), "reused-id-and-uuid-do-not-revive-old-source-token");
        var stable = session.Save();
        var actual = q.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source);
        var roundtrip = MutableRigidSession.Load(stable).PhysicsQueries.RaycastAll(default, PhysicsVector3.UnitX, F(8*S), source);
        Check(actual.SequenceEqual(roundtrip) && stable.AsSpan().SequenceEqual(session.Save()), "query-save-load-and-owned-result-values");
        var write = q.WriteOverlap(RigidQueryShape.Sphere(new(4*S, 0, 0), F(S/4)), Span<EntityQueryHit>.Empty, source);
        Check(write.TotalCount == 1 && write.WrittenCount == 0 && write.Overflow, "entity-overlap-buffer-explicit-count");
    }
    private static void Game(string output)
    {
        foreach (var profile in new[] { PhysicsControllerProfile.Dynamic16, PhysicsControllerProfile.Joint18, PhysicsControllerProfile.Locomotion23,
            PhysicsControllerProfile.Integrated24, PhysicsControllerProfile.Route25, PhysicsControllerProfile.Coupled26,
            PhysicsControllerProfile.Material27, PhysicsControllerProfile.Joint28 })
        {
            var game = new PhysicsControllerGame(profile, editableScene: true); var q = game.PhysicsQueries;
            var before = game.Save(); var filter = q.Excluding(E(game.ActorId), RigidQueryFilter.Solid());
            _ = q.RaycastAll(new(0, S, 0), -PhysicsVector3.UnitY, F(2*S), filter);
            Check(before.AsSpan().SequenceEqual(game.Save()) && game.SupportsEntityQueries, "game-query-read-save-unchanged-" + profile);
            game.Execute(new("right", []), (s, d) => checked(s+d)); Step(game);
            Check(q.Tick == game.Tick && q.Owner(E(game.ActorId)) == game.PhysicsQueries.Owner(E(game.ActorId))
                && q.RaycastAll(new(0, S, 0), -PhysicsVector3.UnitY, F(2*S), filter).All(h => h.Tick == game.Tick), "game-held-view-follows-owner-replacement-" + profile);
            var pending = game.Save(); var restored = PhysicsControllerGame.FromSave(pending);
            Check(q.RaycastAll(new(0, S, 0), -PhysicsVector3.UnitY, F(2*S), filter)
                .SequenceEqual(restored.PhysicsQueries.RaycastAll(new(0, S, 0), -PhysicsVector3.UnitY, F(2*S), filter))
                && pending.AsSpan().SequenceEqual(game.Save()), "game-query-fullsave-reopened-owner-" + profile);
            if (profile == PhysicsControllerProfile.Joint28)
            {
                using var inspect = JsonDocument.Parse(game.StateInspectJson());
                Check(inspect.RootElement.GetProperty("queries").GetProperty("entityOwners").GetBoolean()
                    && inspect.RootElement.GetProperty("queries").GetProperty("maximumCastComponentRaw").GetInt64() == S/8,
                    "inspect-discovers-query-collectors-shapes-limits");
                File.WriteAllBytes(Path.Combine(output, "query.game"), pending);
                File.WriteAllText(Path.Combine(output, "game.sha256"), Convert.ToHexStringLower(SHA256.HashData(pending)));
            }
        }
        var fixedGame = new PhysicsControllerGame(); var bytes = fixedGame.Save();
        Check(!fixedGame.SupportsEntityQueries && Refused(() => _ = fixedGame.PhysicsQueries.Owner(E(1)))
            && bytes.AsSpan().SequenceEqual(fixedGame.Save()), "fixed-presentation-mirror-not-exposed-as-real-entity-owner");
        var reentrant = new PhysicsControllerGame(PhysicsControllerProfile.Joint28); var view = reentrant.PhysicsQueries; var original = reentrant.Save();
        Check(Refused(() => reentrant.Execute(new("step", []), (s, d) => { _ = view.Tick; return s+d; }))
            && original.AsSpan().SequenceEqual(reentrant.Save()), "game-query-busy-guard-late-failure-keeps-original");
    }
}
