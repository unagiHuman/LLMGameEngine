using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;
using Engine.Assets;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public static class SpriteTransform
{
    public static Matrix3x2 Trs(Vector2 position,float radians,Vector2 scale)
    {var value=Matrix3x2.CreateScale(scale)*Matrix3x2.CreateRotation(radians)*Matrix3x2.CreateTranslation(position);Validate(value);return value;}
    public static Matrix3x2 FromWorld(Matrix4x4 world)
    {
        if(!CameraRigMath.Finite(world)||world.M13!=0||world.M23!=0||world.M31!=0||world.M32!=0||world.M33!=1||world.M43!=0||world.M14!=0||world.M24!=0||world.M34!=0||world.M44!=1)throw new GameException("SPRITE_WORLD_PLANE");
        var result=new Matrix3x2(world.M11,world.M12,world.M21,world.M22,world.M41,world.M42);Validate(result);return result;
    }
    internal static void Validate(Matrix3x2 value)
    {
        float[] numbers=[value.M11,value.M12,value.M21,value.M22,value.M31,value.M32];double determinant=(double)value.M11*value.M22-(double)value.M12*value.M21;
        if(numbers.Any(n=>!float.IsFinite(n)||Math.Abs(n)>1e6f)||Math.Abs(determinant)<1e-12||!Matrix3x2.Invert(value,out var inverse)
            ||new[]{inverse.M11,inverse.M12,inverse.M21,inverse.M22,inverse.M31,inverse.M32}.Any(n=>!float.IsFinite(n)))throw new GameException("SPRITE_TRANSFORM");
    }
}
public sealed record SpriteDescription(SpriteAsset Sprite)
{
    public Matrix3x2 Transform {get;init;}=Matrix3x2.Identity;
    public Vector4 ColorLinear {get;init;}=Vector4.One;
    public int SortingLayer {get;init;}
    public int Order {get;init;}
    public bool FlipX {get;init;}
    public bool FlipY {get;init;}
    public bool Visible {get;init;}=true;
}
public sealed class SpriteHandle
{
    internal SpriteScene Owner {get;} internal string Id {get;} internal long Generation {get;}
    internal SpriteHandle(SpriteScene owner,string id,long generation){Owner=owner;Id=id;Generation=generation;}
}
public sealed record SpriteObservation(string Id,SpriteHandle Handle,SpriteDescription Description);
public sealed record SpriteDraw(SpriteObservation Sprite,UiQuadCorners Corners);
public sealed record SpriteHit(SpriteHandle Handle,string Id,Vector2 World,Vector2 Local,Vector2 Normalized,float Alpha);

/// <summary>Immutable painter-ordered snapshot. Hit tests use the same XY transform, pivot and Flip; alpha is an explicit CPU reference.</summary>
public sealed class SpriteSceneFrame
{
    public Camera2D Camera {get;} public ScreenViewport Viewport {get;} public UiLayer Layer {get;} public ReadOnlyCollection<SpriteDraw> Draws {get;}
    internal SpriteSceneFrame(Camera2D camera,ScreenViewport viewport,UiLayer layer,SpriteDraw[] draws){Camera=camera;Viewport=viewport;Layer=layer;Draws=Array.AsReadOnly(draws);}
    public SpriteHit? HitTest(Vector2 pixel,bool alphaTest=false,float alphaThreshold=0)
    {
        if(!float.IsFinite(pixel.X)||!float.IsFinite(pixel.Y)||!float.IsFinite(alphaThreshold)||alphaThreshold<0||alphaThreshold>1)throw new GameException("SPRITE_PICK");
        if(pixel.X<Viewport.X||pixel.Y<Viewport.Y||pixel.X>=Viewport.X+Viewport.Width||pixel.Y>=Viewport.Y+Viewport.Height)return null;
        var world=Camera.ScreenToWorld(pixel,Viewport);
        for(int i=Draws.Count-1;i>=0;i--)
        {
            var item=Draws[i].Sprite;var d=item.Description;var size=d.Sprite.WorldSize;Matrix3x2.Invert(d.Transform,out var inverse);var local=Vector2.Transform(world,inverse);
            var pivot=SpriteScene.GeometryPivot(d);var uv=new Vector2(local.X/size.X+pivot.X,1-pivot.Y-local.Y/size.Y);
            if(uv.X<0||uv.Y<0||uv.X>=1||uv.Y>=1)continue;
            float alpha=d.Sprite.SampleAlpha(uv,d.FlipX,d.FlipY)*d.ColorLinear.W;if(alphaTest&&alpha<=alphaThreshold)continue;
            return new(item.Handle,item.Id,world,local,uv,alpha);
        }
        return null;
    }
}

