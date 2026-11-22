using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Checks a neutral declaration before cooking, then uses the existing Vulkan color executor.</summary>
public static partial class VulkanRenderAuthoring
{
    public static RenderAuthoringBuildResult Compile(RenderAuthoringPlan declaration, ShaderDevelopmentCooker cooker,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(declaration); ArgumentNullException.ThrowIfNull(cooker);
        var check = RenderTargetSupport.Check(declaration, "windows");
        if (!check.CanExecute) return new(false, null, null, check.Diagnostics, 0, 0);
        int cooked = cooker.CookCount, hits = cooker.CacheHits;
        int diskHits=cooker.PersistentCacheHits,diskMisses=cooker.PersistentCacheMisses,oversize=cooker.PersistentCacheOversizeWrites;
        using var notices = cooker.CollectOversizeNotices();
        RenderAuthoringBuildResult Finish(RenderAuthoringBuildResult result)=>result with {
            Diagnostics=result.Diagnostics.Concat(notices.Notices).ToArray(),
            PersistentCacheHits=cooker.PersistentCacheHits-diskHits,PersistentCacheMisses=cooker.PersistentCacheMisses-diskMisses,
            PersistentCacheOversizeWrites=cooker.PersistentCacheOversizeWrites-oversize,
            PersistentCacheOversizeDiagnostic=cooker.PersistentCacheOversizeWrites>oversize?cooker.PersistentCacheLastOversizeDiagnostic:null };
        string? subject = null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var builder = new ColorPipelineBuilder((RenderResourceProfile)declaration.ResourceProfile);
            if(declaration.ResourceProfile==RenderAuthoringResourceProfile.DeviceBudget)builder.UseDeviceBudget(declaration.BudgetPolicy);
            builder.StorageBudget(declaration.StorageBufferBudget);
            var colors = new Dictionary<string, RenderColor>(StringComparer.Ordinal) { ["extracted"] = builder.SceneColor };
            var deferred = CookDeferred(declaration,cooker,cancellation);
            if(deferred is not null)
            {
                var lightingPasses=declaration.InspectPasses().Where(p=>p.Kind=="gbuffer-lighting").ToArray();
                colors.Add(lightingPasses[0].Output,builder.SceneColor);
                foreach(var pass in lightingPasses.Skip(1))colors.Add(pass.Output,new RenderColor(builder,deferred.Outputs[pass.Id].ResourceId,ShaderSemantic.LinearColor));
            }
            var buffers = declaration.InspectBuffers().ToDictionary(b => b.ResourceId, b => builder.StorageBuffer(b.Id,
                Extent(b.Extent), (RenderBufferUsage)b.Usage, (RenderResourceLifetime)b.Lifetime, (RenderBufferFormat)b.Format), StringComparer.Ordinal);
            var histories = new Dictionary<string, RenderHistory>(StringComparer.Ordinal);
            foreach (var history in declaration.InspectHistories())
            {
                var handle = history.ColorSpace == ShaderSemantic.None ? builder.NumericHistory(history.Id, Extent(history.Extent), history.InitialColor)
                    : builder.History(history.Id, Extent(history.Extent), history.ColorSpace, history.InitialColor);
                builder.HistoryResetScope(handle, (RenderHistoryResetScope)history.ResetScope);
                builder.HistoryAppearanceScope(handle, (RenderHistoryAppearanceScope)history.AppearanceScope);
                histories.Add(history.ResourceId, handle);
            }
            ColorSampleBinding Sample(RenderAuthoringSample sample) => sample.Kind switch
            {
                "textureCube" => ColorSampleBinding.Cube(declaration.InspectCubes().Single(c=>c.ResourceId==sample.ResourceId).Asset),
                "colorBuffer" when histories.TryGetValue(sample.ResourceId, out var history) => ColorSampleBinding.History(history, sample.Filter, sample.Address),
                "colorBuffer" => ColorSampleBinding.Color(colors[sample.ResourceId], sample.Filter, sample.Address),
                "storageBuffer" when histories.TryGetValue(sample.ResourceId, out var history) => ColorSampleBinding.NumericHistory(history, sample.Filter, sample.Address),
                "storageBuffer" => ColorSampleBinding.Buffer(buffers[sample.ResourceId], sample.Filter, sample.Address),
                "depth2D" => ColorSampleBinding.Depth(),
                RenderSurfaceSampling.NormalBufferKind => ColorSampleBinding.NormalBuffer(builder.SceneNormal),
                RenderSurfaceSampling.RoughnessBufferKind => ColorSampleBinding.RoughnessBuffer(builder.SceneRoughness),
                "texture2D" when deferred is not null && declaration.InspectGBuffer() is { } gb && sample.ResourceId.StartsWith(gb.ResourceId+"-",StringComparison.Ordinal)
                    => ColorSampleBinding.Image(builder.DeferredAttachmentImage(deferred,sample.ResourceId[(gb.ResourceId.Length+1)..])),
                RenderIdentitySampling.Kind => ColorSampleBinding.Identity(builder.SceneIdentity),
                RenderMotionSampling.Kind => ColorSampleBinding.Motion(builder.SceneMotion),
                _ => throw new RenderContractException("AUTHORING_SAMPLE_KIND")
            };
            foreach (var pass in declaration.InspectPasses())
            {
                cancellation.ThrowIfCancellationRequested(); subject = "pass:user-" + pass.Id;
                var samples = pass.Samples.ToDictionary(pair => pair.Key, pair => Sample(pair.Value), StringComparer.Ordinal);
                bool packed = pass.Samples.Values.Any(s => buffers.TryGetValue(s.ResourceId, out var b) && b.Format is RenderBufferFormat.R32Float or RenderBufferFormat.Rg32Float)
                    || buffers.TryGetValue(pass.Output, out var destination) && destination.Format is RenderBufferFormat.R32Float or RenderBufferFormat.Rg32Float;
                RenderColor? output = null;
                switch (pass.Kind)
                {
                    case "gbuffer-lighting": break; // Owned same-view producers are attached below, before execution.
                    case "tone": output = builder.ToneMap(pass.Id, colors[pass.Input]); break;
                    case "bloom": output = builder.Bloom(pass.Id, colors[pass.Input]); break;
                    case "fxaa": output = builder.Fxaa(pass.Id, colors[pass.Input]); break;
                    case "shader":
                        var program = pass.Program ?? throw new RenderContractException("AUTHORING_PROGRAM_REQUIRED");
                        var package = cooker.Cook(program, RenderShaderKind.Color, cancellation, packed).Package;
                        output = builder.Shader(pass.Id, colors[pass.Input], package, pass.Uniforms,
                            pass.AuxiliaryInput is { } auxiliary ? colors[auxiliary] : null, samples);
                        break;
                    case "compute":
                        var compute = cooker.Cook(pass.Program ?? throw new RenderContractException("AUTHORING_PROGRAM_REQUIRED"), RenderShaderKind.Compute, cancellation, packed).Package;
                        if (pass.ComputePairOutputs is { } pair)
                            builder.ComputePair(pass.Id, compute, new(pair.FirstName, buffers[pass.Output]), new(pair.SecondName, buffers[pair.SecondResource]),
                                (RenderComputeUpdateMode)pass.UpdateMode, pass.Uniforms, samples);
                        else builder.Compute(pass.Id, compute, buffers[pass.Output], (RenderComputeUpdateMode)pass.UpdateMode, pass.Uniforms, samples);
                        break;
                    case "copy": builder.Copy(pass.Id, buffers[pass.Input], buffers[pass.Output]); break;
                    default: throw new RenderContractException("AUTHORING_PASS_KIND");
                }
                if (output is not null) colors.Add(pass.Output, output);
                foreach (string name in pass.HistoryClockUniforms) builder.HistoryClock("user-" + pass.Id, name);
                foreach (string name in pass.NumericHistoryInputUniforms) builder.NumericHistoryInput("user-" + pass.Id, name);
            }
            foreach (var geometry in declaration.InspectGeometryInputs())
            {
                subject = "mesh:" + geometry.MeshId;
                var buffer = buffers[geometry.ResourceId];
                builder.GeometryVertices(geometry.MeshId, buffer, new(geometry.Bounds.Minimum, geometry.Bounds.Maximum));
                if (geometry.WorldGrid is { } grid) builder.RequireWorldSpaceFixedGrid(geometry.MeshId, buffer, grid.Width, grid.Height, grid.ObjectId);
            }
            foreach (var field in declaration.InspectMaterialInputs())
            {
                subject = "material:" + field.ProgramId + "/" + field.SampleName;
                builder.MaterialField(field.ProgramId, field.SampleName, buffers[field.ResourceId], field.Filter, field.Address);
            }
            var materialPackages = new Dictionary<string, MaterialShaderPackage>(StringComparer.Ordinal);
            foreach (var program in declaration.InspectMaterialPrograms())
            {
                cancellation.ThrowIfCancellationRequested(); subject = "material-program:" + program.Id;
                materialPackages.Add(program.Id, cooker.CookMaterial(program.Fragment, program.Vertex, cancellation: cancellation).Package);
            }
            foreach (var history in declaration.InspectHistories())
            {
                subject = "history:" + history.Id;
                if (buffers.TryGetValue(history.SourceResourceId, out var buffer)) { if(history.ColorSpace==ShaderSemantic.None) builder.StoreHistory(histories[history.ResourceId],buffer); else builder.StoreColorHistory(histories[history.ResourceId],buffer,history.ColorSpace); }
                else builder.StoreHistory(histories[history.ResourceId], colors[history.SourceResourceId]);
            }
            var result = builder.Build(colors[declaration.OutputResource]);
            if(deferred is not null)result=new(result.Passes,result.OutputResource,result.Histories,result.Buffers,result.StorageBufferBudget,result.Images,result.ResourceProfile,result.GeometryInputs,result.MaterialInputs,result.BudgetPolicy){Deferred=deferred};
            var shadows=declaration.InspectShadows().ToDictionary(s=>s.Id,s=>s.Definition,StringComparer.Ordinal);
            return Finish(new(true, result, materialPackages.Count == 0 && shadows.Count==0 ? null : new MaterialProgramLibrary(materialPackages,defaults:null,shadows:shadows,deviceBudget:declaration.ResourceProfile==RenderAuthoringResourceProfile.DeviceBudget?declaration.BudgetPolicy:null), [], cooker.CookCount - cooked, cooker.CacheHits - hits));
        }
        catch (Exception error) when (error is ShaderBuildException or RenderContractException or IOException
            or InvalidDataException or InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, subject, target: "windows",
                connectionPath: subject is null ? [] : [subject]);
            return Finish(new(false, null, null, [diagnostic], cooker.CookCount - cooked, cooker.CacheHits - hits));
        }
    }
    private static RenderBufferExtent Extent(RenderAuthoringBufferExtent value) => new(value.Width, value.Height) { RelativeLevel = value.RelativeLevel };
}

