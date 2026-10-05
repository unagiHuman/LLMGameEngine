using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly RenderLight FogSun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,2,true);
    private static readonly ForwardCamera ShadowFogCamera=ForwardCamera.Patch with{ViewProjection=Matrix4x4.CreateScale(1,1,-.2f)*Matrix4x4.CreateTranslation(0,0,.8f)};
    private static Matrix4x4 ShadowFogProjection(float zoom=1)
    {var m=Matrix4x4.CreateScale(.5f/zoom,.5f/zoom,-.2f);m.M31=.3f/zoom;m.M43=.8f;return m;}
    private static RenderDirectionalShadow ShadowFogMap(bool cascades,int pcf=1,string scene="world")
        =>cascades?new("fogMaps",scene,FogSun,ShadowFogCamera,[
            new("near",ShadowFogProjection(),32,.1f,1.8f,.001f,pcf),
            new("middle",ShadowFogProjection(1.2f),48,1.8f,3.4f,.001f,pcf),
            new("far",ShadowFogProjection(1.4f),64,3.4f,6,.001f,pcf)],.15f)
            :new("fogMaps",scene,FogSun,ShadowFogProjection(),65,.001f,pcf);
    private static RenderSceneFrame ShadowFogScene(string hash,bool caster=true)=>CascadeScene(hash,caster:caster,camera:ShadowFogCamera);

    private static int ShadowFogRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{ShadowFogCpu(options["--engine-root"]);AuthoringCatalogCpuChecks();if(gpu){ShadowFogGpu(new(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);report.GpuStatus="passed";}report.Status="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static void ShadowFogCpu(string engineRoot)
    {
        Checks.AddRange(DirectionalShadowApiChecks.Run(engineRoot));Checks.AddRange(CascadeShadowApiChecks.Run(engineRoot));
        foreach(bool cascade in new[]{false,true})foreach(var kind in new[]{RenderShaderKind.Color,RenderShaderKind.Compute})
        {
            var shadow=ShadowFogMap(cascade);var b=new RenderShaderBuilder(kind);var g=b.Graph;var map=b.Shadow("sunDepth",shadow);
            var visibility=g.ShadowVisibility(map,g.Constant(new Vector3(.3f,0,0),ShaderSemantic.WorldPosition));
            var result=kind==RenderShaderKind.Color?g.Scale(g.Constant(Vector4.One,ShaderSemantic.LinearColor),visibility):g.Compose(g.Broadcast(visibility),g.Constant(1f));var definition=b.Build("genericShadow",result);
            var program=definition.Program;var generated=kind==RenderShaderKind.Compute?ComputeShaderAuthoring.Generate(program):ShaderCompiler.Generate(program,bindingAbi:ColorShaderAuthoring.AbiFor(program));
            Check("shadow-fog-cpu-ir17-"+kind+"-"+cascade,program.IrSchemaVersion==17&&ShaderProgram.ParseJson(program.CanonicalJson).IrSha256==program.IrSha256&&generated.Success&&generated.Manifest!.Capabilities.Contains(RenderShadowSampling.Capability),"General typed Shadow IR17 is canonical and has explicit capabilities.");
            var wrong=ShaderCompiler.Generate(program,bindingAbi:kind==RenderShaderKind.Compute?ComputeShaderAuthoring.BindingAbi:ColorShaderAuthoring.BindingAbi);
            Check("shadow-fog-cpu-old-abi-rejected-"+kind+"-"+cascade,!wrong.Success&&wrong.Diagnostics.Any(d=>d.Code=="SHADER_SHADOW_ABI"),"The old ABI cannot silently bind new Shadow descriptors.");
            string source=kind==RenderShaderKind.Compute?ComputeShaderAuthoring.Wrap(program,generated):ColorShaderAuthoring.Wrap(program,generated);
            Check("shadow-fog-cpu-wrapper-"+kind+"-"+cascade,source.Contains("sampleResource0.Load(int3(texel,0))",StringComparison.Ordinal)&&source.Contains("uniformValues[",StringComparison.Ordinal)&&!source.Contains("_engineMaterialShadowParameters",StringComparison.Ordinal)&&!source.Contains("vk::binding(7,2)",StringComparison.Ordinal)&&(!cascade||source.Contains("vk::binding(6,0)",StringComparison.Ordinal)),"Visibility shares exact Material/Cascade arithmetic but uses generic set0 descriptors and appended metadata.");
            var data=MaterialShaderAuthoring.ShadowMetadata(shadow);Check("shadow-fog-cpu-metadata-"+kind+"-"+cascade,data.Length==(cascade?384:80)&&MemoryMarshal.Cast<byte,float>(data).ToArray().All(float.IsFinite),"Owned finite projection/bias/PCF metadata uses existing exact map layout.");
            VolumeFogReject("shadow-schema-downgrade-"+kind+"-"+cascade,()=>ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":17","\"schemaVersion\":13",StringComparison.Ordinal)),"SHADER_ASSET_FIELD");
        }
        foreach(bool cascade in new[]{false,true})
        {
            var g=new ShaderGraphBuilder();var map=cascade?g.ShadowCascades2D("shadow"):g.ShadowMap2D("shadow");var uv=g.Input<ShaderFloat2>("uv");
            var normal=g.SampleNormal(g.NormalBuffer("normal"),uv);var rough=g.SampleRoughness(g.RoughnessBuffer("rough"),uv);var motion=g.Sample(g.Motion2D("motion"),uv,g.Constant(0f));
            var visible=g.ShadowVisibility(map,g.Constant(Vector3.Zero,ShaderSemantic.WorldPosition));
            var p=g.Build("combinedShadow",g.Compose(g.Broadcast(g.Add(g.Add(g.Dot(normal,g.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal)),rough),visible)),g.Dot(g.Rgb(motion),g.Constant(Vector3.UnitX))));
            var generated=ComputeShaderAuthoring.Generate(p,packedBuffers:true);string source=ComputeShaderAuthoring.Wrap(p,generated);
            Check("shadow-fog-cpu-guide-motion-packed-"+cascade,generated.Success&&p.IrSchemaVersion==17&&ShaderProgram.ParseJson(p.CanonicalJson).IrSha256==p.IrSha256&&generated.Manifest!.BindingAbi==ComputeShaderAuthoring.WithPackedBuffers(RenderShadowSampling.ComputeBindingAbi)&&source.Contains("vk::binding(9,0)",StringComparison.Ordinal)&&(!cascade||source.Contains("vk::binding(10,0)",StringComparison.Ordinal)),"Shadow-first ABI remains compatible with Buffer guides, Motion table and packed outer wrapper; appended Cascade slots follow Motion.");
        }
    }
    private static RenderColor ShadowFogCompose(RenderAuthoringComposer c,bool deferred,bool cascades,int steps,
        Action<VolumeFogComposition,RenderDirectionalShadow> capture,bool invalid=false,bool history=false,bool combined=false,
        Action<RenderShaderParameter<ShaderFloat>,RenderShaderParameter<ShaderFloat3>>? parameters=null)
    {
        c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
        var declared=ShadowFogMap(cascades);var shadow=cascades?c.DirectionalCascades(declared.Id,"world",FogSun,ShadowFogCamera,declared.Cascades,declared.BlendFraction)
            :c.DirectionalShadow(declared.Id,"world",FogSun,declared.ViewProjection,declared.Size,declared.DepthBias,declared.PcfRadius);
        IRenderScreenOutputs source;
        if(deferred){var b=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);var map=b.Shadow("sunDepth",shadow);var visibility=b.Graph.ShadowVisibility(map,b.Pixel.WorldPosition);source=c.Deferred("geometry","world","view",b.BuildRadiance("shadowFogLighting",b.Graph.Scale(b.Graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),visibility)),256L*1024*1024);}
        else source=c.Forward("geometry","world","view");
        var witness=new RenderShaderBuilder(RenderShaderKind.Compute);var wg=witness.Graph;var uv=wg.Input<ShaderFloat2>("uv");
        var depth=c.Resources.StorageBuffer("depth-witness",RenderBufferExtent.Render);c.Compute("depth-witness",depth,witness.Build("shadowFogDepth",wg.Compose(wg.Broadcast(wg.SampleDepth(witness.Depth("depth",source.Depth),uv)),wg.Constant(1f))));
        var fog=VolumeFogAuthoring.Build(c,source,"fog",new(){Steps=steps,MaxDistance=5,Extinction=.12f,ScatteringRadiance=FogRadiance},shader=>
        {var map=shader.Shadow("sunDepth",shadow);var density=shader.Uniform("density",invalid?-1f:.12f);var rgb=shader.Uniform("radiance",FogRadiance);parameters?.Invoke(density,rgb);var radiance=VolumeFogShader.LinearRadiance(shader.Graph,rgb.Expression);return point=>new(density.Expression,shader.Graph.Scale(radiance,shader.Graph.ShadowVisibility(map,point.WorldPosition)));});
        capture(fog,shadow);RenderColor output=fog.Output;
        // A real generic Color reader, independent of the Fog helper, also carries Buffer guides and Motion.
        if(combined){var b=new RenderShaderBuilder();var g=b.Graph;var q=g.Input<ShaderFloat2>("uv");var map=b.Shadow("sunDepth",shadow);var d=g.SampleDepth(b.Depth("depth",source.Depth),q);var position=RenderViewShader.Reconstruct(g,q,d).WorldPosition;var v=g.ShadowVisibility(map,position);var n=g.SampleNormal(deferred?b.NormalBuffer("normal",source.Normal):b.Normal("normal",source.Normal),q);var r=g.SampleRoughness(deferred?b.RoughnessBuffer("rough",source.Roughness):b.Roughness("rough",source.Roughness),q);var motion=g.Sample(b.Motion("motion",source.Motion),q,g.Constant(0f));var factor=g.Add(g.Constant(1f),g.Scale(g.Add(g.Add(g.Dot(n,g.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal)),r),g.Dot(g.Rgb(motion),g.Constant(Vector3.UnitX))),g.Constant(0f)));output=c.Color("shadow-color",output,b.Build("combinedShadowColor",g.Scale(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),g.Multiply(factor,g.Add(g.Constant(.5f),g.Scale(v,g.Constant(.5f)))))));}
        if(history){var h=c.Resources.History("fog-trail");var b=new RenderShaderBuilder();var g=b.Graph;var q=g.Input<ShaderFloat2>("uv");output=c.Color("fog-trail",output,b.Build("shadowFogHistory",g.Lerp(g.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),g.Sample(b.History("previous",h,TextureFilter.Nearest),q,g.Constant(0f)),g.Constant(.25f))));c.Resources.StoreHistory(h,output);}
        return output;
    }
    private static void ShadowFogGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var material=cooker.CookMaterial(DeferredSurface(),screenData:true).Package;var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var settings=new RenderPipelineSettings(FogWidth,FogHeight,FogWidth,FogHeight);var job=new RenderAuthoringJob(cooker);var scene=ShadowFogScene(report.BuildHash);var input=scene.ToForwardFrameInput();
        foreach(bool deferred in new[]{false,true})using(var session=job.CreateSession(paths,settings,effects))
        {
            report.Device=session.DeviceInfo;var profile=deferred?FogDeferredProfile:RenderTargetProfile.WindowsLight;
            foreach(bool cascades in new[]{false,true})foreach(int steps in new[]{8,16})
            {
                string mode=(deferred?"deferred":"forward")+"-"+(cascades?"cascade":"single")+"-"+steps;VolumeFogComposition? fog=null;RenderDirectionalShadow? shadow=null;RenderShaderParameter<ShaderFloat>? density=null;RenderShaderParameter<ShaderFloat3>? radiance=null;
                var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ShadowFogCompose(c,deferred,cascades,steps,(f,s)=>{fog=f;shadow=s;},parameters:(d,r)=>{density=d;radiance=r;}),profile);VolumeFogTeardowns(applied,report);
                Check("shadow-fog-public-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Typed Fog declares and consumes exact producer maps.");
                var frame=session.Capture(input);var maps=Enumerable.Range(0,shadow!.CascadeCount).Select(i=>deferred?session.ReadDeferredShadow(i):session.ReadDirectionalShadow(shadow.Id,i)).ToArray();
                var observed=deferred?session.InspectDeferredShadows():session.InspectDirectionalShadows();
                Check("shadow-fog-real-maps-"+mode,observed.Length==shadow.CascadeCount&&observed.Select(m=>m.Image).Distinct().Count()==shadow.CascadeCount&&maps.All(m=>m.All(float.IsFinite)&&m.Any(d=>d<1)),"Each authored map is real caster depth; Deferred reuses exact lighting maps and creates no Forward duplicate.");
                Check("shadow-fog-no-dummy-material-"+mode,session.MaterialPrograms is null&&(!deferred||session.InspectDirectionalShadows().Length==0),"Generic Forward does not require a dummy Material; Deferred uses its existing owner.");
                var record=session.ReadPipelineTensor(fog!.Record.ResourceId);ShadowFogOracle("shadow-fog-midpoint-"+mode,session,input.Scene.Camera,shadow,maps,steps,record);
                if(cascades&&steps==16)
                {
                    long created=session.Resources().Created,cooked=cooker.CookCount;var original=fog.IntegratePass.Definition;
                    job.SetParameters(session,session.Revision,fog.IntegratePass.Id,original.WithParameter(density!,0f));_=session.Capture(input);var clear=session.ReadPipelineTensor(fog.Record.ResourceId);
                    Check("shadow-fog-density-current-value-"+mode,clear.Select((v,i)=>v==(i%4==3?1f:0f)).All(v=>v)&&session.Resources().Created==created&&cooker.CookCount==cooked,"Extinction zero changes current values only; typed Shadow ownership and all native resources/Cook products are retained.");
                    job.SetParameters(session,session.Revision,fog.IntegratePass.Id,original.WithParameter(radiance!,Vector3.Zero));_=session.Capture(input);var absorbed=session.ReadPipelineTensor(fog.Record.ResourceId);
                    Check("shadow-fog-radiance-current-value-"+mode,absorbed.Where((_,i)=>i%4!=3).All(v=>v==0)&&absorbed.Where((_,i)=>i%4==3).SequenceEqual(record.Where((_,i)=>i%4==3))&&session.Resources().Created==created&&cooker.CookCount==cooked,"Pure absorption preserves exact transmission; no recook/native resource allocation.");
                    job.SetParameters(session,session.Revision,fog.IntegratePass.Id,original);frame=session.Capture(input);Check("shadow-fog-current-value-restore-"+mode,session.ReadPipelineTensor(fog.Record.ResourceId).SequenceEqual(record),"Restoring current values keeps the identical map/metadata declaration and exact numerical record.");
                }
                if(!deferred)Check("shadow-fog-forward-graph-barrier-"+mode,observed.All(m=>frame.Graph.Passes.Any(p=>p.Id==m.PassId)&&frame.ExecutedBarriers.Any(b=>b.Plan.ResourceId==m.ResourceId&&b.Plan.PreviousAccess=="depth-write"&&b.Plan.NextAccess=="compute-sampled-read")),"Public producer-to-generic Compute sampling barriers are executed for every map.");
                else Check("shadow-fog-deferred-graph-reuse-"+mode,frame.Graph.Passes.Count(p=>p.Id.Contains("shadow-producer",StringComparison.Ordinal))==shadow.CascadeCount&&session.Composition!.InspectPasses().Single(p=>p.Id==fog.IntegratePass.Id).Inputs.Count(id=>id.Contains("-shadow",StringComparison.Ordinal))==shadow.CascadeCount,"Full executed graph and public inputs refer to one existing Deferred producer per map.");
                var payload=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(payload);
                using var declaration=JsonDocument.Parse(ColorPipelineJson.Write(package.ColorPipeline!));
                Check("shadow-fog-owned-plan13-"+mode,declaration.RootElement.GetProperty("schemaVersion").GetInt32()==13&&package.ColorPipeline!.Passes.Single(p=>p.Id==fog.IntegratePass.Id).Shader!.Program.IrSchemaVersion==17&&payload.Length<=DevelopmentPipelinePackage.MaximumBytes,"Plan13 owns the complete declaration, hash, IR17 and cooked products within the unchanged DPV budget.");
                using(var restored=package.CreateRenderer()){var cold=restored.CaptureComposition(scene,"world");Check("shadow-fog-owned-cold-"+mode,cold.ColorRgba.SequenceEqual(frame.ColorRgba)&&restored.ReadPipelineTensor(fog.Record.ResourceId).SequenceEqual(record),"Cold owned load reproduces every Color and numerical Fog value without author callbacks.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
                _=session.Capture(ShadowFogScene(report.BuildHash,false).ToForwardFrameInput());var unshadowed=session.ReadPipelineTensor(fog.Record.ResourceId);
                Check("shadow-fog-extinction-unchanged-"+mode,record.Where((_,i)=>i%4==3).SequenceEqual(unshadowed.Where((_,i)=>i%4==3))&&Enumerable.Range(0,FogWidth*FogHeight).Any(i=>unshadowed[i*4]>record[i*4]+1e-4f),"Removing casters changes scattering while every transmittance value remains exact.");
                _=session.Draw(input);Check("shadow-fog-display-zero-image-transfer-"+mode,session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal Draw transfers no image to the host.");
                if(deferred&&cascades&&steps==16){File.WriteAllBytes(Path.Combine(output,"shadow-fog.dpv"),payload);File.WriteAllBytes(Path.Combine(output,"cold-color.rgba"),frame.ColorRgba);File.WriteAllBytes(Path.Combine(output,"cold-record.f32"),MemoryMarshal.AsBytes(record.AsSpan()).ToArray());PngCapture.Write(Path.Combine(output,"shadow-fog.png"),frame.ColorRgba,FogWidth,FogHeight);ShadowFogChild(output,report.BuildHash,frame.ColorRgba,record,report);}
            }
            VolumeFogComposition? warmFog=null;
            var warm=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>ShadowFogCompose(c,deferred,true,16,(f,_)=>warmFog=f,history:true,combined:true),profile);VolumeFogTeardowns(warm,report);Check("shadow-fog-combined-history-"+deferred,warm.Applied,warm.Diagnostics.FirstOrDefault()?.Code??"Generic Color, Buffer guides, Motion and warm History share the Shadow ABI.");
            var warmFrame=session.Capture(input);var before=session.InspectColorHistory().Single();var history=session.ReadColorHistory("fog-trail");var held=session.ReadPipelineTensor(warmFog!.Record.ResourceId);long revision=session.Revision;
            if(!deferred)Check("shadow-fog-forward-mrt-producer",warmFrame.Graph.Passes.Single(p=>p.Id=="forward-pass").Accesses.Any(a=>a.ResourceId==RenderSurfaceSampling.ResourceId&&a.Access=="color-write")&&warmFrame.Graph.Passes.Where(p=>p.Id.StartsWith("directional-shadow-pass-",StringComparison.Ordinal)).All(p=>p.Accesses.All(a=>a.ResourceId!=RenderSurfaceSampling.ResourceId)),"A real Forward generic Shadow plus Normal Image reader assigns MRT writes only to forward-pass, regardless of inserted Shadow producers.");
            var invalid=job.TryApply(session,revision,scene,"world",settings,effects,c=>ShadowFogCompose(c,deferred,true,16,(_,_)=>{},invalid:true,history:true,combined:true),profile);VolumeFogTeardowns(invalid,report);
            Check("shadow-fog-failed-candidate-keeps-warm-"+deferred,!invalid.Applied&&session.Revision==revision&&session.InspectColorHistory().Single()==before&&session.ReadColorHistory("fog-trail").SequenceEqual(history)&&session.ReadPipelineTensor(warmFog.Record.ResourceId).SequenceEqual(held)&&invalid.Application?.CandidateTeardown is{Live:0,AllocationBytes:0},"A real GPU nonfinite candidate retains exact accepted Revision/History/record and reclaims all candidate resources.");
            var foreign=job.TryApply(session,revision,scene,"world",settings,effects,c=>{var source=c.Forward("geometry","world","view");var b=new RenderShaderBuilder();var map=b.Shadow("sunDepth",ShadowFogMap(false));return c.Color("foreign",source.Color,b.Build("foreignShadow",b.Graph.Scale(b.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor),b.Graph.ShadowVisibility(map,b.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition)))));},RenderTargetProfile.WindowsLight);
            Check("shadow-fog-owner-before-cook-"+deferred,!foreign.Applied&&foreign.Diagnostics.Single().Code=="RENDER_SHADOW_OWNER"&&session.Revision==revision,"A generic resource from outside this Composer fails the public ownership boundary.");
            session.Dispose();report.Teardowns.Add(session.Resources());
        }
        Check("shadow-fog-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"All normal, old, restored, child and failed candidate GPU resources are reclaimed.");
    }
    private static float ShadowFogVisibility(RenderDirectionalShadow shadow,float[][] maps,Vector3 position)
    {
        float Tap(int index){var c=shadow.IsCascaded?shadow.Cascades[index]:null;var m=c?.ViewProjection??shadow.ViewProjection;int size=c?.Size??shadow.Size,radius=c?.PcfRadius??shadow.PcfRadius;float bias=c?.DepthBias??shadow.DepthBias;var clip=Vector4.Transform(new Vector4(position,1),m);var p=new Vector3(clip.X,clip.Y,clip.Z)/clip.W;float u=p.X*.5f+.5f,v=p.Y*.5f+.5f;if(u<0||u>=1||v<0||v>=1||p.Z<0||p.Z>1)return 1;int cx=(int)MathF.Floor(u*size),cy=(int)MathF.Floor(v*size),count=0;float sum=0;for(int y=-radius;y<=radius;y++)for(int x=-radius;x<=radius;x++){count++;int tx=cx+x,ty=cy+y;if(tx<0||ty<0||tx>=size||ty>=size||p.Z-bias<=maps[index][ty*size+tx])sum++;}return sum/count;}
        if(!shadow.IsCascaded)return Tap(0);var plane=shadow.ViewDepthPlane;float depth=position.X*plane.X+position.Y*plane.Y+position.Z*plane.Z+plane.W;var cascades=shadow.Cascades;if(depth<cascades[0].NearDepth||depth>cascades[^1].FarDepth)return 1;
        for(int i=0;i+1<cascades.Length;i++){float width=shadow.BlendFraction*MathF.Min(cascades[i].FarDepth-cascades[i].NearDepth,cascades[i+1].FarDepth-cascades[i+1].NearDepth),start=cascades[i].FarDepth-width*.5f;if(width>0&&depth>=start&&depth<=start+width){float t=(depth-start)/width;return Tap(i)*(1-t)+Tap(i+1)*t;}}
        int selected=0;while(selected+1<cascades.Length&&depth>=cascades[selected].FarDepth)selected++;return Tap(selected);
    }
    private static void ShadowFogOracle(string name,PipelineDevelopmentSession session,ForwardCamera camera,RenderDirectionalShadow shadow,float[][] maps,int steps,float[] actual)
    {
        Matrix4x4.Invert(camera.ViewProjection,out var inverse);var depth=session.ReadPipelineTensor("user-buffer-depth-witness");double maximum=0;int shadowed=0;
        for(int y=0;y<FogHeight;y++)for(int x=0;x<FogWidth;x++){int offset=(y*FogWidth+x)*4;var origin=VolumeFogUnproject(inverse,x,y,0);var end=VolumeFogUnproject(inverse,x,y,depth[offset]);var direction=-Vector3.Normalize(camera.ViewDirection);double distance=depth[offset]==1?5:Math.Min(5,Math.Max(0,Vector3.Dot(end-origin,direction)));double dt=distance/steps,t=1,sum=0;for(int i=0;i<steps;i++){float visibility=ShadowFogVisibility(shadow,maps,origin+direction*(float)((i+.5)*dt));if(visibility<.99f)shadowed++;double attenuation=Math.Exp(-.12*dt);sum+=t*(1-attenuation)*visibility;t*=attenuation;}double[] expected=[FogRadiance.X*sum,FogRadiance.Y*sum,FogRadiance.Z*sum,t];for(int ch=0;ch<4;ch++)maximum=Math.Max(maximum,Math.Abs(actual[offset+ch]-expected[ch]));}
        Check(name,actual.All(float.IsFinite)&&maximum<4e-5&&shadowed>0,"Independent midpoint integration from real map depth, row-vector projection, PCF and split/blend; max="+maximum+"; occluded samples="+shadowed);
    }
    private static void ShadowFogChild(string output,string hash,byte[] color,float[] record,PipelineReport report)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));foreach(string a in new[]{"shadow-fog-restore","--payload",Path.Combine(output,"shadow-fog.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",hash})start.ArgumentList.Add(a);using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();if(!child.WaitForExit(60000)){child.Kill(entireProcessTree:true);throw new RenderContractException("VERIFY_SHADOW_FOG_CHILD_TIMEOUT");}File.WriteAllText(Path.Combine(output,"child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"child.stderr.log"),stderr.GetAwaiter().GetResult());Check("shadow-fog-owned-other-pid",child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(color)&&File.ReadAllBytes(Path.Combine(output,"restored/record.f32")).SequenceEqual(MemoryMarshal.AsBytes(record.AsSpan()).ToArray()),"Separate PID owned restoration needs no CLR recipe, Cook or source files.");report.Teardowns.Add(JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(output,"restored/resources.json")),PipelineJson.Default.ForwardNativeResources)!);
    }
    private static int ShadowFogRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--payload"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();File.WriteAllBytes(Path.Combine(output,"color.rgba"),renderer.CaptureComposition(ShadowFogScene(args[5]),"world").ColorRgba);File.WriteAllBytes(Path.Combine(output,"record.f32"),MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-fog-record").AsSpan()).ToArray());renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0&&resources.Created==resources.Destroyed?0:1;}catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
