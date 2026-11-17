using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly float[] GlslMathInputs = [0f, MathF.PI/2, -MathF.PI/2, .001f, 1f, -1f, 10000f, -10000f];

    private static RenderColor GlslMathCompose(RenderAuthoringComposer c, bool invalid)
    {
        var scene = c.Forward("scene", "world", "view");
        var first = c.Resources.StorageBuffer("glmath", new(8, 1));
        var second = c.Resources.StorageBuffer("glatan", first.Extent);
        var s = new RenderShaderBuilder(RenderShaderKind.Compute); var g = s.Graph;
        var uv = g.Input<ShaderFloat2>("uv"); var x = g.Components<ShaderFloat>(uv, 0);
        ShaderExpr<ShaderFloat> v = g.Constant(GlslMathInputs[^1]);
        for (int i = GlslMathInputs.Length - 2; i >= 0; i--)
            v = g.Select(g.Less(x, g.Constant((i + 1f) / 8f)), g.Constant(GlslMathInputs[i]), v);
        var positive = invalid ? g.Constant(-1f) : g.Add(g.Abs(v), g.Constant(.001f));
        var a = g.Vector4(g.Sin(v), g.Cos(v), g.Sqrt(positive), g.Log(positive));
        var b = g.Vector4(g.Atan2(v, g.Constant(1f)), g.Constant(0f), g.Constant(0f), g.Constant(1f));
        var definition = s.BuildComputePair("glMathNumeric", new("first", a), new("second", b));
        c.ComputePair("glmath", definition, new("first", first), new("second", second));
        var display = new RenderShaderBuilder(); var d = display.Graph;
        var sample = d.Sample(display.Buffer("data", first, TextureFilter.Nearest), d.Input<ShaderFloat2>("uv"), d.Constant(0f));
        var displayShader = display.Build("glMathDisplay", d.Compose(VolumeFogShader.LinearRadiance(d, d.Abs(d.Rgb(sample))), d.Constant(1f)));
        return c.Color("display", scene.Color, displayShader);
    }

    private static RenderColor GlslHiddenInvalidCompose(RenderAuthoringComposer c, bool logarithm, bool view=false)
    {
        var scene=c.Forward("scene","world","view");var shader=new RenderShaderBuilder();var g=shader.Graph;
        var invalid=shader.Uniform("invalidDomain",-1f);var bad=logarithm?g.Log(invalid.Expression):g.Sqrt(invalid.Expression);
        var selected=g.Select(g.Constant(false),bad,g.Constant(.5f));
        if(view)selected=g.Add(selected,g.Multiply(g.Component(RenderViewShader.TexelSize(g),0),g.Constant(0f)));
        var numeric=g.Vector4(selected,selected,selected,g.Constant(1f));
        var color=g.Add(numeric,g.Constant(Vector4.Zero,ShaderSemantic.LinearColor));
        return c.Color("display",scene.Color,shader.Build("glHiddenInvalid",color));
    }

    private static RenderColor GlslFoldCompose(RenderAuthoringComposer c,bool forceUnroll=false)
    {
        var scene=c.Forward("scene","world","view");var buffer=c.Resources.StorageBuffer("fold",new(8,1));
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var g=shader.Graph;var compiler=new ShaderGlslCompiler(g){ForceUnrollForTest=forceUnroll};
        compiler.Bind("fragCoord",g.Input<ShaderFloat2>("uv"));
        var output=compiler.CompilePost("float advance(float x){return x+1.0;}float march(float bound){float a=0.0;for(int i=0;i<64;i++){if(a>bound)return a;a=advance(a);}return a;}void mainImage(out vec4 c,in vec2 p){c=vec4(march(p.x*8.0),0.0,0.0,1.0);}","gpu-fold.glsl");
        var definition=shader.Build("glslFold",output);
        bool folded=definition.Program.UsesFoldRanges||definition.Program.GraphFunctions.Any(f=>f.Nodes.Any(n=>n.Operation=="FoldRange"));
        if(folded==forceUnroll||!compiler.Diagnostics.Any(d=>d.Code==(forceUnroll?"SHADER_GLSL_LOOP_UNROLLED":"SHADER_GLSL_LOOP_FOLD")))throw new Exception("Unexpected loop lowering");
        c.Compute("fold",buffer,definition);
        var display=new RenderShaderBuilder();var d=display.Graph;
        var sample=d.Sample(display.Buffer("data",buffer,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("glslFoldDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Rgb(sample)),d.Constant(1f))));
    }
    private static RenderColor GlslRefractionCompose(RenderAuthoringComposer c)
    {
        var scene=c.Forward("scene","world","view");var buffer=c.Resources.StorageBuffer("refraction",new(8,1));
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute);var graph=shader.Graph;
        var compiler=new ShaderGlslCompiler(graph);compiler.Bind("fragCoord",graph.Input<ShaderFloat2>("uv"));
        var output=compiler.CompilePost("const float eta=1.0+1.0;const vec3 n=vec3(0.0,1.0,0.0);void mainImage(out vec4 c,in vec2 p){vec3 i=p.x<0.5?vec3(0.0,-1.0,0.0):vec3(1.0,0.0,0.0);vec3 t=refract(i,n,eta);vec3 r=reflect(i,n);c=vec4(t.x,t.y,r.y,1.0);}","gpu-refraction.glsl");
        c.Compute("refraction",buffer,shader.Build("glslRefraction",output));
        var display=new RenderShaderBuilder();var d=display.Graph;
        var sample=d.Sample(display.Buffer("data",buffer,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("glslRefractionDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Abs(d.Rgb(sample))),d.Constant(1f))));
    }
    private static RenderColor GlslFinalNumericCompose(RenderAuthoringComposer c,int mode)
    {
        var scene=c.Forward("scene","world","view");
        var shader=new RenderShaderBuilder(RenderShaderKind.Color,ShaderCapacity.Standard,mode==6?ShaderNumericChecks.PerNode:ShaderNumericChecks.FinalOutput);var graph=shader.Graph;
        var uv=graph.Input<ShaderFloat2>("uv");var bad=graph.Sqrt(graph.Constant(-1f));
        ShaderExpr<ShaderFloat4>? sampled=null;
        if(mode is 3 or 5)
        {
            var unused=shader.Color("unusedSample",scene.Color);
            sampled=graph.Sample(unused,graph.Vector2(bad,bad),graph.Constant(0f));
        }
        if(mode==4)_=RenderViewShader.Reconstruct(graph,graph.Vector2(bad,bad),graph.Constant(.5f));
        var compiler=new ShaderGlslCompiler(graph);compiler.Bind("fragCoord",uv);compiler.Bind("bad",bad);if(sampled is {} value)compiler.Bind("sampled",value);
        var rgba=compiler.CompilePost(mode is 1 or 6
            ?"uniform float bad;void mainImage(out vec4 c,in vec2 p){c=vec4(bad,0.0,0.0,1.0);}"
            :mode==5?"uniform vec4 sampled;void mainImage(out vec4 c,in vec2 p){c=sampled;}"
            :"uniform float bad;void mainImage(out vec4 c,in vec2 p){c=vec4(0.25,0.5,0.75,1.0);}","final-check.glsl");
        var output=mode==2?graph.Constant(Vector4.One,ShaderSemantic.LinearColor):GlslOutputs.Color(graph,rgba);
        var definition=shader.Build("finalNumeric",output);
        return c.Color("final-numeric",scene.Color,definition);
    }
    private static RenderColor GlslFinalLargeCompose(RenderAuthoringComposer c)
    {
        var scene=c.Forward("scene","world","view");var buffer=c.Resources.StorageBuffer("large",new(8,1));
        var graph=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget,ShaderNumericChecks.FinalOutput);
        for(int i=0;i<4100;i++)_ = graph.Constant((i%13)*.001f,new("large-pad"));
        var compiler=new ShaderGlslCompiler(graph);compiler.Bind("fragCoord",graph.Input<ShaderFloat2>("uv"));
        string glsl="float stepValue(float x){return x*0.999+0.001;}void mainImage(out vec4 c,in vec2 p){float a=p.x;"+
            string.Concat(Enumerable.Repeat("a=stepValue(a);",160))+"c=vec4(a,a*0.5,0.25,1.0);}";
        var output=compiler.CompilePost(glsl,"large-final.glsl");var program=graph.Build("glslLargeFinal",output);
        var generated=ShaderCompiler.Generate(program);
        if(program.Nodes.Length<=ShaderGraphBuilder.MaximumNodes||!generated.Success||generated.GeneratedSource.Contains("_engineLargeChunk",StringComparison.Ordinal))throw new Exception("Expected unsplit FinalOutput test source");
        var definition=new RenderShaderDefinition(new object(),RenderShaderKind.Compute,program,new Dictionary<string,float[]>(),new Dictionary<string,ColorSampleBinding>());
        c.Compute("large",buffer,definition);
        var display=new RenderShaderBuilder();var d=display.Graph;
        var sample=d.Sample(display.Buffer("data",buffer,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("largeFinalDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Rgb(sample)),d.Constant(1f))));
    }
    private static RenderColor GlslLargeOutlineCompose(RenderAuthoringComposer c,bool outlined,bool existingValidation=false)
    {
        var scene=c.Forward("scene","world","view");var buffer=c.Resources.StorageBuffer("large",new(8,1));
        var shader=new RenderShaderBuilder(RenderShaderKind.Compute,ShaderCapacity.DeviceBudget);var g=shader.Graph;
        if(existingValidation)g.OutlineComputeValidation();
        // Padding changes the emission threshold without changing the GLSL or its inputs.
        if(outlined)for(int i=0;i<4100;i++)_ = g.Constant((i%13)*.001f,new("large-pad"));
        var compiler=new ShaderGlslCompiler(g);compiler.Bind("fragCoord",g.Input<ShaderFloat2>("uv"));
        string glsl="float stepValue(float x){return x*0.999+0.001;}void mainImage(out vec4 c,in vec2 p){float a=p.x;"+
            string.Concat(Enumerable.Repeat("a=stepValue(a);",160))+"c=vec4(a,a*0.5,0.25,1.0);}";
        var result=compiler.CompilePost(glsl,"large-outline.glsl");
        var definition=shader.Build("glslLargeOutline",result);
        if((definition.Program.Nodes.Length>ShaderGraphBuilder.MaximumNodes)!=outlined)throw new Exception("Unexpected outline threshold");
        var emitted=ShaderCompiler.Generate(definition.Program);
        if(!emitted.Success||emitted.GeneratedSource.Contains("_engineLargeChunk",StringComparison.Ordinal)!=(outlined&&!existingValidation))throw new Exception("Unexpected outlined source");
        c.Compute("large",buffer,definition);
        var display=new RenderShaderBuilder();var d=display.Graph;
        var sample=d.Sample(display.Buffer("data",buffer,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("largeDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Rgb(sample)),d.Constant(1f))));
    }
    private static RenderShaderDefinition GlslInvalidMaterial()
    {
        var shader=new RenderShaderBuilder(RenderShaderKind.Material);var g=shader.Graph;var surface=shader.MaterialSurface();
        var invalid=shader.Uniform("invalidDomain",-1f);var value=g.Select(g.Constant(false),g.Sqrt(invalid.Expression),g.Constant(0f));
        return shader.BuildSurface("glInvalidMaterial",surface with{Emission=g.Add(surface.Emission,g.Scale(g.Constant(Vector3.One,ShaderSemantic.LinearColor),value))});
    }

    private static int GlslMathRun(string[] args)
    {
        var options = new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++) if(i+1>=args.Length || args[i] is not("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i],args[++i])) return 2;
        if(!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output=Path.GetFullPath(options["--output"]); if(Directory.Exists(output)||File.Exists(output))return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT", ProcessId=Environment.ProcessId, HostPath=Environment.ProcessPath! };
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));
        string assemblyPath=Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll");
        report.BuildHash=Hash(File.ReadAllBytes(RuntimeFeature.IsDynamicCodeSupported?assemblyPath:report.HostPath));
        try {
            string shaders=options["--shaders"];
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var settings=new RenderPipelineSettings(AtmosphereWidth,AtmosphereHeight,AtmosphereWidth,AtmosphereHeight);
            var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            var job=new RenderAuthoringJob(cooker); var scene=AtmosphereScene(report.BuildHash);
            // Keep the established probe's bounded cache unchanged: the additional FinalOutput
            // candidates get their own owner and fresh cache rather than consuming its slots.
            using(var finalCooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"graph-final-cook")))
            {
                var finalJob=new RenderAuthoringJob(finalCooker);
                using var finalSession=finalJob.CreateSession(paths,settings,effects);
                try
                {
                    var finalInline=finalJob.TryApply(finalSession,finalSession.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,true,final:true),RenderTargetProfile.WindowsLight);
                    AtmosphereTeardowns(finalInline,report);Check("graph-final-inline-apply",finalInline.Applied,finalInline.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                    var finalValues=finalSession.ReadPipelineTensor("user-buffer-graphfn");
                    var finalCall=finalJob.TryApply(finalSession,finalSession.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,false,final:true),RenderTargetProfile.WindowsLight);
                    AtmosphereTeardowns(finalCall,report);Check("graph-final-call-apply",finalCall.Applied,finalCall.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                    Check("graph-final-gpu-equal",finalSession.ReadPipelineTensor("user-buffer-graphfn").SequenceEqual(finalValues),"FinalOutput call and inlined float32 tensors match");
                    var hiddenFinal=finalJob.TryApply(finalSession,finalSession.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,false,invalid:true,final:true),RenderTargetProfile.WindowsLight);
                    AtmosphereTeardowns(hiddenFinal,report);Check("graph-final-hidden-nan-accepted",hiddenFinal.Applied&&finalSession.ReadPipelineTensor("user-buffer-graphfn").SequenceEqual(finalValues),hiddenFinal.Diagnostics.FirstOrDefault()?.ToString()??"unused nonfinite function node does not affect finite final output");
                }
                finally {finalSession.Dispose();report.Teardowns.Add(finalSession.Resources());}
            }
            using var session=job.CreateSession(paths,settings,effects); report.Device=session.DeviceInfo;
            try {
                GraphFunctionCpuChecks();
                File.WriteAllText(Path.Combine(output,"graph-function.json"), GraphFunctionProgram(false).CanonicalJson);
                var graphInline=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(graphInline,report); Check("graph-inline-gpu-apply",graphInline.Applied,graphInline.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var inlineTensor=session.ReadPipelineTensor("user-buffer-graphfn");
                var graphCalled=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,false),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(graphCalled,report); Check("graph-call-gpu-apply",graphCalled.Applied,graphCalled.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var callTensor=session.ReadPipelineTensor("user-buffer-graphfn");
                Check("graph-call-gpu-equal",callTensor.SequenceEqual(inlineTensor),$"{callTensor.Length} float32 components compared exactly");
                File.WriteAllBytes(Path.Combine(output,"graph-inline.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(inlineTensor.AsSpan()).ToArray());
                File.WriteAllBytes(Path.Combine(output,"graph-call.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(callTensor.AsSpan()).ToArray());
                var graphImage=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                byte[] graphSaved=job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output,"graph-function.dpv"),graphSaved);
                using(var graphRestored=DevelopmentPipelinePackage.Load(graphSaved).CreateRenderer())
                {
                    Check("graph-call-dpv-roundtrip",graphRestored.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(graphImage),"restored capture equals saved composition");
                    graphRestored.Dispose();report.Teardowns.Add(graphRestored.Resources());
                }
                long graphRevision=session.Revision;
                var graphBad=job.TryApply(session,graphRevision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,false,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(graphBad,report);Check("graph-call-nan-rejected",!graphBad.Applied&&graphBad.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")&&session.Revision==graphRevision&&session.ReadPipelineTensor("user-buffer-graphfn").SequenceEqual(callTensor),graphBad.Diagnostics.FirstOrDefault()?.ToString()??"missing diagnostic");
                var controlInline=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,true,control:true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(controlInline,report);Check("graph-control-inline-apply",controlInline.Applied,controlInline.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var controlValues=session.ReadPipelineTensor("user-buffer-graphfn");
                var controlCall=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GraphFunctionCompose(c,false,control:true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(controlCall,report);Check("graph-control-call-apply",controlCall.Applied,controlCall.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                Check("graph-control-gpu-equal",session.ReadPipelineTensor("user-buffer-graphfn").SequenceEqual(controlValues),"local Fold and When match inlined float32 tensor");
                var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslMathCompose(c,false),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied,report); Check("glmath-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"accepted");
                float[] a=session.ReadPipelineTensor("user-buffer-glmath"), b=session.ReadPipelineTensor("user-buffer-glatan");
                if(a.Length!=32 || b.Length!=32)throw new Exception("unexpected tensor size");
                double[] max=new double[5];
                for(int i=0;i<8;i++) {
                    float v=GlslMathInputs[i], pos=MathF.Abs(v)+.001f;
                    float[] reference=[MathF.Sin(v),MathF.Cos(v),MathF.Sqrt(pos),MathF.Log(pos),MathF.Atan2(v,1f)];
                    float[] actual=[a[i*4],a[i*4+1],a[i*4+2],a[i*4+3],b[i*4]];
                    for(int j=0;j<5;j++){if(!float.IsFinite(actual[j]))throw new Exception("nonfinite numeric output");max[j]=Math.Max(max[j],Math.Abs((double)actual[j]-reference[j]));}
                }
                using (var stream=File.Create(Path.Combine(output,"numeric.json"))) using (var writer=new Utf8JsonWriter(stream)) {
                    writer.WriteStartObject();
                    void WriteValues(string name,IEnumerable<double> values){writer.WriteStartArray(name);foreach(double n in values)writer.WriteNumberValue(n);writer.WriteEndArray();}
                    WriteValues("inputs",GlslMathInputs.Select(n=>(double)n)); WriteValues("maxAbsoluteError",max);
                    WriteValues("actualFirst",a.Select(n=>(double)n)); WriteValues("actualSecond",b.Select(n=>(double)n)); writer.WriteEndObject();
                }
                Check("glmath-values-finite",true,"GPU vs MathF max: "+string.Join(",",max.Select(v=>v.ToString("R",CultureInfo.InvariantCulture))));
                long revision=session.Revision;
                var failed=job.TryApply(session,revision,scene,"world",settings,effects,c=>GlslMathCompose(c,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(failed,report);
                Check("glmath-domain-rejected-keeps-old",!failed.Applied && failed.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT") && session.Revision==revision && session.ReadPipelineTensor("user-buffer-glmath").SequenceEqual(a),failed.Diagnostics.FirstOrDefault()?.Code??"missing diagnostic");
                foreach(bool logarithm in new[]{false,true})
                {
                    var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>GlslHiddenInvalidCompose(c,logarithm),RenderTargetProfile.WindowsLight);
                    AtmosphereTeardowns(rejected,report);
                    Check("glmath-hidden-"+(logarithm?"log":"sqrt")+"-rejected",!rejected.Applied&&rejected.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")&&session.Revision==revision&&session.ReadPipelineTensor("user-buffer-glmath").SequenceEqual(a),rejected.Diagnostics.FirstOrDefault()?.Code??"missing diagnostic");
                }
                var viewRejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>GlslHiddenInvalidCompose(c,false,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(viewRejected,report);
                Check("glmath-hidden-view-sqrt-rejected",!viewRejected.Applied&&viewRejected.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT")&&session.Revision==revision&&session.ReadPipelineTensor("user-buffer-glmath").SequenceEqual(a),viewRejected.Diagnostics.FirstOrDefault()?.Code??"missing diagnostic");
                var badMaterial=GlslInvalidMaterial();var badScene=AuthoringScene(report.BuildHash,badMaterial);
                var materialRejected=job.TryApply(session,revision,badScene,"main-scene",settings,effects,c=>{_ = c.Material("glow",badMaterial);return c.Forward("geometry","main-scene","main-view").Color;},RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(materialRejected,report);
                Check("glmath-hidden-material-sqrt-rejected",!materialRejected.Applied&&materialRejected.Diagnostics.Any(d=>d.Code=="MATERIAL_NONFINITE_RESULT")&&session.Revision==revision&&session.ReadPipelineTensor("user-buffer-glmath").SequenceEqual(a),materialRejected.Diagnostics.FirstOrDefault()?.Code??"missing diagnostic");
                var folded=job.TryApply(session,revision,scene,"world",settings,effects,c=>GlslFoldCompose(c),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(folded,report);Check("glsl-fold-gpu-apply",folded.Applied,folded.Diagnostics.FirstOrDefault()?.Code??"accepted");
                var values=session.ReadPipelineTensor("user-buffer-fold");bool correct=values.Length==32;
                for(int i=0;i<8&&values.Length==32;i++)correct &= values[i*4]==i+1&&values[i*4+1]==0&&values[i*4+2]==0&&values[i*4+3]==1;
                File.WriteAllBytes(Path.Combine(output,"fold.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray());
                Check("glsl-fold-gpu-break",correct,"8 float32 pixels match the independent 1..8 oracle");
                var expanded=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslFoldCompose(c,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(expanded,report);Check("glsl-unrolled-gpu-apply",expanded.Applied,expanded.Diagnostics.FirstOrDefault()?.Code??"accepted");
                var expandedValues=session.ReadPipelineTensor("user-buffer-fold");
                Check("glsl-fold-unrolled-gpu",expandedValues.SequenceEqual(values),"folded and forced-unrolled float32 tensors match exactly");
                var ordinary=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslLargeOutlineCompose(c,false),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(ordinary,report);Check("glsl-large-original-gpu-apply",ordinary.Applied,ordinary.Diagnostics.FirstOrDefault()?.Code??"accepted");
                var originalValues=session.ReadPipelineTensor("user-buffer-large");
                var outlined=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslLargeOutlineCompose(c,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(outlined,report);Check("glsl-large-outlined-gpu-apply",outlined.Applied,outlined.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var outlinedValues=session.ReadPipelineTensor("user-buffer-large");
                Check("glsl-large-outlined-gpu-equal",outlinedValues.SequenceEqual(originalValues),"same GLSL and inputs: outlined and original float32 tensors match exactly");
                var existing=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslLargeOutlineCompose(c,true,true),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(existing,report);Check("glsl-large-existing-outline-gpu-apply",existing.Applied,existing.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                Check("glsl-large-existing-outline-gpu-equal",session.ReadPipelineTensor("user-buffer-large").SequenceEqual(originalValues),"existing outlined validation retains its source path and float32 result");
                var finalLarge=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslFinalLargeCompose(c),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(finalLarge,report);Check("glsl-large-final-unsplit-o2",finalLarge.Applied,finalLarge.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var finalLargeValues=session.ReadPipelineTensor("user-buffer-large");
                File.WriteAllBytes(Path.Combine(output,"large-original.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(originalValues.AsSpan()).ToArray());
                File.WriteAllBytes(Path.Combine(output,"large-final.f32"),System.Runtime.InteropServices.MemoryMarshal.AsBytes(finalLargeValues.AsSpan()).ToArray());
                var numeric=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,0),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(numeric,report);Check("glsl-final-unused-nonfinite-accepted",numeric.Applied,numeric.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                long numericRevision=session.Revision;var numericPixels=session.ReadPipelineTensor("user-color-final-numeric");
                var acceptedImage=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"final-numeric.dpv"),saved);
                using(var restored=DevelopmentPipelinePackage.Load(saved).CreateRenderer())
                {
                    Check("glsl-final-save-roundtrip",restored.CaptureComposition(scene,"world").ColorRgba.SequenceEqual(acceptedImage),"Saved FinalOutput package recreates the accepted image.");
                    restored.Dispose();report.Teardowns.Add(restored.Resources());
                }
                var scope=job.TryApply(session,numericRevision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,2),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(scope,report);Check("glsl-final-scope-keeps-old",!scope.Applied&&scope.Diagnostics.Any(d=>d.Code=="SHADER_NUMERIC_CHECKS_SCOPE")&&session.Revision==numericRevision&&session.ReadPipelineTensor("user-color-final-numeric").SequenceEqual(numericPixels),scope.Diagnostics.FirstOrDefault()?.ToString()??"missing diagnostic");
                var nan=job.TryApply(session,numericRevision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,1),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(nan,report);Check("glsl-final-nan-keeps-old",!nan.Applied&&nan.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT"||d.Code.StartsWith("PIPELINE_NONFINITE_RESULT",StringComparison.Ordinal))&&session.Revision==numericRevision&&session.ReadPipelineTensor("user-color-final-numeric").SequenceEqual(numericPixels),nan.Diagnostics.FirstOrDefault()?.ToString()??"missing diagnostic");
                var perNode=job.TryApply(session,numericRevision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,6),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(perNode,report);Check("glsl-pernode-nonfinite-hint-keeps-old",!perNode.Applied&&perNode.Diagnostics.Any(d=>d.Code.Contains("NONFINITE",StringComparison.Ordinal)&&d.Hint?.Contains("ShaderNumericChecks.FinalOutput",StringComparison.Ordinal)==true)&&session.Revision==numericRevision&&session.ReadPipelineTensor("user-color-final-numeric").SequenceEqual(numericPixels),perNode.Diagnostics.FirstOrDefault()?.ToString()??"missing diagnostic");
                Check("glsl-large-final-gpu-equal",finalLargeValues.SequenceEqual(originalValues),"Unsplit FinalOutput matches the ordinary numeric result.");
                var unusedSample=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,3),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(unusedSample,report);Check("glsl-final-unused-nonfinite-sample",unusedSample.Applied,unusedSample.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                long sampleRevision=session.Revision;var samplePixels=session.ReadPipelineTensor("user-color-final-numeric");
                var badSample=job.TryApply(session,sampleRevision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,5),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(badSample,report);Check("glsl-final-nonfinite-sample-keeps-old",!badSample.Applied&&badSample.Diagnostics.Any(d=>d.Code=="COLOR_PASS_NONFINITE_RESULT"||d.Code.StartsWith("PIPELINE_NONFINITE_RESULT",StringComparison.Ordinal))&&session.Revision==sampleRevision&&session.ReadPipelineTensor("user-color-final-numeric").SequenceEqual(samplePixels),badSample.Diagnostics.FirstOrDefault()?.ToString()??"missing diagnostic");
                var unusedView=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>GlslFinalNumericCompose(c,4),RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(unusedView,report);Check("glsl-final-unused-nonfinite-view",unusedView.Applied,unusedView.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var refraction=job.TryApply(session,session.Revision,scene,"world",settings,effects,GlslRefractionCompose,RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(refraction,report);Check("glsl-refraction-gpu-apply",refraction.Applied,refraction.Diagnostics.FirstOrDefault()?.ToString()??"accepted");
                var refracted=session.ReadPipelineTensor("user-buffer-refraction");
                Check("glsl-refraction-gpu-values",refracted.Length==32&&Enumerable.Range(0,8).All(i=>MathF.Abs(refracted[i*4])<.000001f&&MathF.Abs(refracted[i*4+1]-(i<4?-1f:0f))<.000001f&&MathF.Abs(refracted[i*4+2]-(i<4?1f:0f))<.000001f&&refracted[i*4+3]==1f),"global constant, reflection, refraction and total internal reflection");
            } finally {session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("glmath-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"GPU resources reclaimed");
            report.GpuStatus="passed";report.Status="passed";
        } catch(Exception ex){report.Status="failed";report.Failure=ex.ToString();Console.Error.WriteLine(ex);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
