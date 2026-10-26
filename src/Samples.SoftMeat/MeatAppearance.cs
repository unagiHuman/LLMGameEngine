using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.SoftMeat;

internal sealed record MeatAppearanceInfo(int MeatTextureWidth,int MeatTextureHeight,
    string LongitudinalTextureSha256,string CrossSectionTextureSha256,string BoardTextureSha256,
    long TextureLogicalBytes,string SurfaceIrSha256,string SurfacePackageCacheKey,
    float MeatTileMetres,float BoardTileMetres,string NormalScope);

/// <summary>
/// Rendering-only appearance. UVs must come from rest/material coordinates and
/// have a nondegenerate face projection; the material follows the deformed mesh.
/// AI color images remain unchanged. Fine normals and wood are authored in C#.
/// </summary>
internal sealed class MeatAppearance
{
    internal const int MeatTextureSize=512;
    internal const float MeatTileMetres=.12f,BoardTileMetres=.40f;
    private const string ProgramId="venisonAppearance";
    internal ForwardMaterial Outer {get;}
    internal ForwardMaterial Cut {get;}
    internal ForwardMaterial Board {get;}
    internal MaterialShaderPackage DefaultPackage {get;}
    internal MaterialProgramLibrary Programs {get;}
    private readonly MeatAppearanceInfo information;

