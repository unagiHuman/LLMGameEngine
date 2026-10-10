using System.Numerics;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;
internal static partial class Program
{
    private static RenderShaderDefinition MappedMaterial(float strength=1f)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var s=b.MaterialSurface();
        var uv=b.Graph.Input<ShaderFloat2>("uv");
        var texture=new Texture2DAsset(1,1,[204,128,230,255],TextureColorSpace.Data,TextureFilter.Nearest,TextureAddress.Clamp);
        var sample=b.Graph.Sample(b.Texture("detailNormal",texture),uv,b.Graph.Constant(0f));
        var n=MaterialNormalMapping.Decode(b.Graph,sample,b.Uniform("normalStrength",strength).Expression);
        return b.BuildSurface("mappedSurface",s with{Normal=MaterialNormalMapping.ToWorld(b.Graph,n,s.Normal)});
    }
    private static RenderSceneFrame MappedScene(string hash,RenderShaderDefinition material,bool mirrorUv=false,bool reflected=false,bool degenerate=false)
    {
        var input=Input(hash);var b=new RenderSceneBuilder();var mesh=ForwardGeometry.Quad();
        var vertices=mesh.Vertices.Select(v=>new ForwardVertex(v.Position,v.Normal,degenerate?Vector2.Zero:mirrorUv?new(1-v.Uv.X,v.Uv.Y):v.Uv)).ToArray();
        b.AddMesh(mesh with{Vertices=vertices});b.AddMaterial(input.Scene.Materials[0] with{ProgramBinding=material.MaterialBinding("mapped")});
        b.AddInstance("object","quad",input.Scene.Materials[0].Id,Matrix4x4.CreateScale(reflected?-1:1,1,1)*Matrix4x4.CreateRotationZ(.3f),1,false);
        return b.AddCamera("view",ForwardCamera.Patch).BuildFrame(input.Binding,"view",shadowEnabled:false);
    }
    private static RenderColor MappedCompose(RenderAuthoringComposer c,RenderShaderDefinition material)
    {
        c.Material("mapped",material);var scene=c.Forward("scene","world","view");
        c.Compute("data",c.Resources.StorageBuffer("data",new(32,24)),ScreenRead(scene));
        return scene.Color;
    }
    private static int MaterialLightingRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Checks.AddRange(NormalMappingApiChecks.Run());
            var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);var material=MappedMaterial();
            var cooked=cooker.CookMaterial(material.Program,screenData:true);Check("normal-map-cook",cooked.Package.HasScreenData,"Typed mapped normal compiles for Forward, HDR and actual screen-data MRT.");
            if(gpu)NormalMappingGpu(job,material,options["--shaders"],output,report);
            LightingCpu();
            var lightMaterial=LitMaterial(new RenderLighting([RenderLight.Directional("sun",new(1,2,3),Vector3.One,2)]));
            var lightsCook=cooker.CookMaterial(lightMaterial.Program,screenData:true);Check("lighting-cook",lightsCook.Package.Fragment.IrSchemaVersion==7,"Lighting resource and replacement linear radiance are retained in typed canonical IR.");
            if(gpu)LightingGpu(job,options["--shaders"],output,report);
            CubeCpu();
            if(gpu)CubeGpu(job,options["--shaders"],output,report);
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.GetType().Name+": "+e.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));
        Console.WriteLine(report.Status+": "+report.Failure);return report.Status=="passed"?0:1;
    }
    private static TextureCubeAsset AxisCube()
    {
        return TextureCubeAsset.FromMips(4,Enumerable.Range(0,3).Select(mip=>Enumerable.Range(0,6).Select(face=>Enumerable.Range(0,Math.Max(1,4>>mip)*Math.Max(1,4>>mip)).SelectMany(p=>new[]{.2f+face*.3f+mip,.1f+face*.2f+mip*.3f,.05f+face*.1f+mip*.2f,1f}).ToArray())));
    }
    private static TextureCubeAsset ConstantCube(Vector3 color)=>new(2,Enumerable.Range(0,6).Select(_=>Enumerable.Range(0,4).SelectMany(_=>new[]{color.X,color.Y,color.Z,1f}).ToArray()).ToArray());
    private static void CubeCpu()
    {
        var cube=AxisCube();var bytes=CubePayload.Encode(cube);Check("cube-all-mips-exact-save",CubePayload.Decode(bytes).ContentSha256==cube.ContentSha256&&CubePayload.Encode(CubePayload.Decode(bytes)).SequenceEqual(bytes),"Every float bit, mip and face persists with no regeneration.");
        for(int face=0;face<6;face++){var n=Cube.Direction((CubeFace)face,0,0);var expected=new Vector4(.2f+face*.3f,.1f+face*.2f,.05f+face*.1f,1);Check("cube-face-axis-"+face,Vector4.Distance(cube.Sample(n),expected)<1e-6f,"Explicit Vulkan cube face orientation.");}
        var pixels=cube.CopyFace(0);pixels[0]=999;Check("cube-public-copy",cube.CopyFace(0)[0]==.2f,"Public pixels cannot mutate owned radiance.");
        var color=new Vector3(.7f,.2f,1.5f);var baked=EnvironmentLighting.Bake(ConstantCube(color),2,4,32);bool good=true;
        foreach(var product in new[]{baked.DiffuseCube,baked.SpecularCube})for(int mip=0;mip<product.MipCount;mip++)for(int face=0;face<6;face++){var data=product.CopyFace(face,mip);for(int i=0;i<data.Length;i+=4)good&=Vector3.Distance(new(data[i],data[i+1],data[i+2]),color)<1e-5f;}
        Check("environment-constant-convolution",good,"Cosine irradiance/pi and normalized GGX prefilter preserve constant HDR radiance independently of roughness.");
        Reject("cube-zero-direction",()=>cube.Sample(Vector3.Zero));Reject("cube-invalid-face",()=>cube.CopyFace(6));Reject("environment-bake-budget",()=>EnvironmentLighting.Bake(cube,samples:257));
        var graph=new ShaderGraphBuilder();var res=graph.TextureCube("cube");var sample=graph.SampleCube(res,graph.Constant(Vector3.UnitZ,ShaderSemantic.WorldDirection),graph.Constant(0f));
        var cubeProgram=graph.Build("genericCube",sample);
        var wrongAbi=ShaderCompiler.Generate(cubeProgram);
        Check("cube-abi-explicit",!wrongAbi.Success&&wrongAbi.Diagnostics.Any(d=>d.Code=="SHADER_CUBE_ABI"),"Generic Cube IR requires an explicit Color or numerical Compute Cube ABI.");
        Check("cube-color-stage-supported",ColorShaderAuthoring.Generate(cubeProgram).Success,"Public Color Compute accepts HDR Cube sampling with its declared sampler contract.");
    }
    private static (RenderShaderDefinition Shader,RenderShaderParameter<ShaderFloat3> Direction,RenderShaderParameter<ShaderFloat> Lod) CubeMaterial(TextureCubeAsset cube)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);var s=b.MaterialSurface();var direction=b.Uniform("cubeDirection",Vector3.UnitX,ShaderSemantic.WorldDirection);var lod=b.Uniform("cubeLod",0f);
        var sample=b.Graph.Rgb(b.Graph.SampleCube(b.Cube("radianceCube",cube),direction.Expression,lod.Expression));
        return(b.BuildSurface("cubeMaterial",s with{LightingRadiance=sample}),direction,lod);
    }
    private static Vector3 EnvironmentOracle(Vector3 radiance,Vector3 baseColor,float metal,float rough)
    {
        var f0=Vector3.Lerp(new(.04f),baseColor,metal);float a004=MathF.Min((1-rough)*(1-rough),MathF.Pow(2,-9.28f))*(1-rough)+.0425f-.0275f*rough;
        float a=-1.04f*a004+1.04f-.572f*rough,b=1.04f*a004-.04f+.022f*rough;var specular=Vector3.Max(f0*a+new Vector3(b),Vector3.Zero);
        return radiance*(baseColor*(1-metal)*(Vector3.One-f0)+specular);
    }
    private static void CubeGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(33,25,33,25);
        var cube=AxisCube();var authored=CubeMaterial(cube);var scene=LitScene(report.BuildHash,authored.Shader);using var session=job.CreateSession(paths,settings,effects);
        RenderColor Compose(RenderAuthoringComposer c,RenderShaderDefinition material){c.Material("lit",material);return c.Forward("scene","world","view").Color;}
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c,authored.Shader),RenderTargetProfile.WindowsLight);
        Check("cube-gpu-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is {} old)report.Teardowns.Add(old);
        int center=(12*33+16)*4;var before=session.InspectMaterialPrograms()[0];var resources=session.Resources();var current=authored.Shader;
        for(int face=0;face<6;face++)foreach(float lod in new[]{0f,.5f,2f})
        {
            current=authored.Shader.WithParameter(authored.Direction,Cube.Direction((CubeFace)face,0,0)).WithParameter(authored.Lod,lod);var input=LitScene(report.BuildHash,current).ToForwardFrameInput();_=session.Capture(input);var data=session.ReadPipelineTensor("extracted");var expected=cube.Sample(Cube.Direction((CubeFace)face,0,0),lod);
            Check("cube-gpu-face-lod-"+face+"-"+lod,Vector3.Distance(new(data[center],data[center+1],data[center+2]),new(expected.X,expected.Y,expected.Z))<.003f,"Actual Cube view uses the declared face and fractional trilinear mip, preserving HDR.");
        }
        Check("cube-parameter-native-retained",session.Resources().Created==resources.Created&&session.InspectMaterialPrograms()[0].Textures[0].Image==before.Textures[0].Image,"Direction/LOD values update UBO only; native cube and pipeline are retained.");
        var stableInput=LitScene(report.BuildHash,current).ToForwardFrameInput();var stable=session.Capture(stableInput).ColorRgba;long revision=session.Revision;
        var invalid=authored.Shader.WithParameter(authored.Direction,Vector3.Zero);var bad=LitScene(report.BuildHash,invalid);
        var failure=job.TryApply(session,revision,bad,"world",settings,effects,c=>Compose(c,invalid),RenderTargetProfile.WindowsLight);
        Check("cube-invalid-candidate-retained",!failure.Applied&&session.Revision==revision&&session.Capture(stableInput).ColorRgba.SequenceEqual(stable),failure.Diagnostics.FirstOrDefault()?.Code??"Old state retained");if(failure.Application?.CandidateTeardown is {} failed)report.Teardowns.Add(failed);
        var radiance=new Vector3(.7f,.2f,1.5f);var environment=EnvironmentLighting.Bake(ConstantCube(radiance),2,4,32);var b=new RenderShaderBuilder(RenderShaderKind.Material);var surface=b.MaterialSurface();var ibl=MaterialEnvironment.Radiance(b,surface,environment);var material=b.BuildSurface("iblMaterial",surface with{LightingRadiance=ibl});scene=LitScene(report.BuildHash,material);
        applied=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,material),RenderTargetProfile.WindowsLight);Check("environment-gpu-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is {} previous)report.Teardowns.Add(previous);
        var envInput=scene.ToForwardFrameInput();var pixels=session.Capture(envInput).ColorRgba;var actual=session.ReadPipelineTensor("extracted");var oracle=EnvironmentOracle(radiance,new(1,.35f,.08f),.1f,.6f);
        Check("environment-independent-split-sum",Vector3.Distance(oracle,new(actual[center],actual[center+1],actual[center+2]))<.003f,"Static IBL diffuse+GGX mip+analytic split-sum BRDF independently checked in linear HDR.");
        var black=envInput with{Scene=envInput.Scene with{Materials=envInput.Scene.Materials.Select(m=>m with{BaseColorLinear=new(0,0,0,1),Metallic=1,Roughness=1}).ToArray()}};_=session.Capture(black);actual=session.ReadPipelineTensor("extracted");Check("environment-black-rough-metal",actual[center]>=0&&actual[center+1]>=0&&actual[center+2]>=0&&actual.All(float.IsFinite),"Valid rough black metal does not fail due to analytic fit undershoot.");_=session.Capture(envInput);
        var mixedBuilder=new RenderShaderBuilder(RenderShaderKind.Material);var mixedSurface=mixedBuilder.MaterialSurface();var uv=mixedBuilder.Graph.Input<ShaderFloat2>("uv");
        var map=mixedBuilder.Graph.Sample(mixedBuilder.Texture("detailNormal",new Texture2DAsset(1,1,[204,128,230,255],TextureColorSpace.Data)),uv,mixedBuilder.Graph.Constant(0f));
        mixedSurface=mixedSurface with{Normal=MaterialNormalMapping.ToWorld(mixedBuilder.Graph,MaterialNormalMapping.Decode(mixedBuilder.Graph,map,mixedBuilder.Graph.Constant(1f)),mixedSurface.Normal)};
        var mixedLights=new RenderLighting([RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,.4f),RenderLight.Point("point",new(0,0,2),new(.4f,.1f,.05f),1,3)]);mixedBuilder.SetLighting(mixedLights);
        var direct=MaterialLighting.Direct(mixedBuilder.Graph,mixedSurface);var indirect=MaterialEnvironment.Radiance(mixedBuilder,mixedSurface,environment);
        var mixed=mixedBuilder.BuildSurface("mixedSurface",mixedSurface with{LightingRadiance=mixedBuilder.Graph.Add(direct,indirect)});scene=LitScene(report.BuildHash,mixed);
        applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>{c.Material("lit",mixed);var forward=c.Forward("scene","world","view");c.Compute("data",c.Resources.StorageBuffer("data",new(33,25)),ScreenRead(forward));return forward.Color;},RenderTargetProfile.WindowsLight);
        Check("surface-lighting-environment-composition",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is {} mixedPrevious)report.Teardowns.Add(mixedPrevious);
        envInput=scene.ToForwardFrameInput();pixels=session.Capture(envInput).ColorRgba;var fields=session.ReadPipelineTensor("user-buffer-data");var decoded=Vector3.Normalize(new(204/255f*2-1,128/255f*2-1,230/255f*2-1));
        var observation=session.InspectMaterialPrograms()[0];Check("combined-normal-mrt-and-inputs",Vector3.Distance(decoded,new(fields[center],fields[center+1],fields[center+2]))<.003f&&observation.Textures.Length==3&&observation.LightCount==2&&session.ReadPipelineTensor("extracted").All(float.IsFinite),"Normal mapping, direct lighting and two baked HDR cubes share the public Surface contract and actual MRT.");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"environment.dpv"),saved);var package=DevelopmentPipelinePackage.Load(saved);
        Check("environment-owned-full-cubes",package.MaterialPrograms!.Defaults["bright"].Cubes.Values.Select(t=>t.ContentSha256).Order().SequenceEqual(new[]{environment.DiffuseCube.ContentSha256,environment.SpecularCube.ContentSha256}.Order()),"Both baked products and all their authored mips are retained.");
        var owned=envInput with{Scene=envInput.Scene with{Materials=envInput.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
        using(var restored=package.CreateRenderer()){Check("environment-owned-gpu-restore",restored.CapturePipeline(owned).ColorRgba.SequenceEqual(pixels),"No authoring environment or bindings are supplied on restore.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        PngCapture.Write(Path.Combine(output,"environment.png"),pixels,33,25);
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string arg in new[]{"material-lighting-restore","--package",Path.Combine(output,"environment.dpv"),"--output",Path.Combine(output,"restored"),"--build-hash",report.BuildHash})start.ArgumentList.Add(arg);
        using(var p=Process.Start(start)!){var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();p.WaitForExit();File.WriteAllText(Path.Combine(output,"restore.log"),stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());Check("combined-separate-process-restore",p.ExitCode==0&&File.ReadAllBytes(Path.Combine(output,"restored/color.rgba")).SequenceEqual(pixels),"A fresh Runtime process restores owned Normal map, Lights, full Cube mips and GPU Plan, without source/compiler/authoring bindings.");}
        var draw=session.Draw(envInput);Check("combined-normal-draw-copy-zero",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0,"Normal GPU Draw of the composed Material has no image readback.");
        session.Dispose();report.Teardowns.Add(session.Resources());Check("environment-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Cube views, six layers/mips, samplers and all candidate resources reclaimed.");
    }
    private static int MaterialLightingRestore(string[] args)
    {
        if(args.Length!=6||args[0]!="--package"||args[2]!="--output"||args[4]!="--build-hash")return 2;
        try
        {
            string output=Path.GetFullPath(args[3]);if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
            var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(args[1]));var input=Input(args[5]);input=input with{Scene=input.Scene with{Instances=[new(1,0,0,Matrix4x4.Identity,false,"object")],Camera=ForwardCamera.Patch with{Ambient=4,LightIntensity=3}}};
            using var renderer=package.CreateRenderer();var pixels=renderer.CapturePipeline(input).ColorRgba;File.WriteAllBytes(Path.Combine(output,"color.rgba"),pixels);renderer.Dispose();var resources=renderer.Resources();File.WriteAllText(Path.Combine(output,"resources.json"),JsonSerializer.Serialize(resources,PipelineJson.Default.ForwardNativeResources));return resources.Live==0&&resources.AllocationBytes==0?0:1;
        }
        catch(Exception error){Console.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
    private static RenderShaderDefinition LitMaterial(RenderLighting rig)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Material);b.SetLighting(rig);var s=b.MaterialSurface();return b.BuildSurface("litSurface",MaterialLighting.Lit(b.Graph,s));
    }
    private static RenderSceneFrame LitScene(string hash,RenderShaderDefinition material)
    {
        var input=Input(hash);var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddMaterial(input.Scene.Materials[0] with{ProgramBinding=material.MaterialBinding("lit")});
        return b.AddInstance("object","quad","bright",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch with{Ambient=4,LightIntensity=3}).BuildFrame(input.Binding,"view",shadowEnabled:false);
    }
    private static void LightingCpu()
    {
        var rig=new RenderLighting([RenderLight.Directional("sun",new(1,2,3),Vector3.One,1),RenderLight.Point("lamp",new(0,0,2),Vector3.One,2,4),RenderLight.Spot("spot",new(0,0,2),-Vector3.UnitZ,Vector3.One,2,4,.1f,.5f)]);
        Check("lighting-exact-owned-json",RenderLighting.ParseJson(rig.ToJson()).ContentSha256==rig.ContentSha256&&RenderLighting.ParseJson(rig.ToJson()).ExportBuffer().SequenceEqual(rig.ExportBuffer()),"Non-axis unit direction raw bits and light payload survive save/restore.");
        var exposed=rig.Lights;exposed[0]=RenderLight.Point("other",Vector3.Zero,Vector3.One,1,1);Check("lighting-public-copy",rig.Count==3&&rig.Lights.All(l=>l.Id!="other"),"Public array cannot mutate owned lights.");
        Reject("lighting-spot-cos-width",()=>RenderLight.Spot("bad",Vector3.Zero,Vector3.UnitZ,Vector3.One,1,1,0,1e-5f));
        Reject("lighting-shadow-explicit",()=>RenderLight.Point("bad",Vector3.Zero,Vector3.One,1,1,true));
        Reject("lighting-capacity",()=>new RenderLighting(Enumerable.Range(0,17).Select(i=>RenderLight.Point("p"+i,Vector3.Zero,Vector3.One,1,1))));
        var s=LitMaterial(rig);Check("lighting-value-only-dependency",s.WithLighting(new RenderLighting()).Program.IrSha256==s.Program.IrSha256&&s.MaterialBinding("lit").StaticContentSha256==s.WithLighting(new RenderLighting()).MaterialBinding("lit").StaticContentSha256,"Light values/count are not Shader Cook/static dependencies.");
    }
    private static Vector3 LightOracle(RenderLighting rig,Vector3 position,Vector3 baseColor,float metallic,float roughness,Vector3? normal=null)
    {
        Vector3 n=normal??Vector3.UnitZ,v=Vector3.UnitZ,sum=Vector3.Zero;float nv=MathF.Max(Vector3.Dot(n,v),0),rough=MathF.Max(roughness,.045f);
        foreach(var light in rig.Lights)
        {
            var delta=light.Position-position;float d2=delta.LengthSquared(),distance=MathF.Sqrt(d2);var l=light.Type==RenderLightType.Directional?light.Direction:d2>1e-20?delta/distance:n;
            float attenuation=1;if(light.Type!=RenderLightType.Directional){float window=MathF.Max(1-MathF.Pow(distance/light.Range,4),0);attenuation=window*window/MathF.Max(d2,.0001f);}
            if(light.Type==RenderLightType.Spot){float t=Math.Clamp((Vector3.Dot(-l,light.Direction)-MathF.Cos(light.OuterRadians))/(MathF.Cos(light.InnerRadians)-MathF.Cos(light.OuterRadians)),0,1);attenuation*=t*t*(3-2*t);}
            var h=Vector3.Normalize(v+l);float nl=MathF.Max(Vector3.Dot(n,l),0),nh=MathF.Max(Vector3.Dot(n,h),0),vh=MathF.Max(Vector3.Dot(v,h),0),a=rough*rough,a2=a*a,denom=nh*nh*(a2-1)+1,d=a2/(MathF.PI*denom*denom),k=(rough+1)*(rough+1)/8,g=(nv/(nv*(1-k)+k))*(nl/(nl*(1-k)+k));
            var f0=Vector3.Lerp(new(.04f),baseColor,metallic);var f=f0+(Vector3.One-f0)*MathF.Pow(1-vh,5);var diffuse=(Vector3.One-f)*(1-metallic)*baseColor/MathF.PI;var specular=nl>0?d*g*f/MathF.Max(4*nv*nl,.0001f):Vector3.Zero;
            sum+=(diffuse+specular)*light.LinearColor*light.Intensity*nl*attenuation;
        }
        return sum;
    }
    private static void LightingGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(33,25,33,25);
        var rig=new RenderLighting([RenderLight.Directional("sun",new(.2f,.1f,1),new(1,.7f,.4f),2),RenderLight.Point("point",new(-.4f,0,1.25f),new(.2f,1,.5f),1.2f,2),RenderLight.Spot("spot",new(.3f,0,1.25f),-Vector3.UnitZ,new(.4f,.3f,1),1.5f,2,.08f,.4f)]);
        var material=LitMaterial(rig);var scene=LitScene(report.BuildHash,material);using var session=job.CreateSession(paths,settings,effects);
        var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>{c.Material("lit",material);return c.Forward("scene","world","view").Color;},RenderTargetProfile.WindowsLight);
        Check("lighting-apply",applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is {} old)report.Teardowns.Add(old);
        var input=scene.ToForwardFrameInput();_=session.Capture(input);var actual=session.ReadPipelineTensor("extracted");int covered=0;
        for(int y=0;y<25;y++)for(int x=0;x<33;x++)
        {
            var position=new Vector3(2*(x+.5f)/33-1,2*(y+.5f)/25-1,.25f);if(MathF.Abs(position.X)>=.5f||MathF.Abs(position.Y)>=.5f)continue;covered++;
            var expected=LightOracle(rig,position,new(1,.35f,.08f),.1f,.6f);int p=(y*33+x)*4;if(Vector3.Distance(expected,new(actual[p],actual[p+1],actual[p+2]))>.003f)throw new RenderContractException("VERIFY_LIGHTING_ORACLE");
        }
        Check("lighting-independent-pbr-grid",covered>150,"Independent per-pixel Directional/Point/Spot GGX, attenuation and cone reference. Legacy Camera light/ambient is not added.");
        var before=session.InspectMaterialPrograms()[0];var resources=session.Resources();
        var empty=material.WithLighting(new RenderLighting());var emptyInput=LitScene(report.BuildHash,empty).ToForwardFrameInput();_=session.Capture(emptyInput);actual=session.ReadPipelineTensor("extracted");int center=(12*33+16)*4;
        Check("lighting-empty-is-dark",actual[center]==0&&actual[center+1]==0&&actual[center+2]==0,"Explicit empty light resource is not legacy camera lighting.");
        var sixteen=new RenderLighting(Enumerable.Range(0,16).Select(i=>RenderLight.Directional("sun"+i,Vector3.UnitZ,new(.1f),.2f)));
        var changed=material.WithLighting(sixteen);input=LitScene(report.BuildHash,changed).ToForwardFrameInput();var pixels=session.Capture(input).ColorRgba;var after=session.InspectMaterialPrograms()[0];
        Check("lighting-update-no-native-recreation",session.Resources().Created==resources.Created&&before.Pipeline==after.Pipeline&&before.LightingBuffer==after.LightingBuffer&&after.LightCount==16&&after.LightingSha256==sixteen.ContentSha256,"Count/value changes update the existing Light UBO and preserve pipelines/native resources.");
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"multi-light.dpv"),saved);var package=DevelopmentPipelinePackage.Load(saved);
        Check("lighting-current-values-owned",package.MaterialPrograms!.Defaults["bright"].Lighting!.ContentSha256==sixteen.ContentSha256,"Current uploaded bindings, not original values, are saved.");
        var owned=input with{Scene=input.Scene with{Materials=input.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
        using(var restored=package.CreateRenderer()){Check("lighting-owned-gpu-restore",restored.CapturePipeline(owned).ColorRgba.SequenceEqual(pixels),"Owned Light defaults restore with no authored bindings.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        session.Dispose();report.Teardowns.Add(session.Resources());Check("lighting-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"All light buffers and pipelines reclaimed.");
    }
    private static void NormalMappingGpu(RenderAuthoringJob job,RenderShaderDefinition material,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));var settings=new RenderPipelineSettings(32,24,32,24);
        using var session=job.CreateSession(paths,settings,effects);
        foreach(var variant in new[]{(false,false),(true,false),(false,true)})
        {
            var scene=MappedScene(report.BuildHash,material,variant.Item1,variant.Item2);var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>MappedCompose(c,material),RenderTargetProfile.WindowsLight);
            Check("normal-map-apply-"+variant,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Applied");if(applied.Application?.PreviousTeardown is {} old)report.Teardowns.Add(old);
            _=session.Capture(scene.ToForwardFrameInput());var data=session.ReadPipelineTensor("user-buffer-data");
            var tangent=Vector3.TransformNormal(new Vector3(variant.Item1^variant.Item2?-1:1,0,0),Matrix4x4.CreateRotationZ(.3f));
            var bitangent=Vector3.TransformNormal(Vector3.UnitY,Matrix4x4.CreateRotationZ(.3f));
            var decoded=Vector3.Normalize(new(204/255f*2-1,128/255f*2-1,230/255f*2-1));
            var expected=Vector3.Normalize(tangent*decoded.X+bitangent*decoded.Y+Vector3.UnitZ*decoded.Z);
            int covered=0;for(int p=0;p<data.Length;p+=4){if(data[p+3]==0)continue;covered++;if(Vector3.Distance(new(data[p],data[p+1],data[p+2]),expected)>.003f)throw new RenderContractException("VERIFY_TANGENT_ORACLE");}
            Check("normal-map-independent-basis-"+variant,covered>80,"World normals agree with geometric TBN, including reflected UV and world transforms.");
        }
        var good=MappedScene(report.BuildHash,material);var input=good.ToForwardFrameInput();_=session.Capture(input);var pixels=session.Capture(input).ColorRgba;long revision=session.Revision;
        var bad=MappedScene(report.BuildHash,material,degenerate:true);var failed=job.TryApply(session,revision,bad,"world",settings,effects,c=>MappedCompose(c,material),RenderTargetProfile.WindowsLight);
        Check("normal-map-degenerate-retains",!failed.Applied&&session.Revision==revision&&session.Capture(input).ColorRgba.SequenceEqual(pixels),failed.Diagnostics.FirstOrDefault()?.Code??"Old candidate retained");if(failed.Application?.CandidateTeardown is {} candidate)report.Teardowns.Add(candidate);
        byte[] saved=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(output,"normal-mapped.dpv"),saved);
        var ownedInput=input with{Scene=input.Scene with{Materials=input.Scene.Materials.Select(m=>m with{ProgramBinding=null}).ToArray()}};
        using(var restored=DevelopmentPipelinePackage.Load(saved).CreateRenderer()){Check("normal-map-owned-restore",restored.CapturePipeline(ownedInput).ColorRgba.SequenceEqual(pixels),"Normal texture, functions, parameters and all compiled products restore with no authoring bindings reinjected.");restored.Dispose();report.Teardowns.Add(restored.Resources());}
        var draw=session.Draw(input);Check("normal-map-draw-copy-zero",draw.ColorRgba.Length==0&&session.LastReadbackObservation()!.Copies.Length==0,"Ordinary GPU Draw avoids image readback.");
        session.Dispose();report.Teardowns.Add(session.Resources());Check("normal-map-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"Resources reclaimed.");report.GpuStatus="passed";
    }
}
