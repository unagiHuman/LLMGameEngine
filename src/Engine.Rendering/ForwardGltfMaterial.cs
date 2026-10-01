using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Material-only opaque glTF2 adapter. Full meshes/nodes/skins/image codecs are outside this adapter.</summary>
public static class ForwardGltfMaterial
{
    public const string AdapterVersion="opaque-material-one-texel-v1";
    public static ForwardMaterial MaterialFromGltfJson(string json,int materialIndex,byte[]? textureRgba=null)
    {
        try
        {
            if(json.Length>65536)throw new RenderContractException("GLTF_SIZE");using var document=JsonDocument.Parse(json);var root=document.RootElement;
            if(root.GetProperty("asset").GetProperty("version").GetString()!="2.0"||root.TryGetProperty("extensionsRequired",out _))throw new RenderContractException("GLTF_UNSUPPORTED");
            var materials=root.GetProperty("materials");if(materialIndex<0||materialIndex>=materials.GetArrayLength())throw new RenderContractException("GLTF_MATERIAL_INDEX");var material=materials[materialIndex];
            foreach(var field in material.EnumerateObject())if(field.Name is not("name" or "pbrMetallicRoughness" or "alphaMode" or "doubleSided"))throw new RenderContractException("GLTF_UNSUPPORTED");
            if(material.TryGetProperty("alphaMode",out var alpha)&&alpha.GetString()!="OPAQUE"||material.TryGetProperty("doubleSided",out var sided)&&sided.GetBoolean())throw new RenderContractException("GLTF_UNSUPPORTED");
            Vector4 color=Vector4.One;float metallic=1,roughness=1;bool texture=false;
            if(material.TryGetProperty("pbrMetallicRoughness",out var pbr))
            {
                foreach(var field in pbr.EnumerateObject())if(field.Name is not("baseColorFactor" or "metallicFactor" or "roughnessFactor" or "baseColorTexture"))throw new RenderContractException("GLTF_UNSUPPORTED");
                if(pbr.TryGetProperty("baseColorFactor",out var factor)){if(factor.GetArrayLength()!=4)throw new RenderContractException("GLTF_MATERIAL_SHAPE");color=new(factor[0].GetSingle(),factor[1].GetSingle(),factor[2].GetSingle(),factor[3].GetSingle());}
                if(pbr.TryGetProperty("metallicFactor",out var m))metallic=m.GetSingle();if(pbr.TryGetProperty("roughnessFactor",out var r))roughness=r.GetSingle();
                if(pbr.TryGetProperty("baseColorTexture",out var tex)){if(tex.GetProperty("index").GetInt32()!=0||tex.TryGetProperty("texCoord",out var coord)&&coord.GetInt32()!=0)throw new RenderContractException("GLTF_UNSUPPORTED");texture=true;}
            }
            if(texture!=(textureRgba is not null))throw new RenderContractException("GLTF_TEXTURE_BINDING");byte[] texel=textureRgba?.ToArray()??[255,255,255,255];string sourceHash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))),textureHash=Convert.ToHexStringLower(SHA256.HashData(texel));string identity=AdapterVersion+"\n"+materialIndex+"\n"+sourceHash+"\n"+textureHash+"\n";
            var result=new ForwardMaterial("gltf-material-"+materialIndex,color,metallic,roughness,texel,Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity))),"ForwardGltfMaterial.MaterialFromGltfJson") {ImportSourceSha256=sourceHash,ImportTextureSha256=textureHash,ImportAdapter=AdapterVersion};result.Validate();return result;
        }
        catch(Exception error)when(error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){throw new RenderContractException("GLTF_SCHEMA");}
    }
}
