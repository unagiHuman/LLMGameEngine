using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslImagesRun(string[] args)
    {
        if(args.Length is not (3 or 4)||args.Length==4&&args[3] is not ("raymarch-early" or "scene-copy" or "branch-footprint"))return 2;
        string root=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[2]);
        if(Directory.Exists(output)||File.Exists(output))return 2;
        Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
        try
        {
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var settings=new RenderPipelineSettings(32,24,32,24);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            string originals=Path.GetFullPath(Path.Combine(root,"..","..","..","artifacts","engine-threejs-map-1","glsl-probe"));
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
            if (args.Length == 4 && args[3] == "branch-footprint")
                CheckGlslBranchFootprint(paths, settings, effects, output, job, report);
            else foreach(string name in args.Length==4?new[]{args[3]}:new[]{"material","shadertoy","noise","texture","raymarch"})
            {
                string source=name=="scene-copy"?"uniform sampler2D iChannel0;uniform vec3 iResolution;uniform float iTime;void mainImage(out vec4 c,in vec2 p){c=texture(iChannel0,p/iResolution.xy)+vec4(iTime*0.1,0.0,0.0,0.0);}":File.ReadAllText(Path.Combine(originals,(name=="raymarch-early"?"raymarch":name)+".frag"));bool material=name is "material" or "texture";
                if(name=="raymarch-early")source=source.Replace("d < 0.001", "d < 1000000.0");
                if(name is "noise" or "raymarch" or "raymarch-early")source=source.Replace("layout(location = 0) in vec2 uv;","").Replace("layout(location = 0) out vec4 color;","").Replace("void main() {","void mainImage(out vec4 color, in vec2 uv) {");
                File.WriteAllText(Path.Combine(output,name+".used.glsl"),source);
                using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;byte[] package;RenderSceneFrame scene;
                try
                {
                    RenderAuthoringApplyResult applied;RenderShaderParameter<ShaderFloat>? clock=null;RenderShaderDefinition? sceneCopy=null;
                    if(material)
                    {
                        var shader=new RenderShaderBuilder(RenderShaderKind.Material);var g=shader.Graph;ShaderSampled2D? map=null;
                        if(name=="texture")map=shader.Texture("colorMap",new Texture2DAsset(2,2,new byte[]{255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255},TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Clamp,false));
                        var compiler=GlslInputs.Material(g,g.Constant(0f),map);var rgba=compiler.CompileMaterial(source,name+".frag");
                        var definition=shader.BuildSurface("glslImageMaterial",GlslOutputs.Material(g,rgba));scene=AuthoringScene(report.BuildHash,definition);
                        applied=job.TryApply(session,session.Revision,scene,"main-scene",settings,effects,c=>{c.Material("glow",definition);return c.Forward("geometry","main-scene","main-view").Color;},RenderTargetProfile.WindowsLight);
                    }
                    else if(name=="scene-copy")
                    {
                        scene=AtmosphereScene(report.BuildHash);
                        applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>{
                            var forward=c.Forward("scene","world","view");var shader=new RenderShaderBuilder();var g=shader.Graph;
                            clock=shader.Uniform("seconds",0f);var extent=shader.Uniform("extent",new Vector2(1920,1080));
                            var compiler=GlslInputs.Post(g,clock.Expression,extent.Expression,shader.Color("sceneColor",forward.Color));
                            var rgba=compiler.CompilePost(source,"scene-copy.frag");sceneCopy=shader.Build("glslSceneCopy",GlslOutputs.Color(g,rgba));return c.Color("display",forward.Color,sceneCopy);
                        },RenderTargetProfile.WindowsLight);
                    }
                    else
                    {
                        var shader=new RenderShaderBuilder();var g=shader.Graph;ShaderGlslCompiler compiler;
                        if(name=="shadertoy")compiler=GlslInputs.Post(g,g.Constant(0f),g.Constant(new Vector2(1920,1080)));
                        else{compiler=new(g);compiler.Bind("fragCoord",g.Input<ShaderFloat2>("uv"));}
                        var rgba=compiler.CompilePost(source,name+".frag");var definition=shader.Build("glslImageColor",GlslOutputs.Color(g,rgba));scene=AtmosphereScene(report.BuildHash);
                        applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>{var forward=c.Forward("scene","world","view");return c.Color("display",forward.Color,definition);},RenderTargetProfile.WindowsLight);
                    }
                    AtmosphereTeardowns(applied,report);Check("glsl-image-"+name,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"accepted");
                    if(name=="scene-copy")
                    {
                        var before=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                        job.SetParameters(session,session.Revision,"display",sceneCopy!.WithParameter(clock!,1f));
                        var after=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                        Check("glsl-scene-copy-clock-updated",!before.SequenceEqual(after),"explicit host uniform update changes captured pixels");
                    }
                    package=job.SaveCurrent(session);
                }
                finally{session.Dispose();report.Teardowns.Add(session.Resources());}
                using var renderer=DevelopmentPipelinePackage.Load(package).CreateGpuPresentationRenderer();
                try
                {
                    var frame=renderer.CaptureComposition(scene,material?"main-scene":"world");
                    Check("glsl-image-extent-"+name,frame.OutputWidth==1920&&frame.OutputHeight==1080,"1080p GPU presentation capture");
                    SaveCompositionCapture(name,frame,report,output);
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            }
            Check("glsl-images-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"all GPU resources reclaimed");report.GpuStatus="passed";report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static void CheckGlslBranchFootprint(ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, string output, RenderAuthoringJob job, PipelineReport report)
    {
        const string expression = "vec3(texture(colorMap, coords).rg, fwidth(coords.x) * 0.125)";
        const string source = """
            varying vec2 vUv;
            uniform sampler2D colorMap;
            void main() {
                vec2 coords = vUv * vec2(24.0, 7.0);
                EAGER_SAMPLE
                vec3 color = vec3(0.04, 0.08, 0.12);
                if (vUv.x > 0.481) color = CHOSEN_SAMPLE;
                gl_FragColor = vec4(color, 1.0);
            }
            """;
        var data = new byte[32 * 32 * 4];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                int i = (y * 32 + x) * 4;
                data[i] = (byte)((x * 15 + y * 7) & 255);
                data[i + 1] = (byte)((x * 3 + y * 11) & 255);
                data[i + 3] = 255;
            }
        var texture = new Texture2DAsset(32, 32, data, TextureColorSpace.Data, TextureFilter.Linear,
            TextureAddress.Repeat, generateMips: true);
        var captureSettings = settings with { RenderWidth = 96, RenderHeight = 64, OutputWidth = 96, OutputHeight = 64 };
        byte[] Capture(bool branch)
        {
            var shader = new RenderShaderBuilder(RenderShaderKind.Material);
            var graph = shader.Graph;
            var map = shader.Texture("colorMap", texture);
            var glsl = GlslInputs.Material(graph, graph.Constant(0f), map);
            string text = source.Replace("EAGER_SAMPLE", branch ? "" : $"vec3 eager = {expression};", StringComparison.Ordinal)
                .Replace("CHOSEN_SAMPLE", branch ? expression : "eager", StringComparison.Ordinal);
            var color = glsl.CompileMaterial(text, "branch-footprint.frag");
            var definition = shader.BuildSurface("glslImageMaterial", GlslOutputs.Material(graph, color));
            Check(branch ? "branch-footprint-control" : "branch-footprint-eager",
                definition.Program.UsesGlslRuntimeControl == branch, "selected GPU control path");
            var scene = AuthoringScene(report.BuildHash, definition);
            using var session = job.CreateSession(paths, captureSettings, effects);
            try
            {
                var applied = job.TryApply(session, session.Revision, scene, "main-scene", captureSettings, effects,
                    composer => { composer.Material("glow", definition); return composer.Forward("geometry", "main-scene", "main-view").Color; },
                    RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report);
                Check(branch ? "branch-footprint-apply-branch" : "branch-footprint-apply-eager", applied.Applied,
                    applied.Diagnostics.FirstOrDefault()?.ToString() ?? "accepted");
                var frame = session.Capture(scene.ToForwardFrameInput());
                PngCapture.Write(Path.Combine(output, branch ? "branch.png" : "eager.png"), frame.ColorRgba,
                    frame.OutputWidth, frame.OutputHeight);
                return frame.ColorRgba;
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        var eager = Capture(false);
        var preserved = Capture(true);
        Check("branch-footprint-image-exact", eager.AsSpan().SequenceEqual(preserved),
            "mip helper and fwidth use their pre-branch footprint, including quads crossing the branch boundary");
    }
}