public sealed partial class RenderAuthoringJob
{
    /// <summary>The shared declaration is validated before the first Shader cook. Existing callback APIs are retained.</summary>
    public RenderAuthoringBuildResult Build(RenderAuthoringPlan declaration, CancellationToken cancellation = default)
    { Own(); return VulkanRenderAuthoring.Compile(declaration, cooker, cancellation); }

    /// <summary>Build first, then use the existing renderer transaction. Rejected intent never replaces the active renderer.</summary>
    public RenderAuthoringApplyResult TryApply(PipelineDevelopmentSession session, long expectedRevision,
        RenderAuthoringPlan declaration, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        ForwardFrameInput input, CancellationToken cancellation = default)
    {
        Own(); ArgumentNullException.ThrowIfNull(session);
        if (expectedRevision != session.Revision)
            return new(false, session.Revision, null, null, [RenderingAuthoringDiagnostics.Create("PIPELINE_REVISION_CONFLICT",
                "The active rendering revision changed; inspect it before applying this candidate.",
                expected: expectedRevision.ToString(), actual: session.Revision.ToString(), revision: session.Revision)]);
        var sourceCheck = RenderSceneDocument.Check(input.Scene, declaration, "windows", shadowEnabled: input.ShadowEnabled);
        if (!sourceCheck.CanExecute) return new(false, session.Revision, null, null, sourceCheck.Diagnostics);
        var build = Build(declaration, cancellation);
        if (!build.Succeeded) return new(false, session.Revision, build, null, build.Diagnostics);
        if (cancellation.IsCancellationRequested)
            return new(false, session.Revision, build, null, [RenderingAuthoringDiagnostics.Create("AUTHORING_CANCELLED",
                "Candidate was cancelled before GPU application.", revision: session.Revision)]);
        if (effects.AuthoredPost is not null)
            return new(false, session.Revision, build, null, [RenderingAuthoringDiagnostics.Create("COLOR_PLAN_POST_CONFLICT",
                "Remove the separate authored post package before applying a color plan.", revision: session.Revision)]);
        var applied = session.TryApplyCommonAuthoring(expectedRevision, build.RequirePlan(), build.MaterialPrograms, settings, effects, input);
        var diagnostics = applied.Applied ? Array.Empty<RenderingAuthoringDiagnostic>() : applied.AuthoringDiagnostics.Length > 0
            ? applied.AuthoringDiagnostics : [RenderingAuthoringDiagnostics.Create(applied.Code ?? "AUTHORING_APPLY_FAILED",
                "The candidate was rejected; the previous renderer was retained.", revision: applied.Revision, target: "windows")];
        return new(applied.Applied, applied.Revision, build, applied, diagnostics);
    }
}

public sealed partial class PipelineDevelopmentSession
{
    // A common Forward declaration owns the complete optional library. Null removes a prior library,
    // avoiding stale field declarations when the author returns to a default Material plan.
    internal PipelineApplyResult TryApplyCommonAuthoring(long expectedRevision, ColorPipelinePlan plan, MaterialProgramLibrary? programs,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, ForwardFrameInput input)
    {
        Own();
        return TryApplyCore(expectedRevision, forward with { MaterialPrograms = programs }, settings, effects with { ColorPipeline = plan }, input, null);
    }
}
