using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Assets;

namespace Engine.Gameplay.Scene;

public sealed partial class SpriteScene
{
    public const int MaximumSnapshotBytes=1024*1024;
    public string ToJson()
    {
        Outside();using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("format","sprite-scene");w.WriteNumber("schema",1);w.WriteStartArray("sprites");
            foreach(var item in sprites.Values.OrderBy(s=>s.Id,StringComparer.Ordinal))
            {
                var d=item.Description;w.WriteStartObject();w.WriteString("id",item.Id);w.WriteString("atlas",d.Sprite.AtlasSha256);w.WriteString("frame",d.Sprite.Name);
                w.WriteStartArray("transform");foreach(float n in new[]{d.Transform.M11,d.Transform.M12,d.Transform.M21,d.Transform.M22,d.Transform.M31,d.Transform.M32})w.WriteNumberValue(n);w.WriteEndArray();
                w.WriteStartArray("color");foreach(float n in new[]{d.ColorLinear.X,d.ColorLinear.Y,d.ColorLinear.Z,d.ColorLinear.W})w.WriteNumberValue(n);w.WriteEndArray();
                w.WriteNumber("layer",d.SortingLayer);w.WriteNumber("order",d.Order);w.WriteBoolean("flipX",d.FlipX);w.WriteBoolean("flipY",d.FlipY);w.WriteBoolean("visible",d.Visible);w.WriteEndObject();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        if(stream.Length>MaximumSnapshotBytes)throw new GameException("SPRITE_SNAPSHOT_BUDGET");return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static SpriteScene FromJson(string json,IEnumerable<SpriteAtlas> atlases)
    {
        var values=Read(json,atlases);var scene=new SpriteScene();foreach(var value in values)scene.Create(value.Id,value.Description);return scene;
    }
    /// <summary>Stages all descriptors before replacement; successful restore retires every previous handle.</summary>
    public void Restore(string json,IEnumerable<SpriteAtlas> atlases)
    {
        Outside();var values=Read(json,atlases);if(generation>long.MaxValue-values.Length)throw new GameException("SPRITE_GENERATION");
        var next=new Dictionary<string,SpriteObservation>(StringComparer.Ordinal);long count=generation;
        foreach(var value in values){var handle=new SpriteHandle(this,value.Id,++count);next.Add(value.Id,new(value.Id,handle,value.Description));}
        sprites=next;generation=count;
    }
    public SpriteHandle Resolve(string id){Outside();return sprites.TryGetValue(id,out var value)?value.Handle:throw new GameException("SPRITE_MISSING");}
    private static (string Id,SpriteDescription Description)[] Read(string json,IEnumerable<SpriteAtlas> atlases)
    {
        ArgumentNullException.ThrowIfNull(json);ArgumentNullException.ThrowIfNull(atlases);
        var registry=new Dictionary<string,SpriteAtlas>(StringComparer.Ordinal);
        var registered=atlases.Take(33).ToArray();if(registered.Length>32)throw new GameException("SPRITE_ATLAS_REGISTRY");
        foreach(var atlas in registered)
        {
            if(atlas is null)throw new GameException("SPRITE_ATLAS_REGISTRY");registry.TryAdd(atlas.ContentSha256,atlas);
            if(registry.Count>32)throw new GameException("SPRITE_ATLAS_REGISTRY");
        }
        try
        {
            if(new UTF8Encoding(false,true).GetByteCount(json)>MaximumSnapshotBytes)throw new GameException("SPRITE_SNAPSHOT_BUDGET");
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=12});var root=doc.RootElement;Fields(root,"format","schema","sprites");
            if(root.GetProperty("format").GetString()!="sprite-scene"||root.GetProperty("schema").GetInt32()!=1)throw new GameException("SPRITE_SNAPSHOT_VERSION");
            var array=root.GetProperty("sprites");if(array.GetArrayLength()>MaximumSprites)throw new GameException("SPRITE_CAPACITY");
            var names=new HashSet<string>(StringComparer.Ordinal);var result=new List<(string,SpriteDescription)>();
            foreach(var item in array.EnumerateArray())
            {
                Fields(item,"id","atlas","frame","transform","color","layer","order","flipX","flipY","visible");string id=item.GetProperty("id").GetString()!;Name(id);
                if(!names.Add(id))throw new GameException("SPRITE_DUPLICATE");
                if(!registry.TryGetValue(item.GetProperty("atlas").GetString()!,out var atlas))throw new GameException("SPRITE_ATLAS_MISSING");
                var sprite=atlas.Get(item.GetProperty("frame").GetString()!);var m=item.GetProperty("transform");var c=item.GetProperty("color");
                if(m.GetArrayLength()!=6||c.GetArrayLength()!=4)throw new GameException("SPRITE_SNAPSHOT_FORMAT");
                var description=new SpriteDescription(sprite){Transform=new(m[0].GetSingle(),m[1].GetSingle(),m[2].GetSingle(),m[3].GetSingle(),m[4].GetSingle(),m[5].GetSingle()),
                    ColorLinear=new(c[0].GetSingle(),c[1].GetSingle(),c[2].GetSingle(),c[3].GetSingle()),SortingLayer=item.GetProperty("layer").GetInt32(),Order=item.GetProperty("order").GetInt32(),
                    FlipX=item.GetProperty("flipX").GetBoolean(),FlipY=item.GetProperty("flipY").GetBoolean(),Visible=item.GetProperty("visible").GetBoolean()};
                Validate(description);result.Add((id,description));
            }
            return result.ToArray();
        }
        catch(Exception e)when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or EncoderFallbackException or ArgumentException)
        {throw new GameException("SPRITE_SNAPSHOT_FORMAT");}
    }
    private static void Fields(JsonElement value,params string[] names)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var field in value.EnumerateObject())if(!names.Contains(field.Name,StringComparer.Ordinal)||!seen.Add(field.Name))throw new GameException("SPRITE_SNAPSHOT_FORMAT");
        if(seen.Count!=names.Length)throw new GameException("SPRITE_SNAPSHOT_FORMAT");
    }
}
