using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int ColorOutputLegacyGpuRun(string[] args)
    {
        if(args.Length!=3)return 2;
        string shaders=Path.GetFullPath(args[0]),packagePath=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var material=MaterialShaderPackage.Load(Path.Combine(shaders,"material-default","package.json"));
        var composition=AuthorShaderComposition.Create(shaders,paths,material,PostShaderPackage.Load(packagePath));
        using var renderer=ForwardRenderer.CreatePipeline(composition.Forward,new(32,24,32,24),composition.Pipeline);
        var scene=AtmosphereScene(new string('0',64));var input=scene.ToForwardFrameInput();composition.UpdateFrame(renderer,0);
        var frame=renderer.CapturePipeline(input);composition.ValidateFrame(renderer);
        File.WriteAllBytes(Path.Combine(output,"legacy.rgba"),frame.ColorRgba);
        Console.WriteLine("legacy center RGBA="+string.Join(',',frame.ColorRgba.AsSpan((12*32+16)*4,4).ToArray()));
        return 0;
    }
    private static int ColorOutputGpuRun(string[] args)
    {
        if(args.Length is not (3 or 4))return 2;
        string root=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var material=MaterialShaderPackage.Load(Path.Combine(shaders,"material-default","package.json"));
            var settings=new RenderPipelineSettings(32,24,32,24);var effects=Path.Combine(shaders,"effects.comp.spv");
            var scene=AtmosphereScene(report.BuildHash);var original=scene.ToForwardFrameInput();
            var ui=Enumerable.Range(0,4).Select(i=>new UiQuad(i*.25f,0,.25f,.25f,new Vector4(i*.2f,.25f,.75f,1))).ToArray();
            var capabilities = new RenderDeviceCapabilities("probe","1.3",true,true,true,true,true,8,128u*1024*1024,1024,256,"D32_SFLOAT",false);
            byte[] Run(string name,Vector4 value,ColorOutputEncoding encoding,ToneMapOperator? tone,UiQuad[] quads,UiLayer? overlay=null,bool fxaa=false)
            {
                var b=new ShaderGraphBuilder();var program=b.Build("colorOutputProbe",b.Constant(value,ShaderSemantic.LinearColor),encoding);
                var package=CookSampling(root,output,name,program);
                var target=new RenderTargetCompositionBuilder();target.Forward("geometry","scene","main");
                var color=target.Colors.Shader("post",target.Colors.SceneColor,package);
                if(tone is {} selected){using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"tone-"+name));target.SetToneMap(selected,1f,cooker);}
                RenderRequirement geometry = new("geometry",true,["forward-v1"]);
                var profile = fxaa ? RenderTargetProfile.WindowsForwardFxaa : RenderTargetProfile.WindowsLight;
                var plan=target.Compile(color,profile,capabilities,fxaa ? [geometry, new("anti-aliasing",true,["fxaa-v1"])] : [geometry]);
                string planPath=Path.Combine(output,name+"-plan.json");File.WriteAllText(planPath,ColorPipelineJson.Write(plan));
                var restored=ColorPipelineJson.Load(planPath);
                Check("display-plan-roundtrip-"+name,restored.Composition!.Identity==plan.Composition!.Identity&&restored.Composition.DisplaySrgbOutput==(encoding==ColorOutputEncoding.DisplaySrgb),"owned package and output contract survive plan reload");
                if (fxaa)
                {
                    var recompiled = RenderTargetCompositionBuilder.Recompile(restored, profile, capabilities);
                    Check("display-fxaa-order-recompile",
                        recompiled.Composition!.Identity == plan.Composition!.Identity
                        && recompiled.Inspect().Select(p => p.Id).SequenceEqual(["user-post", "user-target-fxaa"]),
                        "Display post feeds final FXAA directly after plan reload and recompilation.");
                }
                var forward=paths with{Fragment=Path.Combine(shaders,"hdr.frag.spv"),MaterialPackage=material,OverlayShaders=overlay is null?null:new UiOverlayShaderPaths(Path.Combine(shaders,"ui-overlay.vert.spv"),Path.Combine(shaders,"ui-overlay.frag.spv"))};
                using var renderer=ForwardRenderer.CreatePipeline(forward,settings,new RenderPipelineShaderPaths(effects){ColorPipeline=plan});report.Device=renderer.DeviceInfo;
                try
                {
                    var frame=renderer.CapturePipeline(original with{Ui=quads,Overlay=overlay});
                    renderer.ValidatePipelineFiniteOutputs(Path.Combine(shaders,"finite-validation.comp.spv"));
                    File.WriteAllBytes(Path.Combine(output,name+".rgba"),frame.ColorRgba);
                    File.WriteAllLines(Path.Combine(output,name+"-timings.txt"),frame.PassTimings.Select(t=>
                        $"{t.PassId} gpuMs={t.GpuMilliseconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unavailable"} cpuRecordMs={t.CpuRecordMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)} reason={t.GpuUnavailableReason}"));
                    return frame.ColorRgba;
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            byte[] pixel(byte[] image,int x,int y)=>image.AsSpan((y*32+x)*4,4).ToArray();
            var direct=Run("display",new Vector4(1.5f,.5f,-.5f,1),ColorOutputEncoding.DisplaySrgb,null,[]);
            var filtered=Run("display-fxaa",new Vector4(1.5f,.5f,-.5f,1),ColorOutputEncoding.DisplaySrgb,null,[],fxaa:true);
            Check("display-fxaa-flat-exact",direct.SequenceEqual(filtered),"FXAA preserves the encoded flat RGB bytes.");
            var none=Run("none",new Vector4(1,.18f,0,1),ColorOutputEncoding.SceneLinear,ToneMapOperator.None,[]);
            var legacy=Run("default",new Vector4(1,.18f,0,1),ColorOutputEncoding.SceneLinear,null,[]);
            var a=pixel(direct,16,12);var n=pixel(none,16,12);var l=pixel(legacy,16,12);
            Check("display-pixels",a[0]==255&&Math.Abs(a[1]-128)<=1&&a[2]==0,string.Join(',',a));
            Check("none-pixels",n[0]==255&&Math.Abs(n[1]-118)<=1&&n[2]==0,string.Join(',',n));
            var directUi=Run("display-ui",new Vector4(.2f,.2f,.2f,1),ColorOutputEncoding.DisplaySrgb,null,ui);
            var linearUi=Run("linear-ui",new Vector4(.2f,.2f,.2f,1),ColorOutputEncoding.SceneLinear,null,ui);
            for(int i=0;i<4;i++)Check("display-ui-"+i,pixel(directUi,4+8*i,3).SequenceEqual(pixel(linearUi,4+8*i,3)),string.Join(',',pixel(directUi,4+8*i,3)));
            var tex=new Texture2DAsset(1,1,[220,80,35,160],TextureColorSpace.Srgb);
            UiLayer[] overlays=[new UiCanvas(32,24).AddPanel(new(4,4,12,12),new(1,0,0,1)).Build(),
                new UiCanvas(32,24).AddPanel(new(4,4,12,12),new(0,1,0,.5f)).Build(),
                new UiCanvas(32,24).AddImage(tex,new(4,4,12,12)).Build(),
                new UiCanvas(32,24).AddPanel(new(4,4,12,12),new(1,0,0,.5f)).AddImage(tex,new(6,6,10,10)).Build()];
            float encoded=RenderMath.EncodeSrgb(.2f/1.2f);
            for(int i=0;i<overlays.Length;i++)
            {
                var encodedUi=Run("display-overlay-"+i,new Vector4(encoded,encoded,encoded,1),ColorOutputEncoding.DisplaySrgb,null,[],overlays[i]);
                var sceneUi=Run("linear-overlay-"+i,new Vector4(.2f,.2f,.2f,1),ColorOutputEncoding.SceneLinear,null,[],overlays[i]);
                Check("display-overlay-"+i,encodedUi.SequenceEqual(sceneUi),"whole image equal with matching background and ordered UI layers");
            }
            using(var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"reject-cook")))
            {
                var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,new RenderPipelineShaderPaths(effects));
                try
                {
                    long revision=session.Revision;var before=session.Capture(original).ColorRgba;
                    var shader=new RenderShaderBuilder();var candidate=shader.Build("rejectDisplay",shader.Graph.Constant(Vector4.One,ShaderSemantic.LinearColor),ColorOutputEncoding.DisplaySrgb);
                    var rejected=job.TryApply(session,revision,scene,"world",settings,new RenderPipelineShaderPaths(effects),c=>{
                        var f=c.Forward("geometry","world","view");var encodedColor=c.Color("display",f.Color,candidate);return c.Resources.ToneMap("illegal",encodedColor);
                    },RenderTargetProfile.WindowsLight,[new RenderRequirement("geometry",true,["forward-v1"])]);
                    Check("display-reject-retains-old",!rejected.Applied&&rejected.Revision==revision&&rejected.Diagnostics.Any(d=>d.Code=="COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL")&&before.SequenceEqual(session.Capture(original).ColorRgba),"linear consumer rejected; revision and pixels retained");
                    var rejectedBloom=job.TryApply(session,revision,scene,"world",settings,new RenderPipelineShaderPaths(effects),c=>{
                        var f=c.Forward("geometry","world","view");return c.Color("display",f.Color,candidate);
                    },RenderTargetProfile.WindowsStandard);
                    Check("display-bloom-reject-retains-old",!rejectedBloom.Applied&&rejectedBloom.Revision==revision
                        &&rejectedBloom.Diagnostics.Any(d=>d.Code=="COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL")
                        &&before.SequenceEqual(session.Capture(original).ColorRgba),"Profile Bloom rejected; revision and pixels retained.");
                    var rejectedMaterial=job.TryApply(session,revision,scene,"world",settings,new RenderPipelineShaderPaths(effects),c=>{
                        var f=c.Forward("geometry","world","view");var graph=new ShaderGraphBuilder();_=GlslOutputs.Material(graph,graph.Constant(Vector4.One),ColorOutputEncoding.DisplaySrgb);return f.Color;
                    },RenderTargetProfile.WindowsLight,[new RenderRequirement("geometry",true,["forward-v1"])]);
                    Check("display-material-reject-retains-old",!rejectedMaterial.Applied&&rejectedMaterial.Revision==revision&&rejectedMaterial.Diagnostics.Any(d=>d.Code=="COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED")&&before.SequenceEqual(session.Capture(original).ColorRgba),"Material rejected; revision and pixels retained");
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
            }
            Check("display-gpu-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"GPU resources reclaimed");
            if(args.Length==4)Check("default-unchanged-old-sdk",legacy.SequenceEqual(File.ReadAllBytes(args[3])),"all output bytes equal the prior SDK capture");
            // Reinhard maps linear white to 0.5; sRGB encoding rounds 187.516... to 188.
            Check("default-pixels",l[0]==188,string.Join(',',l));
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
