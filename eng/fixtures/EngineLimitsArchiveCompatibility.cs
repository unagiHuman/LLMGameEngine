using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// 旧DLLでcompileし、新旧DLLの両方で同じ実行物を動かす保存互換fixture。
internal static class Program
{
    private static int Main(string[] args)
    {
        using var output=File.Create(args[1]);using var writer=new Utf8JsonWriter(output,new(){Indented=true});writer.WriteStartArray();
        foreach(string path in File.ReadAllLines(args[0]))
        {
            byte[] bytes=File.ReadAllBytes(path);string magic=Encoding.ASCII.GetString(bytes,0,4);writer.WriteStartObject();writer.WriteString("path",path);writer.WriteString("magic",magic);
            writer.WriteString("physicalSha256",Convert.ToHexStringLower(SHA256.HashData(bytes)));
            try
            {
                DevelopmentPipelinePackage? package=null;
                if(magic.StartsWith("TPB",StringComparison.Ordinal)){var asset=StaticProbePipelineAsset.Load(bytes);writer.WriteString("contentSha256",asset.ContentSha256);writer.WriteString("savedSha256",PostShaderPackage.Hash(asset.Save()));package=asset.Package;}
                else if(magic.StartsWith("SPB",StringComparison.Ordinal)){var asset=StaticProbeAsset.Load(bytes);writer.WriteString("contentSha256",asset.ContentSha256);writer.WriteString("savedSha256",PostShaderPackage.Hash(asset.Save()));}
                else if(magic.StartsWith("SPV",StringComparison.Ordinal)){var asset=StaticProbeVisibilityAsset.Load(bytes);writer.WriteString("contentSha256",asset.ContentSha256);writer.WriteString("savedSha256",PostShaderPackage.Hash(asset.Save()));}
                else package=DevelopmentPipelinePackage.Load(bytes);
                if(package is not null)
                {
                    writer.WriteString("materialKey",package.MaterialCacheKey);writer.WriteString("payloadSha256",package.PayloadSha256);
                    if(package.ColorPipeline is {} plan){writer.WriteNumber("colorPasses",plan.Inspect().Length);writer.WriteString("outputResource",plan.OutputResource);}
                }
                writer.WriteBoolean("accepted",true);
            }
            catch(Exception error){writer.WriteBoolean("accepted",false);writer.WriteString("diagnostic",error is RenderContractException contract?contract.Code:error.Message);}
            writer.WriteEndObject();
        }
        writer.WriteEndArray();return 0;
    }
}
