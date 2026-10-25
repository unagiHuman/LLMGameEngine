using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay.Scene;

/// <summary>Bounded sparse orthogonal XY map. Rendering is culled; collision baking always reads the entire map.</summary>
public sealed partial class TilemapMap
{
    public const int MaximumCells=65_536,MaximumLayers=16,MaximumEditBatch=4096,MaximumCoordinate=65_535,ChunkSize=16;
    private readonly int thread=Environment.CurrentManagedThreadId;
    private Guid owner=Guid.NewGuid();
    private long generation,revision;
    private Dictionary<string,TilemapLayer> layers=new(StringComparer.Ordinal);
    private Dictionary<TilemapCellKey,TilemapCell> cells=[];
    private Dictionary<(int X,int Y),TilemapCell[]> chunks=[];
    private string json="",contentHash="",collisionHash="";
    private TilemapGrid grid;
    private TilemapTileSet tileSet=null!;
    public TilemapGrid Grid {get{Outside();return grid;}private set=>grid=value;}
    public TilemapTileSet TileSet {get{Outside();return tileSet;}private set=>tileSet=value;}
    public int Count {get{Outside();return cells.Count;}}
    public long Revision {get{Outside();return revision;}}
    public string ContentSha256 {get{Outside();return contentHash;}}
    public string CollisionSha256 {get{Outside();return collisionHash;}}
    public IReadOnlyList<TilemapLayer> Layers {get{Outside();return Array.AsReadOnly(layers.Values.OrderBy(l=>l.Order).ThenBy(l=>l.Id,StringComparer.Ordinal).ToArray());}}
    public IReadOnlyList<TilemapCell> Cells {get{Outside();return Array.AsReadOnly(Ordered(cells.Values).ToArray());}}
    public TilemapMap(TilemapGrid grid,TilemapTileSet tileSet,IEnumerable<TilemapLayer> layers,IEnumerable<TilemapCellEdit>? initialCells=null)
    {
        ValidateGrid(grid);ArgumentNullException.ThrowIfNull(tileSet);ArgumentNullException.ThrowIfNull(layers);Grid=grid;TileSet=tileSet;
        var values=layers.Take(MaximumLayers+1).ToArray();if(values.Length is 0 or >MaximumLayers||values.Any(l=>l is null))throw new GameException("TILEMAP_LAYER_CAPACITY");
        foreach(var l in values){TilemapNames.Validate(l.Id);if(!this.layers.TryAdd(l.Id,l))throw new GameException("TILEMAP_LAYER_DUPLICATE");}
        Publish(this.layers,[],0,0);Edit(initialCells??[],MaximumCells);
    }
    public TilemapCellHandle Resolve(TilemapCellKey cell){Outside();return cells.TryGetValue(cell,out var value)?value.Handle:throw new GameException("TILEMAP_CELL_MISSING");}
    public bool IsAlive(TilemapCellHandle handle){Outside();return handle.Owner==owner&&cells.TryGetValue(handle.Cell,out var value)&&value.Handle.Generation==handle.Generation;}
    public TilemapCell Get(TilemapCellHandle handle){Outside();return IsAlive(handle)?cells[handle.Cell]:throw new GameException("TILEMAP_STALE_HANDLE");}
    public bool TryGetCell(TilemapCellKey key,out TilemapCell cell){Outside();return cells.TryGetValue(key,out cell);}
    public bool SetCell(TilemapCellKey cell,string? tileId,TilemapCellTransform transform=default)=>Apply([new(cell,tileId,transform)]);
    /// <summary>Validate the whole edit batch and complete encoding before publishing. Duplicate cell edits are rejected.</summary>
    public bool Apply(IEnumerable<TilemapCellEdit> edits){Outside();return Edit(edits,MaximumEditBatch);}
    private bool Edit(IEnumerable<TilemapCellEdit> edits,int limit)
    {
        ArgumentNullException.ThrowIfNull(edits);var batch=edits.Take(limit+1).ToArray();if(batch.Length>limit)throw new GameException("TILEMAP_EDIT_CAPACITY");
        var seen=new HashSet<TilemapCellKey>();var next=new Dictionary<TilemapCellKey,TilemapCell>(cells);long count=generation;bool changed=false;
        foreach(var e in batch)
        {
            ValidateCell(e.Cell);if(!seen.Add(e.Cell))throw new GameException("TILEMAP_DUPLICATE_EDIT");
            if(e.Transform.QuarterTurns is <0 or >3)throw new GameException("TILEMAP_TRANSFORM");
            if(e.TileId is null){changed|=next.Remove(e.Cell);continue;}
            _=TileSet.Get(e.TileId);
            if(next.TryGetValue(e.Cell,out var old)&&old.TileId==e.TileId&&old.Transform==e.Transform)continue;
            if(count==long.MaxValue)throw new GameException("TILEMAP_GENERATION");next[e.Cell]=new(new(owner,++count,e.Cell),e.TileId,e.Transform);changed=true;
        }
        if(next.Count>MaximumCells)throw new GameException("TILEMAP_CAPACITY");
        if(changed)Publish(layers,next,count,NextRevision());return changed;
    }
    public bool SetLayer(TilemapLayer layer)
    {
        Outside();ArgumentNullException.ThrowIfNull(layer);TilemapNames.Validate(layer.Id);if(!layers.TryGetValue(layer.Id,out var old))throw new GameException("TILEMAP_LAYER_MISSING");
        if(old==layer)return false;var next=new Dictionary<string,TilemapLayer>(layers,StringComparer.Ordinal){[layer.Id]=layer};Publish(next,cells,generation,NextRevision());return true;
    }
    public TilemapCellBounds Bounds(TilemapCellKey cell)
    {
        Outside();ValidateCell(cell);long x=checked(Grid.Origin.XRaw+(long)cell.X*Grid.CellSize.XRaw),y=checked(Grid.Origin.YRaw+(long)cell.Y*Grid.CellSize.YRaw);
        return new(new(x,y),new(checked(x+Grid.CellSize.XRaw),checked(y+Grid.CellSize.YRaw)));
    }
    /// <summary>Exact signed floor in fixed coordinates, including negative cells and boundaries.</summary>
    public TilemapCellKey WorldToCell(string layer,PhysicsVector2 world)
    {Outside();if(!layers.ContainsKey(layer))throw new GameException("TILEMAP_LAYER_MISSING");var key=new TilemapCellKey(layer,Floor((Int128)world.XRaw-Grid.Origin.XRaw,Grid.CellSize.XRaw),Floor((Int128)world.YRaw-Grid.Origin.YRaw,Grid.CellSize.YRaw));ValidateCell(key);return key;}
    private void Publish(Dictionary<string,TilemapLayer> nextLayers,Dictionary<TilemapCellKey,TilemapCell> nextCells,long nextGeneration,long nextRevision)
    {
        string encoded=Encode(Grid,TileSet,nextLayers,nextCells);string physics=EncodeCollision(Grid,TileSet,nextLayers,nextCells);
        var indexed=nextCells.Values.GroupBy(c=>(Chunk(c.Handle.Cell.X),Chunk(c.Handle.Cell.Y))).ToDictionary(g=>g.Key,g=>g.ToArray());
        string hash=GameFormat.Hash(encoded),pHash=GameFormat.Hash(physics);
        layers=nextLayers;cells=nextCells;generation=nextGeneration;revision=nextRevision;chunks=indexed;json=encoded;contentHash=hash;collisionHash=pHash;
    }
    private long NextRevision()=>revision==long.MaxValue?throw new GameException("TILEMAP_REVISION"):revision+1;
    private static IEnumerable<TilemapCell> Ordered(IEnumerable<TilemapCell> values)=>values.OrderBy(c=>c.Handle.Cell.Layer,StringComparer.Ordinal).ThenBy(c=>c.Handle.Cell.Y).ThenBy(c=>c.Handle.Cell.X);
    private void ValidateCell(TilemapCellKey cell)
    {if(cell.Layer is null||!layers.ContainsKey(cell.Layer))throw new GameException("TILEMAP_LAYER_MISSING");if(Math.Abs((long)cell.X)>MaximumCoordinate||Math.Abs((long)cell.Y)>MaximumCoordinate)throw new GameException("TILEMAP_COORDINATE");}
    private static void ValidateGrid(TilemapGrid grid)
    {
        const long s=Fix64.Scale;
        if(Int128.Abs(grid.Origin.XRaw)>1024*(Int128)s||Int128.Abs(grid.Origin.YRaw)>1024*(Int128)s||grid.CellSize.XRaw<s/4||grid.CellSize.XRaw>8*s||grid.CellSize.YRaw<s/4||grid.CellSize.YRaw>8*s||(grid.CellSize.XRaw&1)!=0||(grid.CellSize.YRaw&1)!=0)throw new GameException("TILEMAP_GRID");
    }
    private static int Floor(Int128 numerator,long denominator)
    {var q=numerator/denominator;if(numerator%denominator<0)q--;if(q<int.MinValue||q>int.MaxValue)throw new GameException("TILEMAP_COORDINATE");return(int)q;}
    private static int Chunk(int value)=>value>=0?value/ChunkSize:(value-(ChunkSize-1))/ChunkSize;
    private void Outside(){if(thread!=Environment.CurrentManagedThreadId)throw new GameException("TILEMAP_THREAD");}
}
