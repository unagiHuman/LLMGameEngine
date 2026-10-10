using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

internal static class PhysicsPreparationChecks
{
    internal static IReadOnlyList<string> Run()
    {
        const long s = Fix64.Scale;
        var checks = new List<string>();
        void Check(bool valid, string name)
        {
            if (!valid) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        var body = RigidShapeMassProperties.CreateBody(1, s, RigidGeometry.Sphere(s / 4), new(0, s / 4, 0));
        RigidPlane[] planes = [new(100, PhysicsVector3.UnitY, 0)];
        var world = new RigidDynamicsWorld([body], planes);
        var original = world.Save();
        var first = world.Contacts;
        Check(first.Length == 1 && world.ContactPreparationStatistics.Builds > 0, "preparation-builds-real-plane-contact");
        var expected = first[0]; first[0] = default;
        var prior = world.ContactPreparationStatistics;
        var second = world.Contacts;
        Check(second.Length == 1 && second[0] == expected && world.ContactPreparationStatistics.Reuses == prior.Reuses + 1,
            "preparation-reuse-keeps-public-array-owned");
        Check(world.Save().AsSpan().SequenceEqual(original), "preparation-counters-and-cache-excluded-from-save");

        bool refused = false;
        try { world.Step([new(1, new(129 * s, 0, 0), default)]); }
        catch (RigidBodyException e) when (e.Code == "DYNAMICS_BOUNDS") { refused = true; }
        Check(refused && world.Save().AsSpan().SequenceEqual(original) && world.Contacts[0] == expected,
            "preparation-invalid-force-keeps-authority-and-contact");

        var shifted = new RigidDynamicsWorld([body with { State = body.State with { Position = new(0, s, 0), Velocity = new(s / 16, 0, 0) } }], planes);
        prior = world.ContactPreparationStatistics;
        world.Restore(shifted.Save());
        Check(world.Contacts.Length == 0 && world.ContactPreparationStatistics.Builds > prior.Builds,
            "preparation-restore-invalidates-changed-pose-velocity");
        world.Restore(original);
        Check(world.Contacts[0] == expected && world.Save().AsSpan().SequenceEqual(original),
            "preparation-restore-old-pose-retains-exact-save");

        var left = body with { State = body.State with { Position = new(0, s / 4, 0) } };
        var right = RigidShapeMassProperties.CreateBody(2, s, RigidGeometry.Sphere(s / 4), new(s / 2, s / 4, 0));
        var sleeping = new RigidDynamicsWorld([left, right], planes, sleep: new(QuietTicks: 1));
        sleeping.Step();
        sleeping.Step(impulses: [new(1, new(-s, 0, 0), default)]);
        Check(sleeping.SleepStates.Single(x => x.BodyId == 1) is { IsSleeping: false, IslandId: 1 }
            && sleeping.SleepStates.Single(x => x.BodyId == 2) is { IsSleeping: true, IslandId: 2 },
            "activity-membership-split-wakes-and-counts-exact-groups");
        sleeping.Step(impulses: [new(1, new(3 * s, 0, 0), default)]);
        Check(sleeping.SleepStates.All(x => x.IslandId == 1 && !x.IsSleeping),
            "activity-membership-merge-wakes-sleeping-neighbour");
        return checks;
    }
}