    /// <summary>Cook once during startup using the caller's fixed development compiler/cache.</summary>
    internal MeatAppearance(string buildHash,ShaderDevelopmentCooker cooker)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        var longitudinal=ReadMeatTexture("Assets.venison-longitudinal.rgba");
        var crossSection=ReadMeatTexture("Assets.venison-cross-section.rgba");
        var wood=CreateWoodTexture();
        // The default package enables correctly decoded linear/mip sampling for
        // the existing knife material. Only the three authored materials bind
        // the numeric appearance program; no additional texture/pass is needed.
        DefaultPackage=cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment()).Package;
        var surface=cooker.CookMaterial(CreateSurfaceProgram()).Package;
        Programs=new(new Dictionary<string,MaterialShaderPackage>{{ProgramId,surface}});
        Outer=Material("outer-meat",longitudinal,0,.024f,.29f,.075f);
        Cut=Material("fresh-cut",crossSection,1,.018f,.25f,.085f);
        Board=Material("table",wood,2,.018f,.69f,.055f);
        information=new(MeatTextureSize,MeatTextureSize,longitudinal.ContentSha256,
            crossSection.ContentSha256,wood.ContentSha256,
            (long)longitudinal.LogicalBytes+crossSection.LogicalBytes+wood.LogicalBytes,
            surface.Fragment.IrSha256,surface.Manifest.CacheKey,MeatTileMetres,BoardTileMetres,
            "Weak procedural tangent-space fibers, attenuated by fragment UV footprint; visual only, no displacement or simulation changes.");

        ForwardMaterial Material(string id,Texture2DAsset texture,float style,float bump,float roughness,float variation)
            =>new(id,Vector4.One,0,roughness,[255,255,255,255],buildHash,"Samples.SoftMeat.MeatAppearance")
            {
                BaseTexture=texture,
                ProgramBinding=new(ProgramId,new Dictionary<string,float[]>
                    {{"appearance",[style,bump,roughness,variation]}})
            };
    }

    internal MeatAppearanceInfo Inspect()=>information;

    private static Texture2DAsset ReadMeatTexture(string suffix)
    {
        var assembly=typeof(MeatAppearance).Assembly;
        var matches=assembly.GetManifestResourceNames().Where(name=>name.EndsWith(suffix,StringComparison.Ordinal)).ToArray();
        if(matches.Length!=1)throw new InvalidDataException("MEAT_APPEARANCE_RESOURCE: "+suffix);
        using var stream=assembly.GetManifestResourceStream(matches[0])??throw new InvalidDataException("MEAT_APPEARANCE_RESOURCE: "+suffix);
        int size=MeatTextureSize*MeatTextureSize*4;
        if(stream.Length!=size)throw new InvalidDataException("MEAT_APPEARANCE_TEXTURE_SIZE: "+suffix);
        var rgba=new byte[size];stream.ReadExactly(rgba);
        for(int i=3;i<rgba.Length;i+=4)if(rgba[i]!=255)throw new InvalidDataException("MEAT_APPEARANCE_TEXTURE_ALPHA: "+suffix);
        return new(MeatTextureSize,MeatTextureSize,rgba,TextureColorSpace.Srgb,
            TextureFilter.Linear,TextureAddress.Repeat,generateMips:true);
    }

    private static Texture2DAsset CreateWoodTexture()
    {
        const int size=256;var rgba=new byte[size*size*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            double u=(double)x/size,v=(double)y/size;
            double bend=.35*Math.Sin(v*Math.Tau)+.12*Math.Sin(v*3*Math.Tau);
            double grain=Math.Sin((u*19+bend)*Math.Tau);
            double fine=Math.Sin((u*71+.13*grain)*Math.Tau);
            uint hash=unchecked((uint)(x*374761393+y*668265263));
            hash=unchecked((hash^(hash>>13))*1274126177);hash^=hash>>16;
            double pores=(hash&65535)/65535.0-.5;
            double shade=grain*.035+fine*.015+pores*.012;
            int offset=(y*size+x)*4;
            rgba[offset]=Channel(.61+shade);rgba[offset+1]=Channel(.43+shade*.8);
            rgba[offset+2]=Channel(.27+shade*.55);rgba[offset+3]=255;
        }
        return new(size,size,rgba,TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Repeat,generateMips:true);
        static byte Channel(double value)=>(byte)Math.Clamp((int)Math.Round(value*255),0,255);
    }

    private static ShaderProgram CreateSurfaceProgram()
    {
        var graph=new ShaderGraphBuilder();
        var uv=graph.Input<ShaderFloat2>("uv");
        var sampled=graph.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor);
        var factor=graph.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor);
        // style / normal slope / base roughness / albedo-linked roughness range.
        var appearance=graph.Uniform<ShaderFloat4>("appearance");
        var color=graph.Multiply(sampled,factor);
        const string longitudinal="float3(sin(uv.x*326.7256+0.8*sin(uv.y*18.8496))+0.28*sin(uv.x*628.3185+uv.y*10.0),0.18*sin(uv.y*18.8496),0.0)";
        const string cross="float3(0.7*sin(uv.x*188.4956+sin(uv.y*37.6991)),0.7*sin(uv.y*201.0619+sin(uv.x*43.9823)),0.0)";
        const string board="float3(sin(uv.x*201.0619+0.5*sin(uv.y*12.5664)),0.12*sin(uv.y*12.5664),0.0)";
        // Fade the fine procedural slope before its period becomes subpixel.
        // It has no clock/world-position input, so it cannot slide across meat.
        string footprint="saturate(1.0-100.0*max(length(ddx(uv)),length(ddy(uv))))";
        string pattern="(appearance.x<0.5?"+longitudinal+":(appearance.x<1.5?"+cross+":"+board+"))";
        graph.RegisterNative(new("venisonFiberNormal",ShaderValueType.Float3,ShaderSemantic.TangentNormal,
            [new("uv",ShaderValueType.Float2),new("appearance",ShaderValueType.Float4)],
            "normalize(float3(0.0,0.0,1.0)+("+pattern+")*(appearance.y*("+footprint+")))",
            [ShaderStage.Fragment],["float32"])
            {Source=new("<MeatAppearance>",Symbol:"MeatAppearance.FiberNormal")});
        graph.RegisterNative(new("venisonWetRoughness",ShaderValueType.Float,ShaderSemantic.None,
            [new("color",ShaderValueType.Float4,ShaderSemantic.LinearColor),new("appearance",ShaderValueType.Float4)],
            "clamp(appearance.z+appearance.w*(0.5-saturate(dot(color.rgb,float3(0.2126,0.7152,0.0722))*3.0)),0.16,0.82)",
            [ShaderStage.Fragment],["float32"])
            {Source=new("<MeatAppearance>",Symbol:"MeatAppearance.WetRoughness")});
        var tangentNormal=graph.Call<ShaderFloat3>("venisonFiberNormal",null,ShaderValue.From(uv),ShaderValue.From(appearance));
        var worldNormal=MaterialNormalMapping.ToWorld(graph,tangentNormal);
        var roughness=graph.Call<ShaderFloat>("venisonWetRoughness",null,ShaderValue.From(color),ShaderValue.From(appearance));
        return graph.BuildSurface("venisonSurface",new ShaderMaterialSurface(color,graph.Constant(0f),roughness,
            graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor),worldNormal));
    }
}
