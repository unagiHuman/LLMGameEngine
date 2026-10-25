using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;

internal static class SamplerChecks
{
    public static void Run(Action<bool,string> check,string output)
    {
        byte[] Resolve(string uri)=>uri=="geometry.bin"?Fixtures.Geometry:Fixtures.Png;
        int[] mins=[9728,9729,9984,9985,9986,9987],wraps=[33071,10497,33648];
        var minFilters=new[]{TextureFilter.Nearest,TextureFilter.Linear,TextureFilter.Nearest,TextureFilter.Linear,TextureFilter.Nearest,TextureFilter.Linear};
        var mipFilters=new[]{TextureMipFilter.None,TextureMipFilter.None,TextureMipFilter.Nearest,TextureMipFilter.Nearest,TextureMipFilter.Linear,TextureMipFilter.Linear};
        string hash=GameFormat.Hash("{}");var identity=new ForwardBinding("sampler-check",hash,"{}",hash,hash,0,1,1);
        int cases=0;
        for(int m=0;m<mins.Length;m++)for(int mag=9728;mag<=9729;mag++)for(int u=0;u<3;u++)for(int v=0;v<3;v++)
        {
            JsonObject model=Fixtures.Model();
            model["samplers"]=new JsonArray(new JsonObject{["minFilter"]=mins[m],["magFilter"]=mag,["wrapS"]=wraps[u],["wrapT"]=wraps[v]});
            model["textures"]![0]!["sampler"]=0;
            var asset=GltfSceneImporter.Import(Fixtures.Json(model),Resolve);
            var expected=new TextureSampler(minFilters[m],mag==9728?TextureFilter.Nearest:TextureFilter.Linear,mipFilters[m],(TextureWrap)u,(TextureWrap)v);
            var builder=new RenderSceneBuilder().AddCamera("view",ForwardCamera.Patch);
            using var binding=GltfRenderBinding.Register(asset,builder,"asset");using var instance=binding.Instantiate("one");
            var scene=builder.BuildFrame(identity,"view",shadowEnabled:false).ToForwardFrameInput().Scene;
            var texture=scene.Materials[0].BaseTexture!;
            check(texture.Sampler==expected&&texture.MipCount==(m<2?1:2),"glTF sampler "+mins[m]+"/"+mag+"/"+wraps[u]+"/"+wraps[v]);
            var payload=ForwardTexturePayload.Encode(texture);var restored=ForwardTexturePayload.Decode(payload);
            var document=RenderSceneDocument.FromScene(scene);
            check(restored.Sampler==expected&&restored.ContentSha256==texture.ContentSha256
                &&RenderSceneDocumentJson.Parse(document.CanonicalJson).Sha256==document.Sha256,"sampler payload and render-document preserve meaning "+cases);
            if(!texture.HasLegacySampler)
            {
                if(document.JsonSchemaVersion!=5||!document.Check("webgpu").Diagnostics.Any(d=>d.Code=="TARGET_TEXTURE_SAMPLER_UNSUPPORTED"))throw new Exception("advanced sampler schema/target");
                if(cases==1)File.WriteAllText(Path.Combine(output,"independent-sampler-scene.json"),document.CanonicalJson);
            }
            cases++;
        }
        check(cases==108,"all 108 core glTF sampler combinations bind");
        byte[] pixels=[255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255];
        Texture2DAsset T(TextureSampler s)=>new(2,2,pixels,TextureColorSpace.Data,s);
        var mirror=T(new(TextureFilter.Nearest,TextureFilter.Nearest,TextureMipFilter.None,TextureWrap.MirroredRepeat,TextureWrap.Clamp));
        check(mirror.Sample(new(-.1f,.1f))==new Vector4(1,0,0,1)&&mirror.Sample(new(1.1f,.1f))==new Vector4(0,1,0,1)
            &&mirror.Sample(new(2.1f,.9f))==new Vector4(0,0,1,1),"negative and multiple mirrored periods, independent V clamp");
        var repeat=T(new(TextureFilter.Nearest,TextureFilter.Nearest,TextureMipFilter.None,TextureWrap.Repeat,TextureWrap.Clamp));
        check(repeat.Sample(new(-.1f,.1f))==new Vector4(0,1,0,1),"repeat and mirrored repeat remain distinguishable");
        var mixed=T(new(TextureFilter.Nearest,TextureFilter.Linear,TextureMipFilter.None));
        check(Vector4.Distance(mixed.Sample(new(.5f,.25f),-1),new(.5f,.5f,0,1))<1e-6f&&mixed.Sample(new(.5f,.25f),1)==new Vector4(0,1,0,1),
            "independent min/mag filters without mipmaps");
        var linearMirror=T(new(TextureFilter.Linear,TextureFilter.Linear,TextureMipFilter.None,TextureWrap.MirroredRepeat,TextureWrap.Clamp));
        check(linearMirror.Sample(new(1,.25f))==new Vector4(0,1,0,1),"linear mirror seam repeats edge texel, does not wrap to opposite edge");
        byte[] stripe=Enumerable.Range(0,16).SelectMany(i=>i%2==0?new byte[]{255,0,0,255}:new byte[]{0,255,0,255}).ToArray();
        var trilinear=new Texture2DAsset(4,4,stripe,TextureColorSpace.Data,new(TextureFilter.Nearest,TextureFilter.Nearest,TextureMipFilter.Linear));
        check(Vector4.Distance(trilinear.Sample(new(.1f,.1f),.5f),new(.75f,.25f,0,1))<.003f,"nearest texels with independently linear mip interpolation");
        var payload3=ForwardTexturePayload.Encode(new Texture2DAsset(2,2,pixels,TextureColorSpace.Srgb,mixed.Sampler));
        var material=new ForwardMaterial("test",Vector4.One,0,.5f,[255,255,255,255],hash,"SamplerChecks");
        check(payload3.AsSpan(0,4).SequenceEqual("FTX3"u8)&&ForwardTexturePayload.Apply(material,payload3,3,hash).BaseTexture!.Sampler==mixed.Sampler,"FTX3 reload applies descriptor");
        string payloadHash=GameFormat.Hash(payload3);
        ForwardReloadPayload.Validate(new("texture","material",3,payloadHash,payloadHash,payload3,1));
        check(true,"FTX3 candidate validation");
        bool mismatch=false;try{ForwardReloadPayload.Validate(new("texture","material",2,payloadHash,payloadHash,payload3,1));}
        catch(RenderContractException e)when(e.Code=="TEXTURE_PAYLOAD"){mismatch=true;}
        check(mismatch,"reload encoding tag must match payload version");
        bool reject=false;try{_ = mixed.Filter;}catch(RenderContractException e)when(e.Code=="TEXTURE_SAMPLER_DESCRIPTOR_REQUIRED"){reject=true;}
        check(reject,"legacy property refuses to silently approximate independent sampler");
        byte[] invalid=payload3.ToArray();BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(16),9);
        reject=false;try{_ = ForwardTexturePayload.Decode(invalid);}catch(RenderContractException e)when(e.Code=="TEXTURE_SAMPLER"){reject=true;}
        check(reject,"invalid descriptor enum is rejected");
        var legacy=new Texture2DAsset(2,2,pixels,TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat,true);
        check(ForwardTexturePayload.Encode(legacy).AsSpan(0,4).SequenceEqual("FTX2"u8)&&ForwardTexturePayload.Decode(ForwardTexturePayload.Encode(legacy)).ContentSha256==legacy.ContentSha256,
            "legacy settings keep FTX2 and content identity");
        string frozen=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"fixtures/legacy-render-scene-v1.json"));
        check(GameFormat.Hash(frozen)=="6e181d159630c8f152a54aa08e5d58a65fb9d8799922c81ac287448af9685a4b"
            &&RenderSceneDocumentJson.Parse(frozen).CanonicalJson==frozen,"frozen pre-extension Scene retains every texture hash and canonical byte");
    }
}
