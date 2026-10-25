using System.Diagnostics;
using System.Runtime.CompilerServices;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class LiveShowcaseProgram
{
    // Only engine-owned Plan values cross to the GPU lane. The private module remains
    // Main-owned; unsupported contracts continue through complete candidate preparation.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryColorShaderReload(LiveCpuPreparedReload prepared, LiveRenderOwner active,
        ref RenderLiveCandidate? module, List<WeakReference> retired, bool savePipeline,
        Action drain, out LiveReloadRecord result)
    {
        result = prepared.Record;
        if (savePipeline || module?.Instance is not IRenderLiveDeltaModule
            || prepared.Candidate?.Instance is not IRenderLiveDeltaModule || active.Declaration is null
            || prepared.RendererRequest!.ValidateFiniteReference)
            return false;

        var watch = Stopwatch.StartNew();
        var timing = new LiveMainSwitchTiming(); result.MainSwitchTiming = timing;
        var oldCandidate = module;
        RenderLiveCandidate? candidate = null;
        try
        {
            var request = prepared.RendererRequest!;
            var oldModule = oldCandidate.Instance;
            var oldScene = oldModule.Frame(prepared.Request.Elapsed);
            if (oldModule is IRenderLiveView oldView) oldView.SetViewCamera(oldScene.Camera);
            var before = LiveDeclarationDelta.WithFrame(active.Declaration,
                new(oldScene, oldModule.SceneId, 1, CollectParameters(oldModule, prepared.Request.Elapsed)));
            timing.ActiveFrameMilliseconds = watch.Elapsed.TotalMilliseconds;
            var stage = Stopwatch.StartNew();
            var delta = LiveDeclarationDelta.CompareColorShaderReplacement(before, request, prepared.DeclarationSnapshot);
            timing.ClassificationMilliseconds = stage.Elapsed.TotalMilliseconds;
            result.ColorShaderReplacementReason = delta.Reason;
            if (!delta.Compatible) return false;

            // Taking the private module cannot fail after a successful GPU commit.
            // No module code is invoked between the commit and the pointer exchange.
            candidate = prepared.TakeCandidate();
            stage.Restart();
            result.ColorShaderReplacement = active.TryReplaceColorShader(delta.Candidate!.BindingPlan,
                request.FiniteValidationShaderPath);
            timing.GpuOwnerCallMilliseconds = stage.Elapsed.TotalMilliseconds;
            var replacement = result.ColorShaderReplacement;
            if (!replacement.Supported)
            {
                // Restore CPU ownership for the complete-candidate fallback.
                prepared.ReturnCandidate(candidate); candidate = null;
                result.ColorShaderReplacementReason = replacement.Code;
                return false;
            }
            result.ChangeKind = "LIVE_COLOR_SHADER_REPLACEMENT";
            result.PreparationMode = "resident-cpu-same-device-color-shader";
            result.RendererMilliseconds = replacement.PreparationMilliseconds;
            result.GpuValidationMilliseconds = replacement.ValidationMilliseconds;
            result.FiniteReadbackBytes = replacement.HostMappedBytes;
            result.GpuValidationMode = "private-color-closure-all-float-16b";
            if (!replacement.Applied)
            {
                result.Failure = replacement.Code;
                return true;
            }
            // The installed Plan keeps the accepted resource owners and replaces only
            // the cooked Shader. Future numeric updates must use those actual bindings.
            stage.Restart();
            delta.Candidate.BindingPlan = replacement.AcceptedBindingPlan
                ?? throw new RenderContractException("LIVE_COLOR_SHADER_ACCEPTED_BINDINGS_REQUIRED");
            active.Declaration = delta.Candidate;
            active.RebindModuleValues = true;
            module = candidate; candidate = null;
            result.Applied = true; result.RendererReused = true;
            result.PassIds = request.Descriptor.PipelinePaths!.ColorPipeline!.Inspect().Select(p => p.Id).ToArray();
            result.HistoryCount = 0; result.InitialHistoryGenerations = [];
            retired.Add(oldCandidate.LoadContextWeakReference); oldCandidate.Dispose();
            timing.AcceptanceMilliseconds = stage.Elapsed.TotalMilliseconds;
            // Reuse the same sharing connection. Drain old replies only after successful
            // acceptance so the first-new-Present receipt belongs to the new revision.
            stage.Restart(); drain(); timing.PresentationDrainMilliseconds = stage.Elapsed.TotalMilliseconds;
            return true;
        }
        finally
        {
            if (candidate is not null) { retired.Add(candidate.LoadContextWeakReference); candidate.Dispose(); }
            result.MainSwitchMilliseconds = watch.Elapsed.TotalMilliseconds;
            result.TotalMilliseconds += result.MainSwitchMilliseconds;
        }
    }
}
