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
        if(definition.Program.UsesFoldRanges==forceUnroll||!compiler.Diagnostics.Any(d=>d.Code==(forceUnroll?"SHADER_GLSL_LOOP_UNROLLED":"SHADER_GLSL_LOOP_FOLD")))throw new Exception("Unexpected loop lowering");
        c.Compute("fold",buffer,definition);
        var display=new RenderShaderBuilder();var d=display.Graph;
        var sample=d.Sample(display.Buffer("data",buffer,TextureFilter.Nearest),d.Input<ShaderFloat2>("uv"),d.Constant(0f));
        return c.Color("display",scene.Color,display.Build("glslFoldDisplay",d.Compose(VolumeFogShader.LinearRadiance(d,d.Rgb(sample)),d.Constant(1f))));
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
            using var session=job.CreateSession(paths,settings,effects); report.Device=session.DeviceInfo;
            try {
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
            } finally {session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("glmath-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"GPU resources reclaimed");
            report.GpuStatus="passed";report.Status="passed";
        } catch(Exception ex){report.Status="failed";report.Failure=ex.ToString();Console.Error.WriteLine(ex);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
