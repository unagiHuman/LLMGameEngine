using System.Collections.ObjectModel;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Assets;

public readonly record struct SpriteRect(int X,int Y,int Width,int Height);
/// <summary>Pixel rect uses top-left image coordinates. Pivot uses normalized bottom-left world coordinates.</summary>
public sealed record SpriteFrameDefinition(string Name,SpriteRect Rect,Vector2? Pivot=null,float PixelsPerUnit=100,float? InsetPixels=null);

public sealed class SpriteAsset
{
    public string Name {get;}
    public Texture2DAsset Texture {get;}
    public SpriteRect Rect {get;}
    public Vector2 Pivot {get;}
    public float PixelsPerUnit {get;}
    public float InsetPixels {get;}
    public string AtlasSha256 {get;}
    public Vector2 WorldSize => new(Rect.Width/PixelsPerUnit,Rect.Height/PixelsPerUnit);
    public Vector4 Uv => new((Rect.X+InsetPixels)/Texture.Width,(Rect.Y+InsetPixels)/Texture.Height,
        (Rect.X+Rect.Width-InsetPixels)/Texture.Width,(Rect.Y+Rect.Height-InsetPixels)/Texture.Height);
    internal SpriteAsset(Texture2DAsset texture,SpriteFrameDefinition definition,string atlasHash)
    {Texture=texture;Name=definition.Name;Rect=definition.Rect;Pivot=definition.Pivot!.Value;PixelsPerUnit=definition.PixelsPerUnit;InsetPixels=definition.InsetPixels!.Value;AtlasSha256=atlasHash;}
    /// <summary>CPU explicit magnification-filter alpha reference. Raster derivatives may select a different minification filter.</summary>
    public float SampleAlpha(Vector2 normalized,bool flipX=false,bool flipY=false)
    {
        if(!float.IsFinite(normalized.X)||!float.IsFinite(normalized.Y))throw new AssetImportException("SPRITE_COORDINATE",Name);
        if(normalized.X<0||normalized.Y<0||normalized.X>=1||normalized.Y>=1)return 0;
        float u=flipX?1-normalized.X:normalized.X,v=flipY?1-normalized.Y:normalized.Y;var uv=Uv;
        // Keep exact edge clicks inside their owned atlas rect, including nearest-filter flips.
        var p=new Vector2(Math.Clamp(uv.X+(uv.Z-uv.X)*u,(Rect.X+.5f)/Texture.Width,(Rect.X+Rect.Width-.5f)/Texture.Width),
            Math.Clamp(uv.Y+(uv.W-uv.Y)*v,(Rect.Y+.5f)/Texture.Height,(Rect.Y+Rect.Height-.5f)/Texture.Height));
        return Texture.Sample(p).W;
    }
}

