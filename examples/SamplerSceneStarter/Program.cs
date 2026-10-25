using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args.Length is not(4 or 5))throw new Exception("Usage: SamplerSceneStarter engine-root|material-package shaders new-output old-material-package [model.gltf]");
string output=Path.GetFullPath(args[2]);if(Directory.Exists(output))throw new Exception("OUTPUT_EXISTS");Directory.CreateDirectory(output);
string Shader(string name)=>Path.Combine(args[1],name);
var package=File.Exists(args[0])?MaterialShaderPackage.Load(args[0]):ShaderDevelopmentCooker.CookMaterialToDirectory(MaterialShaderAuthoring.Fragment(),MaterialShaderAuthoring.Vertex(),args[0],Path.Combine(output,"material"));
var oldPackage=MaterialShaderPackage.Load(args[3]);
if(!package.SupportsIndependentBaseSampler||oldPackage.SupportsIndependentBaseSampler)throw new Exception("SAMPLER_PACKAGE_VERSION");
ForwardShaderPaths Paths(MaterialShaderPackage p)=>new(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=p};
byte[] pixels=new byte[16*16*4];for(int y=0;y<16;y++)for(int x=0;x<16;x++)
{int i=(y*16+x)*4;pixels[i]=(byte)(x<8?255:0);pixels[i+1]=(byte)(y<8?255:0);pixels[i+2]=(byte)(((x/2+y/2)%2)*255);pixels[i+3]=255;}
var legacy=new Texture2DAsset(16,16,pixels,TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat,true);
var independent=new Texture2DAsset(16,16,pixels,TextureColorSpace.Srgb,new(TextureFilter.Nearest,TextureFilter.Linear,TextureMipFilter.None));
uint epoch=1;var reports=new List<string>();int maximumError=0,samples=0,caseNumber=0;
byte[] legacyCapture;
var oldRenderer=new ForwardRenderer(Paths(oldPackage));
try
{
    legacyCapture=Draw(oldRenderer,legacy,4).ColorRgba;
    var accepted=oldRenderer.Resources();bool rejected=false;
    try{_ = Draw(oldRenderer,independent,4);}catch(RenderContractException e)when(e.Code=="TEXTURE_SAMPLER_SHADER_VERSION"){rejected=true;}
    if(!rejected||!Draw(oldRenderer,legacy,4).ColorRgba.AsSpan().SequenceEqual(legacyCapture)||oldRenderer.Resources().AllocationBytes!=accepted.AllocationBytes)
        throw new Exception("OLD_SHADER_SAMPLER_REJECTION");
}
finally{oldRenderer.Dispose();}
if(oldRenderer.Resources().Live!=0)throw new Exception("OLD_SHADER_RETAINED");
var renderer=new ForwardRenderer(Paths(package));
try
{
    var legacyNew=Draw(renderer,legacy,4);int legacyError=legacyNew.ColorRgba.Zip(legacyCapture,(a,b)=>Math.Abs(a-b)).Max();
    if(legacyError>1)throw new Exception("LEGACY_SAMPLER_CHANGED "+legacyError);
    int[] mins=[9728,9729,9984,9985,9986,9987],wraps=[33071,10497,33648];
    foreach(int min in mins)foreach(int mag in new[]{9728,9729})foreach(int u in wraps)foreach(int v in wraps)
    {
        var image=new ImageAsset(16,16,pixels,new string('0',64));
        var descriptor=GltfTextureSampling.Sampler(new(image,mag,min,u,v));
        var texture=image.ToTexture(descriptor);
        foreach(float span in new[]{4f,40f})
        {
            var capture=Draw(renderer,texture,span);float lod=MathF.Log2(16*span/256);int error=0;
            foreach(int y in new[]{1,3,23,67,119,179,237})foreach(int x in new[]{13,15,17,43,91,141,193,229})
            {
                if(capture.ObjectIds[y*256+x]!=1)throw new Exception("SAMPLER_QUAD_NOT_VISIBLE");
                var color=texture.Sample(new(-1.75f+span*(x+.5f)/256,-.125f+span*(y+.5f)/256),lod);
                float[] channels=[color.X,color.Y,color.Z];
                for(int c=0;c<3;c++)error=Math.Max(error,Math.Abs(capture.ColorRgba[(y*256+x)*4+c]-Encode(channels[c])));
                samples++;
            }
            maximumError=Math.Max(maximumError,error);
            if(error>3)throw new Exception($"GPU_CPU_SAMPLER min={min} mag={mag} u={u} v={v} span={span} maxByteError={error}");
            string label=$"case-{caseNumber:D3}-"+(span==4?"mag":"min");
            if(caseNumber is 0 or 13 or 72 or 86)Png.Write(Path.Combine(output,label+".png"),capture.ColorRgba,capture.Width,capture.Height);
            reports.Add("{\"case\":"+caseNumber+",\"min\":"+min+",\"mag\":"+mag+",\"u\":"+u+",\"v\":"+v+",\"span\":"+span.ToString("R",CultureInfo.InvariantCulture)
                +",\"maxByteError\":"+error+",\"textureSha256\":\""+texture.ContentSha256+"\",\"rgbaSha256\":\""+GameFormat.Hash(capture.ColorRgba)+"\"}");
        }
        caseNumber++;
    }
}
finally{renderer.Dispose();}
var resources=renderer.Resources();if(resources.Live!=0||resources.AllocationBytes!=0)throw new Exception("SAMPLER_GPU_RETAINED");
File.WriteAllText(Path.Combine(output,"gpu.json"),"{\"status\":\"passed\",\"width\":256,\"height\":256,\"samplerCases\":"+caseNumber+",\"samples\":"+samples+",\"maximumByteError\":"+maximumError
    +",\"created\":"+resources.Created+",\"destroyed\":"+resources.Destroyed+",\"allocationBytes\":0,\"oldShaderRejectedSafely\":true,\"legacyImageRetained\":true,\"cases\":["+string.Join(',',reports)+"]}");
