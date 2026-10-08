using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

/// <summary>Unchanged public narrow phase is the oracle for accepted current broadphase pairs.</summary>
internal static class ContactBroadphasePreparationChecks
{
    private const long S = Fix64.Scale;
    private sealed record CaseResult(string Name, int? CandidatePairs, int ExpectedContacts, int ActualContacts,
        string ExpectedSha256, string ActualSha256);

    internal static int Run(string[] args)
    {
        if (args.Length != 3 || args[0] != "--verify-contact-broadphase" || args[1] != "--output")
            throw new ArgumentException("Use --verify-contact-broadphase --output <new>.");
        string output = Path.GetFullPath(args[2]);
        if (Path.Exists(output)) throw new ArgumentException("Output must be new.");
        Directory.CreateDirectory(output);
        var checks = new List<string>(); var cases = new List<CaseResult>(); string? failure = null;
        void Check(string name, bool passed)
        { if (!passed) throw new InvalidOperationException(name); checks.Add(name); }
        void Pair(string name, ContactBody first, ContactBody second, bool requireContact = true,
            bool requireBroadphasePair = true)
        {
            var world = new RigidContactWorld([second, first]);
            var expected = RigidShapeCollision.Between(first, second); var actual = world.Contacts;
            cases.Add(new(name, world.CandidatePairs.Length, expected.Length, actual.Length, Hash(expected), Hash(actual)));
            Check(name + "-complete-contacts-exact", expected.AsSpan().SequenceEqual(actual));
            Check(name + "-public-argument-order-exact", expected.AsSpan().SequenceEqual(RigidShapeCollision.Between(second, first)));
            Check(name + "-oracle-exercises-contact-state", requireContact ? expected.Length > 0 : expected.Length == 0);
            Check(name + "-current-broadphase-pair", world.CandidatePairs.Length == (requireBroadphasePair ? 1 : 0));
        }
        try
        {
            var shapes = new[] { RigidGeometry.Sphere(S / 4), RigidGeometry.Box(new(S / 4, S / 4, S / 4)),
                RigidGeometry.Capsule(S / 4, S / 3) };
            var rotation = new PhysicsQuaternion(S / 4, S / 3, S / 5, S);
            if (!rotation.TryNormalize(out rotation)) throw new InvalidOperationException("fixture-rotation");
            rotation = rotation.Canonicalize();
            for (int a = 0; a < shapes.Length; a++) for (int b = a; b < shapes.Length; b++)
            {
                string name = shapes[a].ShapeKind + "-" + shapes[b].ShapeKind;
                Pair(name + "-identity", Body(10, shapes[a]), Body(20, shapes[b], new(S / 2 - S / 256, 0, 0)));
                Pair(name + "-reversed-ids", Body(20, shapes[a]), Body(10, shapes[b], new(S / 2 - S / 256, 0, 0)));
                Pair(name + "-rotated", Body(10, shapes[a], orientation: rotation), Body(20, shapes[b], new(S / 4, 0, 0)));
            }
            Pair("skin64-touch", Body(10, shapes[0]), Body(20, shapes[0], new(S / 2 + 64, 0, 0)));
            Pair("skin65-broadphase-only", Body(10, shapes[0]), Body(20, shapes[0], new(S / 2 + 65, 0, 0)), requireContact: false);
            Pair("skin129-no-broadphase", Body(10, shapes[0]), Body(20, shapes[0], new(S / 2 + 129, 0, 0)), requireContact: false, requireBroadphasePair: false);

            var zeroCapsule = RigidGeometry.Capsule(S / 4, 0);
            var zeroBody = Body(10, zeroCapsule, orientation: rotation); var sphereBody = Body(20, shapes[0], new(S / 2 + 64, 0, 0));
            Pair("capsule-half0-skin64", zeroBody, sphereBody);
            Check("capsule-half0-complete-sphere-contact-exact", RigidShapeCollision.Between(zeroBody, sphereBody).AsSpan()
                .SequenceEqual(RigidShapeCollision.Between(Body(10, shapes[0], orientation: rotation), sphereBody)));

            var compound = RigidGeometry.Compound([
                new(4, shapes[1], new(S / 2, 0, 0), PhysicsQuaternion.Identity, S),
                new(8, shapes[1], new(-S / 2, 0, 0), PhysicsQuaternion.Identity, S)]);
            Pair("compound-fallback", Body(10, compound), Body(20, shapes[0], new(S - S / 256, 0, 0)));
            var hull = RigidGeometry.ConvexHull(RigidConvexHull.Cook(Enumerable.Range(0, 8).Select(i => new PhysicsVector3(
                (i & 1) == 0 ? -S / 4 : S / 4, (i & 2) == 0 ? -S / 4 : S / 4, (i & 4) == 0 ? -S / 4 : S / 4))));
            Pair("hull-fallback", Body(10, hull), Body(20, shapes[0], new(S / 2 - S / 256, 0, 0)));
            var legacyBox = Legacy(10, RigidShape.Box, new(S / 4, S / 4, S / 4));
            Pair("mixed-null-geometry-fallback", legacyBox, Body(20, shapes[2], new(S / 2 - S / 256, 0, 0)));
            Pair("both-null-geometry-fallback", legacyBox, Legacy(20, RigidShape.Sphere, new(S / 4, 0, 0), new(S / 2 - S / 256, 0, 0)));

            var plane = new RigidPlane(90, PhysicsVector3.UnitY, 0); var planeBody = Body(10, shapes[2], new(0, S / 2, 0));
            var planeExpected = RigidShapeCollision.AgainstPlane(planeBody, plane);
            var planeActual = new RigidContactWorld([planeBody], [plane]).Contacts;
            cases.Add(new("plane-fallback", 0, planeExpected.Length, planeActual.Length, Hash(planeExpected), Hash(planeActual)));
            Check("plane-fallback-complete-contacts-exact", planeExpected.Length > 0 && planeExpected.AsSpan().SequenceEqual(planeActual));
            var staticA = Body(10, shapes[0], isStatic: true); var staticB = Body(20, shapes[0], new(S / 4, 0, 0), isStatic: true);
            var staticWorld = new RigidContactWorld([staticA, staticB]);
            Check("static-static-pair-remains-excluded", RigidShapeCollision.Between(staticA, staticB).Length > 0
                && staticWorld.CandidatePairs.Length == 0 && staticWorld.Contacts.Length == 0);

            var invalid = Body(10, shapes[0]) with { IsStatic = true };
            invalid = invalid with { State = invalid.State with { Velocity = new(1, 0, 0) } };
            Check("public-static-state-guard-kept", Code(() => RigidShapeCollision.Between(invalid, sphereBody)) == "CONTACT_STATIC_STATE");
            Check("world-static-state-guard-kept", Code(() => new RigidContactWorld([invalid, sphereBody])) == "CONTACT_STATIC_STATE");

            // The colliding pair starts after index64, using the existing explicit capacity profile.
            var large = Enumerable.Range(0, 64).Select(i => Body((uint)i + 1, shapes[0], new(i * 2 * S, 4 * S, 0))).ToList();
            var highA = Body(65, shapes[0], new(128 * S, 4 * S, 0));
            var highB = Body(66, shapes[0], new(128 * S + S / 2 - S / 65536, 4 * S, 0));
            large.Add(highA); large.Add(highB);
            var expanded = new RigidDynamicsWorld(large, scaleProfile: RigidWorldScaleProfile.Test256);
            var highExpected = RigidShapeCollision.Between(highA, highB); var highActual = expanded.Contacts;
            cases.Add(new("Test256-pair-after-index64", null, highExpected.Length, highActual.Length, Hash(highExpected), Hash(highActual)));
            Check("Test256-pair-after-index64-exact", expanded.BodyCapacity == 256 && expanded.Bodies.Length == 66
                && highExpected.Length > 0 && highExpected.AsSpan().SequenceEqual(highActual));
        }
        catch (Exception error) { failure = error.ToString(); }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteString("fixture", "accepted-current-broadphase-primitive-public-narrow-oracle-v1");
            writer.WriteNumber("count", checks.Count); writer.WriteNumber("processId", Environment.ProcessId);
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            writer.WriteStartArray("cases"); foreach (var result in cases)
            {
                writer.WriteStartObject(); writer.WriteString("name", result.Name);
                if (result.CandidatePairs is { } pairCount) writer.WriteNumber("candidatePairs", pairCount); else writer.WriteNull("candidatePairs");
                writer.WriteNumber("expectedContacts", result.ExpectedContacts); writer.WriteNumber("actualContacts", result.ActualContacts);
                writer.WriteString("expectedSha256", result.ExpectedSha256); writer.WriteString("actualSha256", result.ActualSha256); writer.WriteEndObject();
            }
            writer.WriteEndArray(); if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteString("scope", "Complete ordered RigidContact record comparison against unchanged public Between/AgainstPlane. Six primitive pairs, ID order, general rotation, 64/65/129raw gaps, capsule half0, Compound/Hull/null/Plane fallback, static guards and Test256. No timed Step, saved-state replay, GPU or general physics regression.");
            writer.WriteEndObject();
        }
        Console.WriteLine($"Contact broadphase: {checks.Count} checks; {(failure is null ? "passed" : failure)}");
        return failure is null ? 0 : 1;
    }

    private static ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position = default,
        PhysicsQuaternion? orientation = null, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, S, geometry, position, orientation: orientation, isStatic: isStatic);
    private static ContactBody Legacy(uint id, RigidShape shape, PhysicsVector3 dimensions, PhysicsVector3 position = default)
        => new(new(new(id, shape, S, dimensions), position, default, PhysicsQuaternion.Identity, default));
    private static string? Code(Action action)
    { try { action(); return null; } catch (RigidBodyException error) { return error.Code; } }
    private static string Hash(RigidContact[] contacts)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        writer.Write(contacts.Length); foreach (var contact in contacts)
        {
            writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.FeatureId);
            writer.Write(contact.Point.XRaw); writer.Write(contact.Point.YRaw); writer.Write(contact.Point.ZRaw);
            writer.Write(contact.Normal.XRaw); writer.Write(contact.Normal.YRaw); writer.Write(contact.Normal.ZRaw);
            writer.Write(contact.PenetrationRaw); writer.Write(contact.ChildA); writer.Write(contact.ChildB);
        }
        writer.Flush(); return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
}
