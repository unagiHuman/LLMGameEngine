using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    /// <summary>Update primary deferred scene lights without Cook or new GPU resources. Binding IDs/types stay fixed.</summary>
    public void SetDeferredSceneLights(RenderLighting lights)=>SetDeferredSceneLights(lights,false);

    /// <summary>Optionally update every light-bearing extra output (for example an SSGI donor) atomically.
    /// Each selected output must have the same light identity/type/shadow shape; no partial update is accepted.</summary>
    public void SetDeferredSceneLights(RenderLighting lights,bool includeOutputs)
    {
        Own(); ArgumentNullException.ThrowIfNull(lights);
        var target = GBufferLighting(_deferredLighting ?? throw new RenderContractException("DEFERRED_NOT_CONFIGURED"));
        var old = target.Binding.Lighting ?? throw new RenderContractException("RENDER_LIGHT_BINDING_REQUIRED");
        var previous = old.Lights; var next = lights.Lights;
        if (previous.Length != next.Length || previous.Where((l, i) => l.Id != next[i].Id || l.Type != next[i].Type || l.CastShadow != next[i].CastShadow).Any())
            throw new RenderContractException("RENDER_LIGHT_BINDING_SHAPE");
        var outputs=new Dictionary<string,RenderGBufferLightingDefinition>(StringComparer.Ordinal);
        if(includeOutputs)foreach(var pair in _deferredOutputs)
        {
            var output=GBufferLighting(pair.Value);if(output.Binding.Lighting is null)continue;
            var shape=output.Binding.Lighting.Lights;
            if(shape.Length!=next.Length||shape.Where((l,i)=>l.Id!=next[i].Id||l.Type!=next[i].Type||l.CastShadow!=next[i].CastShadow).Any())
                throw new RenderContractException("RENDER_LIGHT_BINDING_SHAPE");
            outputs.Add(pair.Key,new(new object(),output.Package.Program,output.Package.Layout,output.Binding.WithLighting(lights)));
        }
        SetDeferredLightingBatch(new RenderGBufferLightingDefinition(new object(), target.Package.Program, target.Package.Layout, target.Binding.WithLighting(lights)),outputs);
    }

    private sealed record LightingValueWrite(GBufferLightingTarget Target, RenderGBufferLightingBinding Binding,
        byte[] Parameters, byte[] Lights, byte[] Shadow, byte[] OldParameters, byte[] OldLights, byte[] OldShadow);

    /// <summary>Preflight all selected same-program values, then upload after one fence. Static resources require a Reload candidate.</summary>
    public void SetDeferredLightingBatch(RenderGBufferLightingDefinition? lighting = null,
        IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? outputs = null,
        IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? layers = null)
    {
        Own();
        if (lighting is null && (outputs?.Count ?? 0) == 0 && (layers?.Count ?? 0) == 0) throw new RenderContractException("DEFERRED_LIGHTING_BATCH_EMPTY");
        var writes = new List<LightingValueWrite>();
        void Prepare(GBufferLightingTarget target, RenderGBufferLightingDefinition values)
        {
            ArgumentNullException.ThrowIfNull(values);
            if (values.Program.IrSha256 != target.Package.Program.IrSha256 || values.Layout.ContentSha256 != target.Package.Layout.ContentSha256)
                throw new RenderContractException("DEFERRED_PARAMETER_PROGRAM: " + target.Handle.Id);
            var binding = CurrentLightingShadowBinding(target, values.Binding);
            ValidateGBufferLightingBinding(target.Source, target.Package, binding);
            if (binding.StaticContentSha256 != target.Binding.StaticContentSha256)
                throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED: " + target.Handle.Id);
            byte[] Parameters(RenderGBufferLightingBinding b) => GBufferLightingShaderAuthoring.UniformData(target.Package.Program, b);
            byte[] Lights(RenderGBufferLightingBinding b) => target.Lights is null ? [] : b.Lighting!.ExportBuffer();
            byte[] Shadow(RenderGBufferLightingBinding b) => target.ShadowParameters is null ? [] : GBufferLightingShaderAuthoring.ShadowData(target.Package.Program, b);
            var write = new LightingValueWrite(target, binding, Parameters(binding), Lights(binding), Shadow(binding),
                Parameters(target.Binding), Lights(target.Binding), Shadow(target.Binding));
            ValidateShadowWrite(target.Parameters, write.Parameters, 0);
            if (target.Lights is not null) ValidateShadowWrite(target.Lights, write.Lights, 0);
            if (target.ShadowParameters is not null) ValidateShadowWrite(target.ShadowParameters, write.Shadow, 0);
            writes.Add(write);
        }
        if (lighting is not null) Prepare(GBufferLighting(_deferredLighting ?? throw new RenderContractException("DEFERRED_NOT_CONFIGURED")), lighting);
        foreach (var pair in (outputs ?? new Dictionary<string, RenderGBufferLightingDefinition>()).OrderBy(p=>p.Key,StringComparer.Ordinal))
            Prepare(GBufferLighting(DeferredOutput(pair.Key)), pair.Value);
        foreach (var pair in (layers ?? new Dictionary<string, RenderGBufferLightingDefinition>()).OrderBy(p=>p.Key,StringComparer.Ordinal))
            Prepare(GBufferLighting(DeferredLayer(pair.Key).Lighting), pair.Value);
        Wait();
        void Upload(LightingValueWrite w, bool old)
        {
            Write(w.Target.Parameters!, old ? w.OldParameters : w.Parameters);
            if (w.Target.Lights is not null) Write(w.Target.Lights, old ? w.OldLights : w.Lights);
            if (w.Target.ShadowParameters is not null) Write(w.Target.ShadowParameters, old ? w.OldShadow : w.Shadow);
        }
        try { foreach (var write in writes) Upload(write, false); }
        catch { foreach (var write in writes) Upload(write, true); throw; }
        foreach (var write in writes)
        { write.Target.Binding = write.Binding; write.Target.UniformWrites++; write.Target.ValuesPending = true; }
        _pipelineDevelopmentCapture = null; _pipelineRetainedInput = null; _pipelineFrameAvailable = false;
    }
}

