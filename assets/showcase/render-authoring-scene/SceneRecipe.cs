using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Showcase.CommonRendering;

/// <summary>The same typed Scene is usable by Windows and the common WebGPU publisher.</summary>
public static class SceneRecipe
{
    public static ForwardBinding Binding()
    {
        const string state="common-scene-example";
        return new("common-scene",new string('a',64),state,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state))),new string('b',64),0,1,1);
    }
    public static RenderSceneDocument Build()
    {
        var quad=ForwardGeometry.Quad("plane",0);
        byte[] colors=[128,64,32,255,32,192,96,255,64,96,224,255,224,160,64,255];
        var nearest=new Texture2DAsset(2,2,colors);
        byte[] stripes=new byte[3*5*4];for(int y=0;y<5;y++)for(int x=0;x<3;x++)
        {int i=(y*3+x)*4;stripes[i]=(byte)(40+x*80);stripes[i+1]=(byte)(48+y*40);stripes[i+2]=128;stripes[i+3]=255;}
        var linear=new Texture2DAsset(3,5,stripes,filter:TextureFilter.Linear,address:TextureAddress.Repeat,generateMips:true);
        var camera=ForwardCamera.Patch with{LightIntensity=0,Ambient=1,Exposure=1};
        var frame=new RenderSceneBuilder().AddMesh(quad).AddMesh(ForwardGeometry.Quad("panel",0))
            .AddTexture("quadrants",nearest).AddTexture("stripes",linear)
            .AddOpaqueMaterial("nearest",Vector4.One,textureId:"quadrants")
            .AddOpaqueMaterial("linear",new(.4f,1,.3f,1),textureId:"stripes")
            .AddInstance("left","plane","nearest",Matrix4x4.CreateTranslation(-.45f,.1f,.25f),1,false)
            .AddInstance("right","panel","linear",Matrix4x4.CreateScale(.7f,.8f,1)*Matrix4x4.CreateTranslation(.55f,-.12f,.35f),2,false)
            .AddCamera("view",camera).BuildFrame(Binding(),"view",shadowEnabled:false).ToForwardFrameInput();
        return RenderSceneDocument.FromScene(frame.Scene,new(.02f,.025f,.04f,1));
    }
}
