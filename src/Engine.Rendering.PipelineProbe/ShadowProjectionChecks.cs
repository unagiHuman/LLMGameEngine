using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ForwardCamera ShadowProjectionCamera(int stage)
    {
        if(stage==0)return ShadowFogCamera;
        var eye=new Vector3(stage==1?.12f:.2f,stage==1?-.06f:.08f,stage==1?4.1f:4.2f);
        var direction=stage==1?Vector3.UnitZ:Vector3.Normalize(new Vector3(.06f,-.03f,1));
        return ShadowFogCamera with{Eye=eye,ViewDirection=direction,ViewProjection=Matrix4x4.CreateLookAt(eye,eye-direction,Vector3.UnitY)*Matrix4x4.CreateOrthographic(2,2,0,5)};
    }
    private static RenderSceneFrame ShadowProjectionScene(string hash,int stage)
        =>CascadeScene(hash,camera:ShadowProjectionCamera(stage));
    private static int ShadowProjectionRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(args[i]=="--gpu")continue;if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(ShadowProjectionApiChecks.Run());Checks.AddRange(GlslBranchSampleChecks.Run());AuthoringCatalogCpuChecks();
            ShadowProjectionGpu(new(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static RenderDirectionalShadow ShadowProjectionChange(RenderDirectionalShadow previous,int stage)
    {
        if(previous.IsCascaded)
        {
            if(stage==2)return previous.Refit(ShadowProjectionCamera(stage),3);
            var maps=previous.Cascades.Select((c,i)=>c with{ViewProjection=c.ViewProjection*Matrix4x4.CreateTranslation(.13f,-.07f,.015f),DepthBias=.002f,PcfRadius=0,NearDepth=i==0?.1f:new[]{2f,3.6f}[i-1],FarDepth=new[]{2f,3.6f,6.2f}[i]}).ToArray();
            return previous.WithCascades(ShadowProjectionCamera(stage),maps,.22f);
        }
        var m=ShadowFogProjection(stage==1?1.1f:.9f);m.M41=stage==1?.13f:-.17f;m.M42=stage==1?-.07f:.11f;m.M43=stage==1?.815f:.78f;
        return previous.WithProjection(m,stage==1?.002f:.0015f,stage==1?0:1);
    }
    private static void ShadowProjectionGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var material=cooker.CookMaterial(DeferredSurface(),screenData:true).Package;var paths=DeferredPaths(shaders,material);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var settings=new RenderPipelineSettings(FogWidth,FogHeight,FogWidth,FogHeight);var job=new RenderAuthoringJob(cooker);
        foreach(bool deferred in new[]{false,true})foreach(bool cascade in new[]{false,true})
        {
            string mode=(deferred?"deferred":"forward")+"-"+(cascade?"cascade":"single");string folder=Path.Combine(output,mode);Directory.CreateDirectory(folder);
            using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
            VolumeFogComposition? fog=null;RenderDirectionalShadow? shadow=null;RenderShaderParameter<ShaderFloat>? density=null;
            var applied=job.TryApply(session,session.Revision,ShadowProjectionScene(report.BuildHash,0),"world",settings,effects,
                c=>ShadowFogCompose(c,deferred,cascade,8,(f,s)=>{fog=f;shadow=s;},history:true,combined:true,parameters:(d,_)=>density=d),deferred?FogDeferredProfile:RenderTargetProfile.WindowsLight);
            VolumeFogTeardowns(applied,report);Check("projection-public-apply-"+mode,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied public Shadow/Fog/Color/History composition.");
            var initialFrame=ShadowProjectionScene(report.BuildHash,0);_=session.Capture(initialFrame.ToForwardFrameInput());_=session.Capture(initialFrame.ToForwardFrameInput());
            _=session.ReadPipelineTensor(fog!.Record.ResourceId);_=session.ReadColorHistory("fog-trail"); // allocate only requested diagnostics before comparing resources
            foreach(int index in Enumerable.Range(0,shadow!.CascadeCount))_=deferred?session.ReadDeferredShadow(index):session.ReadDirectionalShadow(shadow.Id,index);
            var original=shadow;var handles=deferred?session.InspectDeferredShadows():session.InspectDirectionalShadows();long created=session.Resources().Created,allocation=session.Resources().AllocationBytes,cooks=cooker.CookCount;
            foreach(int stage in new[]{1,2})
            {
                var next=ShadowProjectionChange(shadow,stage);var nextFrame=ShadowProjectionScene(report.BuildHash,stage);
                var beforeHistory=session.InspectColorHistory().Single();var historyPixels=session.ReadColorHistory("fog-trail");long beforeRevision=session.Revision;
                job.SetDirectionalShadowValues(session,beforeRevision,next,nextFrame);
                Check("projection-set-preserves-warm-"+mode+"-"+stage,session.Revision==beforeRevision+1&&session.InspectColorHistory().Single()==beforeHistory&&session.ReadColorHistory("fog-trail").SequenceEqual(historyPixels),"Value transaction advances only authoring revision; warm History does not reset or advance.");
                VolumeFogReject("projection-old-output-pending-"+mode+"-"+stage,()=>session.ReadPipelineTensor(fog.Record.ResourceId),"PIPELINE_NO_FRAME");
                VolumeFogReject("projection-old-depth-pending-"+mode+"-"+stage,()=>{_=deferred?session.ReadDeferredShadow():session.ReadDirectionalShadow(next.Id);},deferred?"GBUFFER_LIGHTING_VALUES_PENDING":"PIPELINE_NO_FRAME");
                Check("projection-pending-inspection-"+mode+"-"+stage,(deferred?session.InspectDeferredShadows():session.InspectDirectionalShadows()).All(m=>m.ContentSha256==next.ContentSha256&&m.ValuesPending&&m.DrawnContentSha256==shadow.ContentSha256),"Inspection distinguishes accepted values from the previous completed draw.");
                var frame=session.Capture(nextFrame.ToForwardFrameInput());var maps=Enumerable.Range(0,next.CascadeCount).Select(i=>deferred?session.ReadDeferredShadow(i):session.ReadDirectionalShadow(next.Id,i)).ToArray();
                var observed=deferred?session.InspectDeferredShadows():session.InspectDirectionalShadows();
                Check("projection-retains-handles-"+mode+"-"+stage,observed.Zip(handles).All(p=>p.First.Image==p.Second.Image&&p.First.ImageView==p.Second.ImageView&&p.First.Framebuffer==p.Second.Framebuffer&&p.First.FrameUniform==p.Second.FrameUniform&&p.First.DescriptorSet==p.Second.DescriptorSet)&&session.Resources().Created==created&&session.Resources().AllocationBytes==allocation&&cooker.CookCount==cooks,"Current matrices/splits/sampling update without Cook, native creation or changing existing map/UBO/descriptor handles.");
                Check("projection-observation-current-"+mode+"-"+stage,observed.All(o=>o.ContentSha256==next.ContentSha256)&&observed.Select(o=>o.ViewProjection).Zip(next.Cascades).All(p=>p.First.SequenceEqual(MatrixValues(p.Second.ViewProjection))),"Inspect identifies actual current declaration and per-map projection.");
                for(int i=0;i<maps.Length;i++)ShadowProjectionDepthOracle("projection-map-oracle-"+mode+"-"+stage+"-"+i,maps[i],next.Cascades[i]);
                var record=session.ReadPipelineTensor(fog.Record.ResourceId);ShadowFogOracle("projection-fog-oracle-"+mode+"-"+stage,session,nextFrame.ToForwardFrameInput().Scene.Camera,next,maps,8,record);
                ShadowProjectionColorOracle("projection-color-oracle-"+mode+"-"+stage,session,nextFrame.ToForwardFrameInput().Scene.Camera,next,maps);
                if(stage==2)
                {
                    var originalDefinition=fog.IntegratePass.Definition;
                    var zero=originalDefinition.WithParameter(density!,0f);
                    job.SetParameters(session,session.Revision,fog.IntegratePass.Id,zero);_=session.Capture(nextFrame.ToForwardFrameInput());
                    Check("projection-following-uniform-update-"+mode,session.ReadPipelineTensor(fog.Record.ResourceId).Select((v,i)=>v==(i%4==3?1f:0f)).All(v=>v),"The original typed recipe can still change ordinary Uniform values after projection updates.");
                    job.SetParameters(session,session.Revision,fog.IntegratePass.Id,originalDefinition);_=session.Capture(nextFrame.ToForwardFrameInput());
                    Check("projection-following-uniform-restores-current-shadow-"+mode,session.ReadPipelineTensor(fog.Record.ResourceId).SequenceEqual(record)&&session.Resources().Created==created&&cooker.CookCount==cooks,"Restoring ordinary Uniforms preserves accepted Shadow metadata and all Cook/native products.");
                }
                File.WriteAllBytes(Path.Combine(folder,"stage"+stage+"-fog.f32"),MemoryMarshal.AsBytes(record.AsSpan()).ToArray());
                long acceptedRevision=session.Revision;var warmState=session.InspectColorHistory().Single();var warmPixels=session.ReadColorHistory("fog-trail");var currentPlan=ColorPipelineJson.Write(session.ExportColorPipeline());
                VolumeFogReject("projection-revision-conflict-"+mode+"-"+stage,()=>job.SetDirectionalShadowValues(session,beforeRevision,original,nextFrame),"PIPELINE_REVISION_CONFLICT");
                var incompatible=cascade?new RenderDirectionalShadow(next.Id,next.SceneId,FogSun,ShadowProjectionCamera(stage),next.Cascades.Select((m,i)=>i==0?m with{Size=m.Size+1}:m).ToArray(),next.BlendFraction):new RenderDirectionalShadow(next.Id,next.SceneId,FogSun,next.ViewProjection,next.Size+1,next.DepthBias,next.PcfRadius);
                VolumeFogReject("projection-layout-rejected-"+mode+"-"+stage,()=>job.SetDirectionalShadowValues(session,session.Revision,incompatible,nextFrame),"RENDER_SHADOW_VALUES_LAYOUT");
                if(cascade)VolumeFogReject("projection-camera-preflight-"+mode+"-"+stage,()=>job.SetDirectionalShadowValues(session,session.Revision,original,nextFrame),"RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
                Check("projection-rejected-retains-"+mode+"-"+stage,session.Revision==acceptedRevision&&session.InspectColorHistory().Single()==warmState&&session.ReadColorHistory("fog-trail").SequenceEqual(warmPixels)&&ColorPipelineJson.Write(session.ExportColorPipeline())==currentPlan&&session.ReadPipelineTensor(fog.Record.ResourceId).SequenceEqual(record)&&session.Resources().Created==created,"Rejected values/preflight keep accepted values, output, revision, native resources and warm pixels.");
                shadow=next;
            }
            var finalScene=ShadowProjectionScene(report.BuildHash,2);session.ResetTemporalHistory("projection-save-cold");var finalCapture=session.Capture(finalScene.ToForwardFrameInput());var finalRecord=session.ReadPipelineTensor(fog.Record.ResourceId);
            var payload=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(payload);File.WriteAllBytes(Path.Combine(folder,"current.dpv"),payload);File.WriteAllBytes(Path.Combine(folder,"color.rgba"),finalCapture.ColorRgba);
            Check("projection-owned-current-"+mode,payload.Length<=DevelopmentPipelinePackage.MaximumBytes&&package.ColorPipeline!.Inspect().SelectMany(p=>p.Samples).Where(s=>s.Kind.Contains("shadow",StringComparison.OrdinalIgnoreCase)).All(s=>s.ContentSha256==shadow.ContentSha256)&&(!deferred||package.Deferred!.Binding.Shadows.Values.Single().ContentSha256==shadow.ContentSha256),"Saved generic/Deferred closure contains accepted projection and selection values within the original budget.");
            using(var restored=package.CreateRenderer()){var cold=restored.CaptureComposition(finalScene,"world");Check("projection-owned-cold-"+mode,cold.ColorRgba.SequenceEqual(finalCapture.ColorRgba)&&restored.ReadPipelineTensor(fog.Record.ResourceId).SequenceEqual(finalRecord),"Cold owned restore regenerates current maps and exact Fog/Color without Cook.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
            ShadowProjectionChild(folder,report.BuildHash,finalCapture.ColorRgba,finalRecord,report);
            _=session.Draw(finalScene.ToForwardFrameInput());Check("projection-normal-zero-transfer-"+mode,session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal rendering keeps all pixels on the GPU.");
            session.Dispose();report.Teardowns.Add(session.Resources());
        }
        ShadowProjectionMaterialGpu(job,cooker,paths,effects,output,report);
        ShadowProjectionStandaloneGpu(cooker,shaders,report);
        Check("projection-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0&&t.Created==t.Destroyed),"All normal, old and restored owners reclaimed.");
    }
    private static float[] MatrixValues(Matrix4x4 m)=>[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
    private static void ShadowProjectionDepthOracle(string name,float[] actual,RenderShadowCascade map)
    {
        var m=map.ViewProjection;float maximum=0;int written=0;float determinant=m.M11*m.M22-m.M21*m.M12;
        for(int y=0;y<map.Size;y++)for(int x=0;x<map.Size;x++)
        {
            float qx=2f*(x+.5f)/map.Size-1-m.M31*.9f-m.M41,qy=2f*(y+.5f)/map.Size-1-m.M32*.9f-m.M42;
            float wx=(qx*m.M22-qy*m.M21)/determinant,wy=(qy*m.M11-qx*m.M12)/determinant;
            float expected=MathF.Abs(wx)<.2f&&MathF.Abs(wy)<.2f?wx*m.M13+wy*m.M23+.9f*m.M33+m.M43:1;if(expected<1)written++;
            maximum=MathF.Max(maximum,MathF.Abs(actual[y*map.Size+x]-expected));
        }
        Check(name,maximum<1e-4&&written>0,"Independent projected caster rectangle depth max="+maximum+"; written="+written);
    }
    private static void ShadowProjectionColorOracle(string name,PipelineDevelopmentSession session,ForwardCamera camera,RenderDirectionalShadow shadow,float[][] maps)
    {
        var pass=session.ExportColorPipeline().Inspect().Single(p=>p.Id=="user-shadow-color");var input=session.ReadPipelineTensor(pass.Input);var output=session.ReadPipelineTensor(pass.Output);var depth=session.ReadPipelineTensor("user-buffer-depth-witness");Matrix4x4.Invert(camera.ViewProjection,out var inverse);float maximum=0;
        for(int y=0;y<FogHeight;y++)for(int x=0;x<FogWidth;x++){int offset=(y*FogWidth+x)*4;var point=depth[offset]==1?Vector3.Zero:VolumeFogUnproject(inverse,x,y,depth[offset]);float factor=.5f+.5f*ShadowFogVisibility(shadow,maps,point);for(int channel=0;channel<4;channel++)maximum=MathF.Max(maximum,MathF.Abs(output[offset+channel]-input[offset+channel]*factor));}
        Check(name,maximum<5e-5,"Independent generic Color reader consumes the current projection/selection metadata; max="+maximum);
    }
    private static void ShadowProjectionMaterialGpu(RenderAuthoringJob job,ShaderDevelopmentCooker cooker,ForwardShaderPaths paths,RenderPipelineShaderPaths effects,string output,PipelineReport report)
    {
        var settings=new RenderPipelineSettings(65,49,65,49);var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.UnitX,2,true);var fill=RenderLight.Directional("fill",Vector3.UnitZ,Vector3.UnitY,1.5f);var rig=new RenderLighting([sun,fill]);
        using var session=job.CreateSession(paths,settings,effects);RenderDirectionalShadow? initial=null;RenderShaderDefinition? shader=null;
        var build=job.Build(c=>{initial=c.DirectionalCascades("sunMaps","world",sun,ForwardCamera.Patch,CascadeMaps(),.25f);shader=ShadowMaterial(initial,rig);c.Material("cascadeMaterial",shader);return c.Forward("geometry","world","view").Color;},RenderTargetProfile.WindowsLight,session.Capabilities);
        var scene=CascadeScene(report.BuildHash,shader);var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);Check("projection-material-apply",applied.Applied,applied.Code??"Applied");if(applied.PreviousTeardown is{} previous)report.Teardowns.Add(previous);
        _=session.Capture(scene.ToForwardFrameInput());var oldPrograms=session.InspectMaterialPrograms();long created=session.Resources().Created,allocation=session.Resources().AllocationBytes,cooks=cooker.CookCount;
        var maps=initial!.Cascades.Select(m=>m with{ViewProjection=m.ViewProjection*Matrix4x4.CreateTranslation(.1f,-.1f,.02f),DepthBias=.002f,PcfRadius=0}).ToArray();var values=initial.WithCascades(ForwardCamera.Patch,maps,.15f);var nextFrame=scene.WithDirectionalShadowValues(values);
        job.SetDirectionalShadowValues(session,session.Revision,values,nextFrame);_=session.Capture(nextFrame.ToForwardFrameInput());var programs=session.InspectMaterialPrograms();
        Check("projection-material-keeps-native",programs.Zip(oldPrograms).All(p=>p.First.Pipeline==p.Second.Pipeline&&p.First.ShadowPipeline==p.Second.ShadowPipeline&&p.First.UniformBuffer==p.Second.UniformBuffer&&p.First.DescriptorSet==p.Second.DescriptorSet)&&session.Resources().Created==created&&session.Resources().AllocationBytes==allocation&&cooker.CookCount==cooks,"Material current Shadow metadata retains Shader/native descriptor/input buffers and Cook products.");
        CascadeHdrOracle("projection-material-current-reference",session.ReadPipelineTensor("extracted"),values,rig);
        var payload=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(payload);Check("projection-material-owned-current",package.MaterialPrograms!.DeclaredShadows[values.Id].ContentSha256==values.ContentSha256&&package.MaterialPrograms.Defaults.Values.SelectMany(b=>b.Shadows.Values).All(s=>s.ContentSha256==values.ContentSha256),"Declared authority and captured Material defaults save accepted values together.");
        var wrong=initial.WithCascades(ForwardCamera.Patch,maps.Select(m=>m with{DepthBias=.004f}).ToArray());var foreign=scene.WithDirectionalShadowValues(wrong);long revision=session.Revision;
        VolumeFogReject("projection-material-arbitrary-same-id",()=>session.Draw(foreign.ToForwardFrameInput()),"RENDER_SHADOW_PRODUCER_REQUIRED");
        Check("projection-material-foreign-retains",session.Revision==revision&&session.MaterialPrograms!.DeclaredShadows[values.Id].ContentSha256==values.ContentSha256,"Same ID alone never authorizes a different projection hash.");
        session.Dispose();report.Teardowns.Add(session.Resources());
    }
    private static void ShadowProjectionChild(string folder,string hash,byte[] color,float[] record,PipelineReport report)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));foreach(string a in new[]{"shadow-projection-restore","--payload",Path.Combine(folder,"current.dpv"),"--output",Path.Combine(folder,"restored"),"--build-hash",hash})start.ArgumentList.Add(a);
        using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();if(!child.WaitForExit(60000)){child.Kill(entireProcessTree:true);throw new RenderContractException("VERIFY_PROJECTION_CHILD_TIMEOUT");}File.WriteAllText(Path.Combine(folder,"child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(folder,"child.stderr.log"),stderr.GetAwaiter().GetResult());
        Check("projection-separate-pid-"+Path.GetFileName(folder),child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(folder,"restored/color.rgba")).SequenceEqual(color)&&File.ReadAllBytes(Path.Combine(folder,"restored/record.f32")).SequenceEqual(MemoryMarshal.AsBytes(record.AsSpan()).ToArray()),"Another process reconstructs accepted moving-camera values with no original authoring/Cook input.");report.Teardowns.Add(JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder,"restored/resources.json")),PipelineJson.Default.ForwardNativeResources)!);
    }
    private static int ShadowProjectionRestore(string[] args)
    {
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var frame=renderer.CaptureComposition(ShadowProjectionScene(args[5],2),"world");File.WriteAllBytes(Path.Combine(output,"color.rgba"),frame.ColorRgba);File.WriteAllBytes(Path.Combine(output,"record.f32"),MemoryMarshal.AsBytes(renderer.ReadPipelineTensor("user-buffer-fog-record").AsSpan()).ToArray());renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0&&resources.Created==resources.Destroyed?0:1;}catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
