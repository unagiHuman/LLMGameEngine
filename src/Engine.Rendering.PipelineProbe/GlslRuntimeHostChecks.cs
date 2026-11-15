using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslRuntimeHostRun(string[] args)
    {
        if(args.Length!=3)return 2;
        string root=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            var graph=new ShaderGraphBuilder();var glsl=GlslInputs.Post(graph);
            var value=glsl.CompilePost("uniform sampler2D iChannel0;uniform vec3 iResolution;uniform float iTime;void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy)+vec4(iTime*0.1,0.0,0.0,0.0);}","runtime-host.glsl");
            var package=CookSampling(root,output,"glsl-host",graph.Build("glslHost",GlslOutputs.Color(graph,value)));
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var material=MaterialShaderPackage.Load(Path.Combine(shaders,"material-default","package.json"));var composition=AuthorShaderComposition.Create(shaders,paths,material,package);
            using var renderer=ForwardRenderer.CreatePipeline(composition.Forward,new(32,24,32,24),composition.Pipeline);
            report.Device=renderer.DeviceInfo;
            try
            {
                var input=AtmosphereScene(report.BuildHash).ToForwardFrameInput();composition.UpdateFrame(renderer,0);
                var first=renderer.CapturePipeline(input);composition.ValidateFrame(renderer);
                var uniforms=renderer.InspectColorPipeline().Single(p=>p.Id==composition.PostPassId).Uniforms;
                Check("glsl-host-extent",uniforms["glslResolution"].SequenceEqual(new float[]{32,24})&&uniforms["glslTime"][0]==0f,"active output extent and tick zero");
                composition.UpdateFrame(renderer,64);var next=renderer.CapturePipeline(input);composition.ValidateFrame(renderer);
                Check("glsl-host-clock",!first.ColorRgba.SequenceEqual(next.ColorRgba)&&renderer.InspectColorPipeline().Single(p=>p.Id==composition.PostPassId).Uniforms["glslTime"][0]==1f,"tick 64 updates clock and pixels");
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            var badGraph=new ShaderGraphBuilder();var badCompiler=GlslInputs.Post(badGraph);
            var badValue=badCompiler.CompilePost("uniform float iTime;void mainImage(out vec4 c,in vec2 p){float x=sqrt(0.5-iTime);c=vec4(x,x,x,1.0);}","runtime-domain.glsl");
            var badPackage=CookSampling(root,output,"glsl-host-domain",badGraph.Build("glslHostDomain",GlslOutputs.Color(badGraph,badValue)));
            var badComposition=AuthorShaderComposition.Create(shaders,paths,material,badPackage);
            using var badRenderer=ForwardRenderer.CreatePipeline(badComposition.Forward,new(32,24,32,24),badComposition.Pipeline);
            try
            {
                var input=AtmosphereScene(report.BuildHash).ToForwardFrameInput();badComposition.UpdateFrame(badRenderer,0);
                _=badRenderer.CapturePipeline(input);badComposition.ValidateInitial(badRenderer);
                badComposition.UpdateFrame(badRenderer,64);
                try{_=badRenderer.CapturePipeline(input);badComposition.ValidateInitial(badRenderer);throw new InvalidOperationException("Dynamic nonfinite input was accepted");}
                catch(RenderContractException error){Check("glsl-host-dynamic-domain-rejected",error.Code.Contains("NONFINITE",StringComparison.Ordinal),error.Code);}
            }
            finally{badRenderer.Dispose();report.Teardowns.Add(badRenderer.Resources());}
            Check("glsl-host-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"GPU resources reclaimed");report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
