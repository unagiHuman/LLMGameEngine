using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

/// <summary>World XY, +Y up. Screen coordinates address continuous viewport edges, not integer pixel centers.</summary>
public sealed record Camera2D(Vector2 Position,float VerticalSize=10,float RotationRadians=0)
{
    public void Validate()
    {
        if(!float.IsFinite(Position.X)||!float.IsFinite(Position.Y)||Math.Abs(Position.X)>1e6f||Math.Abs(Position.Y)>1e6f
            ||!float.IsFinite(VerticalSize)||VerticalSize<.0001f||VerticalSize>1e6f||!float.IsFinite(RotationRadians))throw new GameException("CAMERA2D_POSE");
    }
    public Vector2 WorldToScreen(Vector2 point,ScreenViewport viewport)
    {
        Validate();viewport.Validate();Point(point);
        double c=Math.Cos(RotationRadians),s=Math.Sin(RotationRadians),x=(double)point.X-Position.X,y=(double)point.Y-Position.Y,ppu=viewport.Height/(double)VerticalSize;
        var result=new Vector2((float)(viewport.X+viewport.Width*.5+(c*x+s*y)*ppu),(float)(viewport.Y+viewport.Height*.5-(-s*x+c*y)*ppu));Point(result);return result;
    }
    public Vector2 ScreenToWorld(Vector2 pixel,ScreenViewport viewport)
    {
        Validate();viewport.Validate();Point(pixel);
        double c=Math.Cos(RotationRadians),s=Math.Sin(RotationRadians),unit=VerticalSize/(double)viewport.Height;
        double x=(pixel.X-viewport.X-viewport.Width*.5)*unit,y=-(pixel.Y-viewport.Y-viewport.Height*.5)*unit;
        var result=new Vector2((float)(Position.X+c*x-s*y),(float)(Position.Y+s*x+c*y));Point(result);return result;
    }
    public ForwardCamera Apply(ForwardCamera authored,float aspect)
    {
        Validate();var up=new Vector3(-MathF.Sin(RotationRadians),MathF.Cos(RotationRadians),0);
        return new CameraLens(Orthographic:true,OrthographicHeight:VerticalSize,Far:100).Apply(authored,
            new(new(Position,10),-Vector3.UnitZ,up,CameraRigMode.TopDown,true,false,10,10,1,false,false),aspect);
    }
    public byte[] Save()
    {
        Validate();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);writer.Write("CAM2D001"u8);
        writer.Write(Position.X);writer.Write(Position.Y);writer.Write(VerticalSize);writer.Write(RotationRadians);writer.Flush();var payload=stream.ToArray();return [..payload,..SHA256.HashData(payload)];
    }
    public static Camera2D FromBytes(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length!=56)throw new GameException("CAMERA2D_SNAPSHOT_BOUNDS");
        if(!bytes[..8].SequenceEqual("CAM2D001"u8))throw new GameException("CAMERA2D_SNAPSHOT_VERSION");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes[..24]),bytes[24..]))throw new GameException("CAMERA2D_SNAPSHOT_HASH");
        using var reader=new BinaryReader(new MemoryStream(bytes.Slice(8,16).ToArray(),false));var result=new Camera2D(new(reader.ReadSingle(),reader.ReadSingle()),reader.ReadSingle(),reader.ReadSingle());result.Validate();return result;
    }
    private static void Point(Vector2 value){if(!float.IsFinite(value.X)||!float.IsFinite(value.Y))throw new GameException("CAMERA2D_POINT");}
}

public sealed record Camera2DSettings(float MoveSpeed=4,float BoostMultiplier=4,float RotationSpeed=MathF.PI/2,
    float ZoomExponentPerNotch=.12f,float WheelUnitsPerNotch=120,float MinimumSize=.1f,float MaximumSize=100);

