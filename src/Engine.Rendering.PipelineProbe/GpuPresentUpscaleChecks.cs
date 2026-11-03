using System.Numerics;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GpuPresentUpscaleRun(string[] args)
    {
        if(args.Length!=3)return 2;
        string current=args[0],old=args[1],output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        ForwardShaderPaths Paths(string d)=>new(Path.Combine(d,"forward.vert.spv"),Path.Combine(d,"hdr.frag.spv"),
            Path.Combine(d,"shadow.vert.spv"),Path.Combine(d,"ui.vert.spv"),Path.Combine(d,"ui.frag.spv"),Path.Combine(d,"forward.frag.spv.reflection.json"));
        var paths=Paths(current);var currentEffects=new RenderPipelineShaderPaths(Path.Combine(current,"effects.comp.spv"));
        var oldEffects=new RenderPipelineShaderPaths(Path.Combine(old,"effects.comp.spv"));
        var full=new RenderPipelineSettings(1920,1080,1920,1080);var small=full with{RenderWidth=960,RenderHeight=540};
        var input=PipelineDemoScene.Create(Hash("present-upscale-fixture"u8),.4f);
        var teardowns=new List<ForwardNativeResources>();
        try
        {
            byte[] oldImage;
            using(var legacy=new ForwardRenderer(paths,full,oldEffects,gpuPresentation:true))
            {oldImage=legacy.CapturePipeline(input).ColorRgba;legacy.Dispose();teardowns.Add(legacy.Resources());}
            using(var normal=new ForwardRenderer(paths,full,currentEffects,gpuPresentation:true))
            {var image=normal.CapturePipeline(input);Check("upscale-default-byte-exact",image.ColorRgba.SequenceEqual(oldImage),"Old effects and new default at 1.0 are byte identical.");normal.Dispose();teardowns.Add(normal.Resources());}
            byte[] bilinear;
            using(var renderer=new ForwardRenderer(paths,small,currentEffects with{PresentationUpscale=RenderSpatialUpscale.Bilinear},gpuPresentation:true))
            {
                var image=renderer.CapturePipeline(input);bilinear=image.ColorRgba;
                var tone=renderer.ReadPipelineTensor("tone");var scaled=renderer.ReadPipelineTensor("scaled");
                Check("upscale-render-extent",image.RenderWidth==960&&image.RenderHeight==540&&tone.Length==960*540*4,"Internal tone resource follows render extent.");
                Check("upscale-output-extent",image.OutputWidth==1920&&image.OutputHeight==1080&&scaled.Length==1920*1080*4&&bilinear.Length==1920*1080*4,"Scaled and packed outputs use output extent.");
                foreach(var (x,y) in new[]{(0,0),(11,9),(400,500),(960,540),(1919,1079)})
                {
                    var q=new Vector2((x+.5f)*.5f-.5f,(y+.5f)*.5f-.5f);q=Vector2.Clamp(q,Vector2.Zero,new(959,539));
                    int ax=(int)MathF.Floor(q.X),ay=(int)MathF.Floor(q.Y);float fx=q.X-ax,fy=q.Y-ay;
                    float At(int px,int py,int c)=>tone[(Math.Min(py,539)*960+Math.Min(px,959))*4+c];
                    for(int c=0;c<4;c++){
                        float a=At(ax,ay,c)+(At(ax+1,ay,c)-At(ax,ay,c))*fx;
                        float b=At(ax,ay+1,c)+(At(ax+1,ay+1,c)-At(ax,ay+1,c))*fx;
                        float expected=a+(b-a)*fy,actual=scaled[(y*1920+x)*4+c];
                        Check($"upscale-bilinear-{x}-{y}-{c}",float.IsFinite(actual)&&MathF.Abs(actual-expected)<.0001f,"Texel-center bilinear reference.");
                    }
                }
                renderer.ValidatePipelineFiniteOutputs();
                var withUi=input with{Ui=[new(0,0,.25f,.25f,new(0,1,0,1))]};var ui=renderer.CapturePipeline(withUi).ColorRgba;
                Check("upscale-ui-output-resolution",ui[0]==0&&ui[1]==255&&ui[2]==0,"UI is packed at output extent after upscaling.");
                var previous=renderer.CapturePipeline(input).ColorRgba;
                void RejectSettings(string name,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,string code)
                {
                    bool rejected=false;try{using var invalid=new ForwardRenderer(paths,settings,effects,gpuPresentation:true);}
                    catch(RenderContractException e)when(e.Code==code){
                        rejected=true;
                        if(e.Data["RendererCandidateTeardown"] is ForwardNativeResources retired)
                            Check(name+"-candidate-reclaimed",retired.Live==0&&retired.AllocationBytes==0&&retired.Created==retired.Destroyed,"Rejected native candidate resources reclaimed.");
                    }
                    Check(name,rejected,"Rejected with "+code);
                    Check(name+"-old-owner",renderer.CapturePipeline(input).ColorRgba.SequenceEqual(previous),"Existing renderer remains intact after rejection.");
                }
                var enabled=currentEffects with{PresentationUpscale=RenderSpatialUpscale.Bilinear};
                RejectSettings("upscale-zero",small with{RenderWidth=0},enabled,"GPU_PRESENT_RENDER_EXTENT");
                RejectSettings("upscale-too-small",small with{RenderWidth=959},enabled,"GPU_PRESENT_RENDER_EXTENT");
                RejectSettings("upscale-too-large",small with{RenderWidth=1921},enabled,"GPU_PRESENT_RENDER_EXTENT");
                RejectSettings("upscale-bad-aspect",small with{RenderWidth=1000},enabled,"GPU_PRESENT_RENDER_ASPECT");
                RejectSettings("upscale-bad-output",small with{OutputWidth=1919},enabled,"GPU_PRESENT_OUTPUT_EXTENT");
                RejectSettings("upscale-old-api-contract",small,currentEffects,"GPU_PRESENT_EXTENT");
                RejectSettings("upscale-old-shader",small,oldEffects with{PresentationUpscale=RenderSpatialUpscale.EdgeAware},"GPU_PRESENT_UPSCALE_SHADER_UNSUPPORTED");
                renderer.Dispose();teardowns.Add(renderer.Resources());
            }
            using(var edge=new ForwardRenderer(paths,small,currentEffects with{PresentationUpscale=RenderSpatialUpscale.EdgeAware},gpuPresentation:true))
            {
                var frame=edge.CapturePipeline(input);edge.ValidatePipelineFiniteOutputs();
                Check("upscale-edge-output",frame.ColorRgba.Length==bilinear.Length&&!frame.ColorRgba.SequenceEqual(bilinear),"Edge-aware output is finite, correctly sized and differs from bilinear on this fixture.");
                edge.Dispose();teardowns.Add(edge.Resources());
            }
            var heightOnly=full with{RenderHeight=1079};byte[] heightBilinear;
            using(var vertical=new ForwardRenderer(paths,heightOnly,currentEffects with{PresentationUpscale=RenderSpatialUpscale.Bilinear},gpuPresentation:true))
            {heightBilinear=vertical.CapturePipeline(input).ColorRgba;vertical.ValidatePipelineFiniteOutputs();vertical.Dispose();teardowns.Add(vertical.Resources());}
            using(var verticalEdge=new ForwardRenderer(paths,heightOnly,currentEffects with{PresentationUpscale=RenderSpatialUpscale.EdgeAware},gpuPresentation:true))
            {
                var frame=verticalEdge.CapturePipeline(input);verticalEdge.ValidatePipelineFiniteOutputs();
                Check("upscale-height-only-edge",!frame.ColorRgba.SequenceEqual(heightBilinear),"The explicit edge mode is also used when only height differs.");
                verticalEdge.Dispose();teardowns.Add(verticalEdge.Resources());
            }
            Check("upscale-resources",teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"All fixture owners reclaimed.");
            File.WriteAllText(Path.Combine(output,"checks.json"),JsonSerializer.Serialize(Checks.ToArray(),PipelineJson.Default.PipelineCheckArray));
            return 0;
        }
        catch(Exception error){File.WriteAllText(Path.Combine(output,"failure.txt"),error.ToString());Console.Error.WriteLine(error);return 1;}
    }
}