public sealed partial class PipelineDevelopmentSession
{
    public long SetDeferredLightingBatch(long expectedRevision, RenderGBufferLightingDefinition? lighting = null,
        IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? outputs = null,
        IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? layers = null)
    {
        Own(); if (expectedRevision != Revision) throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        current.SetDeferredLightingBatch(lighting, outputs, layers); return ++Revision;
    }
}

public sealed partial class RenderAuthoringJob
{
    public long SetDeferredLightingBatch(PipelineDevelopmentSession session, long expectedRevision,
        RenderGBufferLightingDefinition? lighting = null, IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? outputs = null,
        IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? layers = null)
    { Own(); return session.SetDeferredLightingBatch(expectedRevision, lighting, outputs, layers); }

    /// <summary>Cook selected lighting programs and apply one candidate while retaining Geometry, Post and History declarations.</summary>
    public RenderAuthoringApplyResult ReloadDeferredLighting(PipelineDevelopmentSession session, long expectedRevision, RenderSceneFrame scene,
        RenderGBufferLightingDefinition? lighting = null, IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? outputs = null,
        CancellationToken cancellation = default, IReadOnlyDictionary<string, RenderGBufferLightingDefinition>? layers = null)
    {
        Own(); int cooked = cooker.CookCount, hits = cooker.CacheHits;
        int diskHits=cooker.PersistentCacheHits,diskMisses=cooker.PersistentCacheMisses,oversize=cooker.PersistentCacheOversizeWrites;
        string? subject = null;
        try
        {
            if (expectedRevision != session.Revision) throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
            if (lighting is null && (outputs?.Count ?? 0) == 0 && (layers?.Count ?? 0) == 0) throw new RenderContractException("DEFERRED_LIGHTING_BATCH_EMPTY");
            var current = session.ExportColorPipeline(); var deferred = current.Deferred ?? throw new RenderContractException("DEFERRED_NOT_CONFIGURED");
            foreach (var pair in outputs ?? new Dictionary<string, RenderGBufferLightingDefinition>())
                if (!deferred.Outputs.ContainsKey(pair.Key) || pair.Value is null || pair.Value.Layout.ContentSha256 != deferred.Layout.ContentSha256)
                    throw new RenderContractException("DEFERRED_OUTPUT_ID: " + pair.Key);
            foreach (var pair in layers ?? new Dictionary<string, RenderGBufferLightingDefinition>())
                if (!deferred.Layers.TryGetValue(pair.Key,out var layer) || pair.Value is null || pair.Value.Layout.ContentSha256 != layer.Package.Layout.ContentSha256)
                    throw new RenderContractException("DEFERRED_LAYER_ID: " + pair.Key);
            cancellation.ThrowIfCancellationRequested();
            RenderGBufferLightingPackage? main = null;
            if (lighting is not null) { subject = "deferred:" + deferred.Id; main = cooker.CookGBufferLighting(lighting, cancellation).Package; }
            var replacement = new Dictionary<string, RenderDeferredLightingOutput>(StringComparer.Ordinal);
            foreach (var pair in (outputs ?? new Dictionary<string, RenderGBufferLightingDefinition>()).OrderBy(p=>p.Key,StringComparer.Ordinal))
            { subject = "deferred-output:" + pair.Key; replacement.Add(pair.Key, new(pair.Key, cooker.CookGBufferLighting(pair.Value, cancellation).Package, pair.Value.Binding)); }
            var layerReplacement = new Dictionary<string, RenderDeferredLayerDefinition>(StringComparer.Ordinal);
            foreach (var pair in (layers ?? new Dictionary<string, RenderGBufferLightingDefinition>()).OrderBy(p=>p.Key,StringComparer.Ordinal))
            { subject = "deferred-layer:" + pair.Key;var old=deferred.Layers[pair.Key]; layerReplacement.Add(pair.Key, new(pair.Key, old.Selection,
                cooker.CookGBufferLighting(pair.Value, cancellation).Package, pair.Value.Binding,old.DefaultGeometry,old.GeometryPrograms)); }
            var plan = new ColorPipelinePlan(current.Passes, current.OutputResource, current.Histories, current.Buffers,
                current.StorageBufferBudget, current.Images,current.ResourceProfile,current.GeometryInputs,current.MaterialInputs,current.BudgetPolicy)
            { Deferred = deferred.WithLightingOutputs(main, lighting?.Binding, replacement, layerReplacement) };
            if (current.Composition is { } declaration)
                plan = new(plan.Passes, plan.OutputResource, plan.Histories, plan.Buffers, plan.StorageBufferBudget, plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy)
                { Deferred = plan.Deferred, Composition = new(declaration.GeometryId, declaration.SceneId, declaration.ViewId,
                    declaration.Profile, declaration.CompiledAgainst, declaration.Requirements, plan) };
            cancellation.ThrowIfCancellationRequested();
            var build = new RenderAuthoringBuildResult(true, plan, session.MaterialPrograms, [], cooker.CookCount-cooked, cooker.CacheHits-hits) {
                PersistentCacheHits=cooker.PersistentCacheHits-diskHits,PersistentCacheMisses=cooker.PersistentCacheMisses-diskMisses,
                PersistentCacheOversizeWrites=cooker.PersistentCacheOversizeWrites-oversize,
                PersistentCacheOversizeDiagnostic=cooker.PersistentCacheOversizeWrites>oversize?cooker.PersistentCacheLastOversizeDiagnostic:null };
            var applied = session.TryApplyAuthoring(expectedRevision, plan, session.Settings, session.ActiveEffects, scene, deferred.SceneId, session.MaterialPrograms);
            var diagnostics = applied.Applied ? Array.Empty<RenderingAuthoringDiagnostic>() : applied.AuthoringDiagnostics.Length > 0 ? applied.AuthoringDiagnostics
                : [RenderingAuthoringDiagnostics.Create(applied.Code ?? "AUTHORING_APPLY_FAILED", "Lighting batch candidate rejected; previous owner retained.", subject: subject, revision: applied.Revision)];
            return new(applied.Applied, applied.Revision, build, applied, diagnostics);
        }
        catch (Exception error) when (Recoverable(error))
        {
            var diagnostic = RenderingAuthoringDiagnostics.FromException(error, subject, revision: session.Revision);
            return new(false, session.Revision, null, null, [diagnostic]);
        }
    }
}
