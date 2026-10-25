using System.Text.Json;
namespace Engine.Rendering;
public sealed class RenderAuthoringTexture
{
    internal RenderAuthoringBuilder Owner {get;}
    public string Id {get;}
    public string ResourceId=>"user-texture-"+Id;
    public Texture2DAsset Asset {get;}
    internal RenderAuthoringTexture(RenderAuthoringBuilder owner,string id,Texture2DAsset asset){Owner=owner;Id=id;Asset=asset;}
}
public sealed record RenderAuthoringTextureInspection(string Id,string ResourceId,Texture2DAsset Asset);
public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringTextureInspection[] textures;
    public RenderAuthoringTextureInspection[] InspectTextures()=>textures.ToArray();
}
public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumTextures=32;
    private readonly Dictionary<string,RenderAuthoringTexture> textures=new(StringComparer.Ordinal);
    public RenderAuthoringTexture Texture(string id,Texture2DAsset asset)
    {
        Identifier(id);ArgumentNullException.ThrowIfNull(asset);
        if(textures.Count>=MaximumTextures)throw new RenderContractException("AUTHORING_TEXTURE_CAPACITY");
        var texture=new RenderAuthoringTexture(this,id,asset);
        if(!textures.TryAdd(id,texture))throw new RenderContractException("AUTHORING_TEXTURE_DUPLICATE");
        return texture;
    }
}
public sealed partial class RenderAuthoringSample
{
    public static RenderAuthoringSample Texture(RenderAuthoringTexture texture)
    {ArgumentNullException.ThrowIfNull(texture);return new(texture.Owner,"texture2D",texture.ResourceId,texture.Asset.ColorSpace==TextureColorSpace.Srgb?ShaderSemantic.LinearColor:ShaderSemantic.None,texture.Asset.Filter,texture.Asset.Address);}
}
public static partial class RenderAuthoringPlanJson
{
    private static void WriteTextures(Utf8JsonWriter writer,RenderAuthoringPlan plan)
    {
        if(plan.InspectTextures().Length==0)return;writer.WriteStartArray("textures");
        foreach(var texture in plan.InspectTextures())
        {writer.WriteStartObject();writer.WriteString("id",texture.Id);writer.WriteString("resource",texture.ResourceId);writer.WriteString("contentSha256",texture.Asset.ContentSha256);writer.WriteBase64String("payloadBase64",ForwardTexturePayload.Encode(texture.Asset));writer.WriteEndObject();}
        writer.WriteEndArray();
    }
    private static Dictionary<string,RenderAuthoringTexture> ReadTextures(JsonElement root,RenderAuthoringBuilder builder)
    {
        var result=new Dictionary<string,RenderAuthoringTexture>(StringComparer.Ordinal);
        if(!root.TryGetProperty("textures",out var values))return result;Array(values,RenderAuthoringBuilder.MaximumTextures);
        foreach(var value in values.EnumerateArray())
        {
            Keys(value,"id","resource","contentSha256","payloadBase64");byte[] bytes=value.GetProperty("payloadBase64").GetBytesFromBase64();
            if(bytes.Length>5_000_000)throw new RenderContractException("AUTHORING_TEXTURE_BYTES");
            var texture=builder.Texture(Text(value,"id"),ForwardTexturePayload.Decode(bytes));
            if(Text(value,"contentSha256")!=texture.Asset.ContentSha256)throw new RenderContractException("AUTHORING_TEXTURE_HASH");
            if(Text(value,"resource")!=texture.ResourceId||!result.TryAdd(texture.ResourceId,texture))throw new RenderContractException("AUTHORING_TEXTURE_RESOURCE");
        }
        return result;
    }
}
