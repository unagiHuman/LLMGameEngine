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
    private static readonly Vector3 ShadowBase=new(.4f,.5f,.6f),ShadowEmission=new(0,0,.125f);
    private static Matrix4x4 ShadowProjection=>Matrix4x4.CreateScale(1,1,-1)*Matrix4x4.CreateTranslation(0,0,1);
    private static RenderShaderDefinition ShadowMaterial(RenderDirectionalShadow map,RenderLighting lighting,bool visibilityOnly=false)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var handle=b.Shadow("sunDepth",map);
        if(!visibilityOnly)b.SetLighting(lighting);
        return b.BuildSurface("shadowSurface",surface with{LightingRadiance=visibilityOnly?b.Graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor):MaterialLighting.Direct(b.Graph,surface,handle),
            Emission=visibilityOnly?b.Graph.Scale(b.Graph.Constant(Vector3.One,ShaderSemantic.LinearColor),b.Graph.ShadowVisibility(handle,b.Graph.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition))):b.Graph.Constant(ShadowEmission,ShaderSemantic.LinearColor)});
    }
    private static RenderSceneFrame ShadowScene(string hash,RenderShaderDefinition? shader,bool caster=true,float shift=0,bool offscreen=false)
    {
        var input=Input(hash);var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad());
        b.AddMaterial(input.Scene.Materials[0] with{Id="receiver",BaseColorLinear=new(ShadowBase,1),Metallic=.1f,Roughness=.6f,ProgramBinding=shader?.MaterialBinding("shadowed")});
        b.AddMaterial(input.Scene.Materials[0] with{Id="caster",ProgramBinding=null});
        b.AddInstance("receiver","quad","receiver",Matrix4x4.CreateScale(1.6f,1.6f,1),1,false);
        b.AddInstance("caster","quad","caster",Matrix4x4.CreateScale(.4f,.4f,1)*Matrix4x4.CreateTranslation(offscreen?1.2f:shift,0,offscreen?.95f:.35f),2,caster);
        return b.AddCamera("view",ForwardCamera.Patch with{LightViewProjection=Matrix4x4.CreateTranslation(.7f,-.2f,.1f),Ambient=9,LightIntensity=7}).BuildFrame(input.Binding,"view",shadowEnabled:false);
    }
    private static int DirectionalShadowRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try{Checks.AddRange(DirectionalShadowApiChecks.Run(options["--engine-root"]));AuthoringCatalogCpuChecks();if(gpu){ShadowGpu(new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook")),options["--shaders"],output,report);report.GpuStatus="passed";}report.Status="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static void ShadowGpu(ShaderDevelopmentCooker cooker,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(65,49,65,49);var job=new RenderAuthoringJob(cooker);using var session=job.CreateSession(paths,settings,effects);
        var sun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.UnitX,2,true);var green=RenderLight.Directional("fill",Vector3.UnitZ,Vector3.UnitY,1.5f);var rig=new RenderLighting([sun,green]);
        RenderShaderDefinition? shader=null;RenderDirectionalShadow? map=null;byte[] pixels=[];byte[] saved=[];string? shadowPackagePath=null;
        foreach(int pcf in new[]{0,1})
        {
            var build=job.Build(c=>{map=c.DirectionalShadow("sunMap","world",sun,ShadowProjection,32,.001f,pcf);shader=ShadowMaterial(map,rig);c.Material("shadowed",shader);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight,session.Capabilities);
            Check("shadow-build-"+pcf,build.Succeeded,build.Diagnostics.FirstOrDefault()?.Code??"Public authoring build");var scene=ShadowScene(report.BuildHash,shader);var input=scene.ToForwardFrameInput();
            var product=build.MaterialPrograms!.Programs["shadowed"];if(File.Exists(product.PackagePath))shadowPackagePath=product.PackagePath;
            var apply=session.TryApplyAuthoring(session.Revision,build.RequirePlan(),settings,effects,scene,"world",build.MaterialPrograms);Check("shadow-apply-"+pcf,apply.Applied,apply.Code??"Applied");if(apply.PreviousTeardown is{} old)report.Teardowns.Add(old);
            var capture=session.Capture(input);pixels=capture.ColorRgba;var raw=session.ReadPipelineTensor("extracted");var depth=session.ReadDirectionalShadow("sunMap");
            Check("shadow-independent-depth-"+pcf,ShadowDepthOracle(depth,map!,.2f,.6f,0)<.0001f,"Independent projected caster rectangle/device depth, not the sampled output as its own oracle.");
            float maximum=0;int lit=0,occluded=0,partial=0;
            for(int y=0;y<49;y++)for(int x=0;x<65;x++)
            {
                var position=new Vector3(2f*(x+.5f)/65-1,2f*(y+.5f)/49-1,.25f);if(MathF.Abs(position.X)>=.79f||MathF.Abs(position.Y)>=.79f)continue;
                float visibility=ShadowVisibilityOracle(map!,position,.2f,.6f,0);if(visibility==0)occluded++;else if(visibility==1)lit++;else partial++;
                var red=LightOracle(new([sun]),position,ShadowBase,.1f,.6f);var fill=LightOracle(new([green]),position,ShadowBase,.1f,.6f);var expected=red*visibility+fill+ShadowEmission;int i=(y*65+x)*4;maximum=MathF.Max(maximum,Vector3.Distance(expected,new(raw[i],raw[i+1],raw[i+2])));
            }
            Check("shadow-independent-light-pcf-"+pcf,maximum<.003f&&occluded>20&&lit>200&&(pcf==0||partial>0),"Only mapped red light is shadowed; green direct and blue emission remain. Independent texel/PCF oracle max="+maximum+"; lit="+lit+"; shadow="+occluded+"; partial="+partial);
            var observed=session.InspectDirectionalShadows().Single();Check("shadow-public-native-producer-"+pcf,observed.Id=="sunMap"&&observed.LightId=="sun"&&observed.CasterDraws==1&&observed.FrameUniform!=session.InspectMaterialPrograms().Single().UniformBuffer,"Named producer owns independent Frame UBO/image/framebuffer and reports exact caster count.");
            Check("shadow-actual-graph-"+pcf,capture.Graph.Passes.Any(p=>p.Id==observed.PassId&&p.Accesses.Any(a=>a.ResourceId==observed.ResourceId&&a.Access=="depth-write"))&&capture.ExecutedBarriers.Any(b=>b.Plan.ResourceId==observed.ResourceId&&b.Plan.PreviousAccess=="depth-write"&&b.Plan.NextAccess=="sampled-read"),"Actual GPU pass and depth-write→Fragment sampled-read barrier, independent from legacy map.");
            var noCaster=ShadowScene(report.BuildHash,shader,false).ToForwardFrameInput();_=session.Capture(noCaster);var unshadowed=session.ReadPipelineTensor("extracted");Check("shadow-cast-toggle-"+pcf,unshadowed[(24*65+32)*4]>raw[(24*65+32)*4]+.05f&&session.ReadDirectionalShadow("sunMap").All(d=>d==1),"CastShadow false clears the producer and restores mapped direct light.");
            _=session.Capture(ShadowScene(report.BuildHash,shader,true,.35f).ToForwardFrameInput());Check("shadow-moving-caster-"+pcf,ShadowDepthOracle(session.ReadDirectionalShadow("sunMap"),map!,.2f,.6f,.35f)<.0001f,"Caster movement regenerates owned map without recompiling Material.");
            var draw=session.Draw(input);Check("shadow-draw-zero-transfer-"+pcf,draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal map production and sampling remains GPU-only.");
            pixels=session.Capture(input).ColorRgba;saved=job.SaveCurrent(session);var package=DevelopmentPipelinePackage.Load(saved);
            Check("shadow-owned-declaration-"+pcf,package.MaterialPrograms!.DeclaredShadows["sunMap"].ContentSha256==map!.ContentSha256&&package.MaterialPrograms.Defaults["receiver"].Shadows["sunDepth"].ContentSha256==map.ContentSha256,"Owned library schema4 preserves producer and per-material reference, without authoring files.");
            using(var restored=package.CreateRenderer()){var cold=restored.CaptureComposition(ShadowScene(report.BuildHash,null),"world");Check("shadow-owned-cold-"+pcf,cold.ColorRgba.SequenceEqual(pixels)&&restored.ReadDirectionalShadow("sunMap").SequenceEqual(depth),"A new GPU producer regenerates pixels exactly from owned declarations.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
            long revision=session.Revision;var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>{c.Material("shadowed",shader!);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
            Check("shadow-owner-failure-retains-"+pcf,!bad.Applied&&bad.Diagnostics.Single().Code=="RENDER_SHADOW_OWNER"&&session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(pixels),"A foreign or undeclared producer fails before Cook and retains accepted renderer/revision.");
        }
        File.WriteAllBytes(Path.Combine(output,"directional-shadow.dpv"),saved);PngCapture.Write(Path.Combine(output,"directional-shadow.png"),pixels,65,49);
        var portable=DevelopmentPipelinePackage.Load(saved);var consoleSun=RenderLight.Directional("sun",ForwardCamera.Game.DirectionToLight,Vector3.UnitX,2,true);var consoleMap=new RenderDirectionalShadow("sunMap","world",consoleSun,ForwardCamera.Game.LightViewProjection,128,.001f,1);
        var consoleBinding=portable.MaterialPrograms!.Defaults["receiver"].WithLighting(new([consoleSun,green])).WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",consoleMap}});
        var consoleLibrary=new MaterialProgramLibrary(portable.MaterialPrograms.Programs,Enumerable.Range(0,4).ToDictionary(i=>"gltf-material-"+i,_=>consoleBinding,StringComparer.Ordinal),new Dictionary<string,RenderDirectionalShadow>{{consoleMap.Id,consoleMap}});
        // Export the original Cook products for the normal CLI authoring import. Console restore later uses only its DPV closure.
        if(shadowPackagePath is null)throw new RenderContractException("VERIFY_SHADOW_IMPORT_PACKAGE");
        File.WriteAllText(Path.Combine(output,"console-library.json"),MaterialProgramLibraryJson.Write(consoleLibrary,_=>shadowPackagePath,_=>throw new RenderContractException("VERIFY_SHADOW_UNEXPECTED_TEXTURE")));
        File.WriteAllText(Path.Combine(output,"console-plan.json"),ColorPipelineJson.Write(portable.ColorPipeline!));
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));foreach(string argument in new[]{"directional-shadow-restore","--package",Path.Combine(output,"directional-shadow.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(argument);
        using(var child=Process.Start(start)!){var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();child.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(output,"restore.stderr.log"),stderr.GetAwaiter().GetResult());Check("shadow-other-pid-owned",child.Id!=Environment.ProcessId&&child.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored","color.rgba")).SequenceEqual(pixels),"Another process recreates the map, no Cook/source callbacks or GPU depth checkpoint.");}
        var slanted=Vector3.Normalize(new Vector3(1,0,1));var angled=RenderLight.Directional("sun",slanted,Vector3.UnitX,2,true);var projection=new Matrix4x4(.5f,0,-.25f,0,0,1,0,0,-.5f,0,-.25f,0,0,0,.75f,1);
        var offBuild=job.Build(c=>{map=c.DirectionalShadow("sunMap","world",angled,projection,64,.001f,0);shader=ShadowMaterial(map,new([angled,green]),true);c.Material("shadowed",shader);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight,session.Capabilities);
        Check("shadow-standalone-build",offBuild.Succeeded,offBuild.Diagnostics.FirstOrDefault()?.Code??"Visibility expression without sceneLights");var offScene=ShadowScene(report.BuildHash,shader,offscreen:true);var offApply=session.TryApplyAuthoring(session.Revision,offBuild.RequirePlan(),settings,effects,offScene,"world",offBuild.MaterialPrograms);Check("shadow-offscreen-apply",offApply.Applied,offApply.Code??"Applied");if(offApply.PreviousTeardown is{} prior)report.Teardowns.Add(prior);
        _=session.Capture(offScene.ToForwardFrameInput());var offRaw=session.ReadPipelineTensor("extracted");int zero=0,one=0;for(int i=0;i<offRaw.Length;i+=4){if(offRaw[i+3]==0)continue;if(offRaw[i]==0)zero++;if(offRaw[i]==1)one++;}
        Check("shadow-camera-outside-caster",offScene.ToForwardFrameInput().Scene.Instances.Single(i=>i.ObjectId==2).World.M41>1&&session.InspectDirectionalShadows().Single().CasterDraws==1&&zero>10&&one>200,"Caster outside main camera still writes the separate Light projection and standalone typed visibility.");
        var cleared=job.TryApply(session,session.Revision,ShadowScene(report.BuildHash,null),"otherWorld",settings,effects,c=>c.Forward("scene","otherWorld","view").Color,RenderTargetProfile.WindowsLight);
        Check("shadow-authoring-removal",cleared.Applied&&session.MaterialPrograms is null&&session.InspectDirectionalShadows().Length==0&&DevelopmentPipelinePackage.Load(job.SaveCurrent(session)).MaterialPrograms is null,"Replacing the complete authored composition with no Material library removes old producers/defaults and allows a new Scene ID.");if(cleared.Application?.PreviousTeardown is{} removed)report.Teardowns.Add(removed);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("shadow-native-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Every accepted/cold/previous renderer releases tracked native resources.");
    }
    private static float ShadowDepthOracle(float[] depth,RenderDirectionalShadow map,float half,float z,float shift)
    {
        float maximum=0;for(int y=0;y<map.Size;y++)for(int x=0;x<map.Size;x++){float px=2f*(x+.5f)/map.Size-1,py=2f*(y+.5f)/map.Size-1;float expected=MathF.Abs(px-shift)<half&&MathF.Abs(py)<half?1-z:1;maximum=MathF.Max(maximum,MathF.Abs(expected-depth[y*map.Size+x]));}return maximum;
    }
    private static float ShadowVisibilityOracle(RenderDirectionalShadow map,Vector3 p,float half,float z,float shift)
    {
        var q=Vector4.Transform(new Vector4(p,1),map.ViewProjection);float u=q.X*.5f+.5f,v=q.Y*.5f+.5f;if(u<0||u>=1||v<0||v>=1||q.Z<0||q.Z>1)return 1;
        int cx=(int)MathF.Floor(u*map.Size),cy=(int)MathF.Floor(v*map.Size),count=0;float sum=0;
        for(int dy=-map.PcfRadius;dy<=map.PcfRadius;dy++)for(int dx=-map.PcfRadius;dx<=map.PcfRadius;dx++){count++;int x=cx+dx,y=cy+dy;if(x<0||y<0||x>=map.Size||y>=map.Size){sum++;continue;}float wx=2f*(x+.5f)/map.Size-1,wy=2f*(y+.5f)/map.Size-1;float d=MathF.Abs(wx-shift)<half&&MathF.Abs(wy)<half?1-z:1;if(q.Z-map.DepthBias<=d)sum++;}return sum/count;
    }
    private static int DirectionalShadowRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try{string output=Path.GetFullPath(args[3]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);using var renderer=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1])).CreateRenderer();var capture=renderer.CaptureComposition(ShadowScene(args[5],null),"world");File.WriteAllBytes(Path.Combine(output,"color.rgba"),capture.ColorRgba);renderer.Dispose();var r=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(r,PipelineJson.Default.ForwardNativeResources));return r.Live==0&&r.AllocationBytes==0?0:1;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
