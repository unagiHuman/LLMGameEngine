using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Assets;

namespace Engine.Gameplay.Scene;

public sealed partial class TilemapTileSet
{
    public const int MaximumDescriptorBytes=1024*1024;
    private string Write()
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("format","tile-set");w.WriteNumber("schema",1);w.WriteString("id",Id);w.WriteStartArray("tiles");
            foreach(var t in Tiles)
            {
                w.WriteStartObject();w.WriteString("id",t.Id);w.WriteString("atlas",t.Sprite.AtlasSha256);w.WriteString("frame",t.Sprite.Name);w.WriteStartArray("color");foreach(var n in new[]{t.ColorLinear.X,t.ColorLinear.Y,t.ColorLinear.Z,t.ColorLinear.W})w.WriteNumberValue(n);w.WriteEndArray();
                w.WriteNumber("collision",(int)t.Collision);w.WriteNumber("layer",t.CollisionLayer);w.WriteNumber("mask",t.CollisionMask);w.WriteEndObject();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        if(stream.Length>MaximumDescriptorBytes)throw new GameException("TILESET_DESCRIPTOR_BUDGET");return Encoding.UTF8.GetString(stream.ToArray());
    }
    public static TilemapTileSet FromJson(string json,IEnumerable<SpriteAtlas> atlases)
    {
        ArgumentNullException.ThrowIfNull(json);ArgumentNullException.ThrowIfNull(atlases);
        try
        {
            if(new UTF8Encoding(false,true).GetByteCount(json)>MaximumDescriptorBytes)throw new GameException("TILESET_DESCRIPTOR_BUDGET");
            var values=atlases.Take(33).ToArray();if(values.Length>32||values.Any(a=>a is null))throw new GameException("TILESET_ATLAS_REGISTRY");
            var registry=values.GroupBy(a=>a.ContentSha256,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.Ordinal);
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=12});var root=doc.RootElement;TilemapJson.Fields(root,"format","schema","id","tiles");
            if(root.GetProperty("format").GetString()!="tile-set"||root.GetProperty("schema").GetInt32()!=1)throw new GameException("TILESET_DESCRIPTOR_VERSION");
            var array=root.GetProperty("tiles");if(array.GetArrayLength() is 0 or >MaximumTiles)throw new GameException("TILESET_CAPACITY");var tiles=new List<TilemapTileDefinition>();
            foreach(var item in array.EnumerateArray())
            {
                TilemapJson.Fields(item,"id","atlas","frame","color","collision","layer","mask");if(!registry.TryGetValue(item.GetProperty("atlas").GetString()!,out var atlas))throw new GameException("TILESET_ATLAS_MISSING");
                var c=item.GetProperty("color");if(c.GetArrayLength()!=4)throw new GameException("TILEMAP_JSON_FORMAT");
                tiles.Add(new(item.GetProperty("id").GetString()!,atlas.Get(item.GetProperty("frame").GetString()!)){ColorLinear=new(c[0].GetSingle(),c[1].GetSingle(),c[2].GetSingle(),c[3].GetSingle()),Collision=(TilemapCollisionKind)item.GetProperty("collision").GetInt32(),CollisionLayer=item.GetProperty("layer").GetUInt32(),CollisionMask=item.GetProperty("mask").GetUInt32()});
            }
            return new(root.GetProperty("id").GetString()!,tiles);
        }
        catch(Exception e)when(TilemapJson.IsFormatFailure(e)){throw new GameException("TILEMAP_JSON_FORMAT");}
    }
}
public sealed partial class TilemapMap
{
    public const int MaximumSnapshotBytes=16*1024*1024;
    public string ToJson(){Outside();return json;}
    public static TilemapMap FromJson(string json,IEnumerable<SpriteAtlas> atlases)
    {
        ArgumentNullException.ThrowIfNull(json);ArgumentNullException.ThrowIfNull(atlases);
        try
        {
            if(new UTF8Encoding(false,true).GetByteCount(json)>MaximumSnapshotBytes)throw new GameException("TILEMAP_SNAPSHOT_BUDGET");
            using var doc=JsonDocument.Parse(json,new(){MaxDepth=16});var root=doc.RootElement;TilemapJson.Fields(root,"format","schema","grid","tileset","layers","cells");
            if(root.GetProperty("format").GetString()!="tilemap"||root.GetProperty("schema").GetInt32()!=1)throw new GameException("TILEMAP_SNAPSHOT_VERSION");
            var g=root.GetProperty("grid");if(g.GetArrayLength()!=4)throw new GameException("TILEMAP_JSON_FORMAT");var grid=new TilemapGrid(new(g[0].GetInt64(),g[1].GetInt64()),new(g[2].GetInt64(),g[3].GetInt64()));
            var tiles=TilemapTileSet.FromJson(root.GetProperty("tileset").GetRawText(),atlases);var la=root.GetProperty("layers");var ca=root.GetProperty("cells");
            if(la.GetArrayLength() is 0 or >MaximumLayers)throw new GameException("TILEMAP_LAYER_CAPACITY");if(ca.GetArrayLength()>MaximumCells)throw new GameException("TILEMAP_CAPACITY");
            var layers=new List<TilemapLayer>();foreach(var l in la.EnumerateArray()){TilemapJson.Fields(l,"id","order","visible","collision");layers.Add(new(l.GetProperty("id").GetString()!,l.GetProperty("order").GetInt32(),l.GetProperty("visible").GetBoolean(),l.GetProperty("collision").GetBoolean()));}
            var cells=new List<TilemapCellEdit>();foreach(var c in ca.EnumerateArray())
            {
                TilemapJson.Fields(c,"layer","x","y","tile","turns","flipX","flipY");string? tile=c.GetProperty("tile").GetString();if(tile is null)throw new GameException("TILEMAP_JSON_FORMAT");
                cells.Add(new(new(c.GetProperty("layer").GetString()!,c.GetProperty("x").GetInt32(),c.GetProperty("y").GetInt32()),tile,new(c.GetProperty("turns").GetInt32(),c.GetProperty("flipX").GetBoolean(),c.GetProperty("flipY").GetBoolean())));
            }
            return new(grid,tiles,layers,cells);
        }
        catch(Exception e)when(TilemapJson.IsFormatFailure(e)){throw new GameException("TILEMAP_JSON_FORMAT");}
    }
    /// <summary>Complete decode and validation before replacement. Success retires every old cell handle.</summary>
    public void Restore(string json,IEnumerable<SpriteAtlas> atlases)
    {
        Outside();var staged=FromJson(json,atlases);long next=NextRevision();
        Grid=staged.Grid;TileSet=staged.TileSet;owner=staged.owner;generation=staged.generation;revision=next;layers=staged.layers;cells=staged.cells;chunks=staged.chunks;this.json=staged.json;contentHash=staged.contentHash;collisionHash=staged.collisionHash;
    }
    private static string Encode(TilemapGrid grid,TilemapTileSet tileSet,Dictionary<string,TilemapLayer> layers,Dictionary<TilemapCellKey,TilemapCell> cells)
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteString("format","tilemap");w.WriteNumber("schema",1);WriteGrid(w,grid);w.WritePropertyName("tileset");w.WriteRawValue(tileSet.ToJson());w.WriteStartArray("layers");
            foreach(var l in layers.Values.OrderBy(l=>l.Id,StringComparer.Ordinal)){w.WriteStartObject();w.WriteString("id",l.Id);w.WriteNumber("order",l.Order);w.WriteBoolean("visible",l.Visible);w.WriteBoolean("collision",l.CollisionEnabled);w.WriteEndObject();}w.WriteEndArray();w.WriteStartArray("cells");
            foreach(var c in Ordered(cells.Values)){var key=c.Handle.Cell;w.WriteStartObject();w.WriteString("layer",key.Layer);w.WriteNumber("x",key.X);w.WriteNumber("y",key.Y);w.WriteString("tile",c.TileId);w.WriteNumber("turns",c.Transform.QuarterTurns);w.WriteBoolean("flipX",c.Transform.FlipX);w.WriteBoolean("flipY",c.Transform.FlipY);w.WriteEndObject();}
            w.WriteEndArray();w.WriteEndObject();
        }
        if(stream.Length>MaximumSnapshotBytes)throw new GameException("TILEMAP_SNAPSHOT_BUDGET");return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static string EncodeCollision(TilemapGrid grid,TilemapTileSet tileSet,Dictionary<string,TilemapLayer> layers,Dictionary<TilemapCellKey,TilemapCell> cells)
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();WriteGrid(w,grid);w.WriteStartArray("boxes");
            foreach(var c in Ordered(cells.Values))
            {
                var key=c.Handle.Cell;var t=tileSet.Get(c.TileId);if(!layers[key.Layer].CollisionEnabled||t.Collision==TilemapCollisionKind.None)continue;
                w.WriteStartArray();w.WriteStringValue(key.Layer);w.WriteNumberValue(key.X);w.WriteNumberValue(key.Y);w.WriteNumberValue((int)t.Collision);w.WriteNumberValue(t.CollisionLayer);w.WriteNumberValue(t.CollisionMask);w.WriteEndArray();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void WriteGrid(Utf8JsonWriter w,TilemapGrid grid){w.WriteStartArray("grid");foreach(long n in new[]{grid.Origin.XRaw,grid.Origin.YRaw,grid.CellSize.XRaw,grid.CellSize.YRaw})w.WriteNumberValue(n);w.WriteEndArray();}
}
internal static class TilemapJson
{
    internal static bool IsFormatFailure(Exception e)=>e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or EncoderFallbackException or ArgumentException;
    internal static void Fields(JsonElement value,params string[] names)
    {var seen=new HashSet<string>(StringComparer.Ordinal);foreach(var p in value.EnumerateObject())if(!names.Contains(p.Name,StringComparer.Ordinal)||!seen.Add(p.Name))throw new GameException("TILEMAP_JSON_FORMAT");if(seen.Count!=names.Length)throw new GameException("TILEMAP_JSON_FORMAT");}
}