Console.WriteLine($"GPU samplers: {caseNumber} configurations x mag/min, {samples} pixels checked, max byte error {maximumError}, {resources.Created}/{resources.Destroyed} resources released.");
if(args.Length==5)ImportedScene.Check(args[4],Paths(package),Path.Combine(output,"imported"));

byte Encode(float linear){float mapped=linear/(1+linear);float srgb=mapped<=.0031308f?12.92f*mapped:1.055f*MathF.Pow(mapped,1/2.4f)-.055f;return(byte)Math.Clamp((int)MathF.Round(srgb*255),0,255);}
ForwardFrameCapture Draw(ForwardRenderer target,Texture2DAsset texture,float span)
{
    Vector2 U(float x,float y)=>new(-1.75f+x*span,-.125f+y*span);
    ForwardVertex[] vertices=[new(new(-1,-1,0),Vector3.UnitZ,U(0,0)),new(new(1,-1,0),Vector3.UnitZ,U(1,0)),new(new(1,1,0),Vector3.UnitZ,U(1,1)),new(new(-1,1,0),Vector3.UnitZ,U(0,1))];
    string meshHash=GameFormat.Hash(MemoryMarshal.AsBytes(vertices.AsSpan()));
    var mesh=new ForwardMesh("quad",vertices,[0,1,2,0,2,3],meshHash,"SamplerSceneStarter");
    var material=new ForwardMaterial("material",Vector4.One,0,.5f,[255,255,255,255],texture.ContentSha256,"SamplerSceneStarter"){BaseTexture=texture};
    var scene=new ForwardScene([mesh],[material],[new(1,0,0,Matrix4x4.Identity,false,"quad")],ForwardCamera.Patch with{Ambient=1,LightIntensity=0,Exposure=1});
    string hash=GameFormat.Hash("{}");var identity=new ForwardBinding("sampler-starter",hash,"{}",hash,GameFormat.Hash(meshHash+texture.ContentSha256),0,1,epoch++);
    return target.Capture(new(identity,scene,"Desktop",false,true,[]));
}