/// <summary>Owned canonical atlas descriptor; immutable Texture2D pixels remain a separately owned asset.</summary>
public sealed class SpriteAtlas
{
    public const int MaximumFrames=4096,MaximumDescriptorBytes=1024*1024;
    private readonly Dictionary<string,SpriteAsset> frames;
    private readonly string json;
    public Texture2DAsset Texture {get;}
    public string ContentSha256 {get;}
    public ReadOnlyCollection<SpriteAsset> Frames {get;}
    public SpriteAtlas(Texture2DAsset texture,IEnumerable<SpriteFrameDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(texture);ArgumentNullException.ThrowIfNull(definitions);
        if(texture.MipCount!=1||texture.Sampler.WrapU!=TextureWrap.Clamp||texture.Sampler.WrapV!=TextureWrap.Clamp)throw new AssetImportException("SPRITE_ATLAS_SAMPLER","texture");
        var values=definitions.Take(MaximumFrames+1).ToArray();if(values.Length is <1 or >MaximumFrames)throw new AssetImportException("SPRITE_ATLAS_CAPACITY","frames");
        var adopted=new List<SpriteFrameDefinition>();var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var value in values)
        {
            if(value is null)throw new AssetImportException("SPRITE_FRAME","frames");ValidateName(value.Name);
            var r=value.Rect;var p=value.Pivot??new Vector2(.5f);float inset=value.InsetPixels??(texture.Sampler.UsesLinear?.5f:0);
            if(!names.Add(value.Name))throw new AssetImportException("SPRITE_FRAME_DUPLICATE",value.Name);
            if(r.X<0||r.Y<0||r.Width<1||r.Height<1||(long)r.X+r.Width>texture.Width||(long)r.Y+r.Height>texture.Height
                ||!float.IsFinite(p.X)||!float.IsFinite(p.Y)||p.X<0||p.X>1||p.Y<0||p.Y>1
                ||!float.IsFinite(value.PixelsPerUnit)||value.PixelsPerUnit<=0||!float.IsFinite(r.Width/value.PixelsPerUnit)||!float.IsFinite(r.Height/value.PixelsPerUnit)
                ||r.Width/value.PixelsPerUnit>1e6f||r.Height/value.PixelsPerUnit>1e6f||!float.IsFinite(inset)||inset<0||inset>Math.Min(r.Width,r.Height)/2f)
                throw new AssetImportException("SPRITE_FRAME",value.Name);
            adopted.Add(value with{Pivot=p,InsetPixels=inset});
        }
        adopted.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Name,b.Name));Texture=texture;json=Write(texture,adopted);
        if(Encoding.UTF8.GetByteCount(json)>MaximumDescriptorBytes)throw new AssetImportException("SPRITE_ATLAS_BUDGET","descriptor");
        ContentSha256=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        frames=adopted.ToDictionary(d=>d.Name,d=>new SpriteAsset(texture,d,ContentSha256),StringComparer.Ordinal);Frames=Array.AsReadOnly(frames.Values.ToArray());
    }
    public SpriteAsset Get(string name)=>frames.TryGetValue(name,out var value)?value:throw new AssetImportException("SPRITE_FRAME_MISSING",name);
    public string ToJson()=>json;
    public static SpriteAtlas Grid(Texture2DAsset texture,int columns,int rows,float pixelsPerUnit=100,Vector2? pivot=null,string prefix="frame")
    {
        ArgumentNullException.ThrowIfNull(texture);ValidateName(prefix);
        if(columns<1||rows<1||(long)columns*rows>MaximumFrames||texture.Width%columns!=0||texture.Height%rows!=0)throw new AssetImportException("SPRITE_ATLAS_GRID","grid");
        return new(texture,Enumerable.Range(0,columns*rows).Select(i=>new SpriteFrameDefinition(prefix+i.ToString("D4",System.Globalization.CultureInfo.InvariantCulture),
            new(i%columns*(texture.Width/columns),i/columns*(texture.Height/rows),texture.Width/columns,texture.Height/rows),pivot,pixelsPerUnit)));
    }
    public static SpriteAtlas FromJson(Texture2DAsset texture,string json)
    {
        ArgumentNullException.ThrowIfNull(texture);ArgumentNullException.ThrowIfNull(json);
        try
        {
            if(new UTF8Encoding(false,true).GetByteCount(json)>MaximumDescriptorBytes)throw new AssetImportException("SPRITE_ATLAS_BUDGET","descriptor");
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=12});var root=doc.RootElement;Fields(root,"format","schema","texture","frames");
            if(root.GetProperty("format").GetString()!="sprite-atlas"||root.GetProperty("schema").GetInt32()!=1)throw new AssetImportException("SPRITE_ATLAS_VERSION","descriptor");
            if(root.GetProperty("texture").GetString()!=texture.ContentSha256)throw new AssetImportException("SPRITE_ATLAS_TEXTURE","texture");
            var array=root.GetProperty("frames");if(array.GetArrayLength() is <1 or >MaximumFrames)throw new AssetImportException("SPRITE_ATLAS_CAPACITY","frames");
            var values=new List<SpriteFrameDefinition>();
            foreach(var item in array.EnumerateArray())
            {
                Fields(item,"name","rect","pivot","pixelsPerUnit","inset");var r=item.GetProperty("rect");var p=item.GetProperty("pivot");
                if(r.GetArrayLength()!=4||p.GetArrayLength()!=2)throw new AssetImportException("SPRITE_ATLAS_FORMAT","frame");
                values.Add(new(item.GetProperty("name").GetString()!,new(r[0].GetInt32(),r[1].GetInt32(),r[2].GetInt32(),r[3].GetInt32()),new(p[0].GetSingle(),p[1].GetSingle()),item.GetProperty("pixelsPerUnit").GetSingle(),item.GetProperty("inset").GetSingle()));
            }
            return new(texture,values);
        }
        catch(Exception e)when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or EncoderFallbackException)
        {throw new AssetImportException("SPRITE_ATLAS_FORMAT","descriptor");}
    }
    private static void Fields(JsonElement value,params string[] names)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var field in value.EnumerateObject())if(!names.Contains(field.Name,StringComparer.Ordinal)||!seen.Add(field.Name))throw new AssetImportException("SPRITE_ATLAS_FORMAT",field.Name);
        if(seen.Count!=names.Length)throw new AssetImportException("SPRITE_ATLAS_FORMAT","fields");
    }
    private static void ValidateName(string? name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>128||name.Any(char.IsControl))throw new AssetImportException("SPRITE_FRAME_NAME","name");
        try{_=new UTF8Encoding(false,true).GetByteCount(name);}catch(EncoderFallbackException){throw new AssetImportException("SPRITE_FRAME_NAME","name");}
    }
    private static string Write(Texture2DAsset texture,IEnumerable<SpriteFrameDefinition> values)
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("format","sprite-atlas");w.WriteNumber("schema",1);w.WriteString("texture",texture.ContentSha256);w.WriteStartArray("frames");
            foreach(var d in values){w.WriteStartObject();w.WriteString("name",d.Name);w.WriteStartArray("rect");w.WriteNumberValue(d.Rect.X);w.WriteNumberValue(d.Rect.Y);w.WriteNumberValue(d.Rect.Width);w.WriteNumberValue(d.Rect.Height);w.WriteEndArray();
                w.WriteStartArray("pivot");w.WriteNumberValue(d.Pivot!.Value.X);w.WriteNumberValue(d.Pivot.Value.Y);w.WriteEndArray();w.WriteNumber("pixelsPerUnit",d.PixelsPerUnit);w.WriteNumber("inset",d.InsetPixels!.Value);w.WriteEndObject();}
            w.WriteEndArray();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
