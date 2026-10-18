using Engine.Rendering;
using System.Security.Cryptography;

namespace Samples.LanternTrail;

/// <summary>Blender-authored, build-embedded assets. Player and WASM need no source tree or image codec.</summary>
public static class RiverModels
{
    public static readonly string[] StoneNames=["granite","slate","greenstone","sandstone"];
    public static readonly ForwardMesh Body=Mesh("ayu-body"),Tail=Mesh("ayu-tail");
    public static readonly ForwardMesh[] Stones=StoneNames.Select(n=>Mesh("stone-"+n)).ToArray();
    public static readonly Texture2DAsset AyuTexture=Texture("ayu"),StoneTexture=Texture("stones");
    private static byte[] Read(string name)
    {
        using var stream=typeof(RiverModels).Assembly.GetManifestResourceStream("river."+name)
            ??throw new InvalidDataException("RIVER_ASSET_MISSING: "+name);
        using var result=new MemoryStream();stream.CopyTo(result);return result.ToArray();
    }
    private static ForwardMesh Mesh(string name)
    {
        byte[] bytes=Read(name+".mesh");
        return ForwardReloadPayload.DecodeMesh(name,bytes,Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
    private static Texture2DAsset Texture(string name)=>new(512,512,Read(name+".rgba"),
        TextureColorSpace.Srgb,TextureFilter.Linear,TextureAddress.Clamp,generateMips:true);
}
