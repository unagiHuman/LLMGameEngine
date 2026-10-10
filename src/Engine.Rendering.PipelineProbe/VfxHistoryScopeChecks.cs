using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static RenderTargetProfile VfxHistoryScopeProfile()=>new("windows-transparent-layer-scope",1,"windows",["forward-v1"],
        requiredFeatures:VfxTemporalProfile().RequiredFeatures.Append(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability));

    private static RenderColor VfxHistoryScopeCompose(VfxTemporalFixture fixture,RenderAuthoringComposer composer,bool scoped,bool downstream=false)
    {
        var color=fixture.Compose(composer);
        if(scoped)
        {
            composer.Resources.HistoryAppearanceScope(fixture.Temporal!.SurfaceHistory,RenderHistoryAppearanceScope.TransparentLayer);
            composer.Resources.HistoryAppearanceScope(fixture.Temporal.ColorHistory,RenderHistoryAppearanceScope.TransparentLayer);
        }
        if(!downstream)return color;
        var builder=new RenderShaderBuilder();var graph=builder.Graph;var strength=builder.Uniform("scopeStrength",1f);
        var input=graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);
        graph.RegisterNative(new("scopeDownstream",ShaderValueType.Float4,ShaderSemantic.LinearColor,
            [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("strength",ShaderValueType.Float)],
            "float4(color.rgb*strength,color.a)",[ShaderStage.Compute],["float32"]));
        var shader=builder.Build("scopeDownstreamMain",graph.Call<ShaderFloat4>("scopeDownstream",null,ShaderValue.From(input),ShaderValue.From(strength.Expression)));
        return composer.Color("scope-downstream",color,shader);
    }

    private static void VfxHistoryScopeCpu(RenderAuthoringJob job,string output,string? legacyOwned=null)
    {
        var identity=new string('a',64);var oldFixture=new VfxTemporalFixture(identity,directLayer:true);
        var fixture=new VfxTemporalFixture(identity,directLayer:true);
        foreach(var f in new[]{oldFixture,fixture}){f.Controller.Burst(0,1,1);f.Controller.Seek(.5f);}
        var legacy=job.Build(c=>VfxHistoryScopeCompose(oldFixture,c,false),VfxTemporalProfile(),VfxTemporalFacts());
        var built=job.Build(c=>VfxHistoryScopeCompose(fixture,c,true),VfxHistoryScopeProfile(),VfxTemporalFacts());
        Check("history-scope-public-cook",legacy.Succeeded&&built.Succeeded,
            string.Join(';',legacy.Diagnostics.Concat(built.Diagnostics).Select(d=>d.Code+":"+d.Message)));
        var old=legacy.RequirePlan();var plan=built.RequirePlan();var oldJson=ColorPipelineJson.Write(old);var json=ColorPipelineJson.Write(plan);
        using var oldDoc=JsonDocument.Parse(oldJson);using var doc=JsonDocument.Parse(json);
        Check("history-scope-opt-in-json28-default27",oldDoc.RootElement.GetProperty("schemaVersion").GetInt32()==27
            &&doc.RootElement.GetProperty("schemaVersion").GetInt32()==28&&old.InspectHistory().All(h=>h.AppearanceScope==RenderHistoryAppearanceScope.AllAppearance)
            &&plan.InspectHistory().Count(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer)==2
            &&plan.InspectHistory().Count(h=>h.ResetScope==RenderHistoryResetScope.Shared&&h.AppearanceScope==RenderHistoryAppearanceScope.AllAppearance)==2,
            "Only the explicit two View caches add appearanceScope; Shared numerical histories and legacy schema27 keep their defaults.");
        Check("history-scope-shader-source-and-budgets-preserved",plan.Inspect().Length==old.Inspect().Length
            &&plan.InspectBuffers().Length==old.InspectBuffers().Length&&plan.InspectHistory().Length==4
            &&plan.Passes.Where(p=>p.Shader is not null).All(p=>old.ShaderPackage(p.Id).Manifest.SourceSha256==p.Shader!.Manifest.SourceSha256
                &&old.ShaderPackage(p.Id).Program.IrSha256==p.Shader.Program.IrSha256)
            &&plan.Passes.Count<=24&&plan.InspectMaterialInputs().Length==4,
            "The appearance domain adds no Shader, IR, field, Pass, Buffer or History.");
        var closure=plan.InspectTransparentLayerAppearancePasses();var resolve=plan.Inspect().Single(p=>p.Id==fixture.Temporal!.ResolvePassId);
        Check("history-scope-stored-closure-keeps-ordinary-uniforms",closure.Contains(fixture.Temporal!.PackedPassId,StringComparer.Ordinal)
            &&closure.Contains(fixture.Temporal.ResolvePassId,StringComparer.Ordinal)
            &&resolve.Uniforms.ContainsKey("historyWeight")&&resolve.Uniforms.ContainsKey("deviceDepthTolerance")&&resolve.Uniforms.ContainsKey("normalCosThreshold")
            &&!closure.Contains("user-sprite-temporal-compose",StringComparer.Ordinal)&&!closure.Contains("user-target-tone",StringComparer.Ordinal),
            "Stored Surface/resolve producers include every ordinary resolve Uniform; current-background composition and target output are downstream.");
        var fields=plan.CollectTransparentLayerAppearancePasses(plan.InspectMaterialInputs().Select(f=>f.ResourceId));
        Check("history-scope-transparent-field-dependency-closure",plan.InspectMaterialInputs().All(f=>plan.Passes
                .Where(p=>p.Writes(f.ResourceId)).All(p=>fields.Contains(p.Id)))&&fields.Contains(fixture.Particles!.Emitter.PassId),
            "Actual transparent field roots pull in their producer and shared accepted-packet dependencies instead of discarding numerical shader parameters by name.");
        var downstream=job.Build(c=>VfxHistoryScopeCompose(fixture,c,true,true),VfxHistoryScopeProfile(),VfxTemporalFacts());
        Check("history-scope-downstream-ordinary-uniform-is-outside",downstream.Succeeded
            &&downstream.RequirePlan().Inspect().Single(p=>p.Id=="user-scope-downstream").Uniforms.ContainsKey("scopeStrength")
            &&!downstream.RequirePlan().InspectTransparentLayerAppearancePasses().Contains("user-scope-downstream",StringComparer.Ordinal),
            "A normally declared post Uniform remains a real draw dependency while staying outside the cached emission source closure.");
        var noFeature=job.Build(c=>VfxHistoryScopeCompose(fixture,c,true),VfxTemporalProfile(),VfxTemporalFacts());
        Check("history-scope-explicit-profile-feature",!noFeature.Succeeded&&noFeature.Diagnostics.Any(d=>d.Message.Contains("transparent-layer-history-appearance",StringComparison.Ordinal)),
            "A legacy transparent profile cannot silently choose the new appearance domain.");
        var owner=new ColorPipelineBuilder();var other=new ColorPipelineBuilder();var shared=owner.NumericHistory("scope-shared");
        ScopeGuard("history-scope-shared-selection-rejected",()=>owner.HistoryAppearanceScope(shared,RenderHistoryAppearanceScope.TransparentLayer),"TRANSPARENT_LAYER_HISTORY_VIEW_SCOPE_REQUIRED");
        ScopeGuard("history-scope-foreign-owner-rejected",()=>owner.HistoryAppearanceScope(other.NumericHistory("foreign"),RenderHistoryAppearanceScope.TransparentLayer),"COLOR_PLAN_OWNER");
        ScopeGuard("history-scope-invalid-enum-rejected",()=>owner.HistoryAppearanceScope(shared,(RenderHistoryAppearanceScope)99),"COLOR_HISTORY_APPEARANCE_SCOPE");
        ScopeGuard("history-scope-live-options-structural-rejected",()=>oldFixture.Temporal!.WithOptions(new(){AppearanceScope=RenderHistoryAppearanceScope.TransparentLayer}),
            "TEMPORAL_SURFACE_APPEARANCE_SCOPE_REQUIRES_PLAN");

        ColorPipelinePlan Rebuild(IEnumerable<ColorHistoryDefinition> histories,IEnumerable<ColorPassDefinition>? passes=null)
            =>new(passes??plan.Passes,plan.OutputResource,histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs);
        ScopeGuard("history-scope-mixed-view-rejected",()=>Rebuild(plan.Histories.Select(h=>h.Id==fixture.Temporal!.ColorHistory.Id
            ?h with{AppearanceScope=RenderHistoryAppearanceScope.AllAppearance}:h)),"TRANSPARENT_LAYER_HISTORY_MIXED_APPEARANCE_SCOPE");
        ScopeGuard("history-scope-full-hdr-source-rejected",()=>Rebuild(plan.Histories.Select(h=>h.Id==fixture.Temporal!.ColorHistory.Id
            ?h with{Source="extracted"}:h)),"TRANSPARENT_LAYER_HISTORY_HDR_DEPENDENCY");
        var rigid=job.Build(c=>
        {
            var color=VfxHistoryScopeCompose(fixture,c,true);var b=new RenderShaderBuilder();var g=b.Graph;
            var motion=g.SampleMotion(b.Motion("rigid",fixture.View!.Motion),g.Input<ShaderFloat2>("uv"));
            g.RegisterNative(new("scopeRigidColor",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("data",ShaderValueType.Float4)],
                "float4(data.xyz,1.0)",[ShaderStage.Compute],["float32"]));
            return c.Color("scope-rigid",color,b.Build("scopeRigidMain",g.Call<ShaderFloat4>("scopeRigidColor",null,ShaderValue.From(motion))));
        },VfxHistoryScopeProfile(),VfxTemporalFacts());
        Check("history-scope-rigid-motion-mixed-rejected",!rigid.Succeeded&&rigid.Diagnostics.Any(d=>
            d.Code=="TRANSPARENT_LAYER_HISTORY_RIGID_MOTION_UNSUPPORTED"||d.Message.Contains("TRANSPARENT_LAYER_HISTORY_RIGID_MOTION_UNSUPPORTED",StringComparison.Ordinal)),
            "The initial single appearance signature cannot also pretend to cover a separate opaque rigid-motion domain.");
        string Reference(PostShaderPackage package)=>"scope-owned/"+package.Manifest.CacheKey+"/package.json";
        var packages=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).GroupBy(Reference,StringComparer.Ordinal)
            .ToDictionary(g=>g.Key,g=>g.First().ExportFiles(),StringComparer.Ordinal);
        string owned=ColorPipelineJson.Write(plan,Reference,_=>throw new RenderContractException("VERIFY_SCOPE_NO_TEXTURE"));
        var restored=ColorPipelineJson.Read(Encoding.UTF8.GetBytes(owned),output,path=>PostShaderPackage.LoadFiles(packages[path]));
        var declaredSeeds=plan.InspectHistory().ToDictionary(h=>h.Id,h=>h.Initial,StringComparer.Ordinal);
        Check("history-scope-owned-declaration-roundtrip",owned==ColorPipelineJson.Write(restored,Reference,_=>throw new RenderContractException("VERIFY_SCOPE_NO_TEXTURE"))
            &&restored.InspectHistory().Count(h=>h.AppearanceScope==RenderHistoryAppearanceScope.TransparentLayer)==2
            &&restored.InspectHistory().All(h=>h.Initial==declaredSeeds[h.Id])
            &&restored.InspectHistory().Where(h=>h.ResetScope==RenderHistoryResetScope.View).All(h=>h.Initial==Vector4.Zero)
            &&restored.Composition!.Profile.RequiredFeatures.Contains(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability,StringComparer.Ordinal),
            "Owned products retain explicit appearance scope, feature and every declared cold seed, including the packet (0,-1,0,0) sentinel and zero View seeds; the Plan does not serialize accepted GPU history pixels.");
        File.WriteAllText(Path.Combine(output,"history-scope-owned-plan.json"),owned);File.WriteAllText(Path.Combine(output,"history-scope-legacy-plan.json"),oldJson);
        if(legacyOwned is not null)
        {
            var baseline=DevelopmentPipelinePackage.Load(File.ReadAllBytes(legacyOwned)).ColorPipeline??throw new RenderContractException("VERIFY_SCOPE_LEGACY_PLAN_REQUIRED");
            var entries=new[]{"transparentTemporalPackMain","transparentTemporalResolveMain","transparentTemporalCompositeMain"};
            Check("history-scope-accepted-default-source-exact",entries.All(entry=>baseline.Passes.Single(p=>p.Shader?.Program.EntryPoint==entry).Shader!.Manifest.SourceSha256
                ==old.Passes.Single(p=>p.Shader?.Program.EntryPoint==entry).Shader!.Manifest.SourceSha256),
                "All three default direct Temporal Sources match the supplied accepted pre-scope DPV.");
        }

        void ScopeGuard(string name,Action action,string expected)
        {
            bool rejected=false;string diagnostic="No rejection";
            try{action();}catch(RenderContractException error){diagnostic=error.Message;rejected=error.Message.Contains(expected,StringComparison.Ordinal);}
            Check(name,rejected,diagnostic);
        }
    }
}
