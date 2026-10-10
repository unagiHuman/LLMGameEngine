using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly Vector3 CloudAmbientRadiance=new(.4f,.7f,.2f);
    private static VolumetricCloudOptions CloudAmbientOptions=>new(){Steps=32,MaxDistance=8,
        Medium=new(){LayerMinimum=new(-5,-4,-2),LayerMaximum=new(5,4,2),
            ExtinctionPerWorldUnit=new(.12f,.2f,.3f),SingleScatteringAlbedo=new(.6f,.8f,.9f),
            Coverage=.75f,Anisotropy=.2f,SolarIrradiance=Vector3.Zero}};

    private static int CloudAmbientRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            CloudAmbientCpuChecks();
            if(gpu){using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));CloudAmbientGpu(cooker,options["--shaders"],output,report);report.GpuStatus="passed";}
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static void CloudAmbientCpuChecks()
    {
        var options=CloudAmbientOptions;options.Validate();
        Check("cloud-ambient-steps32",VolumetricCloudShader.MaximumSteps==32,"32 is explicit supported view integration; no global Shader or Pass capacity increases.");
        VolumeFogReject("cloud-ambient-step17",()=>VolumetricCloudShader.ValidateSteps(17),"CLOUD_STEPS");
        Vector3 t=CloudExp(-options.Medium.ExtinctionPerWorldUnit*(options.Medium.Coverage*4));
        Vector3 s=options.Medium.SingleScatteringAlbedo*CloudAmbientRadiance*(Vector3.One-t);
        var reference=VolumetricCloudReference.Evaluate(options.Medium,new(0,0,4),-Vector3.UnitZ,8,32,_=>1,ambientRadiance:_=>CloudAmbientRadiance);
        Check("cloud-ambient-reference-closed-form",reference.DistanceWorldUnits==4&&Vector3.Distance(reference.Transmittance,t)<2e-6f&&Vector3.Distance(reference.ScatteringRadiance,s)<2e-6f,"Zero-Sun homogeneous medium: T=exp(-extinction*coverage*4), S=albedo*ambient*(1-T), independently of the CPU midpoint implementation.");
        var blocked=VolumetricCloudReference.Evaluate(options.Medium with{Anisotropy=.8f},new(0,0,4),-Vector3.UnitZ,8,32,_=>1,_=>Vector3.Zero,_=>0,_=>CloudAmbientRadiance);
        Check("cloud-ambient-reference-separate-from-solar",Vector3.Distance(blocked.ScatteringRadiance,s)<2e-6f&&blocked.ScatteringRadiance.X>0,"Ambient fill survives zero solar transmission/world visibility and different solar phase; the same density/front-to-back T attenuates it.");
        VolumeFogReject("cloud-ambient-negative-reference",()=>VolumetricCloudReference.Evaluate(options.Medium,new(0,0,4),-Vector3.UnitZ,8,32,_=>1,ambientRadiance:_=>new Vector3(-1)),"CLOUD_REFERENCE_SOURCE");
        VolumeFogReject("cloud-ambient-nan-reference",()=>VolumetricCloudReference.Evaluate(options.Medium,new(0,0,4),-Vector3.UnitZ,8,32,_=>1,ambientRadiance:_=>new Vector3(float.NaN)),"CLOUD_REFERENCE_SOURCE");
        ShaderProgram Declare(int steps,bool explicitNull,bool ambient=false)
        {
            var g=new ShaderGraphBuilder();var ray=new ShaderVolumeFogRay(g.Constant(new Vector3(0,0,4),ShaderSemantic.WorldPosition),g.Constant(-Vector3.UnitZ,ShaderSemantic.WorldDirection),g.Constant(8f));
            var p=CloudExpressions(g,options.Medium);var value=explicitNull||ambient
                ?VolumetricCloudShader.Integrate(g,ray,p,_=>g.Constant(1f),steps,ambientRadiance:ambient?_=>g.Constant(CloudAmbientRadiance):null)
                :VolumetricCloudShader.Integrate(g,ray,p,_=>g.Constant(1f),steps);
            return g.Build("ambientCloudContract",VolumetricCloudShader.Composite(g,g.Constant(CloudIncoming,ShaderSemantic.LinearColor),value));
        }
        foreach(int steps in new[]{8,16})
        {
            var implicitNull=Declare(steps,false);var explicitNull=Declare(steps,true);
            Check("cloud-ambient-null-preserves-graph-"+steps,implicitNull.CanonicalJson==explicitNull.CanonicalJson&&implicitNull.IrSha256==explicitNull.IrSha256&&implicitNull.NativeFunctions.Length==explicitNull.NativeFunctions.Length,"Omitted and explicitly null ambient callbacks retain identical nodes/resources/Native declarations; no historical golden is invented.");
        }
        var typed=Declare(32,true,true);var generated=ColorShaderAuthoring.Generate(typed);
        Check("cloud-ambient-typed32-bounded",generated.Success&&typed.Nodes.Length<=ShaderGraphBuilder.MaximumNodes&&typed.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&typed.UsesOutlinedComputeValidation&&typed.IrSchemaVersion==23&&ShaderProgram.ParseJson(typed.CanonicalJson).IrSha256==typed.IrSha256,"Typed 32-step ambient graph explicitly owns outlined Compute validation and restores inside existing Shader bounds; nodes="+typed.Nodes.Length+", Native="+typed.NativeFunctions.Length+"; diagnostics="+string.Join(';',generated.Diagnostics.Select(d=>d.Code)));
        VolumeFogReject("cloud-ambient-numeric-meaning",()=>
        {
            var g=new ShaderGraphBuilder();VolumetricCloudShader.Integrate(g,new(g.Constant(new Vector3(0,0,4),ShaderSemantic.WorldPosition),g.Constant(-Vector3.UnitZ,ShaderSemantic.WorldDirection),g.Constant(8f)),CloudExpressions(g,options.Medium),_=>g.Constant(1f),32,ambientRadiance:_=>g.Constant(CloudAmbientRadiance,ShaderSemantic.LinearColor));
        },"SHADER_NATIVE_SIGNATURE");
        var outlined=new ShaderGraphBuilder();outlined.OutlineComputeValidation();
        var value=outlined.Exp(outlined.Uniform<ShaderFloat>("inputValue"));
        var numeric=outlined.Build("outlinedNumeric",outlined.Compose(outlined.Broadcast(value),outlined.Constant(1f)));
        var parsed=ShaderProgram.ParseJson(numeric.CanonicalJson);
        using(var json=JsonDocument.Parse(numeric.CanonicalJson))
            Check("cloud-ambient-outlined-owned-json",numeric.IrSchemaVersion==23&&numeric.UsesOutlinedComputeValidation&&parsed.UsesOutlinedComputeValidation&&parsed.IrSha256==numeric.IrSha256&&json.RootElement.GetProperty("computeValidation").GetString()=="FunctionCalls","A resource-free numerical Compute graph owns explicit schema23 FunctionCalls policy and exact canonical roundtrip.");
        const string outlinedField="\"computeValidation\":\"FunctionCalls\"";
        VolumeFogReject("cloud-ambient-outlined-unknown-mode",()=>ShaderProgram.ParseJson(numeric.CanonicalJson.Replace(outlinedField,"\"computeValidation\":\"Inline\"",StringComparison.Ordinal)),"SHADER_COMPUTE_VALIDATION_MODE");
        VolumeFogReject("cloud-ambient-outlined-nonstring-mode",()=>ShaderProgram.ParseJson(numeric.CanonicalJson.Replace(outlinedField,"\"computeValidation\":true",StringComparison.Ordinal)),"SHADER_COMPUTE_VALIDATION_MODE");
        VolumeFogReject("cloud-ambient-outlined-duplicate-mode",()=>ShaderProgram.ParseJson(numeric.CanonicalJson.Replace(outlinedField,outlinedField+","+outlinedField,StringComparison.Ordinal)),"SHADER_ASSET_DUPLICATE");
        VolumeFogReject("cloud-ambient-outlined-missing-mode",()=>ShaderProgram.ParseJson(numeric.CanonicalJson.Replace(outlinedField+",","",StringComparison.Ordinal).Replace(","+outlinedField,"",StringComparison.Ordinal)),"SHADER_ASSET_FIELD");
        var numericGenerated=ComputeShaderAuthoring.Generate(numeric);string numericSource=ComputeShaderAuthoring.Wrap(numeric,numericGenerated);
        Check("cloud-ambient-outlined-numeric-wrapper",numericGenerated.Success&&numericSource.Contains("[noinline] float _engineComputeCheck(float v)",StringComparison.Ordinal)&&numericSource.Contains("[noinline] float _engineComputeExp(float v)",StringComparison.Ordinal)&&numericSource.Contains("_engineSampleInvalid=true",StringComparison.Ordinal),"The numerical Compute ABI outlines the validation function definitions, retaining their invalid flag and finite/overflow guards.");
        VolumeFogReject("cloud-ambient-outlined-stage",()=>
        {
            var wrong=new ShaderGraphBuilder();wrong.OutlineComputeValidation();wrong.Build("wrongOutlinedStage",wrong.Constant(Vector4.One),ShaderStage.Fragment);
        },"SHADER_COMPUTE_VALIDATION_STAGE");
        var unsupported=ShaderCompiler.Generate(numeric,new(Backend:"wgsl",Profile:"wgsl"),ComputeShaderAuthoring.AbiFor(numeric));
        Check("cloud-ambient-outlined-target-rejected",!unsupported.Success&&unsupported.Diagnostics.Any(d=>d.Code=="SHADER_TARGET_UNSUPPORTED"),"An unsupported target/profile cannot silently accept the Slang-specific outlined validation policy.");
        var unsupportedCompiler=ShaderCompiler.Generate(numeric,new(CompilerId:"unapproved-slang"),ComputeShaderAuthoring.AbiFor(numeric));
        Check("cloud-ambient-outlined-compiler-rejected",!unsupportedCompiler.Success&&unsupportedCompiler.Diagnostics.Any(d=>d.Code=="SHADER_TARGET_UNSUPPORTED"),"FunctionCalls does not silently assume compiler support for a different unapproved compiler identity.");
    }
    private sealed record CloudAmbientWitness(VolumetricCloudComposition Direct,VolumetricCloudLowResolutionComposition Low,
        RenderStorageBuffer Depth,RenderStorageBuffer Scattering,RenderStorageBuffer Transmittance);
    private static RenderColor CloudAmbientCompose(RenderAuthoringComposer c,Action<CloudAmbientWitness> capture,string fault="")
    {
        var source=c.Forward("scene","world","view");var inputShader=new RenderShaderBuilder();
        var input=c.Color("ambient-input",source.Color,inputShader.Build("ambientInput",inputShader.Graph.Constant(CloudIncoming,ShaderSemantic.LinearColor)));
        var witness=new RenderShaderBuilder(RenderShaderKind.Compute);var g=witness.Graph;
        var depth=g.SampleDepth(witness.Depth("sameDepth",source.Depth),g.Input<ShaderFloat2>("uv"));
        var depths=c.Resources.StorageBuffer("ambient-depth",RenderBufferExtent.Render);
        c.Compute("ambient-depth",depths,witness.Build("ambientDepth",g.Compose(g.Broadcast(depth),g.Constant(1f))));
        VolumetricCloudDensityFactory density=shader=>_=>shader.Graph.Constant(1f);
        VolumetricCloudSolarTransmissionFactory solar=shader=>_=>shader.Graph.Constant(Vector3.Zero);
        VolumetricCloudWorldShadowFactory shadow=shader=>_=>shader.Graph.Constant(0f);
        VolumetricCloudAmbientRadianceFactory ambient=shader=>
        {
            if(fault=="nan")
            {
                shader.Graph.EnsureNative(new("ambientFault",ShaderValueType.Float3,ShaderSemantic.None,[],"float3(asfloat(2143289344))",[ShaderStage.Compute],["float32"]));
                return _=>shader.Graph.Call<ShaderFloat3>("ambientFault");
            }
            var value=shader.Uniform("testAmbientRadiance",fault=="negative"?new Vector3(-1):CloudAmbientRadiance);return _=>value.Expression;
        };
        var direct=VolumetricCloudAuthoring.Build(c,source,input,"ambient-direct",CloudAmbientOptions,density,solar,shadow,ambientRadiance:ambient);
        var low=VolumetricCloudLowResolutionAuthoring.Build(c,source,input,"ambient-low",CloudAmbientOptions,new(){DownsampleLevel=1,UseComputePair=true},density,solar,shadow,ambientRadiance:ambient);
        var scatter=c.Resources.StorageBuffer("ambient-saved-s",low.Transport.ScatteringDepth.Extent);
        var transmission=c.Resources.StorageBuffer("ambient-saved-t",low.Transport.Transmittance.Extent);
        c.Resources.Copy("ambient-copy-s",low.Transport.ScatteringDepth,scatter);c.Resources.Copy("ambient-copy-t",low.Transport.Transmittance,transmission);
        capture(new(direct,low,depths,scatter,transmission));return low.Output;
    }
    private static void CloudAmbientGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(CloudWidth,CloudHeight,CloudWidth,CloudHeight);
        var job=new RenderAuthoringJob(cooker);var scene=AtmosphereScene(report.BuildHash);var input=scene.ToForwardFrameInput();using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        CloudAmbientWitness? witness=null;
        try
        {
            var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>CloudAmbientCompose(c,w=>witness=w),RenderTargetProfile.WindowsLight);AtmosphereTeardowns(applied,report);
            File.WriteAllLines(Path.Combine(output,"apply-diagnostics.ndjson"),applied.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check("cloud-ambient-public-direct-low-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
            var w=witness!;var frame=session.Capture(input);var direct=session.ReadPipelineTensor(w.Direct.Output.ResourceId);var depths=session.ReadPipelineTensor(w.Depth.ResourceId);var scatter=session.ReadPipelineTensor(w.Scattering.ResourceId);var transmission=session.ReadPipelineTensor(w.Transmittance.ResourceId);
            Check("cloud-ambient-public-outlined-policy",w.Direct.CloudPass.Definition.Program.UsesOutlinedComputeValidation&&w.Direct.CloudPass.Definition.Program.IrSchemaVersion==23&&w.Low.Transport.EvaluationPasses.All(p=>p.Definition.Program.UsesOutlinedComputeValidation&&p.Definition.Program.IrSchemaVersion==23),"Both public32-step authoring routes explicitly own the outlined validation policy; subsequent invalid-ambient candidates exercise these same validation calls on actual GPU execution.");
            var view=RenderViewInputs.Create(input.Scene.Camera);var options=CloudAmbientOptions;double directMax=0,scatterMax=0,transmitMax=0;int foreground=0,background=0;bool matches=true;
            (Vector3 S,Vector3 T) Expected(Vector2 uv,float z)
            {
                var origin=view.Sample(uv,options.StartDeviceDepth).WorldPosition;var direction=view.IncidentDirection(origin);float distance=options.MaxDistance;
                if(z!=1){var endpoint=view.Sample(uv,z).WorldPosition;distance=z<=options.StartDeviceDepth?0:MathF.Min(Vector3.Dot(endpoint-origin,direction),distance);}
                double length=CloudAmbientBoxLength(origin,direction,distance,options.Medium.LayerMinimum,options.Medium.LayerMaximum);
                var e=options.Medium.ExtinctionPerWorldUnit;var t=new Vector3((float)Math.Exp(-e.X*options.Medium.Coverage*length),(float)Math.Exp(-e.Y*options.Medium.Coverage*length),(float)Math.Exp(-e.Z*options.Medium.Coverage*length));
                return (options.Medium.SingleScatteringAlbedo*CloudAmbientRadiance*(Vector3.One-t),t);
            }
            for(int y=0;y<CloudHeight;y++)for(int x=0;x<CloudWidth;x++)
            {
                int at=(y*CloudWidth+x)*4;float z=depths[at];if(z==1)background++;else foreground++;
                var expected=Expected(new((x+.5f)/CloudWidth,(y+.5f)/CloudHeight),z);var rgb=new Vector3(CloudIncoming.X,CloudIncoming.Y,CloudIncoming.Z)*expected.T+expected.S;
                for(int k=0;k<3;k++){float reference=k==0?rgb.X:k==1?rgb.Y:rgb.Z;double error=Math.Abs(direct[at+k]-reference);directMax=Math.Max(directMax,error);matches&=float.IsFinite(direct[at+k])&&error<=2e-5+2e-4*Math.Abs(reference);}
                matches&=direct[at+3]==CloudIncoming.W;
            }
            Check("cloud-ambient-direct-beer-lambert",matches&&foreground>10&&background>20,"Public direct32-step HDR equals independent clipped-box Beer-Lambert T and albedo*ambient*(1-T), with same-view foreground and clear-depth rays; alpha retained; max="+directMax+"; frozen tolerance2e-5+2e-4*abs(reference).");
            matches=true;var extent=w.Scattering.Extent.Resolve(CloudWidth,CloudHeight);
            for(int y=0;y<extent.Height;y++)for(int x=0;x<extent.Width;x++)
            {
                var uv=RenderViewInputs.TexelUv(new((x+.5f)/extent.Width,(y+.5f)/extent.Height),CloudWidth,CloudHeight);
                int fullX=Math.Clamp((int)MathF.Floor(uv.X*CloudWidth),0,CloudWidth-1),fullY=Math.Clamp((int)MathF.Floor(uv.Y*CloudHeight),0,CloudHeight-1);float z=depths[(fullY*CloudWidth+fullX)*4];
                var expected=Expected(uv,z);int at=(y*extent.Width+x)*4;
                for(int k=0;k<3;k++)
                {
                    float s=k==0?expected.S.X:k==1?expected.S.Y:expected.S.Z,t=k==0?expected.T.X:k==1?expected.T.Y:expected.T.Z;
                    double se=Math.Abs(scatter[at+k]-s),te=Math.Abs(transmission[at+k]-t);scatterMax=Math.Max(scatterMax,se);transmitMax=Math.Max(transmitMax,te);
                    matches&=float.IsFinite(scatter[at+k])&&float.IsFinite(transmission[at+k])&&se<=2e-5+2e-4*Math.Abs(s)&&te<=2e-5+2e-4*Math.Abs(t);
                }
                matches&=scatter[at+3]==z&&transmission[at+3]==1;
            }
            Check("cloud-ambient-half-resolution-s-t",matches&&extent.Width==24&&extent.Height==16&&w.Low.Transport.EvaluationPasses.Count==1,"Public ambient factory reaches both named half-resolution S/T outputs in one Compute; independent same-pixel clipped-box equations match, including exact Depth/alpha records; maxS="+scatterMax+", maxT="+transmitMax+".");
            var low=session.ReadPipelineTensor(w.Low.Output.ResourceId);
            Check("cloud-ambient-low-composite-finite-alpha",low.All(float.IsFinite)&&Enumerable.Range(0,CloudWidth*CloudHeight).All(i=>low[i*4+3]==CloudIncoming.W)&&low.Where((v,i)=>i%4!=3).Any(v=>v>0),"Depth-aware composite remains finite and preserves original alpha; this is integration evidence, not a broad cloud-quality claim.");
            byte[] payload=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"cloud-ambient.dpv"),payload);var owned=DevelopmentPipelinePackage.Load(payload);
            Check("cloud-ambient-owned-bounded",payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&owned.ColorPipeline!.Inspect().Any(p=>p.Id==w.Direct.CloudPass.Id)&&owned.ColorPipeline.Passes.Any(p=>p.Id==w.Low.Transport.EvaluationPasses[0].Id),"Full direct/reduced products and values remain owned within unchanged DPV512KiB; bytes="+payload.Length+".");
            int cooks=cooker.CookCount;
            using(var restored=owned.CreateRenderer())
            {
                try
                {
                    var cold=restored.CaptureComposition(scene,"world");
                    Check("cloud-ambient-owned-cold",cold.ColorRgba.SequenceEqual(frame.ColorRgba)&&restored.ReadPipelineTensor(w.Direct.Output.ResourceId).SequenceEqual(direct)&&restored.ReadPipelineTensor(w.Scattering.ResourceId).SequenceEqual(scatter)&&restored.ReadPipelineTensor(w.Transmittance.ResourceId).SequenceEqual(transmission)&&cooker.CookCount==cooks,"Fresh owned renderer restores all direct/S/T float bits and displayed pixels without a Cooker callback.");
                }
                finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
            }
            long revision=session.Revision;
            foreach(string fault in new[]{"negative","nan"})
            {
                var invalid=job.TryApply(session,revision,scene,"world",settings,effects,c=>CloudAmbientCompose(c,_=>{},fault),RenderTargetProfile.WindowsLight);AtmosphereTeardowns(invalid,report);
                File.WriteAllLines(Path.Combine(output,fault+"-diagnostics.ndjson"),invalid.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
                Check("cloud-ambient-invalid-"+fault+"-retains",!invalid.Applied&&session.Revision==revision&&invalid.Application?.CandidateTeardown is{Live:0,AllocationBytes:0}&&job.SaveCurrent(session).SequenceEqual(payload)&&session.Capture(input).ColorRgba.SequenceEqual(frame.ColorRgba)&&session.ReadPipelineTensor(w.Scattering.ResourceId).SequenceEqual(scatter),"Actual GPU ambient guard rejects invalid radiance, reclaims candidate resources and retains exact old Revision/owned bytes/pixels/transport; diagnostics="+string.Join(';',invalid.Diagnostics.Select(d=>d.Code)));
            }
            var draw=session.Draw(input);
            Check("cloud-ambient-no-normal-image-transfer",draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Ordinary direct/reduced ambient cloud execution transfers no image to CPU.");
            File.WriteAllBytes(Path.Combine(output,"direct.f32"),MemoryMarshal.AsBytes(direct.AsSpan()).ToArray());File.WriteAllBytes(Path.Combine(output,"scattering.f32"),MemoryMarshal.AsBytes(scatter.AsSpan()).ToArray());File.WriteAllBytes(Path.Combine(output,"transmission.f32"),MemoryMarshal.AsBytes(transmission.AsSpan()).ToArray());
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        Check("cloud-ambient-native-reclaimed",report.Teardowns.Count>=4&&report.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Accepted, previous, cold and both failed candidate owners reclaim all tracked native resources.");
    }
    private static double CloudAmbientBoxLength(Vector3 origin,Vector3 direction,float distance,Vector3 minimum,Vector3 maximum)
    {
        double begin=0,end=distance;
        for(int i=0;i<3;i++)
        {
            double o=i==0?origin.X:i==1?origin.Y:origin.Z,d=i==0?direction.X:i==1?direction.Y:direction.Z,lo=i==0?minimum.X:i==1?minimum.Y:minimum.Z,hi=i==0?maximum.X:i==1?maximum.Y:maximum.Z;
            if(d==0){if(o<lo||o>hi)return 0;continue;}
            double a=(lo-o)/d,b=(hi-o)/d;begin=Math.Max(begin,Math.Min(a,b));end=Math.Min(end,Math.Max(a,b));
        }
        return Math.Max(0,end-Math.Min(begin,distance));
    }
}
