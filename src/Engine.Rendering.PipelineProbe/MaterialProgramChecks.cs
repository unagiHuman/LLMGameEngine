using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static ShaderProgram MaterialProgramFixture(bool sampled=false,bool invalid=false)
    {
        var b=new ShaderGraphBuilder();var enabled=b.Uniform<ShaderBool>("enabled");var gain=b.Uniform<ShaderFloat>("result");var glow=b.Uniform<ShaderFloat3>("glow",ShaderSemantic.LinearColor);
        var emission=b.Scale(glow,invalid?b.Saturate(b.Divide(gain,b.Constant(0f))):gain);var rough=b.Constant(.5f);
        if(sampled)
        {
            var uv=b.Add(b.Input<ShaderFloat2>("uv"),b.Constant(new Vector2(.17f,-.13f)));
            var image=b.Sample(b.Texture2D("image"),uv,b.Constant(.65f));
            var control=b.Sample(b.Texture2D("control",ShaderSemantic.None),uv,b.Constant(0f));
            emission=b.Add(b.Scale(b.Rgb(image),b.Multiply(gain,b.Dot(b.Rgb(control),b.Constant(Vector3.UnitX)))),glow);rough=b.Add(b.Constant(.045f),b.Scale(b.Dot(b.Rgb(control),b.Constant(Vector3.UnitX)),b.Constant(.8f)));
        }
        emission=b.Select(enabled,emission,b.Constant(Vector3.Zero,ShaderSemantic.LinearColor));
        return b.BuildSurface(sampled?"sampledGlow":"numericGlow",new(b.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor),b.Constant(0f),rough,emission,b.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal)));
    }
    private static Texture2DAsset ProgramTexture(TextureColorSpace space,byte r,byte g,byte blue,int width=5,int height=3,bool mips=true)
    {
        var bytes=new byte[checked(width*height*4)];for(int i=0;i<bytes.Length;i+=4){bytes[i]=r;bytes[i+1]=g;bytes[i+2]=blue;bytes[i+3]=255;}
        return new(width,height,bytes,space,TextureFilter.Linear,TextureAddress.Repeat,mips);
    }
    private static MaterialProgramBinding ProgramBinding(string id,float gain,Vector3 glow,Texture2DAsset? image=null,Texture2DAsset? data=null)=>new(id,
        new Dictionary<string,float[]>{{"glow",[glow.X,glow.Y,glow.Z]},{"result",[gain]},{"enabled",[1]}},
        image is null?null:new Dictionary<string,Texture2DAsset>{{"image",image},{"control",data!}});
    private static MaterialShaderPackage CookMaterialProgram(string root,string output,string name,ShaderProgram program,string vertex="identity")
    {
        string graph=Path.Combine(output,name+".ir.json"),folder=Path.Combine(output,"cook-"+name);File.WriteAllText(graph,program.CanonicalJson,new UTF8Encoding(false));
        Check("program-cook-"+name,ShaderCommands.Run(["material","build","--graph",graph,"--vertex",vertex,"--engine-root",root,"--output",folder])==0,"Cook through the public graph/Material CLI.");
        return MaterialShaderPackage.Load(Path.Combine(folder,"package.json"));
    }
    private static ShaderProgram MaterialBoundaryProgram(int uniforms=16,int textures=4)
    {
        var b=new ShaderGraphBuilder();for(int i=uniforms-1;i>=2;i--)_=b.Uniform<ShaderFloat>("u"+i.ToString("D2"));
        var rgb=b.Uniform<ShaderFloat3>("u01",ShaderSemantic.LinearColor);var enabled=b.Uniform<ShaderBool>("u00");
        for(int i=textures-1;i>=0;i--)_=b.Texture2D("t"+i,ShaderSemantic.None);
        return b.BuildSurface("boundarySurface",new(b.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor),b.Constant(0f),b.Constant(.5f),b.Select(enabled,rgb,b.Constant(Vector3.Zero,ShaderSemantic.LinearColor)),b.Constant(Vector3.UnitZ,ShaderSemantic.WorldNormal)));
    }
    private static void MaterialProgramCpuChecks(MaterialShaderPackage sampled,MaterialProgramLibrary library,string output)
    {
        var boundary=MaterialBoundaryProgram();var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal);
        for(int i=15;i>=2;i--)uniforms.Add("u"+i.ToString("D2"),[i+.25f]);uniforms.Add("u01",[.1f,.2f,.3f]);uniforms.Add("u00",[1]);
        var textures=new Dictionary<string,Texture2DAsset>();for(int i=3;i>=0;i--)textures.Add("t"+i,ProgramTexture(TextureColorSpace.Data,(byte)(40+i),80,120));
        var binding=new MaterialProgramBinding("boundary",uniforms,textures);MaterialShaderAuthoring.ValidateBinding(boundary,binding);var packed=MaterialShaderAuthoring.UniformData(boundary,binding);
        bool correct=packed.Length==320;float Get(int slot,int component)=>BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(packed.AsSpan(slot*16+component*4,4)));
        for(int i=0;i<16;i++){var values=binding.Uniforms["u"+i.ToString("D2")];for(int c=0;c<4;c++)correct&=Get(i,c)==(c<values.Length?values[c]:0);}
        for(int i=0;i<4;i++)correct&=Get(16+i,0)==textures["t"+i].MipCount&&Get(16+i,1)==1&&Get(16+i,2)==1&&Get(16+i,3)==0;
        Check("program-boundary-packing",correct,"16 reverse-declared Bool/Float3/scalar slots and all 4 texture metadata slots use canonical ordinal float4 packing.");
        Check("program-schema5-roundtrip",boundary.IrSchemaVersion==5&&ShaderProgram.ParseJson(boundary.CanonicalJson).IrSha256==boundary.IrSha256&&ShaderCompiler.Generate(boundary,bindingAbi:MaterialShaderAuthoring.BoundSurfaceBindingAbi).Success,"Material resources retain the schema5 declaration and explicit new ABI.");
        SurfaceReject("program-uniform-limit",()=>MaterialShaderAuthoring.Validate(MaterialBoundaryProgram(17,4),MaterialShaderAuthoring.Vertex()),"MATERIAL_UNIFORM_CAPACITY");
        SurfaceReject("program-texture-limit",()=>MaterialShaderAuthoring.Validate(MaterialBoundaryProgram(16,5),MaterialShaderAuthoring.Vertex()),"MATERIAL_RESOURCE_UNSUPPORTED");
        var wrong=binding.Uniforms.ToDictionary(p=>p.Key,p=>p.Value);wrong["u00"]=[.5f];SurfaceReject("program-bool-type",()=>MaterialShaderAuthoring.ValidateBinding(boundary,new("boundary",wrong,textures)),"MATERIAL_UNIFORM_TYPE");
        wrong=binding.Uniforms.ToDictionary(p=>p.Key,p=>p.Value);wrong["u01"]=[.1f];SurfaceReject("program-vector-type",()=>MaterialShaderAuthoring.ValidateBinding(boundary,new("boundary",wrong,textures)),"MATERIAL_UNIFORM_TYPE");
        uniforms["u01"][0]=99;textures.Clear();var publicCopy=binding.Uniforms;publicCopy["u01"][1]=88;
        Check("program-binding-owned",binding.Uniforms["u01"].SequenceEqual(new[]{.1f,.2f,.3f})&&binding.Textures.Count==4,"Caller dictionaries and returned uniform arrays cannot alter owned values.");
        var roundtrip=MaterialProgramLibraryJson.Load(Path.Combine(output,"library.json"));Check("program-library-json",roundtrip.Programs.Count==2&&roundtrip.Defaults.Count==6&&roundtrip.Defaults.All(p=>p.Value.ContentSha256==library.Defaults[p.Key].ContentSha256),"Public JSON retains Program IDs, current uniform values and Texture FTX2 hashes.");
        var wrongTextures=library.Defaults["left"].Textures.ToDictionary(p=>p.Key,p=>p.Value);wrongTextures["control"]=ProgramTexture(TextureColorSpace.Srgb,128,64,32);
        SurfaceReject("program-texture-semantic",()=>library.Validate(new("sampled",library.Defaults["left"].Uniforms,wrongTextures)),"MATERIAL_TEXTURE_COLOR_SPACE");
        var reflection=JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(sampled.PackagePath)!,"hdr.reflection.json")))!;
        var parameter=reflection["parameters"]!.AsArray().First(p=>p!["name"]!.GetValue<string>()=="_engineMaterialParameters")!;parameter["binding"]!["index"]=1;
        SurfaceReject("program-reflection-tamper",()=>MaterialShaderAuthoring.ValidateReflection(reflection.ToJsonString(),sampled.Fragment),"MATERIAL_BINDING_REFLECTION");
        SurfaceReject("program-default-bound-rejected",()=>new ForwardRenderer(new("","","","","",""){MaterialPackage=sampled}),"MATERIAL_PROGRAM_DEFAULT_BOUND");
        SurfaceReject("program-default-required",()=>new ForwardRenderer(new("","","","","",""){MaterialPrograms=library}),"MATERIAL_PROGRAM_DEFAULT_REQUIRED");
    }
    private static int MaterialProgramRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--engine-root" or "--shaders")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            var sampled=CookMaterialProgram(options["--engine-root"],output,"sampled",MaterialProgramFixture(true));
            var numeric=CookMaterialProgram(options["--engine-root"],output,"numeric",MaterialProgramFixture(),"stretch");
            var invalid=CookMaterialProgram(options["--engine-root"],output,"invalid",MaterialProgramFixture(invalid:true),"stretch");
            var fallback=CookMaterialProgram(options["--engine-root"],output,"fallback",MaterialShaderAuthoring.SurfaceFragment());
            var image=ProgramTexture(TextureColorSpace.Srgb,179,102,51);var data=ProgramTexture(TextureColorSpace.Data,128,64,32,2,1,false);
            string imagePath=Path.Combine(output,"ownedtexture.ftx2"),dataPath=Path.Combine(output,"owneddata.ftx2");File.WriteAllBytes(imagePath,ForwardTexturePayload.Encode(image));File.WriteAllBytes(dataPath,ForwardTexturePayload.Encode(data));
            var programs=new Dictionary<string,MaterialShaderPackage>{{"sampled",sampled},{"numeric",numeric}};
            Dictionary<string,MaterialProgramBinding> Defaults(float gain=1)=>new(){{"left",ProgramBinding("sampled",.7f*gain,new(.02f,.03f,.04f),image,data)},{"right",ProgramBinding("numeric",.6f*gain,new(.18f,.3f,.12f))},{"gltf-material-0",ProgramBinding("sampled",.5f*gain,new(.04f,.02f,.01f),image,data)},{"gltf-material-1",ProgramBinding("numeric",.4f*gain,new(.1f,.2f,.3f))},{"floor",ProgramBinding("sampled",.3f*gain,new(.02f,.02f,.02f),image,data)},{"orange",ProgramBinding("numeric",.8f*gain,new(.3f,.12f,.04f))}};
            var library=new MaterialProgramLibrary(programs,Defaults());var alternate=new MaterialProgramLibrary(programs,Defaults(1.35f));
            var badDefaults=Defaults();foreach(string id in new[]{"left","gltf-material-0","floor"})badDefaults[id]=ProgramBinding("sampled",.7f,new(.18f,.3f,.12f));
            var badLibrary=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"sampled",invalid},{"numeric",numeric}},badDefaults);
            foreach(var fixture in new[]{("library.json",library),("library-alternate.json",alternate),("library-invalid.json",badLibrary)})File.WriteAllText(Path.Combine(output,fixture.Item1),MaterialProgramLibraryJson.Write(fixture.Item2,p=>p.PackagePath,t=>t.ContentSha256==image.ContentSha256?imagePath:dataPath),new UTF8Encoding(false));
            Check("program-package-abis",sampled.Fragment.IrSchemaVersion==5&&numeric.Fragment.IrSchemaVersion==4&&sampled.Manifest.BindingAbi==MaterialShaderAuthoring.BoundSurfaceBindingAbi&&numeric.Manifest.BindingAbi==MaterialShaderAuthoring.BoundSurfaceBindingAbi&&fallback.Manifest.BindingAbi==MaterialShaderAuthoring.SurfaceBindingAbi,"Resource Surface schema5 and numeric-only Surface schema4 share the explicit set2 ABI; fallback remains legacy Surface v2.");
            MaterialProgramCpuChecks(sampled,library,output);
            string previous=Path.Combine(options["--engine-root"],"artifacts/material-surface/direct-v2/run-CoreCLR/cook-glow/package.json");if(File.Exists(previous))Check("program-previous-surface-source-identity",MaterialShaderPackage.Load(previous).Manifest.BindingAbi==MaterialShaderAuthoring.SurfaceBindingAbi,"Previously cooked Surface package validates against current source generation byte identity.");
            if(gpu)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);report.ShaderFiles=Directory.EnumerateFiles(shaders).Where(p=>p.EndsWith(".spv",StringComparison.Ordinal)||p.EndsWith(".json",StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(p=>new PipelineFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();
                var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json")){MaterialPackage=fallback,MaterialPrograms=library};
                MaterialProgramGpuChecks(paths,new(Path.Combine(shaders,"effects.comp.spv")),library,alternate,badLibrary,report,output);report.GpuStatus="passed";
            }
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.GetType().Name+": "+e.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),null,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static ForwardFrameInput MaterialProgramScene(string hash,MaterialProgramBinding? left=null,MaterialProgramBinding? right=null)
    {
        var b=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("plane",0)).AddOpaqueMaterial("left",Vector4.One).AddOpaqueMaterial("right",Vector4.One)
            .AddInstance("left/top","plane","left",Matrix4x4.CreateScale(.66f,.5f,1)*Matrix4x4.CreateTranslation(-.47f,-.32f,.3f),101,true)
            .AddInstance("left/bottom","plane","left",Matrix4x4.CreateScale(.66f,.5f,1)*Matrix4x4.CreateTranslation(-.47f,.32f,.3f),103,true)
            .AddInstance("right/top","plane","right",Matrix4x4.CreateScale(.66f,.5f,1)*Matrix4x4.CreateTranslation(.47f,-.32f,.3f),202,true)
            .AddInstance("right/bottom","plane","right",Matrix4x4.CreateScale(.66f,.5f,1)*Matrix4x4.CreateTranslation(.47f,.32f,.3f),204,true)
            .AddCamera("view",ForwardCamera.Patch with{LightIntensity=0,Ambient=0,Exposure=1.4f});
        if(left is not null)b.BindMaterialProgram("left",left);if(right is not null)b.BindMaterialProgram("right",right);
        return b.BuildFrame(SceneBuilderBinding(hash),"view",shadowEnabled:true,instanced:true).ToForwardFrameInput();
    }
    private static float[] MaterialEmissionOracle(MaterialProgramBinding binding)
    {
        var u=binding.Uniforms;double gain=u["result"][0];var glow=u["glow"];var result=new float[4];
        double Decode(byte v){double s=v/255.0;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
        var image=binding.Textures.GetValueOrDefault("image");var pixel=image?.Rgba;
        for(int c=0;c<3;c++)result[c]=(float)((image is null?glow[c]*gain:Decode(pixel![c])*gain*(binding.Textures["control"].Rgba[0]/255.0)+glow[c])*1.4);result[3]=1;return result;
    }
    private static void MaterialEmissionCheck(string name,ForwardFrameCapture frame,float[] hdr,MaterialProgramBinding left,MaterialProgramBinding right)
    {
        double error=0;int covered=0;var expectedLeft=MaterialEmissionOracle(left);var expectedRight=MaterialEmissionOracle(right);
        for(int p=0;p<frame.ObjectIds.Length;p++)if(frame.ObjectIds[p] is 101 or 103 or 202 or 204){covered++;var expected=frame.ObjectIds[p] is 101 or 103?expectedLeft:expectedRight;for(int c=0;c<4;c++)error=Math.Max(error,Math.Abs(hdr[p*4+c]-expected[c]));}
        Check(name,covered>100&&hdr.All(float.IsFinite)&&error<=.003,"Independent double sRGB decoding + unlit emission before exposure; max="+error);
    }
    private static void MaterialProgramGpuChecks(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,MaterialProgramLibrary library,MaterialProgramLibrary alternate,MaterialProgramLibrary badLibrary,PipelineReport report,string output)
    {
        var settings=new RenderPipelineSettings(64,40,64,40);var defaultSource=MaterialProgramScene(report.BuildHash);var source=MaterialProgramScene(report.BuildHash,library.Defaults["left"],library.Defaults["right"]);byte[] baselineColor;float[] baselineHdr;
        MaterialTextureBudgetChecks(paths, settings, effects, defaultSource, report);
        using(var renderer=new ForwardRenderer(paths,settings,effects))
        {
            report.Device=renderer.DeviceInfo;var full=renderer.CapturePipelineDevelopment(source);baselineColor=full.ColorRgba.ToArray();baselineHdr=renderer.ReadPipelineTensor("extracted");MaterialEmissionCheck("program-two-material-oracle",full,baselineHdr,library.Defaults["left"],library.Defaults["right"]);
            var observation=renderer.InspectMaterialPrograms();Check("program-selected-pipelines",observation.Length==2&&observation[0].ProgramId=="sampled"&&observation[1].ProgramId=="numeric"&&observation.All(o=>o.DrawnForward&&o.DrawnShadow)&&observation[0].Pipeline!=observation[1].Pipeline&&observation[0].ShadowPipeline!=observation[1].ShadowPipeline&&observation[0].VertexSha256!=observation[1].VertexSha256&&observation[0].ShadowSha256!=observation[1].ShadowSha256,"Each Material binds its matching Vertex/Forward/Shadow products in actual draws.");
            int SpanWidth(bool right,bool shadow){int width=shadow?512:64,height=shadow?512:40,min=width,max=-1;for(int y=0;y<height;y++)for(int x=right?width/2:0;x<(right?width:width/2);x++){int p=y*width+x;bool used=shadow?full.ShadowDepth[p]<1:full.ObjectIds[p]!=0;if(used){min=Math.Min(min,x);max=Math.Max(max,x);}}return max-min+1;}
            double forwardRatio=(double)SpanWidth(true,false)/SpanWidth(false,false),shadowRatio=(double)SpanWidth(true,true)/SpanWidth(false,true);Check("program-matching-shadow-geometry",Math.Abs(forwardRatio-.75)<.1&&Math.Abs(shadowRatio-.75)<.04&&full.InstanceDrawCalls==2,"The second program's .75 X stretch affects both real attachment coverage and shadow geometry; batching remains by Material and Mesh.");
            var captured=renderer.CapturePipeline(source);SaveCompositionCapture("program-defaults",captured,report,output);report.Captures[^1]=report.Captures[^1] with{MaterialPrograms=renderer.InspectMaterialPrograms()};
            var left=library.Defaults["left"].WithUniforms(new Dictionary<string,float[]>{{"enabled",[1]},{"result",[1.1f]},{"glow",[.04f,.05f,.06f]}});var updated=MaterialProgramScene(report.BuildHash,left,library.Defaults["right"]);var before=renderer.Resources();var beforeUniform=renderer.InspectMaterialPrograms();var updatedFull=renderer.CapturePipelineDevelopment(updated);var after=renderer.Resources();var afterUniform=renderer.InspectMaterialPrograms();
            Check("program-uniform-static-identity",updated.Scene.Materials[0].AssetSha256==source.Scene.Materials[0].AssetSha256&&left.StaticContentSha256==library.Defaults["left"].StaticContentSha256&&left.ContentSha256!=library.Defaults["left"].ContentSha256,"Dynamic uniforms change drawing identity while keeping program/texture asset identity.");
            Check("program-uniform-reuse",before.Created==after.Created&&beforeUniform.Zip(afterUniform).All(p=>p.First.Pipeline==p.Second.Pipeline&&p.First.UniformBuffer==p.Second.UniformBuffer&&p.First.DescriptorPool==p.Second.DescriptorPool&&p.First.DescriptorSet==p.Second.DescriptorSet&&p.First.Textures.Zip(p.Second.Textures).All(t=>t.First.Image==t.Second.Image))&&afterUniform[0].UniformWrites==beforeUniform[0].UniformWrites+1&&!updatedFull.ColorRgba.SequenceEqual(baselineColor),"Changing numeric values writes the same 320B allocation and retains every GPU resource.");
            MaterialEmissionCheck("program-updated-unlit-oracle",updatedFull,renderer.ReadPipelineTensor("extracted"),left,library.Defaults["right"]);
            before=renderer.Resources();_=renderer.DrawPipeline(updated);Check("program-normal-draw",renderer.Resources().Created==before.Created&&renderer.LastReadbackObservation()!.HostMappedBytes==0,"Normal draw reuses bindings and transfers no images.");
            var malformed=left.Uniforms.ToDictionary(p=>p.Key,p=>p.Value);malformed.Remove("result");var wrongType=left.Uniforms.ToDictionary(p=>p.Key,p=>p.Value);wrongType["result"]=[1,2];
            var badBindings=new[]{new MaterialProgramBinding("sampled",malformed,left.Textures),new MaterialProgramBinding("sampled",wrongType,left.Textures),new MaterialProgramBinding("sampled",left.Uniforms),new MaterialProgramBinding("missing",left.Uniforms,left.Textures)};
            foreach(var bad in badBindings)
            {
                var failed=MaterialProgramScene(report.BuildHash,bad);var vertices=failed.Scene.Meshes[0].Vertices.ToArray();vertices[0].Position.Z=.01f;failed=failed with{Scene=failed.Scene with{Meshes=[failed.Scene.Meshes[0] with{Vertices=vertices}]}};var held=renderer.Resources();var heldBinding=renderer.InspectMaterialPrograms()[0].BindingSha256;
                SurfaceReject("program-preflight-"+Checks.Count,()=>renderer.CapturePipeline(failed));var state=renderer.Resources();Check("program-preflight-retained-"+Checks.Count,state.Created==held.Created&&state.SubmittedSerial==held.SubmittedSerial&&renderer.InspectMaterialPrograms()[0].BindingSha256==heldBinding,"Every binding is validated before even a changed mesh can upload.");
            }
            var large=ProgramTexture(TextureColorSpace.Srgb,90,120,150,1024,1024,false);var budgetMaterials=Enumerable.Range(0,17).Select(i=>source.Scene.Materials[0] with{Id="budget"+i,ProgramBinding=ProgramBinding("sampled",.7f,new(.02f),large,library.Defaults["left"].Textures["control"])}).ToArray();var budgetInput=source with{Scene=source.Scene with{Materials=budgetMaterials,Instances=Enumerable.Range(0,17).Select(i=>source.Scene.Instances[0] with{ObjectId=(uint)(500+i),MaterialIndex=i,SourceEntityId="budget/"+i}).ToArray()}};var heldBudget=renderer.Resources();
            // The batch crosses the limit on the 16th candidate, including the retained material bytes.
            MaterialTextureBudgetRejection("program-duplicated-upload-budget", () => renderer.CapturePipeline(budgetInput),
                "budget15", 67_109_144, 64L << 20, "fixed 64 MiB limit");
            Check("program-budget-preflight",renderer.Resources().Created==heldBudget.Created&&renderer.Resources().SubmittedSerial==heldBudget.SubmittedSerial,"A shared 1024² asset used by 17 Materials still costs 17 actual native uploads and is rejected before GPU work.");
            var overridden=MaterialProgramScene(report.BuildHash,right:library.Defaults["left"]);var explicitFull=renderer.CapturePipelineDevelopment(source);_=explicitFull;
            var overrideFrame=renderer.CapturePipeline(overridden);Check("program-explicit-whole-binding",renderer.InspectMaterialPrograms().Single(o=>o.MaterialId=="right").ProgramId=="sampled"&&!overrideFrame.ColorRgba.SequenceEqual(baselineColor),"Explicit scene bindings replace the whole registry default, including Program and textures.");
            renderer.Dispose();report.Teardowns.Add(renderer.Resources());
        }
        using(var session=new PipelineDevelopmentSession(paths,settings,effects))
        {
            var held=session.Capture(defaultSource);var rejected=session.TryApplyPrograms(1,badLibrary,settings,effects,defaultSource);Check("program-invalid-candidate-keeps-active",!rejected.Applied&&rejected.Revision==1&&rejected.Code=="MATERIAL_NONFINITE_RESULT"&&rejected.CandidateTeardown?.Live==0&&session.Capture(defaultSource).ColorRgba.SequenceEqual(held.ColorRgba),"Sticky zero-division rejects the candidate library and keeps the selected renderer.");if(rejected.CandidateTeardown is{} teardown)report.Teardowns.Add(teardown);
            var applied=session.TryApplyPrograms(1,alternate,settings,effects,defaultSource);Check("program-library-swap",applied.Applied&&applied.Revision==2&&applied.PreviousTeardown?.Live==0&&!applied.Frame!.ColorRgba.SequenceEqual(held.ColorRgba),"A valid library update replaces the active renderer at its completed frame boundary.");report.Teardowns.Add(applied.PreviousTeardown!);session.Dispose();report.Teardowns.Add(session.Resources());
        }
        var builder=new ColorPipelineBuilder();var plan=builder.Build(builder.ToneMap("encode",builder.SceneColor));var payload=DevelopmentPipelinePackage.Create(paths.MaterialPackage!,null,settings,paths,effects.EffectsCompute,plan,library);File.WriteAllBytes(Path.Combine(output,"pipeline.dpv3"),payload);
        Check("program-dpv3-owned-checks",DevelopmentMaterialProgramPackageChecks.Verify(payload)>=7,"DPV3 owns current uniforms, all Cook products and Texture FTX2; corrupt/truncated/expanded compression is rejected.");
        var owned=DevelopmentPipelinePackage.Load(payload);Check("program-dpv3-declarations",owned.PayloadVersion==3&&owned.MaterialPrograms!.Defaults.All(p=>p.Value.ContentSha256==library.Defaults[p.Key].ContentSha256)&&payload.Length<=524288,"Outer Visual encoding and 512KiB budget are unchanged.");
        var folders=Directory.EnumerateDirectories(output,"cook-*").ToArray();try
        {
            foreach(var folder in folders)Directory.Move(folder,folder+"-detached");
            for(int run=0;run<2;run++){using var renderer=(run==0?owned:DevelopmentPipelinePackage.Load(payload)).CreateRenderer();var frame=renderer.CapturePipelineDevelopment(defaultSource);MaterialEmissionCheck("program-dpv3-detached-oracle-"+run,frame,renderer.ReadPipelineTensor("extracted"),library.Defaults["left"],library.Defaults["right"]);Check("program-dpv3-exact-image-"+run,frame.ColorRgba.SequenceEqual(baselineColor),"Fresh owned renderer runs with every original Cook folder unavailable.");SaveCompositionCapture("program-dpv3-"+run,renderer.CapturePipeline(defaultSource),report,output);report.Captures[^1]=report.Captures[^1] with{MaterialPrograms=renderer.InspectMaterialPrograms()};renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        }
        finally{foreach(var folder in folders)if(Directory.Exists(folder+"-detached"))Directory.Move(folder+"-detached",folder);}
        Check("program-native-reclaimed",report.Teardowns.All(r=>r.Live==0&&r.AllocationBytes==0),"Active, replaced, rejected and detached renderers reclaim native buffers/images/pipelines/descriptors.");
    }

    private static void MaterialTextureBudgetChecks(ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, ForwardFrameInput source, PipelineReport report)
    {
        const long fixedLimit = 64L << 20;
        var texture = ProgramTexture(TextureColorSpace.Srgb, 90, 120, 150, 1024, 1024, false);
        var smallBudget = new RenderBudgetPolicy(nativeBytes: 256L << 20, inputBytes: 6L << 20);
        var largeBudget = new RenderBudgetPolicy(nativeBytes: 256L << 20, inputBytes: 96L << 20);
        ForwardFrameInput Input(int count, RenderBudgetPolicy? policy, int first = 0) => source with
        {
            Scene = source.Scene with
            {
                DeviceBudget = policy,
                Materials = Enumerable.Range(first, count).Select(i => source.Scene.Materials[0] with
                {
                    Id = $"texture-budget-{i}", BaseTexture = texture
                }).ToArray(),
                Instances = [source.Scene.Instances[0]]
            }
        };

        using (var renderer = new ForwardRenderer(paths, settings, effects))
        {
            var frame = renderer.CapturePipeline(Input(1, null));
            var pixels = renderer.ReadPipelineTensor("extracted");
            var held = renderer.Resources();
            foreach (int count in new[] { 1, 16 })
            {
                // The subsequent check still requires a DeviceBudget pipeline to draw a budgeted scene.
                string code = "SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED";
                try
                {
                    _ = renderer.CapturePipeline(Input(count, largeBudget));
                    Check($"program-standard-budget-accepts-{count}", false, "Expected the next, independent scene/pipeline check.");
                }
                catch (RenderContractException e) when (e.Code == code)
                {
                    Check($"program-standard-budget-accepts-{count}", renderer.Resources() == held && e.Message.Contains(RenderBudgetPipelineDiagnostics.SkeletonDeclaration, StringComparison.Ordinal),
                        $"total texture bytes={(long)count * texture.LogicalBytes}; reached {e.Message}");
                }
            }
            MaterialTextureBudgetRejection("program-standard-budget-over", () => renderer.CapturePipeline(Input(17, largeBudget)),
                "texture-budget-16", 17L * texture.LogicalBytes, fixedLimit, "fixed 64 MiB limit");
            MaterialTextureBudgetRejection("program-standard-scene-budget-smaller", () => renderer.CapturePipeline(Input(1, smallBudget, 1)),
                "texture-budget-1", 2L * texture.LogicalBytes, smallBudget.InputBytes, "scene budget");
            var current = renderer.Resources();
            bool retained = renderer.ReadPipelineTensor("extracted").SequenceEqual(pixels);
            Check("program-budget-retained-frame-and-resources", current == held && retained,
                $"Prior frame tick={frame.Binding.Tick}; live={current.Live}; allocationBytes={current.AllocationBytes}; submitted={current.SubmittedSerial}; retained pixels={retained}.");
            renderer.Dispose();
            report.Teardowns.Add(renderer.Resources());
        }

        foreach (var pipelineBudget in new[] { smallBudget, largeBudget })
        {
            var builder = new ColorPipelineBuilder();
            builder.UseDeviceBudget(pipelineBudget);
            var plan = builder.Build(builder.ToneMap("encode", builder.SceneColor));
            using var renderer = new ForwardRenderer(paths, settings, effects with { ColorPipeline = plan });
            _ = renderer.CapturePipeline(Input(1, largeBudget));
            var held = renderer.Resources();
            bool pipelineIsSmaller = pipelineBudget == smallBudget;
            var sceneBudget = pipelineIsSmaller ? largeBudget : smallBudget;
            string limitSource = pipelineIsSmaller ? "pipeline budget" : "scene budget";
            MaterialTextureBudgetRejection($"program-device-{limitSource.Replace(' ', '-')}-smaller",
                () => renderer.CapturePipeline(Input(1, sceneBudget, 1)),
                "texture-budget-1", 2L * texture.LogicalBytes, smallBudget.InputBytes, limitSource);
            Check($"program-device-retained-{limitSource.Replace(' ', '-')}", renderer.Resources() == held,
                $"live={held.Live}; allocationBytes={held.AllocationBytes}; submitted={held.SubmittedSerial}.");
            renderer.Dispose();
            report.Teardowns.Add(renderer.Resources());
        }
    }

    private static void MaterialTextureBudgetRejection(string name, Action action, string materialId, long total, long limit, string source)
    {
        try { action(); }
        catch (RenderContractException e) when (e.Code == "MATERIAL_PROGRAM_TEXTURE_BUDGET")
        {
            Check(name, e.Message == $"MATERIAL_PROGRAM_TEXTURE_BUDGET: Material '{materialId}': total texture bytes={total}, limit bytes={limit} ({source}). Reduce texture bytes or use a scene RenderBudgetPolicy and a compatible DeviceBudget pipeline with enough input budget. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}",
                e.Message);
            return;
        }
        Check(name, false, "Expected MATERIAL_PROGRAM_TEXTURE_BUDGET.");
    }
}
