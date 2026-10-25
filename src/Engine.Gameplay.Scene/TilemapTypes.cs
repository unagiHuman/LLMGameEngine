using System.Numerics;
using System.Text;
using Engine.Assets;

namespace Engine.Gameplay.Scene;

public enum TilemapCollisionKind { None, Solid, Trigger }
/// <summary>Artwork fits the entire orthogonal cell. Collision is an optional full-cell box, independent of alpha.</summary>
public sealed record TilemapTileDefinition(string Id,SpriteAsset Sprite)
{
    public Vector4 ColorLinear {get;init;}=Vector4.One;
    public TilemapCollisionKind Collision {get;init;}
    public uint CollisionLayer {get;init;}=1;
    public uint CollisionMask {get;init;}=uint.MaxValue;
}
public sealed partial class TilemapTileSet
{
    public const int MaximumTiles=1024;
    private readonly Dictionary<string,TilemapTileDefinition> tiles;
    private readonly string json;
    public string Id {get;}
    public string ContentSha256 {get;}
    public IReadOnlyList<TilemapTileDefinition> Tiles {get;}
    public TilemapTileSet(string id,IEnumerable<TilemapTileDefinition> definitions)
    {
        TilemapNames.Validate(id);ArgumentNullException.ThrowIfNull(definitions);var values=definitions.Take(MaximumTiles+1).ToArray();
        if(values.Length is 0 or >MaximumTiles||values.Any(t=>t is null))throw new GameException("TILESET_CAPACITY");
        tiles=new(StringComparer.Ordinal);
        foreach(var t in values)
        {
            TilemapNames.Validate(t.Id);ArgumentNullException.ThrowIfNull(t.Sprite);
            var c=t.ColorLinear;if(new[]{c.X,c.Y,c.Z,c.W}.Any(v=>!float.IsFinite(v)||v<0||v>1))throw new GameException("TILESET_COLOR");
            if(!Enum.IsDefined(t.Collision)||t.CollisionLayer==0||(t.CollisionLayer&(t.CollisionLayer-1))!=0)throw new GameException("TILESET_COLLISION");
            if(!tiles.TryAdd(t.Id,t))throw new GameException("TILESET_DUPLICATE");
        }
        if(values.Select(t=>t.Sprite.AtlasSha256).Distinct(StringComparer.Ordinal).Count()>32||values.Select(t=>t.Sprite.Texture.ContentSha256).Distinct(StringComparer.Ordinal).Count()>32)throw new GameException("TILESET_TEXTURE_CAPACITY");
        Id=id;Tiles=Array.AsReadOnly(tiles.Values.OrderBy(t=>t.Id,StringComparer.Ordinal).ToArray());json=Write();ContentSha256=GameFormat.Hash(json);
    }
    public TilemapTileDefinition Get(string id)=>tiles.TryGetValue(id,out var value)?value:throw new GameException("TILESET_MISSING");
    public string ToJson()=>json;
}
public readonly record struct TilemapGrid(PhysicsVector2 Origin,PhysicsVector2 CellSize);
public sealed record TilemapLayer(string Id,int Order=0,bool Visible=true,bool CollisionEnabled=true);
public readonly record struct TilemapCellKey(string Layer,int X,int Y);
/// <summary>Source artwork flips, followed by counterclockwise quarter turns. Neither changes the full-cell collision box.</summary>
public readonly record struct TilemapCellTransform(int QuarterTurns=0,bool FlipX=false,bool FlipY=false);
public readonly record struct TilemapCellEdit(TilemapCellKey Cell,string? TileId,TilemapCellTransform Transform=default);
public readonly record struct TilemapCellHandle(Guid Owner,long Generation,TilemapCellKey Cell);
public readonly record struct TilemapCell(TilemapCellHandle Handle,string TileId,TilemapCellTransform Transform);
public readonly record struct TilemapCellBounds(PhysicsVector2 Min,PhysicsVector2 Max)
{
    public PhysicsVector2 Center=>new(Min.XRaw+(Max.XRaw-Min.XRaw)/2,Min.YRaw+(Max.YRaw-Min.YRaw)/2);
}
internal static class TilemapNames
{
    internal static void Validate(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>80||value.Any(char.IsControl))throw new GameException("TILEMAP_NAME");
        try{_=new UTF8Encoding(false,true).GetByteCount(value);}catch(EncoderFallbackException){throw new GameException("TILEMAP_NAME");}
    }
}
