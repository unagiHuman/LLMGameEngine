using Engine.Rendering;
using Engine.Rendering.Vulkan;
var paths=new ForwardShaderPaths("missing","missing","missing","missing","missing","missing");
var settings=new RenderPipelineSettings(64,64,64,64);
var pipeline=new RenderPipelineShaderPaths("missing","missing");
int checks=0;
void Reject(Action create,string expected){
    try{create();throw new Exception("accepted invalid pair");}
    catch(RenderContractException e)when(e.Code=="PIPELINE_ARGUMENTS"){
        if(!e.Message.Contains(expected)||!e.Message.Contains("CreateDefault")||!e.Message.Contains("CreatePipeline"))throw;
        checks++;
    }
}
Reject(()=>new ForwardRenderer(paths,settings,null),"pipelinePaths=null");
Reject(()=>new ForwardRenderer(paths,null,pipeline),"settings=null");
Reject(()=>ForwardRenderer.CreatePipeline(paths,null!,pipeline),"settings=null");
Reject(()=>ForwardRenderer.CreatePipeline(paths,settings,null!),"pipelinePaths=null");
Reject(()=>ForwardRenderer.CreatePipeline(paths,null!,null!),"settings=null; pipelinePaths=null");
// These method groups compile the complete factory option surface without GPU allocation.
Func<ForwardShaderPaths,bool,bool,string?,ForwardRenderer> defaultFactory=ForwardRenderer.CreateDefault;
Func<ForwardShaderPaths,RenderPipelineSettings,RenderPipelineShaderPaths,FsrcnnModel?,bool,bool,string?,ForwardRenderer> explicitFactory=ForwardRenderer.CreatePipeline;
Console.WriteLine($"Renderer construction: {checks} rejection checks passed; both factories compiled.");
