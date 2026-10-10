using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Batched;
using Engine.Physics.Lab;

namespace Engine.Physics.BatchedProbe;

internal static partial class Program
{
    private const int CrowdDiagnoseTicks = 128, CrowdVerifyTicks = 512, CrowdResumeTick = 64;

    private static void CrowdFields(Utf8JsonWriter writer, CrowdScene scene, int ticks)
    {
        writer.WriteNumber("ragdolls", scene.RagdollCount); writer.WriteNumber("boxes", scene.BoxCount);
        writer.WriteNumber("bodies", scene.BodyCount); writer.WriteNumber("joints", scene.JointCount);
        writer.WriteNumber("substeps", scene.World.Settings.Substeps); writer.WriteNumber("velocityIterations", scene.World.Settings.VelocityIterations);
        writer.WriteString("collisionMode", scene.World.Settings.CollisionMode.ToString());
        writer.WriteNumber("plannedTicks", ticks);
    }
    private static void CrowdVector(Utf8JsonWriter writer, string name, PhysicsVector3 value)
    {
        writer.WriteStartArray(name); writer.WriteNumberValue(value.XRaw); writer.WriteNumberValue(value.YRaw); writer.WriteNumberValue(value.ZRaw); writer.WriteEndArray();
    }
    private static void CrowdContact(Utf8JsonWriter writer, RigidContact contact)
    {
        writer.WriteStartObject(); writer.WriteNumber("bodyA", contact.BodyA); writer.WriteNumber("bodyB", contact.BodyB);
        writer.WriteNumber("featureId", contact.FeatureId); writer.WriteNumber("childA", contact.ChildA); writer.WriteNumber("childB", contact.ChildB);
        writer.WriteNumber("penetrationRaw", contact.PenetrationRaw); CrowdVector(writer, "pointRaw", contact.Point); CrowdVector(writer, "normalRaw", contact.Normal); writer.WriteEndObject();
    }
    private static bool CrowdFootContact(RigidContact contact) => contact.BodyA is 13 or 14 or 15 || contact.BodyB is 13 or 14 or 15;
    private static void CrowdObservation(Utf8JsonWriter writer, CrowdScene scene, RigidContact[] fresh, bool rejected)
    {
        // Fresh diagnostics may describe the refused final pass; body getters below
        // always describe the accepted authority. Never inspect candidate bodies.
        var accepted = scene.World.Contacts;
        writer.WriteStartObject(); writer.WriteNumber("acceptedTick", scene.World.Tick); writer.WriteNumber("attemptedTick", scene.World.Tick + (rejected ? 1 : 0));
        writer.WriteBoolean("freshQualityFromRejectedAttempt", rejected); writer.WriteNumber("acceptedContactCount", accepted.Length);
        writer.WriteNumber("acceptedMaximumPenetrationRaw", accepted.Length == 0 ? 0 : accepted.Max(c => c.PenetrationRaw));
        writer.WriteStartArray("acceptedFootContacts"); foreach (var c in accepted.Where(CrowdFootContact)) CrowdContact(writer, c); writer.WriteEndArray();
        writer.WriteStartArray("acceptedFootBodies");
        foreach (var body in scene.World.Bodies.Where(b => b.State.Definition.Id is 13 or 14 or 15))
        {
            writer.WriteStartObject(); writer.WriteNumber("bodyId", body.State.Definition.Id);
            CrowdVector(writer, "positionRaw", body.State.Position); CrowdVector(writer, "velocityRaw", body.State.Velocity);
            CrowdVector(writer, "omegaRaw", RigidContactSolver.AngularVelocity(body));
            writer.WriteStartArray("orientationRaw"); writer.WriteNumberValue(body.State.Orientation.XRaw); writer.WriteNumberValue(body.State.Orientation.YRaw);
            writer.WriteNumberValue(body.State.Orientation.ZRaw); writer.WriteNumberValue(body.State.Orientation.WRaw); writer.WriteEndArray(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteNumber("freshQualityContactCount", fresh.Length);
        writer.WriteStartArray("freshQualityFootOrOverCapContacts");
        foreach (var c in fresh.Where(c => CrowdFootContact(c) || c.PenetrationRaw > ContactCap)) CrowdContact(writer, c);
        writer.WriteEndArray(); writer.WriteStartArray("freshQualityPairs");
        foreach (var pair in fresh.GroupBy(c => (c.BodyA, c.BodyB)).OrderBy(g => g.Key.BodyA).ThenBy(g => g.Key.BodyB))
        {
            writer.WriteStartObject(); writer.WriteNumber("bodyA", pair.Key.BodyA); writer.WriteNumber("bodyB", pair.Key.BodyB);
            writer.WriteNumber("contactCount", pair.Count()); writer.WriteNumber("maximumPenetrationRaw", pair.Max(c => c.PenetrationRaw)); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
    private static bool DiagnoseCrowdStages(Utf8JsonWriter writer)
    {
        var scene = new CrowdScene(16, 128, 1); using var scheduler = new JobScheduler(4);
        CrowdFields(writer, scene, CrowdDiagnoseTicks); string? failure = null; bool failedSaveHeld = false, failedStatisticsHeld = false;
        writer.WriteStartArray("lateAcceptedAndFreshObservations");
        try
        {
            for (int tick = 0; tick < CrowdDiagnoseTicks; tick++)
            {
                byte[] held = scene.World.Save(); var statistics = scene.World.LastStatistics;
                try { scene.Step(scheduler); }
                catch (Exception error)
                {
                    failure = Error(error); var fresh = scene.World.FreshQualityContactsForProbe;
                    failedSaveHeld = held.AsSpan().SequenceEqual(scene.World.Save()); failedStatisticsHeld = statistics == scene.World.LastStatistics;
                    CrowdObservation(writer, scene, fresh, true); break;
                }
                if (scene.World.Tick >= 60) CrowdObservation(writer, scene, scene.World.FreshQualityContactsForProbe, false);
            }
        }
        finally { writer.WriteEndArray(); }
        writer.WriteNumber("completedTicks", scene.World.Tick); writer.WriteString("observedFailure", failure);
        writer.WriteBoolean("failedSaveHeld", failedSaveHeld); writer.WriteBoolean("failedStatisticsHeld", failedStatisticsHeld);
        writer.WriteString("finalAcceptedSaveSha256", Hash(scene.World.Save()));
        writer.WriteString("scope", "The exact 16-ragdoll/128-Box CrowdScene and its Tick8/20 inputs, one substep/eight iterations and four workers. Only accepted body/ordinary contact getters and the existing last fresh-quality contact diagnostic are read; refused candidate poses are never inspected or published. Tick60 onward is recorded; no automatic budget/cap changes, visual certification or old suite reruns.");
        return failure is null;
    }

    private static bool VerifyCrowdStages(Utf8JsonWriter writer)
    {
        var serial = new CrowdScene(16, 128, 1); var parallel = new CrowdScene(16, 128, 1);
        using var one = new JobScheduler(1); using var four = new JobScheduler(4);
        using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        CrowdFields(writer, parallel, CrowdVerifyTicks); int compared = 0, suffix = 0; string? failure = null;
        var fixture = new Fixture("crowd16-box128", parallel.World.Bodies, parallel.World.Planes, parallel.World.Joints,
            parallel.World.Gravity, [], parallel.RagdollCount);
        BatchedRigidWorld? resumed = null; Quality maximumQuality = default, stoppedTickQuality = default;
        long maximumAngular = 0, stoppedTickAngular = 0;
        int retryTicks = 0, totalRecoveryRetries = 0, maximumRecoveryRetries = 0, maximumSubsteps = 0, maximumIterations = 0;
        byte[]? midpointSave = null;
        BatchedSolverStatistics? stoppedTickStatistics = null;
        bool failedSaveHeld = false, failedStatisticsHeld = false;
        try
        {
            Require(serial.World.Save().AsSpan().SequenceEqual(parallel.World.Save()), "crowd-initial-workers-exact");
            for (int tick = 0; tick < CrowdVerifyTicks; tick++)
            {
                byte[] held = parallel.World.Save(); var statistics = parallel.World.LastStatistics;
                try { parallel.Step(four); }
                catch
                {
                    failedSaveHeld = held.AsSpan().SequenceEqual(parallel.World.Save()); failedStatisticsHeld = statistics == parallel.World.LastStatistics;
                    throw;
                }
                serial.Step(one); byte[] saved = parallel.World.Save();
                Require(saved.AsSpan().SequenceEqual(serial.World.Save()), "crowd-workers1-4-complete-save-exact");
                Require(FreshQualityComparable(parallel.World.LastStatistics) == FreshQualityComparable(serial.World.LastStatistics),
                    "crowd-workers1-4-public-statistics-except-job-count-exact");
                var contacts = parallel.World.FreshQualityContactsForProbe;
                Require(contacts.AsSpan().SequenceEqual(serial.World.FreshQualityContactsForProbe), "crowd-workers1-4-fresh-contact-fields-exact");
                var bodies = parallel.World.Bodies;
                var quality = Inspect(fixture, bodies, BatchedRigidWorld.MaximumBodies);
                maximumQuality = MergeQuality(maximumQuality, quality);
                Require(Within(quality), "crowd-independent-final-contact-anchor-axis-limit-caps-tick" + (tick + 1));
                Require(contacts.All(c => c.PenetrationRaw <= ContactCap), "crowd-final-fresh-contact-cap-tick" + (tick + 1));
                long angular = bodies.Where(b => !b.IsStatic).Select(b => RigidContactSolver.AngularVelocity(b).LengthRaw()).DefaultIfEmpty().Max();
                maximumAngular = Math.Max(maximumAngular, angular);
                Require(angular <= 16 * S, "crowd-accepted-angular-speed-cap-tick" + (tick + 1));
                var actual = parallel.World.LastStatistics;
                maximumSubsteps = Math.Max(maximumSubsteps, actual.Substeps);
                maximumIterations = Math.Max(maximumIterations, actual.VelocityIterations);
                if (actual.RecoveryRetryCount > 0) retryTicks++;
                totalRecoveryRetries += actual.RecoveryRetryCount; maximumRecoveryRetries = Math.Max(maximumRecoveryRetries, actual.RecoveryRetryCount);
                if (parallel.World.Tick == 65) { stoppedTickStatistics = actual; stoppedTickQuality = quality; stoppedTickAngular = angular; }
                trace.AppendData(SHA256.HashData(saved)); compared++;
                if (resumed is not null)
                {
                    // The only authored commands occurred at Tick8/20. This
                    // suffix has the same empty input as CrowdScene.Step.
                    resumed.StepJobs(one);
                    Require(saved.AsSpan().SequenceEqual(resumed.Save()), "crowd-load-complete-suffix-exact");
                    Require(contacts.AsSpan().SequenceEqual(resumed.FreshQualityContactsForProbe), "crowd-load-fresh-contact-fields-exact");
                    Require(FreshQualityComparable(actual, true) == FreshQualityComparable(resumed.LastStatistics, true),
                        "crowd-load-public-statistics-except-job-count-and-schedule-cache-exact"); suffix++;
                }
                if (parallel.World.Tick == CrowdResumeTick)
                {
                    midpointSave = saved;
                    resumed = BatchedRigidWorld.Load(saved);
                    Require(saved.AsSpan().SequenceEqual(resumed.Save()), "crowd-midpoint-codec-exact");
                }
            }
            Require(midpointSave is not null, "crowd-midpoint-save-present");
            CrowdLegacyReplay(writer, midpointSave!, one);
            CrowdInvalidExternalImpulse(writer, one);
            CrowdDenseLegacyNonRegression(writer, four);
            CrowdExhaustedRecovery(writer, one);
        }
        catch (Exception error) { failure = Error(error); }
        writer.WriteNumber("completedTicks", parallel.World.Tick); writer.WriteNumber("workers1and4ComparedTicks", compared);
        writer.WriteNumber("saveLoadSuffixComparedTicks", suffix); WriteQuality(writer, maximumQuality);
        writer.WriteNumber("maximumAngularSpeedRaw", maximumAngular); writer.WriteNumber("angularSpeedCapRaw", 16 * S);
        writer.WriteNumber("retryTicks", retryTicks); writer.WriteNumber("maximumEffectiveSubsteps", maximumSubsteps);
        writer.WriteNumber("maximumEffectiveVelocityIterations", maximumIterations);
        writer.WriteNumber("totalRecoveryRetryCount", totalRecoveryRetries); writer.WriteNumber("maximumRecoveryRetryCountPerTick", maximumRecoveryRetries);
        if (stoppedTickStatistics is { } stopped)
        {
            writer.WriteStartObject("originalStoppingTick65"); writer.WriteNumber("tick", 65);
            writer.WriteNumber("effectiveSubsteps", stopped.Substeps); writer.WriteNumber("effectiveVelocityIterations", stopped.VelocityIterations);
            writer.WriteBoolean("retried", stopped.RecoveryRetryCount > 0); writer.WriteNumber("recoveryRetryCount", stopped.RecoveryRetryCount);
            WriteQuality(writer, stoppedTickQuality); writer.WriteNumber("maximumAngularSpeedRaw", stoppedTickAngular); writer.WriteEndObject();
        }
        writer.WriteBoolean("failedSaveHeld", failedSaveHeld); writer.WriteBoolean("failedStatisticsHeld", failedStatisticsHeld);
        writer.WriteString("completeTickSaveTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
        writer.WriteString("finalAcceptedSaveSha256", Hash(parallel.World.Save())); writer.WriteString("failure", failure);
        writer.WriteString("scope", "One focused mixed CrowdScene, 512 accepted fixed Ticks/eight simulation seconds, complete Save/fresh contact fields/public statistics compared between workers1/4 (actual job count excluded). Independent generic current-pose contact/anchor/axis/limit caps and angular speed<=16 are checked every Tick with explicit 8192-Body/65536-contact/262144-pair diagnostic bounds. Load at Tick64 compares the 448-Tick empty-input suffix, excluding only job count and derived schedule-cache reuse from statistics. Actual recovery retry counts and effective budgets are reported, including original stopping Tick65. Explicit v4 Tick64 codec/rejection holding, invalid v5 external angular impulse holding and unrecoverable initial overlap holding are checked once; dense64 compares v5/v4 complete authority and contacts for the existing 32-Tick input trace with no recovery. Existing hardcaps remain unchanged. No timing selection, candidate pose publication, general extended ragdoll or whole previous suite certification.");
        return failure is null && compared == CrowdVerifyTicks && suffix == CrowdVerifyTicks - CrowdResumeTick;
    }

    private static void CrowdLegacyReplay(Utf8JsonWriter writer, byte[] current, JobScheduler scheduler)
    {
        writer.WriteStartObject("explicitLegacyV4Replay");
        try
        {
            var legacy = CrowdSaveV4(current);
            var world = BatchedRigidWorld.Load(legacy);
            Require(world.Tick == CrowdResumeTick && legacy.AsSpan().SequenceEqual(world.Save()), "crowd-v4-midpoint-codec-byte-exact");
            var heldStatistics = world.LastStatistics; string? code = null;
            try { world.StepJobs(scheduler); }
            catch (Exception error) { code = error is RigidBodyException rigid ? rigid.Code : Error(error); }
            Require(code == "BATCHED_CONTACT_RESIDUAL", "crowd-v4-original-tick65-contact-refusal");
            Require(world.Tick == CrowdResumeTick && heldStatistics == world.LastStatistics && legacy.AsSpan().SequenceEqual(world.Save()),
                "crowd-v4-failed-tick-save-statistics-held");
            writer.WriteNumber("version", 4); writer.WriteNumber("acceptedTick", world.Tick); writer.WriteNumber("attemptedTick", world.Tick + 1);
            writer.WriteString("observedFailure", code); writer.WriteBoolean("saveByteExactHeld", true); writer.WriteBoolean("statisticsHeld", true);
            writer.WriteString("saveSha256", Hash(legacy)); writer.WriteString("status", "passed");
        }
        catch (Exception error) { writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); throw; }
        finally { writer.WriteEndObject(); }
    }
    private static void CrowdInvalidExternalImpulse(Utf8JsonWriter writer, JobScheduler scheduler)
    {
        writer.WriteStartObject("invalidV5ExternalAngularImpulse");
        try
        {
            var body = RigidShapeMassProperties.CreateBody(1, S, RigidGeometry.Sphere(S / 8), new(0, S, 0));
            var world = new BatchedRigidWorld([body], [], [], default, new() { Substeps = 1, VelocityIterations = 8 });
            byte[] held = world.Save(); var heldStatistics = world.LastStatistics; string? code = null;
            Require(BinaryPrimitives.ReadInt32LittleEndian(held.AsSpan(8, 4)) == 5, "crowd-invalid-input-v5");
            // Bounds permit this linear impulse and lever arm separately, but
            // their torque drives the small Sphere beyond the angular limit.
            BodyImpulse[] inputs = [new(1, new(S, 0, 0), new(0, S, 0))];
            try { world.StepJobs(scheduler, inputs); }
            catch (Exception error) { code = error is RigidBodyException rigid ? rigid.Code : Error(error); }
            Require(code == "RIGID_ANGULAR_SPEED", "crowd-invalid-input-angular-refusal");
            Require(world.Tick == 0 && heldStatistics == world.LastStatistics && held.AsSpan().SequenceEqual(world.Save())
                && world.FreshQualityContactsForProbe.Length == 0, "crowd-invalid-input-save-statistics-held-without-final-quality-pass");
            writer.WriteNumber("version", 5); writer.WriteNumber("acceptedTick", world.Tick); writer.WriteString("observedFailure", code);
            writer.WriteBoolean("saveByteExactHeld", true); writer.WriteBoolean("statisticsHeld", true); writer.WriteBoolean("noFinalQualityPass", true);
            writer.WriteString("heldSaveSha256", Hash(held)); writer.WriteString("status", "passed");
        }
        catch (Exception error) { writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); throw; }
        finally { writer.WriteEndObject(); }
    }
    private static byte[] CrowdSaveV4(byte[] current)
    {
        Require(BinaryPrimitives.ReadInt32LittleEndian(current.AsSpan(8, 4)) == 5, "crowd-current-snapshot-v5");
        var legacy = (byte[])current.Clone(); BinaryPrimitives.WriteInt32LittleEndian(legacy.AsSpan(8, 4), 4);
        const string old = "physics-batched-surface-friction-q32-v4-experimental";
        byte[] fingerprint = SHA256.HashData(Encoding.UTF8.GetBytes(old + "|" + Fix64.ContractId
            + "|" + PhysicsMath.ContractId + "|" + PhysicsQuaternion.ContractId + "|" + RigidShapeCollision.ContractId
            + "|" + RigidCollision.ContractId + "|" + RigidJointSolver.ContractId));
        fingerprint.CopyTo(legacy, 12); Rehash(legacy); return legacy;
    }
    private static void CrowdDenseLegacyNonRegression(Utf8JsonWriter writer, JobScheduler scheduler)
    {
        writer.WriteStartObject("dense64V5V4NonRegression");
        try
        {
            var fixture = Make("dense64"); var current = StageWorld(fixture, ScheduleSettings());
            var legacy = BatchedRigidWorld.Load(CrowdSaveV4(current.Save()));
            using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int tick = 0; tick < 32; tick++)
            {
                var input = fixture.Inputs[tick]; current.StepJobs(scheduler, input); legacy.StepJobs(scheduler, input);
                var a = current.Bodies; var b = legacy.Bodies;
                Require(a.Length == b.Length && a.Zip(b).All(p => p.First.State == p.Second.State
                    && p.First.IsStatic == p.Second.IsStatic && p.First.Geometry?.ShapeKind == p.Second.Geometry?.ShapeKind
                    && p.First.Geometry?.Dimensions == p.Second.Geometry?.Dimensions), "crowd-dense64-v5-v4-body-fields-exact");
                Require(current.Contacts.AsSpan().SequenceEqual(legacy.Contacts), "crowd-dense64-v5-v4-complete-contact-fields-exact");
                byte[] converted = CrowdSaveV4(current.Save());
                Require(converted.AsSpan().SequenceEqual(legacy.Save()), "crowd-dense64-v5-v4-complete-authority-exact");
                Require(current.LastStatistics.RecoveryRetryCount == 0 && legacy.LastStatistics.RecoveryRetryCount == 0,
                    "crowd-dense64-no-recovery-needed");
                Require(current.LastStatistics == legacy.LastStatistics, "crowd-dense64-v5-v4-all-statistics-exact");
                trace.AppendData(SHA256.HashData(converted));
            }
            writer.WriteNumber("comparedTicks", 32); writer.WriteNumber("substeps", 1); writer.WriteNumber("velocityIterations", 8);
            writer.WriteNumber("recoveryRetryCount", 0); writer.WriteString("completeConvertedSaveTraceSha256", Convert.ToHexStringLower(trace.GetHashAndReset()));
            writer.WriteString("status", "passed");
        }
        catch (Exception error) { writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); throw; }
        finally { writer.WriteEndObject(); }
    }
    private static void CrowdExhaustedRecovery(Utf8JsonWriter writer, JobScheduler scheduler)
    {
        writer.WriteStartObject("exhaustedV5RecoveryHeld");
        try
        {
            var geometry = RigidGeometry.Sphere(S / 8);
            var a = RigidShapeMassProperties.CreateBody(1, S, geometry, new(-S / 20, S, 0));
            var b = RigidShapeMassProperties.CreateBody(2, S, geometry, new(S / 20, S, 0));
            var world = new BatchedRigidWorld([a, b], [], [], default, new() { Substeps = 1, VelocityIterations = 8 });
            byte[] held = world.Save(); var heldStatistics = world.LastStatistics; string? code = null;
            try { world.StepJobs(scheduler); }
            catch (Exception error) { code = error is RigidBodyException rigid ? rigid.Code : Error(error); }
            Require(code == "BATCHED_CONTACT_RESIDUAL", "crowd-exhausted-recovery-contact-refusal");
            Require(world.Tick == 0 && heldStatistics == world.LastStatistics && held.AsSpan().SequenceEqual(world.Save()),
                "crowd-exhausted-recovery-save-statistics-held");
            var fresh = world.FreshQualityContactsForProbe;
            Require(fresh.Any(c => c.PenetrationRaw > ContactCap), "crowd-exhausted-recovery-last-fresh-contact-still-over-cap");
            writer.WriteNumber("acceptedTick", world.Tick); writer.WriteNumber("initialOverlapRaw", S / 4 - 2 * (S / 20));
            writer.WriteNumber("lastFreshMaximumPenetrationRaw", fresh.Max(c => c.PenetrationRaw)); writer.WriteString("observedFailure", code);
            writer.WriteBoolean("saveByteExactHeld", true); writer.WriteBoolean("statisticsHeld", true); writer.WriteString("heldSaveSha256", Hash(held));
            writer.WriteString("status", "passed");
        }
        catch (Exception error) { writer.WriteString("status", "failed"); writer.WriteString("failure", Error(error)); throw; }
        finally { writer.WriteEndObject(); }
    }
}
