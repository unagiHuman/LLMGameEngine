using System.Numerics;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public sealed record TilemapDraw(TilemapCell Cell,TilemapCellBounds Bounds,TilemapTileDefinition Tile,UiQuadCorners Corners);
public sealed record TilemapHit(TilemapCellHandle Cell,string TileId,Vector2 World,Vector2 SourceNormalized,float Alpha);
/// <summary>Immutable painter-ordered display snapshot. Verify map.IsAlive(hit.Cell) before editing a picked cell.</summary>
public sealed class TilemapFrame
{
    public Camera2D Camera {get;}
    public ScreenViewport Viewport {get;}
    public UiLayer Layer {get;}
    public IReadOnlyList<TilemapDraw> Draws {get;}
    public int OccupiedChunksTested {get;}
    public int CandidateCellsVisited {get;}
    internal TilemapFrame(Camera2D camera,ScreenViewport viewport,UiLayer layer,TilemapDraw[] draws,int chunks,int candidates)
    {Camera=camera;Viewport=viewport;Layer=layer;Draws=Array.AsReadOnly(draws);OccupiedChunksTested=chunks;CandidateCellsVisited=candidates;}
    public TilemapHit? HitTest(Vector2 pixel,bool alphaTest=false,float alphaThreshold=0)
    {
        if(!float.IsFinite(pixel.X)||!float.IsFinite(pixel.Y)||!float.IsFinite(alphaThreshold)||alphaThreshold<0||alphaThreshold>1)throw new GameException("TILEMAP_PICK");
        if(pixel.X<Viewport.X||pixel.Y<Viewport.Y||pixel.X>=Viewport.X+Viewport.Width||pixel.Y>=Viewport.Y+Viewport.Height)return null;
        var p=Camera.ScreenToWorld(pixel,Viewport);
        for(int i=Draws.Count-1;i>=0;i--)
        {
            var d=Draws[i];var min=d.Bounds.Min.ToVector2();var max=d.Bounds.Max.ToVector2();if(p.X<min.X||p.X>=max.X||p.Y<min.Y||p.Y>=max.Y)continue;
            var uv=new Vector2((p.X-min.X)/(max.X-min.X),(max.Y-p.Y)/(max.Y-min.Y));var transform=d.Cell.Transform;
            uv=transform.QuarterTurns switch{1=>new(1-uv.Y,uv.X),2=>Vector2.One-uv,3=>new(uv.Y,1-uv.X),_=>uv};
            // An included world cell edge can rotate onto the source image's 1 edge.
            // Keep that closed texture edge in its owned rect, as the GPU sampler does.
            var sample=Vector2.Clamp(uv,Vector2.Zero,new(MathF.BitDecrement(1)));
            float alpha=d.Tile.Sprite.SampleAlpha(sample,transform.FlipX,transform.FlipY)*d.Tile.ColorLinear.W;if(alphaTest&&alpha<=alphaThreshold)continue;
            if(transform.FlipX)uv.X=1-uv.X;if(transform.FlipY)uv.Y=1-uv.Y;
            return new(d.Cell.Handle,d.Cell.TileId,p,uv,alpha);
        }
        return null;
    }
}
public sealed partial class TilemapMap
{
    /// <summary>Screen selection resolves an integer cell; authored positions still come only from the fixed grid.</summary>
    public TilemapCellKey ScreenToCell(string layer,Camera2D camera,Vector2 pixel,ScreenViewport viewport)
    {
        Outside();ArgumentNullException.ThrowIfNull(camera);if(!layers.ContainsKey(layer))throw new GameException("TILEMAP_LAYER_MISSING");viewport.Validate();
        if(!float.IsFinite(pixel.X)||!float.IsFinite(pixel.Y)||pixel.X<viewport.X||pixel.Y<viewport.Y||pixel.X>=viewport.X+viewport.Width||pixel.Y>=viewport.Y+viewport.Height)throw new GameException("TILEMAP_PICK");
        var p=camera.ScreenToWorld(pixel,viewport);const double s=Engine.Core.Numerics.Prototypes.Fix64.Scale;
        double x=Math.Floor((p.X-Grid.Origin.XRaw/s)/(Grid.CellSize.XRaw/s)),y=Math.Floor((p.Y-Grid.Origin.YRaw/s)/(Grid.CellSize.YRaw/s));
        if(x< -MaximumCoordinate||x>MaximumCoordinate||y< -MaximumCoordinate||y>MaximumCoordinate)throw new GameException("TILEMAP_COORDINATE");return new(layer,(int)x,(int)y);
    }
    /// <summary>Only visible cells consume quads. Explicit budget reserves space for other sprites/HUD; overflow rejects the whole frame.</summary>
    public TilemapFrame Build(Camera2D camera,int width,int height,int maximumQuads=UiCanvas.MaximumQuads)
    {
        Outside();ArgumentNullException.ThrowIfNull(camera);camera.Validate();var viewport=new ScreenViewport(0,0,width,height);viewport.Validate();
        if(maximumQuads<0||maximumQuads>UiCanvas.MaximumQuads)throw new GameException("TILEMAP_DRAW_BUDGET");
        var world=new[]{Vector2.Zero,new(width,0),new Vector2(width,height),new(0,height)}.Select(p=>camera.ScreenToWorld(p,viewport)).ToArray();
        double ox=Grid.Origin.XRaw/(double)Engine.Core.Numerics.Prototypes.Fix64.Scale,oy=Grid.Origin.YRaw/(double)Engine.Core.Numerics.Prototypes.Fix64.Scale;
        double sx=Grid.CellSize.XRaw/(double)Engine.Core.Numerics.Prototypes.Fix64.Scale,sy=Grid.CellSize.YRaw/(double)Engine.Core.Numerics.Prototypes.Fix64.Scale;
        double minX=Math.Floor((world.Min(p=>p.X)-ox)/sx),maxX=Math.Floor((world.Max(p=>p.X)-ox)/sx),minY=Math.Floor((world.Min(p=>p.Y)-oy)/sy),maxY=Math.Floor((world.Max(p=>p.Y)-oy)/sy);
        var candidates=new List<TilemapCell>();int visited=0;
        foreach(var (chunk,values) in chunks)
        {
            if((long)chunk.X*ChunkSize>maxX||(long)chunk.X*ChunkSize+ChunkSize<minX||(long)chunk.Y*ChunkSize>maxY||(long)chunk.Y*ChunkSize+ChunkSize<minY)continue;
            visited+=values.Length;
            foreach(var c in values){var key=c.Handle.Cell;if(key.X<minX-1||key.X>maxX||key.Y<minY-1||key.Y>maxY||!layers[key.Layer].Visible)continue;if(TileSet.Get(c.TileId).ColorLinear.W>0)candidates.Add(c);}
        }
        var canvas=new UiCanvas(width,height);var draws=new List<TilemapDraw>();
        foreach(var cell in candidates.OrderBy(c=>layers[c.Handle.Cell.Layer].Order).ThenBy(c=>c.Handle.Cell.Layer,StringComparer.Ordinal).ThenBy(c=>c.Handle.Cell.Y).ThenBy(c=>c.Handle.Cell.X))
        {
            var b=Bounds(cell.Handle.Cell);var a=b.Min.ToVector2();var z=b.Max.ToVector2();var corners=new[]{new Vector2(a.X,z.Y),z,new Vector2(z.X,a.Y),a}.Select(p=>camera.WorldToScreen(p,viewport)).ToArray();
            if(corners.All(p=>p.X<0)||corners.All(p=>p.Y<0)||corners.All(p=>p.X>width)||corners.All(p=>p.Y>height))continue;
            bool collapsed=false;for(int i=0;i<4;i++){var p=corners[i];var q=corners[(i+1)%4];var r=corners[(i+2)%4];if(((double)q.X-p.X)*(r.Y-q.Y)-((double)q.Y-p.Y)*(r.X-q.X)==0){collapsed=true;break;}}if(collapsed)continue;
            if(draws.Count>=maximumQuads)throw new GameException("TILEMAP_VISIBLE_CAPACITY");
            int turn=cell.Transform.QuarterTurns;var quad=new UiQuadCorners(corners[(4-turn)%4],corners[(5-turn)%4],corners[(6-turn)%4],corners[(7-turn)%4]);var tile=TileSet.Get(cell.TileId);var uv=tile.Sprite.Uv;
            if(cell.Transform.FlipX)(uv.X,uv.Z)=(uv.Z,uv.X);if(cell.Transform.FlipY)(uv.Y,uv.W)=(uv.W,uv.Y);
            int count=canvas.Count;canvas.AddImageQuad(tile.Sprite.Texture,quad,tile.ColorLinear,uv);if(canvas.Count!=count)draws.Add(new(cell,b,tile,quad));
        }
        return new(camera,viewport,canvas.Build(),draws.ToArray(),chunks.Count,visited);
    }
}
