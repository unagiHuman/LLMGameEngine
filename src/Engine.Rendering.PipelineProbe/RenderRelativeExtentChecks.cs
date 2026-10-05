using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void RenderRelativeExtentCpu()
    {
        void Rejection(string name,Action action)
        {
            try{action();}catch(RenderContractException e){Check(name,true,e.Code);return;}
            catch(ShaderBuildException e){Check(name,true,e.Diagnostic.Code);return;}
            throw new RenderContractException("VERIFY_REJECTION_"+name);
        }
        Check("relative-level-zero-compatible",RenderBufferExtent.RenderLevel(0)==RenderBufferExtent.Render,"Level zero retains the old zero/zero Render declaration.");
        foreach(var item in new[]{(1920,1080,1,960,540),(1920,1080,2,480,270),(1280,720,3,160,90),(13,7,1,7,4),(13,7,2,4,2),(13,7,4,1,1),(1920,1080,11,1,1)})
            Check("relative-ceil-"+item.Item1+"-"+item.Item2+"-"+item.Item3,RenderBufferExtent.RenderLevel(item.Item3).Resolve(item.Item1,item.Item2)==(item.Item4,item.Item5),"Each axis uses integer ceil division; NPOT edge texels remain represented.");
        var declarations=new ColorPipelineBuilder();
        Rejection("relative-negative-level",()=>RenderBufferExtent.RenderLevel(-1));
        Rejection("relative-over-level",()=>RenderBufferExtent.RenderLevel(12));
        Rejection("relative-on-fixed-extent",()=>declarations.StorageBuffer("bad",new(13,7){RelativeLevel=1}));
        Rejection("relative-fixed-bound-preserved",()=>declarations.StorageBuffer("bad",new(513,7)));
        Rejection("relative-invalid-render-extent",()=>RenderBufferExtent.RenderLevel(1).Resolve(0,7));
        Rejection("relative-zero-budget",()=>declarations.StorageBudget(0));
        Rejection("relative-over-budget",()=>declarations.StorageBudget(ColorPipelineBuilder.MaximumStorageBufferBudget+1));
        var legacy=new ColorPipelineBuilder();var oldPlan=legacy.Build(legacy.ToneMap("tone",legacy.SceneColor));
        Check("relative-default-budget-schema",oldPlan.StorageBufferBudget==64L*1024*1024&&!ColorPipelineJson.Write(oldPlan).Contains("storageBufferBudget",StringComparison.Ordinal)&&JsonNode.Parse(ColorPipelineJson.Write(oldPlan))!["schemaVersion"]!.GetValue<int>()==1,"An ordinary existing plan preserves its old canonical schema and implicit 64 MiB cap.");
        var increased=new ColorPipelineBuilder();increased.StorageBudget(256L*1024*1024);var budgetPlan=increased.Build(increased.ToneMap("tone",increased.SceneColor));
        Check("relative-explicit-budget-schema9",budgetPlan.StorageBufferBudget==256L*1024*1024&&JsonNode.Parse(ColorPipelineJson.Write(budgetPlan))!["schemaVersion"]!.GetValue<int>()==9,"A nondefault author-owned cap requires schema9.");
        var graph=new ShaderGraphBuilder();var uv=graph.Input<ShaderFloat2>("uv");
        var seed=graph.Build("viewDepthSeed",ScreenDepthHierarchy.SeedView(graph,graph.Depth2D("depth"),uv));
        Check("relative-seed-existing-view-abi",seed.IrSchemaVersion==9&&ComputeShaderAuthoring.Generate(seed).Success,"View-relative depth uses the existing coordinate View ABI.");
        var reduce=new ShaderGraphBuilder();var reduction=reduce.Build("viewDepthReduction",ScreenDepthHierarchy.ReduceView(reduce,reduce.StorageBuffer("source"),reduce.Input<ShaderFloat2>("uv"),0));
        Check("relative-reduce-view-derived-size",reduction.IrSchemaVersion==9&&ComputeShaderAuthoring.Generate(reduction).Success&&reduction.NativeFunctions.Any(f=>f.Name=="screenDepthViewExtent"),"Source dimensions come from the actual View rather than an authored 512-bound constant.");
        var sample=new ShaderGraphBuilder();var range=ScreenDepthHierarchy.SampleView(sample,sample.StorageBuffer("source"),sample.Input<ShaderFloat2>("uv"),2);var sampled=sample.Build("viewDepthSample",range.Record);
        Check("relative-sample-owned-ir",ShaderProgram.ParseJson(sampled.CanonicalJson).IrSha256==sampled.IrSha256&&ComputeShaderAuthoring.Generate(sampled).Success,"View-relative mapping retains owned IR and explicit base-texel grouping.");
        Rejection("relative-reduce-max-level",()=>ScreenDepthHierarchy.ReduceView(new(),new ShaderGraphBuilder().StorageBuffer("source"),new ShaderGraphBuilder().Constant(Vector2.Zero),11));
        var buffers=new ColorPipelineBuilder();var proper=buffers.StorageBuffer("proper",RenderBufferExtent.RenderLevel(2));var wrong=buffers.StorageBuffer("wrong",new(4,2));
        var bound=ScreenDepthHierarchyAuthoring.BindRender(new RenderShaderBuilder(),"hiz",proper,2);
        Check("relative-authoring-binding",bound.IsRenderRelative&&bound.Level==2,"BindRender checks the declared relative level and fixes Nearest/Clamp.");
        Rejection("relative-authoring-fixed-refused",()=>ScreenDepthHierarchyAuthoring.BindRender(new RenderShaderBuilder(),"hiz",wrong,2));
        Rejection("relative-authoring-level-refused",()=>ScreenDepthHierarchyAuthoring.BindRender(new RenderShaderBuilder(),"hiz",proper,1));
    }

    private static void RenderRelativePlanChecks(ColorPipelinePlan plan,string output)
    {
        string canonical=ColorPipelineJson.Write(plan);string path=Path.Combine(output,"relative-plan.json");File.WriteAllText(path,canonical);
        var restored=ColorPipelineJson.Load(path);
        Check("relative-plan-owned-schema9",JsonNode.Parse(canonical)!["schemaVersion"]!.GetValue<int>()==9&&ColorPipelineJson.Write(restored)==canonical&&restored.InspectBuffers().SequenceEqual(plan.InspectBuffers())&&restored.StorageBufferBudget==plan.StorageBufferBudget&&restored.Composition?.Identity==plan.Composition?.Identity,"JSON preserves relative extent, budget, samples and static composition identity.");
        void Refuse(string name,Action<JsonObject> mutate)
        {
            var root=JsonNode.Parse(canonical)!.AsObject();mutate(root);string changed=Path.Combine(output,name+".json");File.WriteAllText(changed,root.ToJsonString());
            try{ColorPipelineJson.Load(changed);}catch(RenderContractException e){Check(name,true,e.Code);return;}
            throw new RenderContractException("VERIFY_REJECTION_"+name);
        }
        Refuse("relative-json-old-version",root=>root["schemaVersion"]=8);
        Refuse("relative-json-negative-level",root=>root["buffers"]!.AsArray().First(b=>b!["renderLevel"] is not null)!["renderLevel"]=-1);
        Refuse("relative-json-redundant-level",root=>root["buffers"]!.AsArray().First(b=>b!["renderLevel"] is not null)!["renderLevel"]=0);
        Refuse("relative-json-fixed-level-conflict",root=>root["buffers"]!.AsArray().First(b=>b!["renderLevel"] is not null)!["width"]=13);
        Refuse("relative-json-budget-overflow",root=>root["storageBufferBudget"]=256L*1024*1024+1);
        Refuse("relative-json-unknown-field",root=>root["extentFallback"]="half");
        string duplicate=canonical.Replace("\"schemaVersion\": 9","\"schemaVersion\": 9, \"schemaVersion\": 9",StringComparison.Ordinal);string dupPath=Path.Combine(output,"relative-json-duplicate-field.json");File.WriteAllText(dupPath,duplicate);
        try{ColorPipelineJson.Load(dupPath);}catch(RenderContractException e){Check("relative-json-duplicate-field",true,e.Code);return;}
        throw new RenderContractException("VERIFY_REJECTION_relative-json-duplicate-field");
    }
}
