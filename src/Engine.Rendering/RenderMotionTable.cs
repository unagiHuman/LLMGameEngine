using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

public readonly record struct RenderMotionSample(Vector2 PreviousUv,float PreviousDeviceDepth,bool Valid)
{public Vector4 Packed=>new(PreviousUv,PreviousDeviceDepth,Valid?1:0);}
public readonly record struct RenderPreviousViewRay(Vector3 IncidentDirection,bool Valid);
public sealed record RenderMotionObject(uint ObjectId,string SourceEntityId,string? MotionIdentity,string MeshHash,string VertexHash,Matrix4x4 World);
/// <summary>Owned immutable camera/rigid-pose metadata. Contains no simulation state or GPU pixels.</summary>
public sealed class RenderMotionFrame
{
    private readonly RenderMotionObject[] objects;
    public ForwardBinding Binding {get;}
    public ForwardCamera Camera {get;}
    public RenderMotionObject[] Objects=>objects.ToArray();
    internal ReadOnlySpan<RenderMotionObject> ObjectData=>objects;
    private RenderMotionFrame(ForwardBinding binding,ForwardCamera camera,RenderMotionObject[] objects){Binding=binding;Camera=camera;this.objects=objects;}
    public static RenderMotionFrame Capture(ForwardFrameInput input,string vertexHash="fixed-forward",IReadOnlyDictionary<string,string>? ownedMeshHashes=null,IReadOnlyDictionary<string,string>? materialVertexHashes=null)
    {ForwardFrameValidation.Validate(input);return CaptureValidated(input,vertexHash,ownedMeshHashes,materialVertexHashes);}
    internal static RenderMotionFrame CaptureValidated(ForwardFrameInput input,string vertexHash,IReadOnlyDictionary<string,string>? ownedMeshHashes=null,IReadOnlyDictionary<string,string>? materialVertexHashes=null)
    {
        ArgumentNullException.ThrowIfNull(input);var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var mesh in input.Scene.Meshes)
        {
            if(ownedMeshHashes is not null&&ownedMeshHashes.TryGetValue(mesh.Id,out var hash))hashes.Add(mesh.Id,hash);
            else {using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);sha.AppendData(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));sha.AppendData(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));hashes.Add(mesh.Id,Convert.ToHexStringLower(sha.GetHashAndReset()));}
        }
        return new(input.Binding,input.Scene.Camera,input.Scene.Instances.Select(i=>new RenderMotionObject(i.ObjectId,i.SourceEntityId,i.MotionIdentity,hashes[input.Scene.Meshes[i.MeshIndex].Id],materialVertexHashes is not null?materialVertexHashes[input.Scene.Materials[i.MaterialIndex].Id]:vertexHash,i.World)).OrderBy(i=>i.ObjectId).ToArray());
    }
}
/// <summary>Version-one table: 44 header floats and 20 per current object. Object IDs retain exact uint bits.</summary>
public sealed class RenderMotionTable
{
    public const int HeaderFloatCount=44,ObjectFloatCount=20,MaximumObjects=4096;
    public const int MaximumFloatCount=HeaderFloatCount+MaximumObjects*ObjectFloatCount;
    public const int PreviousViewRayTailFloatCount=17;
    private readonly float[] data;
    private readonly RenderViewInputs current;
    private readonly RenderViewInputs? previous;
    private readonly Dictionary<uint,Matrix4x4> transforms;
    public bool Valid {get;}
    public int ObjectCount {get;}
    public int MatchedObjects=>transforms.Count;
    public int Width {get;}
    public int Height {get;}
    internal ReadOnlySpan<float> Data=>data;
    public float[] Export()=>data.ToArray();
    private RenderMotionTable(float[] data,RenderViewInputs current,RenderViewInputs? previous,Dictionary<uint,Matrix4x4> transforms,bool valid,int count,int width,int height)
    {this.data=data;this.current=current;this.previous=previous;this.transforms=transforms;Valid=valid;ObjectCount=count;Width=width;Height=height;}
    public static RenderMotionTable Create(ForwardFrameInput current,ForwardFrameInput? previous,int width,int height,string vertexHash="fixed-forward")
        =>Create(RenderMotionFrame.Capture(current,vertexHash),previous is null?null:RenderMotionFrame.Capture(previous,vertexHash),width,height,current.TemporalResetReason is null);
    // Preserve the original CLR entry point and its optional default for previously
    // compiled callers. The extended table is an explicit six-argument declaration.
    public static RenderMotionTable Create(RenderMotionFrame current,RenderMotionFrame? previous,int width,int height,bool allowPrevious=true)
        =>Create(current,previous,width,height,allowPrevious,includePreviousViewRay:false);
    public static RenderMotionTable Create(RenderMotionFrame current,RenderMotionFrame? previous,int width,int height,bool allowPrevious,bool includePreviousViewRay)
    {
        ArgumentNullException.ThrowIfNull(current);_=RenderViewInputs.TexelUv(Vector2.Zero,width,height);
        var view=RenderViewInputs.Create(current.Camera);var old=previous is null?null:RenderViewInputs.Create(previous.Camera);
        var a=current.Binding;var b=previous?.Binding;
        bool valid=allowPrevious&&b is not null&&a.RunId==b.RunId&&a.BuildHash==b.BuildHash&&a.AssetHash==b.AssetHash&&a.SimEpoch==b.SimEpoch&&a.RenderEpoch==b.RenderEpoch&&a.Tick>=b.Tick&&current.Camera.Orthographic==previous!.Camera.Orthographic;
        var objects=current.ObjectData.ToArray();if(objects.Length>MaximumObjects||objects.Any(o=>o.ObjectId==0)||objects.Select(o=>o.ObjectId).Distinct().Count()!=objects.Length)throw new RenderContractException("MOTION_OBJECTS");
        int tail=HeaderFloatCount+objects.Length*ObjectFloatCount;
        var values=new float[tail+(includePreviousViewRay?PreviousViewRayTailFloatCount:0)];WriteMatrix(values,0,view.InverseViewProjection);
        if(includePreviousViewRay){WriteMatrix(values,tail,old?.InverseViewProjection??Matrix4x4.Identity);values[tail+16]=old?.Orthographic==true?1:0;}
        WriteMatrix(values,16,old?.ViewProjection??Matrix4x4.Identity);values[32]=old?.Eye.X??0;values[33]=old?.Eye.Y??0;values[34]=old?.Eye.Z??0;values[35]=valid?1:0;
        values[36]=old?.Forward.X??0;values[37]=old?.Forward.Y??0;values[38]=old?.Forward.Z??0;values[39]=objects.Length;values[40]=width;values[41]=height;
        var known=previous?.Objects.ToDictionary(o=>o.ObjectId)??new();var transforms=new Dictionary<uint,Matrix4x4>();
        static bool Affine(Matrix4x4 m)=>m.M14==0&&m.M24==0&&m.M34==0&&m.M44==1;
        if(objects.Any(o=>!Affine(o.World))||previous?.Objects.Any(o=>!Affine(o.World))==true)throw new RenderContractException("MOTION_WORLD_AFFINE");
        for(int i=0;i<objects.Length;i++)
        {
            var o=objects[i];int offset=HeaderFloatCount+i*ObjectFloatCount;values[offset]=BitConverter.UInt32BitsToSingle(o.ObjectId);
            if(valid&&!string.IsNullOrWhiteSpace(o.MotionIdentity)&&known.TryGetValue(o.ObjectId,out var p)&&o.SourceEntityId==p.SourceEntityId&&o.MotionIdentity==p.MotionIdentity&&o.MeshHash==p.MeshHash&&o.VertexHash==p.VertexHash&&Affine(o.World)&&Affine(p.World)&&Matrix4x4.Invert(o.World,out var inverse))
            {var transform=inverse*p.World;if(RenderMath.Finite(transform)){values[offset+1]=1;WriteMatrix(values,offset+4,transform);transforms.Add(o.ObjectId,transform);}}
        }
        return new(values,view,old,transforms,valid,objects.Length,width,height);
    }
    /// <summary>CPU reference of the prior completed camera ray, using explicit normalized UV without clamping or Depth lookup.</summary>
    public RenderPreviousViewRay PreviousIncidentDirectionAtUv(Vector2 uv)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y))throw new RenderContractException("PREVIOUS_VIEW_RAY_NONFINITE");
        if(!Valid||previous is null||uv.X<0||uv.X>1||uv.Y<0||uv.Y>1)return default;
        if(previous.Orthographic)return new(previous.Forward,true);
        var position=previous.Sample(uv,.5f);
        if(!position.SurfaceValid)return default;
        var direction=previous.IncidentDirection(position.WorldPosition);
        return direction==Vector3.Zero?default:new(direction,true);
    }
    public RenderMotionSample Sample(Vector2 uv,float deviceDepth,uint objectId)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||!float.IsFinite(deviceDepth))throw new RenderContractException("MOTION_SAMPLE_NONFINITE");
        if(!Valid||previous is null||uv.X<0||uv.Y<0||uv.X>1||uv.Y>1||!transforms.TryGetValue(objectId,out var transform))return default;
        var surface=current.Sample(RenderViewInputs.TexelUv(uv,Width,Height),deviceDepth);if(!surface.SurfaceValid)return default;
        var position=Vector4.Transform(new Vector4(surface.WorldPosition,1),transform);if(!RenderMath.Finite(position)||MathF.Abs(position.W)<RenderViewInputs.MinimumHomogeneousW)return default;
        var projected=previous.Project(new Vector3(position.X,position.Y,position.Z)/position.W);return new(projected.Uv,projected.DeviceDepth,projected.Valid);
    }
    internal static void WriteMatrix(Span<float> values,int offset,Matrix4x4 m)
    {values[offset]=m.M11;values[offset+1]=m.M12;values[offset+2]=m.M13;values[offset+3]=m.M14;values[offset+4]=m.M21;values[offset+5]=m.M22;values[offset+6]=m.M23;values[offset+7]=m.M24;values[offset+8]=m.M31;values[offset+9]=m.M32;values[offset+10]=m.M33;values[offset+11]=m.M34;values[offset+12]=m.M41;values[offset+13]=m.M42;values[offset+14]=m.M43;values[offset+15]=m.M44;}
}