public sealed class Camera2DController
{
    private readonly Camera2DSettings settings;
    private readonly int thread=Environment.CurrentManagedThreadId;
    private Camera2D frame;
    public Camera2D Frame=>Volatile.Read(ref frame);
    public Camera2DController(Camera2D camera,Camera2DSettings? settings=null)
    {
        ArgumentNullException.ThrowIfNull(camera);this.settings=settings??new();
        float[] values=[this.settings.MoveSpeed,this.settings.BoostMultiplier,this.settings.RotationSpeed,this.settings.ZoomExponentPerNotch,this.settings.WheelUnitsPerNotch,this.settings.MinimumSize,this.settings.MaximumSize];
        if(values.Any(n=>!float.IsFinite(n))||this.settings.MoveSpeed<0||this.settings.BoostMultiplier<1||this.settings.RotationSpeed<0||this.settings.ZoomExponentPerNotch<0||this.settings.ZoomExponentPerNotch>4
            ||this.settings.WheelUnitsPerNotch<=0||this.settings.MinimumSize<.0001f||this.settings.MaximumSize>1e6f||this.settings.MaximumSize<this.settings.MinimumSize)throw new GameException("CAMERA2D_SETTINGS");
        frame=camera;Reset(camera);
    }
    public void Reset(Camera2D camera)
    {
        Outside();ArgumentNullException.ThrowIfNull(camera);camera.Validate();if(camera.VerticalSize<settings.MinimumSize||camera.VerticalSize>settings.MaximumSize)throw new GameException("CAMERA2D_SETTINGS");Volatile.Write(ref frame,camera);
    }
    public Camera2D Update(InputActionSnapshot input,float dt,ScreenViewport viewport,Vector2? zoomAnchor=null)
    {
        Outside();ArgumentNullException.ThrowIfNull(input);viewport.Validate();
        if(!float.IsFinite(dt)||dt<0||dt>.25f)throw new GameException("CAMERA_DELTA_TIME");
        var old=Frame;var next=old;Vector2 anchor=zoomAnchor??new Vector2(viewport.X+viewport.Width/2f,viewport.Y+viewport.Height/2f);
        // Validate an optional anchor before publishing any pan/rotation.
        _=old.ScreenToWorld(anchor,viewport);
        var axis=new Vector2(input["camera.strafe"].Value,input["camera.forward"].Value);if(axis.LengthSquared()>1)axis=Vector2.Normalize(axis);
        var movement=Vector2.TransformNormal(axis,Matrix3x2.CreateRotation(old.RotationRadians))*settings.MoveSpeed*dt*(input["camera.boost"].Active?settings.BoostMultiplier:1);
        var look=input["camera.look"];
        if(look.Active||look.Released&&!look.Cancelled)
        {
            var delta=new Vector2(input["camera.look-x"].Value,input["camera.look-y"].Value);
            movement-=Vector2.TransformNormal(new Vector2(delta.X,-delta.Y)*(old.VerticalSize/viewport.Height),Matrix3x2.CreateRotation(old.RotationRadians));
        }
        next=next with{Position=next.Position+movement,RotationRadians=MathF.IEEERemainder(next.RotationRadians+input["camera.rotate"].Value*settings.RotationSpeed*dt,2*MathF.PI)};
        double exponent=Math.Clamp(-input["camera.zoom"].Value/settings.WheelUnitsPerNotch*settings.ZoomExponentPerNotch,-80,80);
        float size=(float)Math.Clamp(next.VerticalSize*Math.Exp(exponent),settings.MinimumSize,settings.MaximumSize);
        var before=next.ScreenToWorld(anchor,viewport);next=next with{VerticalSize=size};next=next with{Position=next.Position+before-next.ScreenToWorld(anchor,viewport)};next.Validate();Volatile.Write(ref frame,next);return next;
    }
    private void Outside(){if(Environment.CurrentManagedThreadId!=thread)throw new GameException("CAMERA2D_THREAD");}
    public static InputActionBinding[] DefaultBindings=>[..FreeCameraController.DefaultBindings.Where(b=>b.Action!="camera.vertical"),
        new("camera.rotate",InputSource.Keyboard,"q",Polarity:-1),new("camera.rotate",InputSource.Keyboard,"e"),new("camera.zoom",InputSource.Mouse,"wheel",InputActionMode.Delta,-1000000,1000000)];
}
