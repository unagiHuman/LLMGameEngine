using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Authoring;
using Engine.Contracts;
using Engine.Simulation;

internal static class EcsProbe
{
    private const string SuiteVersion = "w6-ecs-probe-v1";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    public static int Run(string path)
    {
        EcsManifest fixture;
        byte[] bytes;
        SceneIr scene;
        RecordedTickInput[] inputs;
        try
        {
            if (new FileInfo(path).Length is 0 or > 262144) throw new InvalidDataException("ECS fixture size limit.");
            bytes = File.ReadAllBytes(path);
            if (bytes.Length is 0 or > 262144) throw new InvalidDataException("ECS fixture size limit.");
            fixture = JsonSerializer.Deserialize(bytes, EcsJsonContext.Default.EcsManifest)
                ?? throw new InvalidDataException("ECS fixture object required.");
            if (fixture.SchemaVersion != 1 || fixture.SuiteVersion != SuiteVersion || fixture.Ticks != 120 ||
                fixture.ExpectedPositionRule != "forward-60-backward-60" || fixture.DtRaw != "71582788" ||
                fixture.Inputs is not { Length: 2 } || fixture.Inputs.Any(input => input is null) ||
                fixture.Inputs[0].Tick != 1 || fixture.Inputs[1].Tick != 61 ||
                fixture.Inputs[0].VelocityRaw != "4294967296" || fixture.Inputs[1].VelocityRaw != "-4294967296" ||
                fixture.Inputs.Any(input => input.Target != fixture.WalkerId || input.AccelerationRaw != "0"))
                throw new InvalidDataException("Unsupported frozen ECS fixture.");
            var compilation = SceneCompiler.Compile(fixture.SceneJsonc);
            scene = compilation.Scene ?? throw new InvalidDataException("ECS scene must compile successfully.");
            var fixtureWalker = EntityId.Parse(fixture.WalkerId);
            var fixtureAnchor = EntityId.Parse(fixture.AnchorId);
            if (scene.Entities.Count != 2 || fixtureWalker == fixtureAnchor || !scene.Entities.Any(entity => entity.Id == fixtureWalker) ||
                !scene.Entities.Any(entity => entity.Id == fixtureAnchor)) throw new InvalidDataException("ECS scene identity set mismatch.");
            _ = Raw(fixture.ExpectedRadiusRaw);
            _ = Raw(fixture.ExpectedAnchorPositionRaw);
            _ = Raw(fixture.ExpectedFinalPositionRaw);
            _ = Raw(fixture.ExpectedFinalVelocityRaw);
            inputs = fixture.Inputs.Select(input => new RecordedTickInput(input.Tick,
                new[] { new MotionInput(EntityId.Parse(input.Target), input.VelocityRaw is null ? null : Raw(input.VelocityRaw),
                    input.AccelerationRaw is null ? null : Raw(input.AccelerationRaw)) })).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or JsonException or FormatException or WorldValidationException)
        {
            Console.Error.WriteLine($"ECS fixture error: {error.Message}");
            return 1;
        }

        var observations = new List<EcsObservation>();
        var first = HeadlessRunner.Run(scene, fixture.Ticks, inputs);
        var second = HeadlessRunner.Run(scene, fixture.Ticks, inputs);
        var walker = EntityId.Parse(fixture.WalkerId);
        var anchor = EntityId.Parse(fixture.AnchorId);
        var running = new DeterministicWorld(scene);
        for (var tick = 0; tick <= fixture.Ticks; tick++)
        {
            var snapshot = tick == 0 ? running.CaptureState() : running.Step(inputs.FirstOrDefault(input => input.Tick == tick)?.Inputs);
            var bodies = running.QueryCanonical();
            var body = bodies.Single(item => item.Id == walker);
            var anchorBody = bodies.Single(item => item.Id == anchor);
            var expectedPosition = checked((long)(tick <= 60 ? tick : 120 - tick) * Raw(fixture.DtRaw));
            var expectedVelocity = tick == 0 ? 0L : tick <= 60 ? 4_294_967_296L : -4_294_967_296L;
            var expectedRadius = Raw(fixture.ExpectedRadiusRaw);
            var passed = body.PositionRaw == expectedPosition && body.VelocityRaw == expectedVelocity &&
                body.RadiusRaw == expectedRadius && body.AccelerationRaw == 0 && anchorBody.PositionRaw == Raw(fixture.ExpectedAnchorPositionRaw) &&
                anchorBody.VelocityRaw == 0 && snapshot.CanonicalJson == first.States[tick].CanonicalJson &&
                snapshot.CanonicalJson == second.States[tick].CanonicalJson && snapshot.Sha256 == Hash(snapshot.CanonicalJson) &&
                snapshot.Tick == tick && first.States[tick].Sha256 == second.States[tick].Sha256;
            Check(observations, "tick-" + tick.ToString("D4", Invariant), passed,
                Text(body.PositionRaw) + ":" + Text(body.VelocityRaw) + ":" + Text(body.RadiusRaw) + ":" + snapshot.Sha256);
        }
        var finalBody = running.QueryCanonical().Single(item => item.Id == walker);
        Check(observations, "frozen-final-raw", Text(finalBody.PositionRaw) == fixture.ExpectedFinalPositionRaw &&
            Text(finalBody.VelocityRaw) == fixture.ExpectedFinalVelocityRaw, Text(finalBody.PositionRaw) + ":" + Text(finalBody.VelocityRaw));
        var zero = HeadlessRunner.Run(scene, 0);
        Check(observations, "zero-tick-initial", zero.States.Count == 1 && zero.States[0].Tick == 0 &&
            zero.States[0].CanonicalJson == new DeterministicWorld(scene).CaptureState().CanonicalJson, zero.States[0].Sha256);
        Check(observations, "fixed-system-order", string.Join(",", DeterministicWorld.SystemOrder) ==
            "apply-inputs,one-axis-motion,flush-deferred-structure" && DeterministicWorld.TickDeltaRaw == Raw(fixture.DtRaw),
            string.Join(",", DeterministicWorld.SystemOrder) + ":" + Text(DeterministicWorld.TickDeltaRaw));

        var extra = new AuthoringEntityIr(EntityId.Parse("00000001-0000-4000-8000-000000000001"), "New body", 123,
            4_294_967_296, 4_294_967_296, null);
        var other = extra with { Id = EntityId.Parse("00000002-0000-4000-8000-000000000001"), Name = "Other body" };
        var lifecycle = new DeterministicWorld(scene);
        lifecycle.TryGetHandle(walker, out var oldHandle);
        lifecycle.DestroyEntity(oldHandle);
        var replacement = lifecycle.CreateEntity(extra);
        var replacementBody = lifecycle.Get(replacement);
        Check(observations, "generation-reuse-clears-storage", replacement.Index == oldHandle.Index &&
            replacement.Generation == oldHandle.Generation + 1 && replacementBody.Id == extra.Id &&
            replacementBody.PositionRaw == 123 && replacementBody.VelocityRaw == 4_294_967_296 &&
            replacementBody.AccelerationRaw == 0, Handle(replacement) + ":" + replacementBody.Id);
        Reject(observations, "stale-handle-get", "ENTITY_HANDLE_STALE", () => lifecycle.Get(oldHandle), lifecycle);
        lifecycle.DestroyEntity(replacement);
        Reject(observations, "double-destroy", "ENTITY_HANDLE_STALE", () => lifecycle.DestroyEntity(replacement), lifecycle);
        var sorting = new DeterministicWorld(scene);
        var unsortedHandle = sorting.CreateEntity(extra);
        Check(observations, "query-uuid-order", unsortedHandle.Index == 2 && sorting.QueryCanonical()[0].Id == extra.Id &&
            sorting.QueryCanonical().Select(item => item.Id).SequenceEqual(sorting.QueryCanonical().Select(item => item.Id).Order()),
            string.Join(",", sorting.QueryCanonical().Select(item => item.Id)));
        var free = new DeterministicWorld(scene);
        free.TryGetHandle(walker, out var freeA);
        free.TryGetHandle(anchor, out var freeB);
        free.DestroyEntity(freeB);
        free.DestroyEntity(freeA);
        var freeFirst = free.CreateEntity(extra);
        var freeSecond = free.CreateEntity(other);
        Check(observations, "allocator-lowest-free-slot", freeFirst.Index == 0 && freeSecond.Index == 1,
            Handle(freeFirst) + ":" + Handle(freeSecond));
        var deferred = new DeterministicWorld(scene);
        deferred.QueueCreate(extra);
        Check(observations, "deferred-not-visible-before-boundary", deferred.PendingCount == 1 && deferred.Count == 2 &&
            !deferred.TryGetHandle(extra.Id, out _), deferred.CaptureState().Sha256);
        deferred.Step();
        deferred.TryGetHandle(extra.Id, out var born);
        Check(observations, "deferred-create-at-boundary", deferred.Count == 3 && deferred.PendingCount == 0 &&
            deferred.Tick == 1 && deferred.Get(born).PositionRaw == 123, deferred.CaptureState().Sha256);
        deferred.Step();
        Check(observations, "new-body-integrates-next-tick", deferred.Get(born).PositionRaw == 123 + DeterministicWorld.TickDeltaRaw,
            Text(deferred.Get(born).PositionRaw));

        var batch = new DeterministicWorld(scene);
        batch.TryGetHandle(walker, out var batchHandle);
        batch.QueueDestroy(batchHandle);
        batch.QueueDestroy(batchHandle);
        Reject(observations, "invalid-batch-is-atomic", "ENTITY_HANDLE_STALE", () => batch.Step(), batch);
        Check(observations, "failed-batch-preserves-pending", batch.Tick == 0 && batch.Count == 2 && batch.PendingCount == 2,
            batch.CaptureState().Sha256);
        batch.ClearPending();
        batch.QueueDestroy(batchHandle);
        batch.QueueCreate(extra);
        batch.Step();
        batch.TryGetHandle(extra.Id, out var reused);
        Check(observations, "fifo-destroy-create-reuses-slot", reused.Index == batchHandle.Index &&
            reused.Generation == batchHandle.Generation + 1 && batch.Count == 2 && batch.PendingCount == 0, Handle(reused));

        var referenceScene = new SceneIr(scene.SchemaVersion, scene.Revision, scene.SceneId, scene.NumericContract,
            scene.Entities.Select(item => item.Id == walker ? item with { Reference = anchor } : item));
        var reference = new DeterministicWorld(referenceScene);
        reference.TryGetHandle(anchor, out var referenceTarget);
        reference.QueueDestroy(referenceTarget);
        Reject(observations, "deferred-reference-validation-atomic", "REFERENCE_UNRESOLVED", () => reference.Step(), reference);
        var inputWorld = new DeterministicWorld(scene);
        Reject(observations, "input-target-unresolved", "INPUT_TARGET_UNRESOLVED", () => inputWorld.Step(
            new[] { new MotionInput(extra.Id, 0) }), inputWorld);
        Reject(observations, "input-duplicate-target", "INPUT_DUPLICATE_TARGET", () => inputWorld.Step(
            new[] { new MotionInput(walker, 1), new MotionInput(walker, 2) }), inputWorld);
        Reject(observations, "overflow-tick-is-atomic", "OverflowException", () => inputWorld.Step(
            new[] { new MotionInput(walker, long.MaxValue, long.MaxValue) }), inputWorld);
        Reject(observations, "system-structural-mutation-forbidden", "SYSTEM_STRUCTURAL_MUTATION_FORBIDDEN",
            () => inputWorld.ExecuteReadOnlySystem(world => world.CreateEntity(extra)), inputWorld);
        Reject(observations, "input-iterator-cannot-mutate-world", "SYSTEM_STRUCTURAL_MUTATION_FORBIDDEN",
            () => inputWorld.Step(MaliciousInput(inputWorld, walker)), inputWorld);

        var resetWorld = new DeterministicWorld(scene);
        resetWorld.TryGetHandle(walker, out var resetOld);
        resetWorld.DestroyEntity(resetOld);
        var resetReplacement = resetWorld.CreateEntity(extra);
        var resetExtraSlot = resetWorld.CreateEntity(other);
        resetWorld.QueueDestroy(resetReplacement);
        resetWorld.Reset();
        resetWorld.TryGetHandle(walker, out var afterReset);
        Check(observations, "reset-restores-values-invalidates-handles", resetWorld.Tick == 0 && resetWorld.Count == 2 &&
            resetWorld.PendingCount == 0 && afterReset.Generation > resetReplacement.Generation &&
            resetWorld.Get(afterReset).PositionRaw == 0 && resetWorld.Get(afterReset).VelocityRaw == 0,
            Handle(afterReset) + ":" + resetWorld.CaptureState().Sha256);
        Reject(observations, "reset-original-handle-stale", "ENTITY_HANDLE_STALE", () => resetWorld.Get(resetOld), resetWorld);
        Reject(observations, "reset-reused-handle-stale", "ENTITY_HANDLE_STALE", () => resetWorld.Get(resetReplacement), resetWorld);
        var afterResetExtra = resetWorld.CreateEntity(other);
        Check(observations, "reset-high-water-generation-retained", afterResetExtra.Index == resetExtraSlot.Index &&
            afterResetExtra.Generation > resetExtraSlot.Generation, Handle(afterResetExtra));
        Reject(observations, "reset-extra-slot-handle-stale", "ENTITY_HANDLE_STALE", () => resetWorld.Get(resetExtraSlot), resetWorld);
        Reject(observations, "headless-negative-tick-count", "TICK_COUNT_RANGE", () => HeadlessRunner.Run(scene, -1), null);
        Reject(observations, "headless-duplicate-input-tick", "INPUT_TIMELINE_INVALID", () => HeadlessRunner.Run(scene, 1,
            new[] { new RecordedTickInput(1, Array.Empty<MotionInput>()), new RecordedTickInput(1, Array.Empty<MotionInput>()) }), null);

        var unicodeWorld = new DeterministicWorld(scene);
        Reject(observations, "create-high-surrogate-rejected", "ENTITY_DATA_INVALID",
            () => unicodeWorld.CreateEntity(extra with { Name = "\uD800" }), unicodeWorld);
        Reject(observations, "create-low-surrogate-rejected", "ENTITY_DATA_INVALID",
            () => unicodeWorld.CreateEntity(extra with { Name = "\uDC00" }), unicodeWorld);
        Reject(observations, "pending-high-surrogate-rejected", "ENTITY_DATA_INVALID",
            () => unicodeWorld.QueueCreate(extra with { Name = "\uD800" }), unicodeWorld);
        Reject(observations, "pending-low-surrogate-rejected", "ENTITY_DATA_INVALID",
            () => unicodeWorld.QueueCreate(extra with { Name = "\uDC00" }), unicodeWorld);
        var pairedWorld = new DeterministicWorld(scene);
        var replacementWorld = new DeterministicWorld(scene);
        var pairedHandle = pairedWorld.CreateEntity(extra with { Name = "\uD83D\uDE00" });
        var replacementHandle = replacementWorld.CreateEntity(extra with { Name = "\uFFFD" });
        Check(observations, "valid-unicode-pair-lossless", pairedWorld.Get(pairedHandle).Name == "\uD83D\uDE00" &&
            replacementWorld.Get(replacementHandle).Name == "\uFFFD" &&
            pairedWorld.CaptureState().Sha256 != replacementWorld.CaptureState().Sha256,
            pairedWorld.CaptureState().Sha256 + ":" + replacementWorld.CaptureState().Sha256);
        var pairedPending = new DeterministicWorld(scene);
        var replacementPending = new DeterministicWorld(scene);
        pairedPending.QueueCreate(extra with { Name = "\uD83D\uDE00" });
        replacementPending.QueueCreate(extra with { Name = "\uFFFD" });
        Check(observations, "pending-valid-unicode-pair-lossless", pairedPending.PendingCount == 1 && replacementPending.PendingCount == 1 &&
            pairedPending.CaptureState().Sha256 != replacementPending.CaptureState().Sha256,
            pairedPending.CaptureState().Sha256 + ":" + replacementPending.CaptureState().Sha256);

        var states = first.States.Select(item => new EcsTickState(Text(item.Tick), item.CanonicalJson, item.Sha256)).ToArray();
        var manifestHash = Hash(bytes);
        var payload = new StringBuilder("suiteVersion=" + SuiteVersion + "\nmanifestSha256=" + manifestHash + "\n");
        foreach (var state in states) payload.Append("state=").Append(state.Tick).Append('\t').Append(state.CanonicalJson).Append('\n');
        foreach (var item in observations) payload.Append(JsonSerializer.Serialize(item, EcsJsonContext.Default.EcsObservation)).Append('\n');
        var failed = observations.Count(item => !item.Passed);
        var report = new EcsProbeReport(1, "engine.ecs.probe", SuiteVersion, DeterministicWorld.ContractId, manifestHash,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeInformation.ProcessArchitecture.ToString(),
            RuntimeInformation.RuntimeIdentifier, Environment.Version.ToString(), failed == 0 ? "passed" : "failed",
            observations.Count - failed, failed, Hash(payload.ToString()), payload.ToString(), observations.ToArray(), states,
            ["W6 is a single-thread identity and one-axis sphere-motion world, without collision or a generic component registry.",
             "Handles are local to one World; cross-World handle use is unsupported.",
             "Reset restores authoring values and advances generations; a fresh World is required for fresh-run byte replay.",
             "Tick dt is quantized Q32.32 raw 71582788, not exact rational 1/60 or a wall-clock delta.",
             "ARM64 and other platforms remain unverified by this Windows-first run."]);
        Console.WriteLine(JsonSerializer.Serialize(report, EcsJsonContext.Default.EcsProbeReport));
        return failed == 0 ? 0 : 1;
    }

