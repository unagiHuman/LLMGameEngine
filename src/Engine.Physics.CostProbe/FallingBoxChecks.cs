#if BOX_FACE_CHECKS
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Engine.Contracts;
using Engine.Physics.Batched;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.CostProbe;

// --boxes P0|P0clear|P0small|P0smallClear|P1|P2|P1flat|P2flat rigid|batched|faces|resume|default|default-resume ticks newDirectory
// P0 repeats the two E2 rates. Flat controls isolate stack convergence
// from the physical angular speed of an off-centre impact.
internal static class FallingBoxChecks
{
    private const long S = 1L << 32;
    private static readonly ComponentId Look = ComponentId.Parse("e2000000-0000-4000-8000-000000000001");
    private static readonly FieldId Kind = FieldId.Parse("e2000000-0000-4000-8000-000000000101");
    private static readonly EcsComponentSchema Schema = new(Look, "look", 1,
        [new EcsFieldSchema(Kind, "kind", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 3)]);
    private static readonly PhysicsVector3 Gravity = new(0, -5 * S, 0);
    private static readonly ContactBody Sentinel = new(new(new(1, RigidShape.Sphere, S, new(S / 2, 0, 0)),
        new(0, -1000 * S, 0), default, PhysicsQuaternion.Identity, default), true);

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    private static MutableRigidBodyCreation Birth(int tick, int i, int rate, int side, bool flat)
    {
        ulong ordinal = (ulong)(tick * 64 + i + 16), h = Mix(ordinal - 16);
        long cell = ((tick * rate + i) * 337) % (side * side);
        long x = (cell % side - side / 2) * S + S / 2;
        long z = (cell / side - side / 2) * S + S / 2;
        long y = 5 * S;
        // Separate successive cohorts at creation even on the narrow 4x4 grid.
        if (side == 4) y += (tick - 1) / 4 * (3 * S / 4);
        PhysicsVector3 momentum = default;
        if (!flat)
        {
            x += (long)((h & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
            z += (long)(((h >> 16) & 0xFFFF) * (ulong)(S / 5) >> 16) - S / 10;
            y += (long)(((h >> 32) & 0xFFFF) * (ulong)(S / 2) >> 16);
            momentum = new(((long)((h >> 48) & 255) - 128) * (S / 1280), 0, ((long)((h >> 40) & 255) - 128) * (S / 1280));
        }
        // 91 ticks aloft and 57+ ticks between visits. The original J5
        // cell sequence occasionally produces actual box contacts at rate 40.
        if (side == 48) y = 5 * S + S / 4;
        long kind = ordinal % 50 == 0 ? 3 : (long)((h >> 58) & 1);
        var box = new ContactBody(new(new(checked((uint)(ordinal + 2)), RigidShape.Box, S, new(S / 5, S / 5, S / 5)),
            new(x, y, z), new(0, -3 * S, 0), PhysicsQuaternion.Identity, momentum));
        return new(new EcsEntityDefinition(EntityId.Parse($"e2000000-0000-4000-8000-{ordinal:x12}"),
            "box/" + ordinal.ToString(CultureInfo.InvariantCulture),
            [new EcsComponent(Look, [new EcsFieldValue(Kind, EcsValue.FromInt64(kind))])]), new BodyTopologyAddition(box));
    }

    private static double Ms(long ticks) => ticks * (1000d / Stopwatch.Frequency);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

#if BOX_PROBE_ONLY
    private static int Main(string[] args) => args is ["--boxes", var scene, var mode, var ticks, var output]
        ? Run(scene, mode, int.Parse(ticks, CultureInfo.InvariantCulture), output) : 1;
#endif

    internal static int Run(string scene, string product, int ticks, string output)
    {
        if (scene is not ("P0" or "P0clear" or "P0small" or "P0smallClear" or "P1" or "P2" or "P1flat" or "P2flat") ||
            product is not ("rigid" or "batched" or "faces" or "resume" or "default" or "default-resume") || ticks is < 1 or > 600 || scene.StartsWith("P0", StringComparison.Ordinal) && ticks > 480 || Path.Exists(output) || !Path.IsPathFullyQualified(output))
            throw new ArgumentException("Invalid box scene, world, tick count or output directory.");
        Directory.CreateDirectory(output);
        bool batch = product == "batched", pit = scene.StartsWith("P0", StringComparison.Ordinal);
        bool full = product is "default" or "default-resume";
        if (full && pit) throw new ArgumentException("Use rigid for the P0 change stream.");
        bool clear = scene is "P0clear" or "P0smallClear";
        int rate = scene is "P0" or "P0clear" ? 40 : 4, side = pit ? (clear ? 48 : 24) : scene.StartsWith("P2", StringComparison.Ordinal) ? 4 : 16;
        bool flat = scene.EndsWith("flat", StringComparison.Ordinal);
        int lastBirth = pit ? 480 : side == 4 ? 16 : 250;
        RigidPlane[] floor = pit ? [] : [new(2, new(0, S, 0), 0)];
        var bindings = new List<PhysicsEntityBinding> { new(EntityId.Parse("e2000000-0000-4000-9000-000000000001"), 1) };
        if (!pit) bindings.Add(new(EntityId.Parse("e2000000-0000-4000-9000-000000000002"), 2));
        var session = new MutableRigidSession(new([Sentinel], floor, new(Gravity, 0, 0, WarmStart: false),
            scaleProfile: RigidWorldScaleProfile.Test4096), bindings, [Schema], seed: 5);
        MutableRigidStepChangesResult Step() => product == "rigid" ? session.StepChanges() : session.StepChangesWithBoxFaces();
        var settings = new BatchedSolverSettings { FrictionRaw = 0 };
        var bulk = new BatchedRigidWorld([Sentinel], floor, null, Gravity, settings);
        var fallen = new List<EcsEntityHandle>();
        int count = 0;
        using var log = new StreamWriter(Path.Combine(output, "ticks.csv"));
        log.WriteLine("tick,count,total,queue,step,topology,physics,broad,narrow,prep,velocity,position,drift,validation,ecs,size,capture,bytes,gc0,gc1,gc2,saveHashMs,hash,events,clamps,bodiesClamped,peakOmegaRaw,minBottomRaw,minYRaw,maxYRaw,maxVyRaw,meanAbsVyRaw,maxOmegaRaw");
        for (int tick = 1; tick <= ticks; tick++)
        {
            var sample = new RigidCostSample();
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long allocation = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int births = tick <= lastBirth ? rate : 0;
            var additions = new MutableRigidBodyCreation[births];
            for (int i = 0; i < births; i++) additions[i] = Birth(tick, i, rate, side, flat);
            if (batch)
            {
                // Batched has fixed topology. Rebuild only at an edit; account
                // for it outside Step and keep all surviving body bits.
                var bodies = bulk.Bodies;
                if (births != 0 || bodies.Any(b => !b.IsStatic && b.State.Position.YRaw < -4 * S))
                {
                    var next = bodies.Where(b => b.IsStatic || b.State.Position.YRaw >= -4 * S)
                        .Concat(additions.Select(a => a.Addition.Body)).ToArray();
                    bulk = new(next, floor, null, Gravity, settings);
                    count = next.Length - 1;
                }
                bulk.EnablePhaseClockForProbe();
            }
            else
            {
                if (fallen.Count > 0) session.QueueDestroyBodies(fallen.Distinct().OrderBy(h => h.Index));
                if (births != 0) session.QueueCreateBodies(additions);
            }
            long queued = Stopwatch.GetTimestamp();
            long stepped;
            int events;
            try
            {
                RigidCostSample.Current = sample;
                if (batch)
                {
                    bulk.Step();
                    stepped = Stopwatch.GetTimestamp();
                    events = bulk.LastStatistics.ContactCount;
                }
                else if (full)
                {
                    var result = session.Step();
                    stepped = Stopwatch.GetTimestamp();
                    events = result.Dynamics.Events.Length;
                    count += births;
                }
                else
                {
                    var result = Step();
                    stepped = Stopwatch.GetTimestamp();
                    events = result.Dynamics.Events.Length;
                    count += births - result.Ecs.DestroyedEntities.Length;
                    fallen.Clear();
                    foreach (var c in result.Ecs.ComponentChanges)
                        if (pit && c.ComponentId == EcsPhysicsSession.PoseComponentId && c.Component is { } pose &&
                            pose.Get(EcsPhysicsSession.PositionYField).Raw < -4 * S) fallen.Add(c.Handle);
                }
            }
            catch (RigidBodyException error)
            {
                RigidCostSample.Current = null;
                var prior = batch ? bulk.Bodies : session.Physics.Bodies;
                var state = batch ? bulk.Save() : session.Save();
                var detail = $"tick={tick} count={count} elapsedMs={Ms(Stopwatch.GetTimestamp() - queued)} pendingHash={Hash(state)} {error.Message}\n{sample.Failure}";
                // Re-run the rejected input on the same owner and prove that
                // neither the pending FIFO nor any accepted byte has changed.
                try
                {
                    if (batch) bulk.Step(); else if (full) session.Step(); else Step();
                    throw new InvalidOperationException("Rejected tick unexpectedly succeeded.");
                }
                catch (RigidBodyException retry) when (retry.Code == error.Code)
                {
                    if (!state.AsSpan().SequenceEqual(batch ? bulk.Save() : session.Save()))
                        throw new InvalidOperationException("Rejected tick changed state.");
                    detail += "\nretry=held";
                }
                using var failure = new StreamWriter(Path.Combine(output, "failure.txt"));
                failure.WriteLine(detail);
                // Residual diagnostics carry pair=A/B rather than a contact
                // record. Retain both pre-step bodies even in that case.
                int pair = error.Message.IndexOf("pair=", StringComparison.Ordinal);
                var pairIds = pair < 0 ? Array.Empty<string>() : error.Message[(pair + 5)..].Split(',', ']')[0].Split('/');
                foreach (var body in prior)
                {
                    uint id = body.State.Definition.Id;
                    if (pairIds.Contains(id.ToString(CultureInfo.InvariantCulture)) ||
                        detail.Contains($"body={id};") || detail.Contains($"BodyA = {id},") || detail.Contains($"BodyB = {id},"))
                        failure.WriteLine($"previous={body} omega={RigidContactSolver.AngularVelocity(body)}");
                }
                Console.Error.WriteLine(detail);
                return 2;
            }
            finally { RigidCostSample.Current = null; }
            long end = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocation;
            g0 = GC.CollectionCount(0) - g0; g1 = GC.CollectionCount(1) - g1; g2 = GC.CollectionCount(2) - g2;
            long save = Stopwatch.GetTimestamp();
            byte[] snapshot = batch ? bulk.Save() : session.Save();
            string hash = Hash(snapshot);
            double saveMs = Ms(Stopwatch.GetTimestamp() - save);
            var world = batch ? null : session.Physics;
            if ((product is "resume" or "default-resume") && tick == ticks / 2)
            {
                session = MutableRigidSession.Load(snapshot);
                if (!snapshot.AsSpan().SequenceEqual(session.Save())) throw new InvalidOperationException("Load changed bytes.");
            }
            long lowest = long.MaxValue, minY = long.MaxValue, maxY = long.MinValue;
            long maxVy = 0, totalVy = 0, maxOmega = 0;
            var stats = world?.LastStatistics ?? default;
            foreach (var body in world?.Bodies ?? bulk.Bodies)
            {
                if (body.IsStatic) continue;
                lowest = Math.Min(lowest, RigidCollision.Bounds(body.State).Min.YRaw);
                minY = Math.Min(minY, body.State.Position.YRaw);
                maxY = Math.Max(maxY, body.State.Position.YRaw);
                maxVy = Math.Max(maxVy, Math.Abs(body.State.Velocity.YRaw));
                totalVy = checked(totalVy + Math.Abs(body.State.Velocity.YRaw));
                maxOmega = Math.Max(maxOmega, RigidContactSolver.AngularVelocity(body).LengthRaw());
            }
            if (maxOmega > 16 * S) throw new InvalidOperationException("Accepted angular overspeed");
            var t = sample.Physics;
            if (batch)
            {
                double Phase(BatchedMeasuredPhase phase) => bulk.PhaseClockForProbe!.Milliseconds(phase);
                t = new(Phase(BatchedMeasuredPhase.ConstraintPreparation) + Phase(BatchedMeasuredPhase.BodyPreparation),
                    Phase(BatchedMeasuredPhase.Solver), Phase(BatchedMeasuredPhase.IntegrationAndValidation), 0,
                    Phase(BatchedMeasuredPhase.FinalQuality), bulk.PhaseClockForProbe!.TotalMilliseconds);
            }
            log.WriteLine(FormattableString.Invariant($"{tick},{count},{Ms(end-start):F5},{Ms(queued-start):F5},{Ms(stepped-queued):F5},{Ms(sample.Topology):F5},{t.TotalMilliseconds:F5},{Ms(sample.Broad):F5},{Ms(sample.Narrow):F5},{t.PreparationMilliseconds:F5},{t.VelocityMilliseconds:F5},{t.PositionMilliseconds:F5},{t.DriftMilliseconds:F5},{t.ValidationMilliseconds+Ms(sample.Validation):F5},{Ms(sample.Mirror):F5},{Ms(sample.Size):F5},{Ms(sample.Capture):F5},{bytes},{g0},{g1},{g2},{saveMs:F5},{hash},{events},{stats.AngularClampCount},{stats.AngularClampedBodyCount},{stats.MaximumPreClampAngularSpeedRaw},{lowest},{minY},{maxY},{maxVy},{totalVy / count},{maxOmega}"));
        }
        return 0;
    }
}
#endif
