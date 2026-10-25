using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay.Scene;

public readonly record struct TilemapColliderRegion(EntityId Entity,string Layer,int X,int Y,int WidthInCells);
/// <summary>Immutable full-map authoring result. IsCurrent detects collision edits, including invisible/off-camera cells. No live Physics world is edited implicitly.</summary>
public sealed class TilemapCollisionBake
{
    private readonly Dictionary<EntityId,TilemapColliderRegion> regions;
    public string SourceSha256 {get;}
    public string SourceCollisionSha256 {get;}
    public IReadOnlyList<Physics2DCollider> Colliders {get;}
    public IReadOnlyList<TilemapColliderRegion> Regions {get;}
    internal TilemapCollisionBake(string source,string collision,Physics2DCollider[] colliders,TilemapColliderRegion[] regions)
    {SourceSha256=source;SourceCollisionSha256=collision;Colliders=Array.AsReadOnly(colliders);Regions=Array.AsReadOnly(regions);this.regions=regions.ToDictionary(r=>r.Entity);}
    public bool IsCurrent(TilemapMap map){ArgumentNullException.ThrowIfNull(map);return map.CollisionSha256==SourceCollisionSha256;}
    public bool TryGetRegion(EntityId entity,out TilemapColliderRegion region)=>regions.TryGetValue(entity,out region);
}
public sealed partial class TilemapMap
{
    /// <summary>Full-cell boxes; compatible adjacent solids merge into horizontal runs no wider than 8m. Triggers stay per-cell. Reserve one of the 64 bodies for a character.</summary>
    public TilemapCollisionBake BakeCollision(EntityId scope,int maximumColliders=63,bool mergeSolidRows=true)
    {
        Outside();if(!scope.IsValid)throw new GameException("TILEMAP_COLLISION_SCOPE");if(maximumColliders<0||maximumColliders>63)throw new GameException("TILEMAP_COLLISION_BUDGET");
        var source=Ordered(cells.Values).Where(c=>layers[c.Handle.Cell.Layer].CollisionEnabled&&TileSet.Get(c.TileId).Collision!=TilemapCollisionKind.None).ToArray();
        var result=new List<Physics2DCollider>();var regions=new List<TilemapColliderRegion>();
        for(int i=0;i<source.Length;)
        {
            var c=source[i];var key=c.Handle.Cell;var t=TileSet.Get(c.TileId);int length=1,maxRun=(int)(8*Fix64.Scale/Grid.CellSize.XRaw);
            if(mergeSolidRows&&t.Collision==TilemapCollisionKind.Solid)
            {
                while(length<maxRun&&i+length<source.Length)
                {
                    var n=source[i+length];var nk=n.Handle.Cell;var nt=TileSet.Get(n.TileId);
                    if(nk.Layer!=key.Layer||nk.Y!=key.Y||nk.X!=(long)key.X+length||nt.Collision!=TilemapCollisionKind.Solid||nt.CollisionLayer!=t.CollisionLayer||nt.CollisionMask!=t.CollisionMask)break;length++;
                }
            }
            if(result.Count>=maximumColliders)throw new GameException("TILEMAP_COLLISION_CAPACITY");
            var b=Bounds(key);long halfX=checked(Grid.CellSize.XRaw*length/2),halfY=Grid.CellSize.YRaw/2;var center=new PhysicsVector2(checked(b.Min.XRaw+halfX),checked(b.Min.YRaw+halfY));
            if(Int128.Abs(center.XRaw)>1024*(Int128)Fix64.Scale||Int128.Abs(center.YRaw)>1024*(Int128)Fix64.Scale)throw new GameException("TILEMAP_COLLISION_BOUNDS");
            var id=ColliderEntity(scope,key,length,t);result.Add(new(id,Physics2DShape.Box(new(halfX,halfY)),center){IsTrigger=t.Collision==TilemapCollisionKind.Trigger,Layer=t.CollisionLayer,Mask=t.CollisionMask});
            regions.Add(new(id,key.Layer,key.X,key.Y,length));i+=length;
        }
        return new(ContentSha256,CollisionSha256,result.ToArray(),regions.ToArray());
    }
    private EntityId ColliderEntity(EntityId scope,TilemapCellKey key,int length,TilemapTileDefinition tile)
    {
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartArray();w.WriteStringValue("tilemap-box-v1");w.WriteStringValue(scope.ToString());w.WriteStringValue(key.Layer);w.WriteNumberValue(key.X);w.WriteNumberValue(key.Y);w.WriteNumberValue(length);
            foreach(long v in new[]{Grid.Origin.XRaw,Grid.Origin.YRaw,Grid.CellSize.XRaw,Grid.CellSize.YRaw})w.WriteNumberValue(v);w.WriteNumberValue((int)tile.Collision);w.WriteNumberValue(tile.CollisionLayer);w.WriteNumberValue(tile.CollisionMask);w.WriteEndArray();
        }
        var bytes=SHA256.HashData(stream.ToArray())[..16];bytes[7]=(byte)((bytes[7]&15)|0x50);bytes[8]=(byte)((bytes[8]&63)|0x80);return EntityId.Parse(new Guid(bytes).ToString("D"));
    }
}