    private static IEnumerable<MotionInput> MaliciousInput(DeterministicWorld world, EntityId id)
    {
        world.TryGetHandle(id, out var handle);
        world.QueueDestroy(handle);
        yield return new MotionInput(id, 0);
    }
    private static void Reject(List<EcsObservation> observations, string id, string expected, Action action, DeterministicWorld? world)
    {
        var before = world?.CaptureState().CanonicalJson;
        string? error = null;
        try { action(); }
        catch (WorldValidationException exception) { error = exception.Code; }
        catch (OverflowException) { error = "OverflowException"; }
        var after = world?.CaptureState().CanonicalJson;
        observations.Add(new EcsObservation(id, error == expected && before == after, error, after ?? "no-world"));
    }
    private static void Check(List<EcsObservation> observations, string id, bool passed, string actual) =>
        observations.Add(new EcsObservation(id, passed, null, actual));
    private static string Handle(EntityHandle handle) => handle.Index.ToString(Invariant) + ":" + handle.Generation.ToString(Invariant);
    private static long Raw(string text)
    {
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, Invariant, out var value) || Text(value) != text)
            throw new InvalidDataException("ECS raw values require canonical Int64 strings.");
        return value;
    }
    private static string Text(long value) => value.ToString(Invariant);
    private static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
