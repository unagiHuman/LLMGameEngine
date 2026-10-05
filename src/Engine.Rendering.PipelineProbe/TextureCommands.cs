using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class ShaderCommands
{
    private static int RunTexture(string[] args)
    {
        string command=args.FirstOrDefault()??"";var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=1;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--rgba" or "--width" or "--height" or "--space" or "--filter" or "--address" or "--mips" or "--output" or "--texture")||!options.TryAdd(args[i],args[++i]))return 2;
        if(command is not("build" or "inspect"))return 2;
        try
        {
            Texture2DAsset texture;string path;
            if(command=="inspect")
            {
                if(options.Count!=1||!options.TryGetValue("--texture",out path!))return 2;
                texture=ReadTexturePayload(path);
            }
            else
            {
                if(!options.ContainsKey("--rgba")||!options.ContainsKey("--width")||!options.ContainsKey("--height")||!options.ContainsKey("--output")||options.ContainsKey("--texture"))return 2;
                if(!int.TryParse(options["--width"],out int w)||!int.TryParse(options["--height"],out int h)||w is <1 or >1024||h is <1 or >1024)throw new RenderContractException("TEXTURE_SHAPE");
                var info=new FileInfo(options["--rgba"]);if(!info.Exists||info.Length!=4L*w*h)throw new RenderContractException("TEXTURE_RAW_SIZE");
                var space=options.GetValueOrDefault("--space","srgb") switch{"srgb"=>TextureColorSpace.Srgb,"data"=>TextureColorSpace.Data,_=>throw new RenderContractException("TEXTURE_SPACE")};
                var filter=options.GetValueOrDefault("--filter","nearest") switch{"nearest"=>TextureFilter.Nearest,"linear"=>TextureFilter.Linear,_=>throw new RenderContractException("TEXTURE_FILTER")};
                var address=options.GetValueOrDefault("--address","clamp") switch{"clamp"=>TextureAddress.Clamp,"repeat"=>TextureAddress.Repeat,_=>throw new RenderContractException("TEXTURE_ADDRESS")};
                bool mips=options.GetValueOrDefault("--mips","false") switch{"true"=>true,"false"=>false,_=>throw new RenderContractException("TEXTURE_MIPS")};
                texture=new(w,h,File.ReadAllBytes(info.FullName),space,filter,address,mips);byte[] payload=ForwardTexturePayload.Encode(texture);
                string directory=Path.GetFullPath(options["--output"]);if(Directory.Exists(directory)||File.Exists(directory))throw new RenderContractException("SHADER_OUTPUT_EXISTS");
                Directory.CreateDirectory(directory);path=Path.Combine(directory,"texture.ftx2");File.WriteAllBytes(path,payload);
            }
            string metadata=TextureMetadata(texture,path);if(command=="build")File.WriteAllText(Path.Combine(Path.GetDirectoryName(path)!,"texture.json"),metadata,new UTF8Encoding(false));Console.WriteLine(metadata);return 0;
        }
        catch(Exception error)when(error is RenderContractException or IOException or InvalidDataException or FormatException)
        {string code=error is RenderContractException contract?contract.Code:error.GetType().Name;Write(new("failed","texture-"+command,null,null,null,null,code,[new(code,"error",error.Message)]));return 1;}
    }
    internal static Texture2DAsset ReadTexturePayload(string path)
    {
        var info=new FileInfo(path);if(!info.Exists||info.Length is <28 or >ForwardReloadPayload.MaximumPayloadBytes)throw new RenderContractException("TEXTURE_PAYLOAD");return ForwardTexturePayload.Decode(File.ReadAllBytes(info.FullName));
    }
    private static string TextureMetadata(Texture2DAsset texture,string path)
    {
        using var output=new MemoryStream();using(var writer=new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteNumber("schemaVersion",2);writer.WriteString("texture",Path.GetFullPath(path));writer.WriteString("contentSha256",texture.ContentSha256);writer.WriteString("payloadSha256",HashFile(path));
            writer.WriteNumber("width",texture.Width);writer.WriteNumber("height",texture.Height);writer.WriteNumber("logicalBytes",texture.LogicalBytes);writer.WriteString("space",texture.ColorSpace.ToString());writer.WriteString("filter",texture.Filter.ToString());writer.WriteString("address",texture.Address.ToString());writer.WriteBoolean("opaque",texture.Opaque);
            writer.WriteStartArray("mips");for(int i=0;i<texture.MipCount;i++){var (w,h)=texture.Extent(i);writer.WriteStartObject();writer.WriteNumber("level",i);writer.WriteNumber("width",w);writer.WriteNumber("height",h);writer.WriteString("sha256",PostShaderPackage.Hash(texture.CopyMip(i)));writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteString("scope","Owned RGBA8 raw input / bounded FTX2 payload. Rendering supports 1024 dimensions; Reload payload is <=1MiB including 24-byte header. Opaque material requires sRGB and alpha255.");writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