/// <summary>World XY sprites composited after 3D color and before HUD. No 3D depth/identity attachment or physics owner is implied.</summary>
public sealed partial class SpriteScene
{
    public const int MaximumSprites=UiCanvas.MaximumQuads;
    private Dictionary<string,SpriteObservation> sprites=new(StringComparer.Ordinal);
    private long generation;
    private readonly int thread=Environment.CurrentManagedThreadId;
    public int Count=>sprites.Count;
    public SpriteHandle Create(string id,SpriteDescription description)
    {
        Outside();Name(id);Validate(description);
        if(sprites.Count>=MaximumSprites)throw new GameException("SPRITE_CAPACITY");if(sprites.ContainsKey(id))throw new GameException("SPRITE_DUPLICATE");if(generation==long.MaxValue)throw new GameException("SPRITE_GENERATION");
        var handle=new SpriteHandle(this,id,generation+1);sprites.Add(id,new(id,handle,description));generation++;return handle;
    }
    public bool IsAlive(SpriteHandle handle){Outside();return handle is not null&&ReferenceEquals(handle.Owner,this)&&sprites.TryGetValue(handle.Id,out var value)&&value.Handle.Generation==handle.Generation;}
    public SpriteObservation Get(SpriteHandle handle){Outside();return Require(handle);}
    public void Update(SpriteHandle handle,SpriteDescription description){Outside();var old=Require(handle);Validate(description);sprites[old.Id]=old with{Description=description};}
    public void SetTransform(SpriteHandle handle,Matrix3x2 transform)=>Update(handle,Get(handle).Description with{Transform=transform});
    public void SetFrame(SpriteHandle handle,SpriteAsset sprite)=>Update(handle,Get(handle).Description with{Sprite=sprite});
    public void Remove(SpriteHandle handle){Outside();var value=Require(handle);sprites.Remove(value.Id);}
    public SpriteSceneFrame Build(Camera2D camera,int width,int height)
    {
        Outside();ArgumentNullException.ThrowIfNull(camera);camera.Validate();var viewport=new ScreenViewport(0,0,width,height);viewport.Validate();var canvas=new UiCanvas(width,height);var draws=new List<SpriteDraw>();
        foreach(var item in Ordered())
        {
            var d=item.Description;if(!d.Visible||d.ColorLinear.W==0)continue;var points=Points(d);var screen=points.Select(p=>camera.WorldToScreen(p,viewport)).ToArray();var c=new UiQuadCorners(screen[0],screen[1],screen[2],screen[3]);
            if(screen.All(p=>p.X<0)||screen.All(p=>p.Y<0)||screen.All(p=>p.X>width)||screen.All(p=>p.Y>height))continue;
            // A valid world quad can collapse after float pixel projection at a distant zoom.
            // It has no raster area and should not turn an otherwise valid scene into an invalid display list.
            bool collapsed=false;for(int i=0;i<4;i++){var a=screen[i];var b=screen[(i+1)%4];var e=screen[(i+2)%4];if(((double)b.X-a.X)*(e.Y-b.Y)-((double)b.Y-a.Y)*(e.X-b.X)==0){collapsed=true;break;}}if(collapsed)continue;
            var uv=d.Sprite.Uv;if(d.FlipX)(uv.X,uv.Z)=(uv.Z,uv.X);if(d.FlipY)(uv.Y,uv.W)=(uv.W,uv.Y);
            int count=canvas.Count;canvas.AddImageQuad(d.Sprite.Texture,c,d.ColorLinear,uv);if(canvas.Count!=count)draws.Add(new(item,c));
        }
        return new(camera,viewport,canvas.Build(),draws.ToArray());
    }
    private IEnumerable<SpriteObservation> Ordered()=>sprites.Values.OrderBy(s=>s.Description.SortingLayer).ThenBy(s=>s.Description.Order).ThenBy(s=>s.Id,StringComparer.Ordinal);
    private SpriteObservation Require(SpriteHandle handle)=>IsAlive(handle)?sprites[handle.Id]:throw new GameException("SPRITE_STALE_HANDLE");
    private static Vector2[] Points(SpriteDescription d)
    {
        var size=d.Sprite.WorldSize;var p=GeometryPivot(d);float left=-p.X*size.X,right=(1-p.X)*size.X,top=(1-p.Y)*size.Y,bottom=-p.Y*size.Y;
        return new[]{new Vector2(left,top),new(right,top),new(right,bottom),new(left,bottom)}.Select(v=>Vector2.Transform(v,d.Transform)).ToArray();
    }
    internal static Vector2 GeometryPivot(SpriteDescription d)=>new(d.FlipX?1-d.Sprite.Pivot.X:d.Sprite.Pivot.X,d.FlipY?1-d.Sprite.Pivot.Y:d.Sprite.Pivot.Y);
    private static void Validate(SpriteDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);ArgumentNullException.ThrowIfNull(description.Sprite);SpriteTransform.Validate(description.Transform);var color=description.ColorLinear;
        if(!float.IsFinite(color.X)||!float.IsFinite(color.Y)||!float.IsFinite(color.Z)||!float.IsFinite(color.W)||color.X<0||color.X>1||color.Y<0||color.Y>1||color.Z<0||color.Z>1||color.W<0||color.W>1)throw new GameException("SPRITE_COLOR");
        if(Points(description).Any(p=>!float.IsFinite(p.X)||!float.IsFinite(p.Y)||Math.Abs(p.X)>1e6f||Math.Abs(p.Y)>1e6f))throw new GameException("SPRITE_WORLD_BOUNDS");
    }
    private static void Name(string? id)
    {
        if(string.IsNullOrWhiteSpace(id)||id.Length>128||id.Any(char.IsControl))throw new GameException("SPRITE_NAME");
        try{_=new UTF8Encoding(false,true).GetByteCount(id);}catch(EncoderFallbackException){throw new GameException("SPRITE_NAME");}
    }
    private void Outside(){if(Environment.CurrentManagedThreadId!=thread)throw new GameException("SPRITE_THREAD");}
}
