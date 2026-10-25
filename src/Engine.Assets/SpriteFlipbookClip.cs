using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Assets;

public sealed record SpriteFlipbookKey(SpriteAsset Sprite,double Duration);

/// <summary>Owned ordered sprite frames and durations; atlas pixels remain immutable shared assets.</summary>
public sealed class SpriteFlipbookClip
{
    public const int MaximumFrames=4096,MaximumDescriptorBytes=1024*1024;
    private readonly SpriteFlipbookKey[] frames;
    private readonly double[] ends;
    private readonly string json;
    public string Id {get;}
    public double Duration {get;}
    public string ContentSha256 {get;}
    public ReadOnlyCollection<SpriteFlipbookKey> Frames {get;}
    public SpriteFlipbookClip(string id,IEnumerable<SpriteFlipbookKey> frames)
    {
        Name(id);ArgumentNullException.ThrowIfNull(frames);this.frames=frames.Take(MaximumFrames+1).ToArray();
        if(this.frames.Length is <1 or >MaximumFrames)throw new AssetImportException("FLIPBOOK_FRAME_CAPACITY",id);
        ends=new double[this.frames.Length];double time=0;
        for(int i=0;i<this.frames.Length;i++)
        {
            var frame=this.frames[i];
            if(frame is null||frame.Sprite is null||!double.IsFinite(frame.Duration)||frame.Duration<.000001||frame.Duration>1e9)throw new AssetImportException("FLIPBOOK_FRAME",id);
            double next=time+frame.Duration;if(!double.IsFinite(next)||next>1e9||next<=time)throw new AssetImportException("FLIPBOOK_DURATION",id);ends[i]=time=next;
        }
        Id=id;Duration=time;Frames=Array.AsReadOnly(this.frames);json=Write();
        if(Encoding.UTF8.GetByteCount(json)>MaximumDescriptorBytes)throw new AssetImportException("FLIPBOOK_DESCRIPTOR_BUDGET",id);
        ContentSha256=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
    public static SpriteFlipbookClip Uniform(string id,SpriteAtlas atlas,IEnumerable<string> frameNames,double framesPerSecond=12)
    {
        ArgumentNullException.ThrowIfNull(atlas);ArgumentNullException.ThrowIfNull(frameNames);
        if(!double.IsFinite(framesPerSecond)||framesPerSecond<=0||framesPerSecond>1e6)throw new AssetImportException("FLIPBOOK_FRAME_RATE",id);
        return new(id,frameNames.Take(MaximumFrames+1).Select(name=>new SpriteFlipbookKey(atlas.Get(name),1/framesPerSecond)));
    }
    public double StartTime(int index){Index(index);return index==0?0:ends[index-1];}
    public double EndTime(int index){Index(index);return ends[index];}
    /// <summary>Clip seconds clamp to endpoints. Forward uses [start,end); reverse traversal uses (start,end].</summary>
    public int FrameIndexAt(double clipSeconds,bool reverseTraversal=false)
    {
        if(!double.IsFinite(clipSeconds))throw new AssetImportException("FLIPBOOK_SAMPLE_TIME",Id);
        double time=Math.Clamp(clipSeconds,0,Duration);int low=0,high=ends.Length;
        while(low<high){int mid=(low+high)/2;bool passed=reverseTraversal?ends[mid]<time:ends[mid]<=time;if(passed)low=mid+1;else high=mid;}
        return Math.Min(low,frames.Length-1);
    }
    public string ToJson()=>json;
    public static SpriteFlipbookClip FromJson(string json,IEnumerable<SpriteAtlas> atlases)
    {
        ArgumentNullException.ThrowIfNull(json);ArgumentNullException.ThrowIfNull(atlases);
        var input=atlases.Take(33).ToArray();if(input.Length>32||input.Any(a=>a is null))throw new AssetImportException("FLIPBOOK_ATLAS_REGISTRY","atlases");
        var registry=input.DistinctBy(a=>a.ContentSha256).ToDictionary(a=>a.ContentSha256,StringComparer.Ordinal);
        try
        {
            if(new UTF8Encoding(false,true).GetByteCount(json)>MaximumDescriptorBytes)throw new AssetImportException("FLIPBOOK_DESCRIPTOR_BUDGET","descriptor");
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=12});var root=doc.RootElement;Fields(root,"format","schema","id","frames");
            if(root.GetProperty("format").GetString()!="sprite-flipbook"||root.GetProperty("schema").GetInt32()!=1)throw new AssetImportException("FLIPBOOK_DESCRIPTOR_VERSION","descriptor");
            string id=root.GetProperty("id").GetString()!;var array=root.GetProperty("frames");if(array.GetArrayLength() is <1 or >MaximumFrames)throw new AssetImportException("FLIPBOOK_FRAME_CAPACITY",id);
            var keys=new List<SpriteFlipbookKey>();foreach(var item in array.EnumerateArray())
            {
                Fields(item,"atlas","frame","duration");if(!registry.TryGetValue(item.GetProperty("atlas").GetString()!,out var atlas))throw new AssetImportException("FLIPBOOK_ATLAS_MISSING",id);
                keys.Add(new(atlas.Get(item.GetProperty("frame").GetString()!),item.GetProperty("duration").GetDouble()));
            }
            return new(id,keys);
        }
        catch(Exception e)when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or EncoderFallbackException or ArgumentException)
        {throw new AssetImportException("FLIPBOOK_DESCRIPTOR_FORMAT","descriptor");}
    }
    private string Write()
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("format","sprite-flipbook");w.WriteNumber("schema",1);w.WriteString("id",Id);w.WriteStartArray("frames");
            foreach(var frame in frames){w.WriteStartObject();w.WriteString("atlas",frame.Sprite.AtlasSha256);w.WriteString("frame",frame.Sprite.Name);w.WriteNumber("duration",frame.Duration);w.WriteEndObject();}
            w.WriteEndArray();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private void Index(int index){if(index<0||index>=frames.Length)throw new AssetImportException("FLIPBOOK_FRAME_INDEX",Id);}
    private static void Name(string? id)
    {
        if(string.IsNullOrWhiteSpace(id)||id.Length>128||id.Any(char.IsControl))throw new AssetImportException("FLIPBOOK_ID","id");
        try{_=new UTF8Encoding(false,true).GetByteCount(id);}catch(EncoderFallbackException){throw new AssetImportException("FLIPBOOK_ID","id");}
    }
    private static void Fields(JsonElement value,params string[] names)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var field in value.EnumerateObject())if(!names.Contains(field.Name,StringComparer.Ordinal)||!seen.Add(field.Name))throw new AssetImportException("FLIPBOOK_DESCRIPTOR_FORMAT",field.Name);
        if(seen.Count!=names.Length)throw new AssetImportException("FLIPBOOK_DESCRIPTOR_FORMAT","fields");
    }
}
