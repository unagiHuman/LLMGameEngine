using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static byte[] Checker(int width,int height)
    {
        var pixels=new byte[width*height*4];for(int y=0;y<height;y++)for(int x=0;x<width;x++){int i=(y*width+x)*4;pixels[i]=(byte)((x+y)%2==0?32:224);pixels[i+1]=(byte)(x%3*80);pixels[i+2]=(byte)(y%3*80);pixels[i+3]=255;}return pixels;
    }
    private static void ExpansionCpuChecks()
    {
        byte[] pixels=[0,0,0,255,255,255,255,255];var texture=new Texture2DAsset(2,1,pixels,filter:TextureFilter.Linear,generateMips:true);pixels[0]=255;
        Check("texture-own-source",texture.CopyMip(0)[0]==0,"Caller bytes copied.");var publicCopy=texture.CopyMip(0);publicCopy[0]=255;Check("texture-own-export",texture.CopyMip(0)[0]==0,"Export isolated.");
        Check("texture-srgb-mip",Math.Abs(texture.CopyMip(1)[0]-188)<=1,"Linear-light average of black and white encoded to sRGB.");
        Check("texture-linear-reference",Math.Abs(texture.Sample(new(.5f,.5f)).X-.5f)<1e-6,"sRGB decoded before filtering.");
        var odd=new Texture2DAsset(3,5,Checker(3,5),generateMips:true);Check("texture-odd-mips",odd.Extent(1)==(1,2)&&odd.Extent(2)==(1,1),"Vulkan floor mip dimensions.");
        var repeat=new Texture2DAsset(2,1,[0,0,0,255,255,255,255,255],address:TextureAddress.Repeat);Check("texture-repeat-negative",repeat.Sample(new(-.25f,.5f)).X==1,"Negative UV wraps.");
        var payload=ForwardTexturePayload.Encode(odd);Check("texture-payload-roundtrip",ForwardTexturePayload.Decode(payload).ContentSha256==odd.ContentSha256,"Extent, mip and settings reconstructed.");
        var narrow=new Texture2DAsset(1,15,Checker(1,15),generateMips:true);Check("texture-narrow-mips",narrow.MipCount==4&&narrow.Extent(3)==(1,1),"Non-square chain.");
        Check("texture-identity-layout",new Texture2DAsset(1,2,[0,0,0,255,255,255,255,255]).ContentSha256!=repeat.ContentSha256,"Same bytes different extent/address are distinct.");
        Reject("texture-size",()=>new Texture2DAsset(1025,1,new byte[4100]));Reject("texture-filter",()=>new Texture2DAsset(1,1,[0,0,0,255],filter:(TextureFilter)9));Reject("texture-nonfinite-uv",()=>texture.Sample(new(float.NaN,0)));Reject("texture-mip-range",()=>texture.CopyMip(2));
        Reject("texture-reload-budget",()=>ForwardTexturePayload.Encode(new Texture2DAsset(512,512,new byte[512*512*4])));
        var material=new ForwardMaterial("cpu",Vector4.One,0,.5f,[255,255,255,255],new string('0',64),"cpu"){BaseTexture=odd};
        string json=JsonSerializer.Serialize(new ForwardScene([ForwardGeometry.Quad("cpu")],[material],[new(1,0,0,Matrix4x4.Identity,false,"cpu")],ForwardCamera.Patch),ExpansionJson.Default.ForwardScene);
        var restored=JsonSerializer.Deserialize(json,ExpansionJson.Default.ForwardScene)!;Check("texture-scene-json",restored.Materials[0].BaseTexture!.ContentSha256==odd.ContentSha256,"NativeAOT source-generated Scene serialization preserves pixels/settings.");
        var fragment=MaterialShaderAuthoring.Fragment();var vertex=MaterialShaderAuthoring.Vertex();Check("material-stage-ir",fragment.Stage==ShaderStage.Fragment&&vertex.Stage==ShaderStage.Vertex&&fragment.IrSchemaVersion==2,"Explicit schema2 graphics stages.");
        Check("material-ir-roundtrip",ShaderProgram.ParseJson(fragment.CanonicalJson).IrSha256==fragment.IrSha256&&ShaderProgram.ParseJson(vertex.CanonicalJson).IrSha256==vertex.IrSha256,"Graphics assets roundtrip.");
        Check("material-fragment-generation",ShaderCompiler.Generate(fragment).Success,"Fragment stage capability selected.");Check("material-vertex-generation",ShaderCompiler.Generate(vertex).Success,"Vertex stage capability selected.");
        var map=MaterialShaderAuthoring.SourceMap(fragment,vertex);Check("material-combined-source-map",map.Length==fragment.Nodes.Length+vertex.Nodes.Length&&map.Where(m=>m.Stage==ShaderStage.Vertex).Min(m=>m.GeneratedLineStart)>map.Where(m=>m.Stage==ShaderStage.Fragment).Max(m=>m.GeneratedLineEnd),"Combined compiler coordinates retain graphics stage and original C# nodes.");
        Reject("post-reject-fragment",()=>PostShaderAuthoring.Generate(fragment));
    }
    private static ForwardFrameInput TextureInput(string buildHash,Texture2DAsset texture,int uvScale=1)
    {
        var mesh=ForwardReloadPayload.FixtureQuad("texture-quad",1);mesh=mesh with{Vertices=mesh.Vertices.Select(v=>new ForwardVertex(new(v.Position.X,v.Position.Y,.5f),v.Normal,v.Uv*uvScale)).ToArray()};
        string canonical="texture-probe-state",state=Hash(Encoding.UTF8.GetBytes(canonical));var material=new ForwardMaterial("texture-material",Vector4.One,0,.5f,[255,255,255,255],texture.ContentSha256,"TextureInput"){BaseTexture=texture};
        var camera=ForwardCamera.Patch with{LightIntensity=0,Ambient=1};return new(new("texture-expansion",buildHash,canonical,state,texture.ContentSha256,0,1,1),new([mesh],[material],[new(77,0,0,Matrix4x4.Identity,false,"texture-object")],camera),"Desktop",false,false,[]);
    }
    private static void ExpansionGpuChecks(ForwardShaderPaths legacy,MaterialShaderPackage package,RenderPipelineShaderPaths effects,string? warmPath,PipelineReport report,string output)
    {
        var paths=legacy with{MaterialPackage=package};
        foreach(var (id,w,h,filter,address,mips,scale) in new[]{("nearest",3,5,TextureFilter.Nearest,TextureAddress.Clamp,false,1),("linear",16,8,TextureFilter.Linear,TextureAddress.Clamp,false,1),("repeat",8,4,TextureFilter.Linear,TextureAddress.Repeat,false,2),("mip",1024,1024,TextureFilter.Linear,TextureAddress.Clamp,true,1)})
        {
            byte[] bytes=id=="mip"?Enumerable.Range(0,w*h).SelectMany(i=>new byte[]{(byte)((i/w+i%w)%2*255),(byte)((i/w+i%w)%2*255),(byte)((i/w+i%w)%2*255),255}).ToArray():Checker(w,h);
            var texture=new Texture2DAsset(w,h,bytes,filter:filter,address:address,generateMips:mips);var renderer=new ForwardRenderer(paths);
            try
            {
                var frame=renderer.Capture(TextureInput(report.BuildHash,texture,scale));double maximum=0;
                for(int y=0;y<frame.Height;y++)for(int x=0;x<frame.Width;x++)
                {
                    int i=(y*frame.Width+x)*4;var sampled=texture.Sample(new((x+.5f)/frame.Width*scale,(y+.5f)/frame.Height*scale),id=="mip"?2:0);
                    float[] linear=[sampled.X,sampled.Y,sampled.Z];for(int c=0;c<3;c++){byte expected=(byte)Math.Clamp((int)MathF.Round(RenderMath.EncodeSrgb(linear[c]/(1+linear[c]))*255),0,255);maximum=Math.Max(maximum,Math.Abs(frame.ColorRgba[i+c]-expected));}
                }
                Check("texture-gpu-"+id,maximum<=2,"Independent CPU sample/tone max channel delta="+maximum);Check("texture-gpu-ids-"+id,frame.ObjectIds.All(value=>value==77),"Shader retains IDs.");
                PngCapture.Write(Path.Combine(output,"texture-"+id+".png"),frame.ColorRgba,frame.Width,frame.Height);
                Check("texture-native-bytes-"+id,frame.NativeBindings.Single(a=>a.Kind=="texture").LogicalBytes==(ulong)texture.LogicalBytes,"All mip logical bytes reported.");
            }
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());Check("texture-dispose-"+id,renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Resources reclaimed.");}
        }
        var initialTexture=new Texture2DAsset(4,8,Checker(4,8));var initial=TextureInput(report.BuildHash,initialTexture);var reload=new ForwardRenderer(paths);
        try
        {
            var before=reload.CaptureDevelopment(initial);var changed=new Texture2DAsset(8,4,Checker(8,4),filter:TextureFilter.Linear,generateMips:true);byte[] payload=ForwardTexturePayload.Encode(changed);string hash=ForwardReloadPayload.Hash(payload);
            var next=initial with{Binding=initial.Binding with{AssetHash=hash,RenderEpoch=2},Scene=initial.Scene with{Materials=[ForwardTexturePayload.Apply(initial.Scene.Materials[0],payload,2,hash)]}};
            var accepted=reload.TryReload(new("texture","texture-material",2,hash,hash,payload,1),next);Check("texture-reload-v2",accepted.Observation.Accepted&&accepted.Capture is not null&&!before.ColorRgba.SequenceEqual(accepted.Capture.ColorRgba),"Texture shape/filter/mip exchange changes pixels.");
            var preview=reload.PrepareDevelopmentPreview();var color=reload.CaptureDevelopmentPreview(preview,new(next.Binding,next.Scene.Camera,next.Scene.Instances,next.Profile,next.ShadowEnabled,next.Instanced,next.Ui));Check("texture-prepared-preview",color.ColorRgba.SequenceEqual(accepted.Capture!.ColorRgba),"Prepared static asset binding refreshed.");
            _=reload.CaptureDevelopment(next);var bad=payload.ToArray();bad[0]=0;string badHash=ForwardReloadPayload.Hash(bad);var rejected=reload.TryReload(new("texture","texture-material",2,badHash,badHash,bad,2),next with{Binding=next.Binding with{RenderEpoch=3,AssetHash=badHash}});Check("texture-reload-rejected-old",!rejected.Observation.Accepted&&rejected.Capture!.ColorRgba.SequenceEqual(accepted.Capture!.ColorRgba),"Malformed candidate retains old frame.");
            byte[] fragment="{}"u8.ToArray();
            string fragmentHash=ForwardReloadPayload.Hash(fragment);var legacyRejected=reload.TryReload(new("forward-fragment","forward-fragment",1,ForwardReloadPayload.OriginalSourceSha256,fragmentHash,fragment,2),next);
            Check("material-legacy-fragment-rejected",!legacyRejected.Observation.Accepted&&legacyRejected.Observation.Code=="MATERIAL_LEGACY_FRAGMENT_RELOAD"&&legacyRejected.Capture!.ColorRgba.SequenceEqual(accepted.Capture!.ColorRgba),"sRGB package cannot be replaced by double-decoding legacy fragment.");
        }
        finally{reload.Dispose();report.Teardowns.Add(reload.Resources());Check("texture-reload-dispose",reload.Resources().Live==0&&reload.Resources().AllocationBytes==0,"Candidate and active resources reclaimed.");}
        MaterialCandidateChecks(paths,package,effects,warmPath,report,output);
    }
    private static void MaterialCandidateChecks(ForwardShaderPaths paths,MaterialShaderPackage package,RenderPipelineShaderPaths effects,string? warmPath,PipelineReport report,string output)
    {
        if(warmPath is null)throw new RenderContractException("VERIFY_WARM_MATERIAL_REQUIRED");var warm=MaterialShaderPackage.Load(warmPath);
        var settings=new RenderPipelineSettings(32,24,64,48,true,1,.6f,1.2f,1.1f,.8f,true);var input=Input(report.BuildHash);
        using var session=new PipelineDevelopmentSession(paths,settings,effects);var first=session.Capture(input);
        var conflict=session.TryApplyMaterial(0,warm,settings,effects,input);Check("material-revision-conflict",!conflict.Applied&&session.Revision==1&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Stale revision retains active image.");
        var invalid=session.TryApplyMaterial(1,warm,settings with{RenderWidth=0},effects,input);Check("material-invalid-settings-old",!invalid.Applied&&session.Revision==1&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Settings rejection retains active material.");
        var failed=session.TryApplyMaterial(1,warm,settings,effects,input with{Binding=input.Binding with{StateSha256="invalid"}});Check("material-failed-candidate-old",!failed.Applied&&session.Revision==1&&failed.CandidateTeardown?.Live==0&&failed.CandidateTeardown.AllocationBytes==0&&session.Capture(input).ColorRgba.SequenceEqual(first.ColorRgba),"Candidate failure reclaims resources and retains active image.");
        var applied=session.TryApplyMaterial(1,warm,settings,effects,input);Check("material-candidate-apply",applied.Applied&&applied.Revision==2&&applied.PreviousTeardown?.Live==0&&applied.PreviousTeardown.AllocationBytes==0&&applied.Frame!.Binding==input.Binding&&!applied.Frame.ColorRgba.SequenceEqual(first.ColorRgba),"Cooked fragment and vertex candidate rendered before publication.");
        PngCapture.Write(Path.Combine(output,"material-warm-stretch.png"),applied.Frame!.ColorRgba,64,48);
        var restored=session.TryApplyMaterial(2,package,settings,effects,input);Check("material-restored",restored.Applied&&restored.Frame!.ColorRgba.SequenceEqual(first.ColorRgba),"Original owned package reproduces exact pixels.");
        foreach(var teardown in new[]{failed.CandidateTeardown,applied.PreviousTeardown,restored.PreviousTeardown})if(teardown is not null)report.Teardowns.Add(teardown);
        session.Dispose();report.Teardowns.Add(session.Resources());Check("material-session-dispose",session.Resources().Live==0&&session.Resources().AllocationBytes==0,"All active and candidate resources retired.");
        string source=Path.GetDirectoryName(package.PackagePath)!,bad=Path.Combine(output,"corrupt-material");Directory.CreateDirectory(bad);
        foreach(string file in Directory.EnumerateFiles(source))File.Copy(file,Path.Combine(bad,Path.GetFileName(file)));
        string manifestPath=Path.Combine(bad,"package.json"),binaryPath=Path.Combine(bad,"fragment.spv");var owned=MaterialShaderPackage.Load(manifestPath);byte[] binary=File.ReadAllBytes(binaryPath);binary[^1]^=1;File.WriteAllBytes(binaryPath,binary);
        ShaderReject("material-corrupt-product",()=>MaterialShaderPackage.Load(manifestPath));
        using(var renderer=new ForwardRenderer(paths with{MaterialPackage=owned})){Check("material-owned-product",renderer.Capture(input).ColorRgba.Length==256*256*4,"Loaded package owns validated binary, independent of later file edits.");renderer.Dispose();report.Teardowns.Add(renderer.Resources());Check("material-owned-dispose",renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Owned package renderer reclaimed.");}
        File.Copy(Path.Combine(source,"fragment.spv"),binaryPath,true);var root=JsonNode.Parse(File.ReadAllText(manifestPath))!;root["products"]![0]=null;File.WriteAllText(manifestPath,root.ToJsonString());Reject("material-null-product",()=>MaterialShaderPackage.Load(manifestPath));
        File.Copy(Path.Combine(source,"package.json"),manifestPath,true);root=JsonNode.Parse(File.ReadAllText(manifestPath))!;root["unexpected"]=1;File.WriteAllText(manifestPath,root.ToJsonString());Reject("material-unknown-schema",()=>MaterialShaderPackage.Load(manifestPath));
    }
}

[JsonSourceGenerationOptions(IncludeFields=true,PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ForwardScene))]
internal partial class ExpansionJson:JsonSerializerContext;