internal sealed record EcsManifest(int SchemaVersion, string SuiteVersion, string SceneJsonc, int Ticks,
    string WalkerId, string AnchorId, string DtRaw, string ExpectedPositionRule, string ExpectedRadiusRaw,
    string ExpectedAnchorPositionRaw, string ExpectedFinalPositionRaw, string ExpectedFinalVelocityRaw, EcsInputFixture[] Inputs);
internal sealed record EcsInputFixture(int Tick, string Target, string? VelocityRaw, string? AccelerationRaw);
internal sealed record EcsObservation(string Id, bool Passed, string? Error, string Actual);
internal sealed record EcsTickState(string Tick, string CanonicalJson, string Sha256);
internal sealed record EcsProbeReport(int SchemaVersion, string Event, string SuiteVersion, string ContractId, string ManifestSha256,
    string Mode, string Architecture, string RuntimeIdentifier, string RuntimeVersion, string Status, int PassedCases,
    int FailedCases, string RawFingerprint, string RawPayload, EcsObservation[] Observations, EcsTickState[] States, string[] Limitations);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16)]
[JsonSerializable(typeof(EcsManifest))]
[JsonSerializable(typeof(EcsProbeReport))]
[JsonSerializable(typeof(EcsObservation))]
internal partial class EcsJsonContext : JsonSerializerContext;
