using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

public sealed partial class BatchedRigidWorld
{
    internal static int VerifyWarmMergeTransitionsForProbe() => BatchedConstraintSolver.VerifyWarmMergeTransitionsForProbe();
}

internal sealed partial class BatchedConstraintSolver
{
    // Actual preparation and warm application, with nonzero solved old impulses.
    // This is a friend-probe fixture; it never participates in a World Tick.
    internal static int VerifyWarmMergeTransitionsForProbe()
    {
        RigidContact Contact(uint body, ulong feature, bool xNormal = false) => new(body, 100, feature,
            new((long)(feature % 4) * S / 128, 0, S / 128),
            xNormal ? -PhysicsVector3.UnitX : -PhysicsVector3.UnitY, S / 1024);
        var a = Contact(1, 2); var b = Contact(1, 4); var c = Contact(1, 6);
        var d = Contact(2, 2); var e = Contact(2, 4); var f = Contact(3, 2);
        ulong boundary = (ulong)long.MaxValue;
        (RigidContact[][] Frames, bool[][] Separated)[] tests = [
            ([[a, b, c], [Contact(1, 1), b, Contact(1, 5), c]], [[], []]),
            ([[], [a, b], [], [a, b]], [[], [], [], []]),
            ([[a, d, e, f], [a, d, e, f]], [[], [true, true, false, false]]),
            ([[a, b, Contact(1, 6, true)], [Contact(1, 1), Contact(1, 4, true), Contact(1, 6, true)],
                [Contact(1, 1), b, Contact(1, 6, true)]], [[], [], []]),
            ([[Contact(1, boundary - 1), Contact(1, boundary + 1), Contact(1, ulong.MaxValue - 1)],
                [Contact(1, boundary - 2), Contact(1, boundary + 1), Contact(1, ulong.MaxValue - 1), Contact(1, ulong.MaxValue)]], [[], []])
        ];
        bool reusedNonzeroContact = false, reusedNonzeroSurface = false;
        foreach (var test in tests)
        {
            foreach (var mode in new[] { BatchedContactSolveMode.PointRows, BatchedContactSolveMode.SurfaceManifolds })
            {
                var settings = new BatchedSolverSettings { ContactSolveMode = mode };
                var solvers = new[] { new BatchedConstraintSolver(new() { [1] = 0, [2] = 1, [3] = 2 }, [], [100], mode),
                    new BatchedConstraintSolver(new() { [1] = 0, [2] = 1, [3] = 2 }, [], [100], mode),
                    new BatchedConstraintSolver(new() { [1] = 0, [2] = 1, [3] = 2 }, [], [100], mode) };
                solvers[0].LegacyContactWarmLookup = solvers[0].LegacySurfaceWarmLookup = true;
                solvers[1].LegacySurfaceWarmLookup = true;
                bool solvedNonzero = false;
                for (int frame = 0; frame < test.Frames.Length; frame++)
                {
                    var stores = new BatchedBodyStore[3];
                    var contacts = test.Frames[frame]; var separated = test.Separated[frame];
                    var manifold = new BatchedManifoldContact[contacts.Length];
                    for (int i = 0; i < contacts.Length; i++)
                        manifold[i] = new(contacts[i], contacts[i].Point, default,
                            separated.Length != 0 && separated[i] ? S / 4096 : -contacts[i].PenetrationRaw);
                    for (int variant = 0; variant < 3; variant++)
                    {
                        var bodies = new ContactBody[3];
                        for (int i = 0; i < 3; i++)
                        {
                            var body = RigidShapeMassProperties.CreateBody((uint)i + 1, S,
                                RigidGeometry.Box(new(S / 8, S / 8, S / 8)), default);
                            bodies[i] = body with { State = body.State with { Velocity = new(-S / 8, -S / 8, S / 16) } };
                        }
                        stores[variant] = new(bodies);
                        solvers[variant].Prepare(stores[variant], contacts, settings, S / (64 * settings.Substeps), manifold);
                        if (variant == 0 && frame > 0)
                        {
                            reusedNonzeroContact |= solvers[0]._contacts.Take(solvers[0].ContactCount).Any(row => row.NormalImpulse > 0);
                            reusedNonzeroSurface |= solvers[0]._surfaces.Take(solvers[0].ContactManifoldCount)
                                .Any(row => row.XImpulse != 0 || row.YImpulse != 0 || row.TwistImpulse != 0);
                        }
                        solvers[variant].WarmStart(stores[variant]);
                    }
                    for (int variant = 1; variant < 3; variant++)
                        if (!stores[0].Export().AsSpan().SequenceEqual(stores[variant].Export())
                            || !WarmBytesForProbe(solvers[0]).AsSpan().SequenceEqual(WarmBytesForProbe(solvers[variant]))
                            || solvers[0]._contactHits != solvers[variant]._contactHits
                            || solvers[0]._surfaceHits != solvers[variant]._surfaceHits)
                            throw new RigidBodyException("BATCHED_PROBE_WARM_TRANSITION_PREPARE");
                    foreach (var (solver, store) in solvers.Zip(stores)) solver.Solve(store, 2);
                    solvedNonzero |= solvers[0]._warm.Take(solvers[0]._warmCount).Any(w => w.NormalImpulse > 0);
                    for (int variant = 1; variant < 3; variant++)
                        if (!stores[0].Export().AsSpan().SequenceEqual(stores[variant].Export())
                            || !WarmBytesForProbe(solvers[0]).AsSpan().SequenceEqual(WarmBytesForProbe(solvers[variant])))
                            throw new RigidBodyException("BATCHED_PROBE_WARM_TRANSITION_SOLVE");
                }
                if (!solvedNonzero) throw new RigidBodyException("BATCHED_PROBE_WARM_TRANSITION_EMPTY");
            }
        }
        if (!reusedNonzeroContact || !reusedNonzeroSurface)
            throw new RigidBodyException("BATCHED_PROBE_WARM_TRANSITION_NO_REUSE");
        return tests.Length;
    }

    private static byte[] WarmBytesForProbe(BatchedConstraintSolver solver)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true)) solver.WriteState(writer);
        return stream.ToArray();
    }
}
