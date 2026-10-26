using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly RenderBudgetPolicy Phase2Budget=new(2L*1024*1024*1024,256L*1024*1024);
    private static int EngineLimitsPhase2ARun(string[] args)
    {
        string output=Path.GetFullPath(args[0]),shaders=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=new string('a',64)};
        try
        {
            var input=Input(report.BuildHash);var source=input.Scene;
            var big=Phase2Grid();big.Validate(Phase2Budget);EngineLimitsReject("旧Mesh頂点・index上限",()=>big.Validate());
            using(var hasher=new RenderMeshContentHasher(Phase2Budget))Check("10万頂点hash",hasher.Compute(big.Vertices,big.Indices)==RenderSceneDocument.FromScene(source with{DeviceBudget=Phase2Budget,Meshes=[big],Instances=[source.Instances[0] with{MeshIndex=0,MaterialIndex=0}]}).ToForwardScene().Meshes[0].AssetSha256,"頂点とindexの順序を保つSHA-256。");
            var meshes=Enumerable.Range(0,129).Select(i=>i==0?big:source.Meshes[0] with{Id="mesh"+i}).ToArray();
            var materials=Enumerable.Range(0,129).Select(i=>source.Materials[0] with{Id="material"+i}).ToArray();
            var instances=Enumerable.Range(0,20000).Select(i=>new ForwardInstance((uint)i+1,i==0?0:1+i%128,i%129,Matrix4x4.Identity,false,"instance"+i){MotionIdentity="owner:"+i}).ToArray();
            var scene=new ForwardScene(meshes,materials,instances,ForwardCamera.Patch){DeviceBudget=Phase2Budget};scene.Validate();
            EngineLimitsReject("旧Scene件数",()=>(scene with{DeviceBudget=null}).Validate());
            EngineLimitsReject("入力予算拒否",()=>(scene with{DeviceBudget=new(Phase2Budget.NativeBytes,1024)}).Validate());
            EngineLimitsReject("index整合維持",()=> (big with{Indices=[0,1,100000]}).Validate(Phase2Budget));
            var document=RenderSceneDocument.FromScene(scene);var restored=RenderSceneDocumentJson.Parse(document.CanonicalJson,Phase2Budget);
            Check("Scene schema10往復",document.JsonSchemaVersion==10&&restored.Sha256==document.Sha256&&restored.ToForwardScene().Instances.Length==20000,"明示capability・読込予算・canonical hashを保持。");
            EngineLimitsReject("旧Scene reader拒否",()=>RenderSceneDocumentJson.Parse(document.CanonicalJson));
            EngineLimitsReject("読込側予算拒否",()=>RenderSceneDocumentJson.Parse(document.CanonicalJson,new(1024,1024)));
            File.WriteAllText(Path.Combine(output,"scene-hash.txt"),document.Sha256);
            var frame=input with{Scene=scene};var motion=RenderMotionTable.Create(frame,frame,16,16);
            Check("Motion2万件",motion.ObjectCount==20000&&motion.MatchedObjects==20000&&motion.Export()[39]==20000,"件数floatとuint ID bitcastの精度契約を保持。");
            var canvas=new UiCanvas(16,16,Phase2Budget);for(int i=0;i<513;i++)canvas.AddPanel(new(0,0,1,1),Vector4.One);
            Check("UI513quad",canvas.Build().Quads.Count==513,"明示予算で旧512件を越える。");
            EngineLimitsReject("旧UI512件",()=>{var old=new UiCanvas(16,16);for(int i=0;i<513;i++)old.AddPanel(new(0,0,1,1),Vector4.One);});
            var builder=new RenderSceneBuilder(Phase2Budget);foreach(var mesh in meshes)builder.AddMesh(mesh);foreach(var material in materials)builder.AddMaterial(material);
            Check("公開SceneBuilder129資産",true,"公開C#登録で旧128件を越える。");
            var cubes=Enumerable.Range(0,6).Select(_=>{var values=new float[128*128*4];for(int i=3;i<values.Length;i+=4)values[i]=1;return values;}).ToArray();
            var cube=new TextureCubeAsset(128,cubes,Phase2Budget);Check("Cube128",cube.Size==128&&cube.LogicalBytes==128*128*96,"旧64軸を明示予算で拡張。");
            EngineLimitsReject("旧Cube64軸",()=>_=new TextureCubeAsset(128,cubes));
            using var cooker=new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(),Path.Combine(output,"cook"));
            var graph=new ShaderGraphBuilder();var motionProgram=graph.Build("phase2Motion",graph.SampleMotion(graph.Motion2D("motion"),graph.Input<ShaderFloat2>("uv")));
            var motionPackage=cooker.Cook(motionProgram,RenderShaderKind.Compute).Package;
            var scalar=cooker.Cook(EngineLimitsScalar(),RenderShaderKind.Compute).Package;
            var package=cooker.CookMaterial(MaterialShaderAuthoring.Fragment()).Package;
            var programs=new Dictionary<string,MaterialShaderPackage>{{"p",package}};var defaults=Enumerable.Range(0,129).ToDictionary(i=>"material"+i,_=>new MaterialProgramBinding("p"));
            var library=new MaterialProgramLibrary(programs,defaults,null,Phase2Budget);string libraryPath=Path.Combine(output,"library.json");File.WriteAllText(libraryPath,MaterialProgramLibraryJson.Write(library));
            Check("Material129保存往復",MaterialProgramLibraryJson.Load(libraryPath,Phase2Budget).Defaults.Count==129,"schema7・明示予算でProgram8のABIを保つ。");
            EngineLimitsReject("旧Material128",()=>_=new MaterialProgramLibrary(programs,defaults));EngineLimitsReject("旧library reader拒否",()=>MaterialProgramLibraryJson.Load(libraryPath));
            Phase2Geometry(scalar,output);
            foreach(var device in EngineLimitsDevices(output))Phase2Gpu(frame,canvas.Build(),shaders,device,report,output,motionPackage);
            Check("全資源回収",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"候補と両GPUのnative所有を全回収。");report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }
    private static ForwardMesh Phase2Grid()
    {
        const int w=400,h=250;var vertices=new ForwardVertex[w*h];var indices=new uint[(w-1)*(h-1)*6];int n=0;
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)vertices[y*w+x]=new(new(-.9f+1.8f*x/(w-1),-.9f+1.8f*y/(h-1),.5f),Vector3.UnitZ,new((float)x/(w-1),(float)y/(h-1)));
        for(int y=0;y<h-1;y++)for(int x=0;x<w-1;x++){uint a=(uint)(y*w+x),b=a+w;indices[n++]=a;indices[n++]=b;indices[n++]=a+1;indices[n++]=a+1;indices[n++]=b;indices[n++]=b+1;}
        using var hasher=new RenderMeshContentHasher(Phase2Budget);return new("large-grid",vertices,indices,hasher.Compute(vertices,indices),"Phase2Grid");
    }
    private static ColorPipelinePlan Phase2Plan(RenderBudgetPolicy policy,PostShaderPackage? motion=null)
    {
        var b=new ColorPipelineBuilder();b.UseDeviceBudget(policy);
        if(motion is not null)b.Compute("motion",motion,b.StorageBuffer("motion",RenderBufferExtent.Render),samples:new Dictionary<string,ColorSampleBinding>{{"motion",ColorSampleBinding.Motion(b.SceneMotion)}});
        return b.Build(b.ToneMap("tone",b.SceneColor));
    }
    private static void Phase2Geometry(PostShaderPackage scalar,string output)
    {
        var b=new ColorPipelineBuilder();b.UseDeviceBudget(Phase2Budget);var vertices=b.StorageBuffer("vertices",new(800,250),RenderBufferUsage.All|RenderBufferUsage.VertexRead);
        b.Compute("vertices",scalar,vertices,new Dictionary<string,float[]>{{"gain",[.25f]}});b.GeometryVertices("large-grid",vertices,new(new(-1,-1,0),new(1,1,1)));b.RequireWorldSpaceFixedGrid("large-grid",vertices,400,250,1);
        var plan=b.Build(b.ToneMap("tone",b.SceneColor));string path=Path.Combine(output,"geometry.json");File.WriteAllText(path,ColorPipelineJson.Write(plan));
        Check("world grid予算・schema往復",ColorPipelineJson.Write(ColorPipelineJson.Load(path))==ColorPipelineJson.Write(plan),"幅400・高さ250・10万頂点を入力予算で受理。");
        EngineLimitsReject("旧world grid入口",()=>new ColorPipelineBuilder().StorageBuffer("vertices",new(800,250),RenderBufferUsage.All|RenderBufferUsage.VertexRead));
        EngineLimitsReject("world grid overflow",()=>{var x=new ColorPipelineBuilder();x.UseDeviceBudget(Phase2Budget);_=x.StorageBuffer("overflow",new(int.MaxValue,int.MaxValue));});
        var common=new RenderAuthoringBuilder(RenderAuthoringResourceProfile.DeviceBudget,Phase2Budget);var cb=common.StorageBuffer("vertices",new(800,250),RenderAuthoringBufferUsage.All|RenderAuthoringBufferUsage.VertexRead);
        common.Compute("vertices",scalar.Program,cb,uniforms:new Dictionary<string,float[]>{{"gain",[.25f]}});common.GeometryVertices("large-grid",cb,new(new(-1,-1,0),new(1,1,1)));common.RequireWorldSpaceFixedGrid("large-grid",cb,400,250,1);
        var cp=common.Build(common.ToneMap("tone",common.SceneColor));Check("共通world grid往復",RenderAuthoringPlanJson.Parse(cp.CanonicalJson).Sha256==cp.Sha256,"共通作者schema13で新しい規模を維持。");
    }
    private static void Phase2Gpu(ForwardFrameInput frame,UiLayer overlay,string shaders,LimitsDevice device,PipelineReport report,string output,PostShaderPackage motion)
    {
        string id=device.VendorId==0x8086?"Intel":"RTX";
        var paths=EngineLimitsPaths(shaders) with{PhysicalDeviceIndex=device.Index,OverlayShaders=new(Path.Combine(shaders,"ui-overlay.vert.spv"),Path.Combine(shaders,"ui-overlay.frag.spv"))};
        var settings=new RenderPipelineSettings(16,16,16,16);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv")){ColorPipeline=Phase2Plan(Phase2Budget,motion)};
        using var renderer=new ForwardRenderer(paths,settings,effects);
        try
        {
            var capture=renderer.CapturePipeline(frame);
            _=renderer.CapturePipeline(frame);
            Check(id+"_Motion2万件GPU",renderer.InspectRenderMotion() is{ObjectCount:20000,MatchedObjects:20000,ReprojectionValid:true},"拡張storage bufferと更新descriptorで2frameを実行。");
            Check(id+"_10万頂点_2万Instance_129MeshMaterial",capture.ColorRgba.Length==1024&&renderer.InspectCpuPreparation().MeshContentSha256.Count==129,"実GPU描画と独立資産の受理。");
            foreach(int size in new[]{2048,4096})
            {
                byte[] pixels=new byte[size*size*4];for(int i=0;i<pixels.Length;i+=4){pixels[i]=128;pixels[i+1]=192;pixels[i+2]=64;pixels[i+3]=255;}
                var texture=new Texture2DAsset(size,size,pixels,TextureColorSpace.Srgb,TextureSampler.Legacy(TextureFilter.Nearest,TextureAddress.Clamp,false),Phase2Budget);
                EngineLimitsReject(id+"_旧Texture"+size,()=>_=new Texture2DAsset(size,size,pixels));
                var material=frame.Scene.Materials[0] with{BaseTexture=texture};
                var scene=frame.Scene with{Meshes=[frame.Scene.Meshes[0]],Materials=[material],Instances=[frame.Scene.Instances[0] with{MeshIndex=0,MaterialIndex=0}]};
                var textured=renderer.CapturePipeline(frame with{Scene=scene});
                Check(id+"_Texture"+size,textured.ColorRgba.Any(v=>v>0),"RGBA8を実uploadして描画。");
            }
            var ui=Enumerable.Range(0,513).Select(_=>new UiQuad(0,0,.01f,.01f,Vector4.One)).ToArray();
            _=renderer.CapturePipeline(frame with{Ui=ui,Overlay=overlay});
            Check(id+"_UI513実描画",renderer.UiObservation().Quads==513,"矩形UIと画像UIの拡張経路。");
            var textures=new UiCanvas(16,16,Phase2Budget);for(int i=0;i<33;i++)textures.AddImage(new Texture2DAsset(1,1,[(byte)i,128,64,255],TextureColorSpace.Data),new(0,0,1,1));
            _=renderer.CapturePipeline(frame with{Overlay=textures.Build()});Check(id+"_UI33Texture",renderer.UiObservation().Textures==33,"同時描画Texture32件の旧上限を越える。");
            int excessive=checked((int)renderer.Capabilities.Limits!.MaxImageDimension2D+1);
            var narrow=new Texture2DAsset(excessive,1,Enumerable.Range(0,excessive).SelectMany(_=>new byte[]{128,128,128,255}).ToArray(),TextureColorSpace.Srgb,TextureSampler.Legacy(TextureFilter.Nearest,TextureAddress.Clamp,false),Phase2Budget);
            var bad=frame.Scene with{Materials=frame.Scene.Materials.Select(m=>m with{BaseTexture=narrow}).ToArray()};
            EngineLimitsReject(id+"_device軸上限",()=>renderer.CapturePipeline(frame with{Scene=bad}));
            File.WriteAllText(Path.Combine(output,id+"-resources.json"),JsonSerializer.Serialize(renderer.Resources(),PipelineJson.Default.ForwardNativeResources));
        }
        finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
        using var session=new PipelineDevelopmentSession(paths,settings,effects);
        try
        {
            var warm=session.Capture(frame);var resources=session.Resources();long revision=session.Revision;
            var denied=session.TryApply(revision,settings,effects with{ColorPipeline=Phase2Plan(new(1024,Phase2Budget.InputBytes))},frame);
            Check(id+"_予算拒否旧owner保持",!denied.Applied&&session.Revision==revision&&session.Resources().AllocationBytes==resources.AllocationBytes&&session.Capture(frame).ColorRgba.SequenceEqual(warm.ColorRgba),denied.Code??"診断なし");
            if(denied.CandidateTeardown is{} teardown){report.Teardowns.Add(teardown);Check(id+"_拒否候補回収",teardown.Live==0&&teardown.AllocationBytes==0,"部分確保を残さない。");}
        }
        finally{session.Dispose();report.Teardowns.Add(session.Resources());}
    }
}
