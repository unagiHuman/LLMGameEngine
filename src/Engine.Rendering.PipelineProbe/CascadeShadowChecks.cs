using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly float[] CascadeEnds=[3.38f,3.52f,4.2f];
    private static RenderShadowCascade[] CascadeMaps(int pcf=1)
        => Enumerable.Range(0,3).Select(i=>new RenderShadowCascade("split"+i,
            Matrix4x4.CreateScale(1f/(1+i*.4f),1f/(1+i*.4f),-(.5f+i*.2f))*Matrix4x4.CreateTranslation(0,0,1),
            32+i*16,i==0?.1f:CascadeEnds[i-1],CascadeEnds[i],.001f,pcf)).ToArray();
    private static RenderSceneFrame CascadeScene(string hash,RenderShaderDefinition? shader=null,bool caster=true,float shift=0,ForwardCamera? camera=null)
    {
        var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("quad",0));var material=Input(hash).Scene.Materials[0];
        b.AddMaterial(material with{Id="receiver",BaseColorLinear=new(ShadowBase,1),Metallic=.1f,Roughness=.6f,ProgramBinding=shader?.MaterialBinding("cascadeMaterial")});
        b.AddMaterial(material with{Id="caster",ProgramBinding=null});
        var slope=Matrix4x4.Identity;slope.M13=.35f;
        b.AddInstance("receiver","quad","receiver",Matrix4x4.CreateScale(1.6f,1.6f,1)*slope*Matrix4x4.CreateTranslation(0,0,.55f),1,false);
        b.AddInstance("caster","quad","caster",Matrix4x4.CreateScale(.4f,.4f,1)*Matrix4x4.CreateTranslation(shift,0,.9f),2,caster);
        return b.AddCamera("view",camera??ForwardCamera.Patch).BuildFrame(Input(hash).Binding,"view",shadowEnabled:false);
    }
    private static int CascadeRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(i+1>=args.Length||!options.TryAdd(args[i],args[++i]))return 2;}
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{Checks.AddRange(DirectionalShadowApiChecks.Run(options["--engine-root"]));Checks.AddRange(CascadeShadowApiChecks.Run(options["--engine-root"]));AuthoringCatalogCpuChecks();CascadeGpu(new(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);report.Status="passed";report.GpuStatus="passed";}
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }
    private static void CascadeGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(65,49,65,49);var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);report.Device=session.DeviceInfo;
        var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.UnitX,2,true);var fill=RenderLight.Directional("fill",Vector3.UnitZ,Vector3.UnitY,1.5f);var rig=new RenderLighting([sun,fill]);
        RenderDirectionalShadow? shadow=null;RenderShaderDefinition? shader=null;byte[] pixels=[];
        foreach(int pcf in new[]{0,1})
        {
            var build=job.Build(c=>{
                shadow=c.DirectionalCascades("sunMaps","world",sun,ForwardCamera.Patch,CascadeMaps(pcf),.25f);
                shader=ShadowMaterial(shadow,rig);c.Material("cascadeMaterial",shader);return c.Forward("geometry","world","view").Color;
            },RenderTargetProfile.WindowsLight,session.Capabilities);
            Check("cascade-forward-build-"+pcf,build.Succeeded,build.Diagnostics.FirstOrDefault()?.Code??"Public C# declared three independent maps.");
            var scene=CascadeScene(report.BuildHash,shader);var applied=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);
            Check("cascade-forward-apply-"+pcf,applied.Applied,applied.Code??"Applied");if(applied.PreviousTeardown is{} previous)report.Teardowns.Add(previous);
            var capture=session.Capture(scene.ToForwardFrameInput());var hdr=session.ReadPipelineTensor("extracted");pixels=capture.ColorRgba;
            CascadeHdrOracle("cascade-forward-reference-"+pcf,hdr,shadow!,rig);
            var observed=session.InspectDirectionalShadows();
            Check("cascade-independent-map-handles-"+pcf,observed.Length==3&&observed.Select(m=>m.Image).Distinct().Count()==3&&observed.Select(m=>m.FrameUniform).Distinct().Count()==3&&observed.All(m=>m.CasterDraws==1),"Three actual images and immutable per-map Frame UBOs, one scene caster each.");
            for(int i=0;i<3;i++)CascadeDepthOracle("cascade-map-depth-"+pcf+"-"+i,session.ReadDirectionalShadow("sunMaps",i),shadow!.Cascades[i],0);
            Check("cascade-graph-barriers-"+pcf,observed.All(m=>capture.Graph.Passes.Any(p=>p.Id==m.PassId)&&capture.ExecutedBarriers.Any(b=>b.Plan.ResourceId==m.ResourceId&&b.Plan.PreviousAccess=="depth-write"&&b.Plan.NextAccess=="sampled-read")),"Every producer participates in the actual graph and sampled-read barriers.");
            _=session.Capture(CascadeScene(report.BuildHash,shader,false).ToForwardFrameInput());
            Check("cascade-cast-toggle-"+pcf,Enumerable.Range(0,3).All(i=>session.ReadDirectionalShadow("sunMaps",i).All(d=>d==1)),"CastShadow=false clears every map.");
            _=session.Capture(CascadeScene(report.BuildHash,shader,true,.3f).ToForwardFrameInput());for(int i=0;i<3;i++)CascadeDepthOracle("cascade-moved-depth-"+pcf+"-"+i,session.ReadDirectionalShadow("sunMaps",i),shadow!.Cascades[i],.3f);
            _=session.Draw(scene.ToForwardFrameInput());Check("cascade-normal-zero-image-transfer-"+pcf,session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal production remains GPU-only.");
            pixels=session.Capture(scene.ToForwardFrameInput()).ColorRgba;var payload=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(payload);
            Check("cascade-owned-projection-splits-"+pcf,package.MaterialPrograms!.DeclaredShadows["sunMaps"].ContentSha256==shadow!.ContentSha256&&package.MaterialPrograms.Programs["cascadeMaterial"].Manifest.BindingAbi==MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi,"Owned JSON and products retain three maps, selection View, split/blend and new ABI.");
            using(var restored=package.CreateRenderer()){Check("cascade-owned-cold-exact-"+pcf,restored.CaptureComposition(CascadeScene(report.BuildHash),"world").ColorRgba.SequenceEqual(pixels),"Cold owned recreation without compiler reproduces every output byte.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
            long revision=session.Revision;var wrong=job.TryApply(session,revision,scene,"world",settings,effects,c=>{c.Material("cascadeMaterial",shader!);return c.Forward("geometry","world","view").Color;},RenderTargetProfile.WindowsLight);
            Check("cascade-foreign-owner-retains-"+pcf,!wrong.Applied&&wrong.Diagnostics.Single().Code=="RENDER_SHADOW_OWNER"&&session.Revision==revision&&session.Capture(scene.ToForwardFrameInput()).ColorRgba.SequenceEqual(pixels),"Undeclared resources fail before application and retain the accepted state.");
            Reject("cascade-stale-selection-view-"+pcf,()=>session.Draw(CascadeScene(report.BuildHash,shader,camera:ForwardCamera.Patch with{Eye=new(0,0,4.1f)}).ToForwardFrameInput()));
            if(pcf==1)File.WriteAllBytes(Path.Combine(output,"cascade-forward.dpv"),payload);
        }
        PngCapture.Write(Path.Combine(output,"cascade-forward.png"),pixels,65,49);
        var deferredScene=CascadeScene(report.BuildHash);var deferred=job.TryApply(session,session.Revision,deferredScene,"world",settings,effects,c=>{
            shadow=c.DirectionalCascades("sunMaps","world",sun,ForwardCamera.Patch,CascadeMaps(),.25f);
            var b=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);b.SetLighting(rig);var handle=b.Shadow("sunDepth",shadow);
            var radiance=MaterialLighting.Direct(b.Graph,b.Surface,handle);return c.Deferred("geometry","world","view",b.BuildRadiance("cascadeLighting",b.Graph.Add(radiance,b.Graph.Constant(ShadowEmission,ShaderSemantic.LinearColor)),false),256L*1024*1024).Color;
        },RenderTargetProfile.WindowsDeferred);
        Check("cascade-deferred-build-apply",deferred.Applied,deferred.Diagnostics.FirstOrDefault()?.Code??"Public Deferred uses identical typed shadow intent.");if(deferred.Application?.PreviousTeardown is{} old)report.Teardowns.Add(old);
        var df=session.Capture(deferredScene.ToForwardFrameInput());CascadeHdrOracle("cascade-deferred-reference",session.ReadPipelineTensor("extracted"),shadow!,rig);
        Check("cascade-deferred-actual-pass-closure",df.Graph.Passes.Count(p=>p.Id.Contains("shadow-producer-cascade-",StringComparison.Ordinal))==3&&session.Composition!.InspectResources().Count(r=>r.Id.Contains("-shadow-cascade-",StringComparison.Ordinal))==3,"Declared map IDs match actual Deferred depth producer passes.");
        var beforeRead=session.InspectDeferredLighting();for(int i=0;i<3;i++)CascadeDepthOracle("cascade-deferred-depth-"+i,session.ReadDeferredShadow(i),shadow!.Cascades[i],0);
        var afterRead=session.InspectDeferredLighting();
        Check("cascade-deferred-read-nonadvance",afterRead.Revision==beforeRead.Revision&&afterRead.SourceDrawRevision==beforeRead.SourceDrawRevision&&afterRead.BindingSha256==beforeRead.BindingSha256&&session.InspectDeferredShadows().Select(m=>m.FrameUniform).Distinct().Count()==3,"Explicit per-map depth read does not advance producer or History and exposes independent UBOs; requested staging allocation is separate.");
        var deferredPayload=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"cascade-deferred.dpv"),deferredPayload);
        using(var restored=DevelopmentPipelinePackage.Load(deferredPayload).CreateRenderer()){Check("cascade-deferred-owned-exact",restored.CaptureComposition(deferredScene,"world").ColorRgba.SequenceEqual(df.ColorRgba),"Deferred map ownership survives DPV5 cold restoration.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        CascadeChild(output,report.BuildHash,df.ColorRgba);
        // The normal Console fixture shares its Game View and public four-History screen recipe.
        var console=job.Build(c=>{
            var light=RenderLight.Directional("sun",ForwardCamera.Game.DirectionToLight,Vector3.One,2,true);
            var maps=Enumerable.Range(0,3).Select(i=>new RenderShadowCascade("split"+i,ForwardCamera.Game.LightViewProjection,64+i*32,i==0?.1f:new[]{5f,15f}[i-1],new[]{5f,15f,40f}[i],.001f,1)).ToArray();
            var depth=c.DirectionalCascades("sunMaps","world",light,ForwardCamera.Game,maps,.1f);var b=new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);b.SetLighting(new([light]));
            var handle=b.Shadow("sunDepth",depth);var root=c.Deferred("geometry","world","view",b.BuildRadiance("consoleCascadeLighting",MaterialLighting.Direct(b.Graph,b.Surface,handle)),256L*1024*1024);
            return ScreenSpaceEffectsAuthoring.Build(c,root,"screen",DeferredGuideOptions).Output;
        },DeferredGuideProfile,session.Capabilities);
        Check("cascade-console-owned-build",console.Succeeded,console.Diagnostics.FirstOrDefault()?.Code??"Standard owned Console route, four signal histories.");
        var consolePayload=DevelopmentPipelinePackage.Create(session.MaterialPackage!,null,settings,paths,effects.EffectsCompute,console.RequirePlan(),console.MaterialPrograms);
        Check("cascade-console-payload-budget",consolePayload.Length<=524288&&DevelopmentPipelinePackage.Load(consolePayload).Deferred!.Binding.Shadows.Values.Single().CascadeCount==3,"New resources stay inside the existing owned payload budget.");File.WriteAllBytes(Path.Combine(output,"console.dpv"),consolePayload);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("cascade-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Normal, old, restored and replaced GPU resources all reclaimed.");
    }
    private static void CascadeDepthOracle(string name,float[] depth,RenderShadowCascade map,float shift)
    {
        float max=0;var m=map.ViewProjection;float z=Vector4.Transform(new Vector4(0,0,.9f,1),m).Z;
        for(int y=0;y<map.Size;y++)for(int x=0;x<map.Size;x++){float wx=(2f*(x+.5f)/map.Size-1-m.M41)/m.M11,wy=(2f*(y+.5f)/map.Size-1-m.M42)/m.M22;float expected=MathF.Abs(wx-shift)<.2f&&MathF.Abs(wy)<.2f?z:1;max=MathF.Max(max,MathF.Abs(depth[y*map.Size+x]-expected));}
        Check(name,max<.0001f,"Independent rectangle/projection depth max="+max);
    }
    private static float CascadeMapVisibility(RenderShadowCascade map,Vector3 p)
    {
        var q=Vector4.Transform(new Vector4(p,1),map.ViewProjection);float u=q.X*.5f+.5f,v=q.Y*.5f+.5f;if(u<0||u>=1||v<0||v>=1||q.Z<0||q.Z>1)return 1;
        int cx=(int)MathF.Floor(u*map.Size),cy=(int)MathF.Floor(v*map.Size),count=0;float sum=0;var m=map.ViewProjection;float z=Vector4.Transform(new Vector4(0,0,.9f,1),m).Z;
        for(int dy=-map.PcfRadius;dy<=map.PcfRadius;dy++)for(int dx=-map.PcfRadius;dx<=map.PcfRadius;dx++){count++;int x=cx+dx,y=cy+dy;if(x<0||y<0||x>=map.Size||y>=map.Size){sum++;continue;}float wx=(2f*(x+.5f)/map.Size-1-m.M41)/m.M11,wy=(2f*(y+.5f)/map.Size-1-m.M42)/m.M22;float d=MathF.Abs(wx)<.2f&&MathF.Abs(wy)<.2f?z:1;if(q.Z-map.DepthBias<=d)sum++;}return sum/count;
    }
    private static float CascadeVisibilityOracle(RenderDirectionalShadow shadow,Vector3 p,out int index,out bool blended)
    {
        float depth=4-p.Z;var maps=shadow.Cascades;index=-1;blended=false;if(depth<maps[0].NearDepth||depth>maps[^1].FarDepth)return 1;
        for(int i=0;i<maps.Length;i++)if(depth<=maps[i].FarDepth){index=i;break;}
        for(int i=0;i+1<maps.Length;i++){float width=shadow.BlendFraction*MathF.Min(maps[i].FarDepth-maps[i].NearDepth,maps[i+1].FarDepth-maps[i+1].NearDepth);float start=maps[i].FarDepth-width*.5f;if(width>0&&depth>=start&&depth<=start+width){blended=true;float t=(depth-start)/width;return CascadeMapVisibility(maps[i],p)*(1-t)+CascadeMapVisibility(maps[i+1],p)*t;}}
        return index<0?1:CascadeMapVisibility(maps[index],p);
    }
    private static void CascadeHdrOracle(string name,float[] hdr,RenderDirectionalShadow shadow,RenderLighting rig)
    {
        float max=0;int blends=0;var selected=new int[3];
        for(int y=0;y<49;y++)for(int x=0;x<65;x++){float px=2f*(x+.5f)/65-1,py=2f*(y+.5f)/49-1;if(MathF.Abs(px)>=.79f||MathF.Abs(py)>=.79f)continue;var position=new Vector3(px,py,.55f+.35f*px);float visibility=CascadeVisibilityOracle(shadow,position,out int index,out bool blend);if(index>=0)selected[index]++;if(blend)blends++;
            var normal=Vector3.Normalize(new Vector3(-.35f,0,1));
            var expected=LightOracle(new([rig.Lights.Single(l=>l.Id=="sun")]),position,ShadowBase,.1f,.6f,normal)*visibility+LightOracle(new([rig.Lights.Single(l=>l.Id=="fill")]),position,ShadowBase,.1f,.6f,normal)+ShadowEmission;int offset=(y*65+x)*4;max=MathF.Max(max,Vector3.Distance(expected,new(hdr[offset],hdr[offset+1],hdr[offset+2])));}
        Check(name,max<.003f&&selected.All(n=>n>0)&&blends>0,"Independent per-map texel PCF/split/blend/Light/Emission reference max="+max+"; selection="+string.Join(',',selected)+"; blend="+blends);
    }
    private static void CascadeChild(string output,string hash,byte[] expected)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string a in new[]{"cascade-shadow-restore","--payload",Path.Combine(output,"cascade-deferred.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",hash})start.ArgumentList.Add(a);
        using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"child.stderr.log"),stderr.GetAwaiter().GetResult());Check("cascade-owned-another-pid",child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(expected),"Owned products redraw in another process with no authoring input.");
    }
    private static int CascadeRestore(string[] args)
    {
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();File.WriteAllBytes(Path.Combine(output,"color.rgba"),renderer.CaptureComposition(CascadeScene(args[5]),"world").ColorRgba);renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
