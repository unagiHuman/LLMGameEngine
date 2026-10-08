using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    internal static void AtmosphereRuntimeCpuChecks()
    {
        static void FinishWorker(AtmosphereRuntimeController controller)
        {
            if (!controller.Completion.Wait(TimeSpan.FromSeconds(10))) throw new RenderContractException("VERIFY_ATMOSPHERE_RUNTIME_WORKER_TIMEOUT");
        }
        static AtmosphereUpdateGeneration Ready(AtmosphereRuntimeController controller, long clock)
        {
            controller.Advance(clock); FinishWorker(controller); controller.Advance(clock);
            return controller.ReadyGeneration ?? throw new RenderContractException("VERIFY_ATMOSPHERE_RUNTIME_READY");
        }
        var settings = new AtmosphereIntegrationSettings { ViewSamples = 16, SunSamples = 8,
            MultipleScattering = new() { AltitudeSamples = 4, SunZenithSamples = 8, DirectionSamples = 16, GroundHemisphereSamples = 8 } };
        var options = new AtmosphereRuntimeOptions { SkyFaceSize = 1, DiffuseSize = 1, SpecularSize = 1, EnvironmentSamples = 4,
            MinimumIntervalTicks = 10, MaximumPreparedPayloadBytes = 64 * 1024 };
        var parameters = new AtmosphereParameters();
        var first = new AtmosphereUpdateSource(1, parameters, settings);
        var second = new AtmosphereUpdateSource(2, parameters with { SunDirection = Vector3.UnitX, SolarIrradiance = new(2f) }, settings);
        var third = new AtmosphereUpdateSource(3, parameters with { SunDirection = -Vector3.UnitY, SolarIrradiance = new(3f), ObserverAltitudeMetres = 5f }, settings);
        using var controller = new AtmosphereRuntimeController(options);
        Check("atmosphere-runtime-source-owned-identity", first.InputSha256 == new AtmosphereUpdateSource(20, parameters, settings).InputSha256
            && first.InputSha256 != second.InputSha256 && second.InputSha256 != third.InputSha256
            && !ReferenceEquals(first.Parameters, parameters) && !ReferenceEquals(first.Settings, settings),
            "Validated immutable inputs have deterministic content identity independent of revision and own their parameter/settings records.");
        controller.ObserveSource(first); controller.Advance(0);
        controller.ObserveSource(second); controller.ObserveSource(third);
        FinishWorker(controller); var coalesced = controller.Advance(0);
        Check("atmosphere-runtime-latest-only-interval", coalesced.StartedRequests == 1 && coalesced.DiscardedRequests == 1
            && coalesced.CoalescedSources == 1 && coalesced.Dirty && controller.ReadyGeneration is null
            && controller.Advance(9).StartedRequests == 1 && controller.Accepted is null,
            "One active source and one latest dirty notification are retained; stale work cannot publish and start-to-start interval is enforced.");
        var failedCandidate = Ready(controller, 10);
        Check("atmosphere-runtime-complete-private-ready", failedCandidate.Bundle.Source.Revision == 3 && controller.Accepted is null
            && ReferenceEquals(failedCandidate.Bundle.Model, failedCandidate.Bundle.Sky.Model)
            && failedCandidate.Bundle.Environment.SourceContentSha256 == failedCandidate.Bundle.Sky.Radiance.ContentSha256
            && failedCandidate.Bundle.Transport is null && failedCandidate.Bundle.PreparedPayloadBytes == 288,
            "A Ready generation contains the exact model, displayed Sky and IBL convolution, but is not yet an accepted display source.");
        failedCandidate.RequireCurrent(); controller.Acknowledge(failedCandidate, applied: false, failureCode: "TEST_GPU_CANDIDATE_FAILURE");
        var blocked = controller.Advance(100);
        Check("atmosphere-runtime-failed-candidate-retains", blocked.Stage == AtmosphereRuntimeStage.Failed
            && blocked.Code == "TEST_GPU_CANDIDATE_FAILURE" && blocked.StartedRequests == 2 && blocked.AcceptedRequests == 0
            && controller.Accepted is null, "External candidate failure leaves accepted state unchanged and prevents an automatic retry loop.");
        Reject("atmosphere-runtime-old-request-ack", () => controller.Acknowledge(failedCandidate, true));
        controller.Retry(); var initial = Ready(controller, 100); initial.RequireCurrent(); controller.Acknowledge(initial, true);
        var old = controller.Accepted!;
        Check("atmosphere-runtime-ack-only-publication", ReferenceEquals(old, initial.Bundle) && !controller.Inspect().Dirty
            && controller.Inspect().AcceptedRequests == 1, "Only an exact successful candidate acknowledgment publishes a complete bundle.");

        var fourth = new AtmosphereUpdateSource(4, parameters with { SolarIrradiance = new(4f), ObserverAltitudeMetres = 8f }, settings);
        controller.ObserveSource(fourth); controller.Advance(100);
        Check("atmosphere-runtime-no-early-sun-or-ibl", ReferenceEquals(controller.Accepted, old)
            && controller.Accepted!.Model.Parameters.SunDirection == -Vector3.UnitY
            && controller.Accepted!.Model.Parameters.SolarIrradiance == new Vector3(3f)
            && controller.Accepted!.Model.Parameters.ObserverAltitudeMetres == 5f,
            "Sun, energy, observer and IBL remain the previous complete source while the new source waits or prepares.");
        var replacement = Ready(controller, 110);
        Check("atmosphere-runtime-ready-keeps-old-bundle", ReferenceEquals(controller.Accepted, old)
            && replacement.Bundle.Source.InputSha256 == fourth.InputSha256
            && replacement.Bundle.Environment.SourceContentSha256 == replacement.Bundle.Sky.Radiance.ContentSha256
            && replacement.Bundle.Environment.ContentSha256 != old.Environment.ContentSha256,
            "A changed physical source prepares changed Sky/IBL privately and retains the old accepted bundle through candidate application.");
        replacement.RequireCurrent(); controller.Acknowledge(replacement, true);
        Check("atmosphere-runtime-complete-source-swap", ReferenceEquals(controller.Accepted, replacement.Bundle)
            && controller.Accepted!.Model.Parameters.ObserverAltitudeMetres == 8f && controller.Inspect().AcceptedRequests == 2,
            "One acknowledgment swaps all atmosphere products together.");
        using var foreign = new AtmosphereRuntimeController(options, old);
        foreign.ObserveSource(fourth); var foreignRequest = Ready(foreign, 0);
        Reject("atmosphere-runtime-cross-owner-generation", () => controller.Acknowledge(foreignRequest, true));
        Reject("atmosphere-runtime-double-ack", () => controller.Acknowledge(replacement, true));
        using var stale = new AtmosphereRuntimeController(options, old);
        stale.ObserveSource(fourth); var staleGeneration = Ready(stale, 0);
        stale.ObserveSource(new(5, parameters with { SolarIrradiance = new(5f) }, settings));
        Reject("atmosphere-runtime-stale-before-external-apply", () => staleGeneration.RequireCurrent());
        Reject("atmosphere-runtime-stale-ack", () => stale.Acknowledge(staleGeneration, true));
        stale.Advance(0); var latestCandidate = Ready(stale, 10);
        stale.Acknowledge(latestCandidate, false, "TEST_GPU_CANDIDATE_FAILURE");
        Check("atmosphere-runtime-stale-and-failed-keep-accepted", ReferenceEquals(stale.Accepted, old)
            && stale.Inspect().AcceptedRequests == 0 && stale.Inspect().DiscardedRequests == 1
            && stale.Inspect().Stage == AtmosphereRuntimeStage.Failed,
            "A newer notification invalidates the exact old lease; subsequent GPU candidate failure keeps the prior complete accepted bundle.");
        controller.ObserveSource(new AtmosphereUpdateSource(5, fourth.Parameters, settings));
        Check("atmosphere-runtime-identical-content-no-rebuild", !controller.Inspect().Dirty && controller.Accepted!.Source.Revision == 4
            && controller.Advance(120).StartedRequests == 4,
            "Increasing a notification revision without changing content neither rebuilds nor relabels the actual accepted receipt.");
        Reject("atmosphere-runtime-source-revision", () => controller.ObserveSource(first));
        Reject("atmosphere-runtime-same-revision-mutated-source", () => controller.ObserveSource(new(5, parameters, settings)));
        Reject("atmosphere-runtime-retrograde-clock", () => controller.Advance(119));
        Reject("atmosphere-runtime-negative-clock", () => controller.Advance(-1));
        Reject("atmosphere-runtime-owner-thread", () => Task.Run(() => controller.Inspect()).GetAwaiter().GetResult());

        var groundSource = new AtmosphereUpdateSource(6, parameters with { GroundAlbedo = new(.2f), MultipleScatteringScale = 1f }, settings);
        using var ground = new AtmosphereRuntimeController(options);
        ground.ObserveSource(groundSource); var groundGeneration = Ready(ground, 0);
        Check("atmosphere-runtime-ground-transport-background", groundGeneration.Bundle.Transport is { Size: 8 }
            && ReferenceEquals(groundGeneration.Bundle.Transport!.Model, groundGeneration.Bundle.Model)
            && groundGeneration.Bundle.Transport!.SourceHash == groundGeneration.Bundle.SourceHash
            && groundGeneration.Bundle.Model.MultipleScattering is not null
            && groundGeneration.Bundle.PreparedPayloadBytes == 288 + 4 * 8 * 9 * sizeof(float) + 2 * 8 * 3 * sizeof(float) + 6 * 8 * 8 * 4 * sizeof(float),
            "Ground/multiple preparation includes the complete transport data Cube, both sky illumination tables and their logical payload budget on the worker.");
        using var denied = new AtmosphereRuntimeController(options with { MaximumPreparedPayloadBytes = 287 });
        Reject("atmosphere-runtime-cube-budget", () => denied.ObserveSource(first));
        using var deniedGround = new AtmosphereRuntimeController(options with { MaximumPreparedPayloadBytes = 288 });
        Reject("atmosphere-runtime-ground-transport-budget", () => deniedGround.ObserveSource(groundSource));
        var groundOnlyWide = new AtmosphereUpdateSource(1, parameters with { GroundAlbedo = new(.2f) }, settings with
            { MultipleScattering = settings.MultipleScattering with { SunZenithSamples = 32 } });
        using var deniedWideGround = new AtmosphereRuntimeController(options);
        Check("atmosphere-runtime-ground-only-wide-estimate", options.EstimatePreparedPayloadBytes(groundOnlyWide)
            == 288 + 32 * 3 * sizeof(float) + 6 * 32 * 32 * 4 * sizeof(float),
            "Ground-only transport preserves every authored solar knot; it does not silently shrink a 32-column grid to an 8px Cube.");
        Reject("atmosphere-runtime-ground-only-wide-budget", () => deniedWideGround.ObserveSource(groundOnlyWide));
        Check("atmosphere-runtime-budget-no-partial-start", denied.Inspect().StartedRequests == 0 && !denied.Inspect().Dirty
            && deniedGround.Inspect().StartedRequests == 0, "Unsupported payloads are rejected before mutation or Task.Run; no silent quality reduction occurs.");

        var dense = new AtmosphereUpdateSource(6, parameters with { PlanetRadiusMetres = 1_000_000f, AtmosphereRadiusMetres = 2_000_000f,
            RayleighScaleHeightMetres = 1_000_000f, RayleighScatteringPerMetre = new(.01f), MieScatteringPerMetre = Vector3.Zero,
            MieAbsorptionPerMetre = Vector3.Zero, OzoneAbsorptionPerMetre = Vector3.Zero, MultipleScatteringScale = 1f }, settings);
        controller.ObserveSource(dense); controller.Advance(130); FinishWorker(controller); var failed = controller.Advance(130);
        var retained = controller.Accepted;
        Check("atmosphere-runtime-preparation-failure-retains", failed.Stage == AtmosphereRuntimeStage.Failed
            && failed.Code == "ATMOSPHERE_MULTIPLE_SCATTERING_NONCONVERGENT" && controller.ReadyGeneration is null
            && ReferenceEquals(retained, replacement.Bundle), "A failed background model cannot publish partial Sky/IBL or replace accepted display state.");
        controller.ObserveSource(new AtmosphereUpdateSource(7, parameters with { SolarIrradiance = new(5f) }, settings));
        controller.Advance(140); controller.Cancel(); FinishWorker(controller);
        Check("atmosphere-runtime-cancel-completion", controller.Inspect().Stage == AtmosphereRuntimeStage.Canceled
            && controller.Completion.IsCompletedSuccessfully && !controller.Inspect().Dirty && controller.ReadyGeneration is null
            && ReferenceEquals(controller.Accepted, retained),
            "Cancel drops pending sources/results without publishing; Completion observes the worker actually ending and accepted state is retained.");
        Reject("atmosphere-runtime-canceled-source", () => controller.ObserveSource(first));
        controller.Dispose(); controller.Dispose();
        Check("atmosphere-runtime-dispose-idempotent", controller.Inspect().Stage == AtmosphereRuntimeStage.Disposed
            && controller.Completion.IsCompletedSuccessfully, "Dispose is idempotent and nonblocking, with explicit completion observation.");
        Reject("atmosphere-runtime-invalid-quality", () => _ = new AtmosphereRuntimeController(options with { SkyFaceSize = 65 }));
        Reject("atmosphere-runtime-invalid-interval", () => _ = new AtmosphereRuntimeController(options with { MinimumIntervalTicks = -1 }));
        Reject("atmosphere-runtime-invalid-budget", () => _ = new AtmosphereRuntimeController(options with { MaximumPreparedPayloadBytes = AtmosphereRuntimeOptions.MaximumPayloadBytes + 1 }));
        Reject("atmosphere-runtime-initial-recipe", () => _ = new AtmosphereRuntimeController(options with { SkyFaceSize = 2 }, old));
        Reject("atmosphere-runtime-invalid-source", () => _ = new AtmosphereUpdateSource(0, parameters with { SolarIrradiance = new(float.NaN) }));
        Reject("atmosphere-runtime-invalid-source-revision", () => _ = new AtmosphereUpdateSource(-1, parameters));
    }
}
