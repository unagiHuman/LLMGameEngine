using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryIncrementalReload(LiveCpuPreparedReload prepared, LiveRenderOwner active,
        ref RenderLiveCandidate? module, List<WeakReference> retired, bool savePipeline,
        Action drain, out LiveReloadRecord result)
    {
        result = prepared.Record;
        if (savePipeline || module?.Instance is not IRenderLiveDeltaModule
            || prepared.Candidate?.Instance is not IRenderLiveDeltaModule || active.Declaration is null)
        { result.PreparationReason = "LIVE_DELTA_NOT_ENABLED"; return false; }
        if (RenderTargetProfileJson.Write((module.Instance as IRenderLiveTargetProfile)?.Profile ?? RenderTargetProfile.WindowsDeferred)
            != RenderTargetProfileJson.Write((prepared.Candidate.Instance as IRenderLiveTargetProfile)?.Profile ?? RenderTargetProfile.WindowsDeferred))
        { result.ChangeKind = "LIVE_DELTA_TARGET_CHANGED"; return false; }
        var preflight = Stopwatch.StartNew();
        var record = result;
        bool declarationCompatible; string reason;
        try
        {
            declarationCompatible = LiveStructuralPreparation.TryProceed(active.Declaration,
                prepared.RendererRequest!, () => { preflight.Stop(); record.IncrementalDrainCount++; drain(); }, out reason,
                prepared.DeclarationSnapshot);
        }
        finally
        {
            record.IncrementalPreflightMilliseconds = preflight.Elapsed.TotalMilliseconds;
            record.TotalMilliseconds += record.IncrementalPreflightMilliseconds;
        }
        result.ChangeKind = reason;
        if (!declarationCompatible) return false;
        var watch = Stopwatch.StartNew();
        var oldCandidate = module;
        var oldModule = oldCandidate.Instance;
        var request = prepared.RendererRequest!;
        var oldScene = oldModule.Frame(prepared.Request.Elapsed);
        if (oldModule is IRenderLiveView oldView) oldView.SetViewCamera(oldScene.Camera);
        var before = LiveDeclarationDelta.WithFrame(active.Declaration,
            new(oldScene, oldModule.SceneId, 1, CollectParameters(oldModule, prepared.Request.Elapsed)));
        var delta = LiveDeclarationDelta.Compare(before, request, prepared.DeclarationSnapshot);
        result.ChangeKind = delta.Reason;
        if (!delta.Compatible) return false;
        // Snapshot the actual current GPU-owner values, rather than an initial declaration's clock.
        var previous = active.ExportColorPipeline();
        var rollback = previous.Inspect().Where(p => p.ShaderCacheKey is not null)
            .Select(p => new RenderShaderParameterUpdate(p.Id, previous.ShaderValues(p.Id, p.Uniforms))).ToArray();
        var updates = delta.UniformUpdates.Select(p => new RenderShaderParameterUpdate(p.PassId,
            delta.Candidate!.BindingPlan.ShaderValues(p.PassId, p.Values))).ToArray();
        try
        {
            foreach (var update in updates) active.SetShaderParameters(update.PassId, update.Values);
            if (delta.RequiresHistoryReset) active.ResetTemporalHistory("live-declaration-delta");
            result.PassIds = active.InspectColorPipeline().Select(p => p.Id).ToArray();
            var histories = active.InspectColorHistory();
            result.HistoryCount = histories.Length;
            result.InitialHistoryGenerations = histories.Select(h => h.Generation).ToArray();
            var candidate = prepared.TakeCandidate();
            active.Declaration = delta.Candidate;
            active.RebindModuleValues = true;
            module = candidate;
            retired.Add(oldCandidate.LoadContextWeakReference);
            result.Applied = true; result.RendererReused = true; result.GpuValidationMode = "accepted-numeric-contract";
            oldCandidate.Dispose();
        }
        catch
        {
            foreach (var update in rollback) active.SetShaderParameters(update.PassId, update.Values);
            throw;
        }
        finally { result.MainSwitchMilliseconds = watch.Elapsed.TotalMilliseconds; result.TotalMilliseconds += result.MainSwitchMilliseconds; }
        return true;

    }
}

/// <summary>Check immutable declaration contracts before waiting on the active renderer.
/// Animated CPU geometry still needs a same-clock old-module Frame after the drain,
/// rather than comparison against the initial acceptance frame.</summary>
internal static class LiveStructuralPreparation
{
    internal static bool TryProceed(LiveDeclarationSnapshot accepted,
        PreparedRendererDeclarationRequest candidate, Action drain, out string reason,
        LiveDeclarationSnapshot? prepared = null)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(drain);
        var delta = LiveDeclarationDelta.CompareDeclaration(accepted, candidate, prepared);
        reason = delta.Reason;
        if (!delta.Compatible) return false;
        drain();
        return true;
    }
}
