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

    private static int GlslMathRun(string[] args)
    {
        var options = new Dictionary<string,string>();
        for(int i=0;i<args.Length;i++) if(i+1>=args.Length || args[i] is not("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i],args[++i])) return 2;
        if(!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output=Path.GetFullPath(options["--output"]); if(Directory.Exists(output)||File.Exists(output))return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT", ProcessId=Environment.ProcessId, HostPath=Environment.ProcessPath! };
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll")));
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
            } finally {session.Dispose();report.Teardowns.Add(session.Resources());}
            Check("glmath-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"GPU resources reclaimed");
            report.GpuStatus="passed";report.Status="passed";
        } catch(Exception ex){report.Status="failed";report.Failure=ex.ToString();Console.Error.WriteLine(ex);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
}
