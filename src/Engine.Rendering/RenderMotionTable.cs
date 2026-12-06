using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

public readonly record struct RenderMotionSample(Vector2 PreviousUv,float PreviousDeviceDepth,bool Valid)
{public Vector4 Packed=>new(PreviousUv,PreviousDeviceDepth,Valid?1:0);}
public readonly record struct RenderPreviousViewRay(Vector3 IncidentDirection,bool Valid);
public sealed record RenderMotionObject(uint ObjectId,string SourceEntityId,string? MotionIdentity,string MeshHash,string VertexHash,Matrix4x4 World);
/// <summary>Owned immutable camera/pose metadata and explicitly opted-in CPU deformation positions/topology.
/// Contains no simulation state or GPU pixels. Capturing a candidate does not make it a successful baseline;
/// the renderer's completed owner Fence and numerical guards must commit it.</summary>
public sealed class RenderMotionFrame
{
    private readonly RenderMotionObject[] objects;
    private readonly Dictionary<uint,string> objectMeshes;
    private readonly Dictionary<string,CpuDeformationSnapshot> cpuDeformations;
    private readonly string? temporalResetReason;
    private Lazy<RenderMotionFrame>? rigidData;
    internal RenderBudgetPolicy? DeviceBudget {get;private init;}
    private HashSet<uint> crossfading = new();
    internal bool HasCrossfade(uint id) => rigidData is null ? crossfading.Contains(id) : rigidData.Value.HasCrossfade(id);
    private sealed class CpuDeformationSnapshot
    {
        internal readonly Vector3[] Positions;
        internal readonly uint[] Indices;
        internal CpuDeformationSnapshot(ForwardMesh mesh)
        {Positions=mesh.Vertices.Select(v=>v.Position).ToArray();Indices=mesh.Indices.ToArray();}
    }
    public ForwardBinding Binding {get;}
    public ForwardCamera Camera {get;}
    public RenderMotionObject[] Objects=>ObjectData.ToArray();
    /// <summary>Number of private immutable CPU snapshots; meshes without explicit opt-in retain no vertex payload.</summary>
    public int CpuDeformationMeshCount=>cpuDeformations.Count;
    internal ReadOnlySpan<RenderMotionObject> ObjectData=>rigidData is null ? objects : rigidData.Value.ObjectData;
    private RenderMotionFrame(ForwardBinding binding,ForwardCamera camera,RenderMotionObject[] objects,
        Dictionary<uint,string> objectMeshes,Dictionary<string,CpuDeformationSnapshot> cpuDeformations,string? temporalResetReason)
    {Binding=binding;Camera=camera;this.objects=objects;this.objectMeshes=objectMeshes;this.cpuDeformations=cpuDeformations;this.temporalResetReason=temporalResetReason;}
    public static RenderMotionFrame Capture(ForwardFrameInput input,string vertexHash="fixed-forward",IReadOnlyDictionary<string,string>? ownedMeshHashes=null,IReadOnlyDictionary<string,string>? materialVertexHashes=null)
    {ForwardFrameValidation.Validate(input);return CaptureValidated(input,vertexHash,ownedMeshHashes,materialVertexHashes);}
    // Only for a validated private rigid scene. Keep the full representation available
    // if a later frame switches to the general correspondence path.
    internal static RenderMotionFrame BorrowRigid(ForwardFrameInput input, string vertexHash,
        IReadOnlyDictionary<string,string> meshHashes, IReadOnlyDictionary<string,string> materialVertexHashes)
        => new(input.Binding,input.Scene.Camera,[],new(),new(),input.TemporalResetReason)
        {
            DeviceBudget=input.Scene.DeviceBudget,
            rigidData=new(() => CaptureValidated(input,vertexHash,meshHashes,materialVertexHashes))
        };
    internal static RenderMotionFrame CaptureValidated(ForwardFrameInput input,string vertexHash,IReadOnlyDictionary<string,string>? ownedMeshHashes=null,IReadOnlyDictionary<string,string>? materialVertexHashes=null)
    {
        ArgumentNullException.ThrowIfNull(input);var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var mesh in input.Scene.Meshes)
        {
            if(ownedMeshHashes is not null&&ownedMeshHashes.TryGetValue(mesh.Id,out var hash))hashes.Add(mesh.Id,hash);
            else {using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);sha.AppendData(MemoryMarshal.AsBytes(mesh.Vertices.AsSpan()));sha.AppendData(MemoryMarshal.AsBytes(mesh.Indices.AsSpan()));hashes.Add(mesh.Id,Convert.ToHexStringLower(sha.GetHashAndReset()));}
        }
        var objects=input.Scene.Instances.Select(i=>new RenderMotionObject(i.ObjectId,i.SourceEntityId,i.MotionIdentity,hashes[input.Scene.Meshes[i.MeshIndex].Id],materialVertexHashes is not null?materialVertexHashes[input.Scene.Materials[i.MaterialIndex].Id]:vertexHash,i.World)).OrderBy(i=>i.ObjectId).ToArray();
        var objectMeshes=input.Scene.Instances.ToDictionary(i=>i.ObjectId,i=>input.Scene.Meshes[i.MeshIndex].Id);
        var cpuDeformations=input.Scene.Meshes.Where(m=>m.FixedTopologyMotion).ToDictionary(m=>m.Id,m=>new CpuDeformationSnapshot(m),StringComparer.Ordinal);
        return new(input.Binding,input.Scene.Camera,objects,objectMeshes,cpuDeformations,input.TemporalResetReason){DeviceBudget=input.Scene.DeviceBudget,crossfading=input.Scene.Instances.Where(i=>i.LodCrossfade is not null).Select(i=>i.ObjectId).ToHashSet()};
    }

    /// <summary>Match this candidate's indexed CPU surface to a caller-supplied previous successful owner frame.
    /// Successful output is a fresh caller-owned array: previous World positions and canonical validity one.
    /// UVs, elapsed time and mutable caller arrays never establish correspondence. False returns an empty array
    /// and a specific cold/discontinuity reason; topology changes invalidate only this declared correspondence.</summary>
    public bool TryGetPreviousDeformationWorldVertices(RenderMotionFrame? previous,uint objectId,bool allowPrevious,
        out Vector4[] vertices,out string reason)
    {
        vertices=[];
        static bool Reject(string value,out string rejection){rejection=value;return false;}
        reason="";
        if(!allowPrevious)return Reject("previous-disallowed",out reason);
        if(temporalResetReason is not null)return Reject("temporal-reset",out reason);
        if(previous is null)return Reject("cold",out reason);
        var a=Binding;var b=previous.Binding;
        if(a.RunId!=b.RunId)return Reject("run-change",out reason);
        if(a.BuildHash!=b.BuildHash||a.AssetHash!=b.AssetHash||a.RenderEpoch!=b.RenderEpoch)return Reject("render-identity-change",out reason);
        if(a.SimEpoch!=b.SimEpoch||a.Tick<b.Tick)return Reject("simulation-discontinuity",out reason);
        if(Camera.Orthographic!=previous.Camera.Orthographic)return Reject("projection-mode-change",out reason);
        var currentObject=objects.SingleOrDefault(o=>o.ObjectId==objectId);
        if(previous.rigidData is not null)previous=previous.rigidData.Value;
        var previousObject=previous.objects.SingleOrDefault(o=>o.ObjectId==objectId);
        if(currentObject is null||previousObject is null)return Reject("object-not-matched",out reason);
        if(string.IsNullOrWhiteSpace(currentObject.MotionIdentity)||currentObject.MotionIdentity!=previousObject.MotionIdentity
            ||currentObject.SourceEntityId!=previousObject.SourceEntityId)return Reject("instance-incarnation-change",out reason);
        if(currentObject.VertexHash!=previousObject.VertexHash)return Reject("vertex-program-change",out reason);
        if(!objectMeshes.TryGetValue(objectId,out var meshId)||!previous.objectMeshes.TryGetValue(objectId,out var previousMeshId)
            ||meshId!=previousMeshId)return Reject("mesh-assignment-change",out reason);
        if(!cpuDeformations.TryGetValue(meshId,out var currentMesh)||!previous.cpuDeformations.TryGetValue(previousMeshId,out var previousMesh))
            return Reject("cpu-deformation-not-declared",out reason);
        if(currentMesh.Positions.Length!=previousMesh.Positions.Length||!currentMesh.Indices.AsSpan().SequenceEqual(previousMesh.Indices))
            return Reject("topology-change",out reason);
        static bool Affine(Matrix4x4 m)=>m.M14==0&&m.M24==0&&m.M34==0&&m.M44==1;
        if(!Affine(currentObject.World)||!Affine(previousObject.World))return Reject("world-not-affine",out reason);
        var result=new Vector4[previousMesh.Positions.Length];
        for(int i=0;i<result.Length;i++)
        {
            var position=Vector4.Transform(new Vector4(previousMesh.Positions[i],1),previousObject.World);
            if(!RenderMath.Finite(position)||position.W!=1)return Reject("previous-world-nonfinite",out reason);
            result[i]=new(position.X,position.Y,position.Z,1);
        }
        vertices=result;reason="matched";return true;
    }
}
/// <summary>Version-one table: 44 header floats and 20 per current object. Object IDs retain exact uint bits.</summary>
public sealed class RenderMotionTable
{
    public const int HeaderFloatCount=44,ObjectFloatCount=20,MaximumObjects=4096;
    public const int MaximumFloatCount=HeaderFloatCount+MaximumObjects*ObjectFloatCount;
    internal const int BudgetedObjectCountBits = 24;
    public const int PreviousViewRayTailFloatCount=17;
    private readonly float[] data;
    private readonly RenderViewInputs current;
    private readonly RenderViewInputs? previous;
    private readonly Dictionary<uint,Matrix4x4> transforms;
    public bool Valid {get;}
    public int ObjectCount {get;}
    internal int? RigidMatchedObjects { get; set; }
    public int MatchedObjects=>RigidMatchedObjects??transforms.Count;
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
        ArgumentNullException.ThrowIfNull(current);
        int count=current.ObjectData.Length;
        var objects=current.ObjectData.ToArray();if(current.DeviceBudget is null&&objects.Length>MaximumObjects||objects.Any(o=>o.ObjectId==0)||objects.Select(o=>o.ObjectId).Distinct().Count()!=objects.Length)throw new RenderContractException("MOTION_OBJECTS");
        int tail=checked(HeaderFloatCount+objects.Length*ObjectFloatCount);
        var table=CreateHeader(current,previous,width,height,allowPrevious,count,tail,includePreviousViewRay);
        var known=previous?.Objects.ToDictionary(o=>o.ObjectId)??new();
        if(objects.Any(o=>!Affine(o.World))||previous?.Objects.Any(o=>!Affine(o.World))==true)throw new RenderContractException("MOTION_WORLD_AFFINE");
        for(int i=0;i<objects.Length;i++)
        {
            var o=objects[i];
            var row=table.data.AsSpan(HeaderFloatCount+i*ObjectFloatCount,ObjectFloatCount);
            row[0]=BitConverter.UInt32BitsToSingle(o.ObjectId);
            if(table.Valid&&!current.HasCrossfade(o.ObjectId)&&!previous!.HasCrossfade(o.ObjectId)&&!string.IsNullOrWhiteSpace(o.MotionIdentity)&&known.TryGetValue(o.ObjectId,out var p)&&o.SourceEntityId==p.SourceEntityId&&o.MotionIdentity==p.MotionIdentity&&o.MeshHash==p.MeshHash&&o.VertexHash==p.VertexHash&&WriteRigidTransform(row,o.World,p.World,out var transform))
                table.transforms.Add(o.ObjectId,transform);
        }
        return table;
    }
    internal static RenderMotionTable CreateRigidHeader(RenderMotionFrame current, RenderMotionFrame? previous,
        int width, int height, bool allowPrevious, int count)
        => CreateHeader(current,previous,width,height,allowPrevious,count,HeaderFloatCount,false);

    private static RenderMotionTable CreateHeader(RenderMotionFrame current,RenderMotionFrame? previous,
        int width,int height,bool allowPrevious,int count,int tail,bool includePreviousViewRay)
    {
        _=RenderViewInputs.TexelUv(Vector2.Zero,width,height);
        var view=RenderViewInputs.Create(current.Camera);var old=previous is null?null:RenderViewInputs.Create(previous.Camera);
        var a=current.Binding;var b=previous?.Binding;
        bool valid=allowPrevious&&b is not null&&a.RunId==b.RunId&&a.BuildHash==b.BuildHash&&a.AssetHash==b.AssetHash&&a.SimEpoch==b.SimEpoch&&a.RenderEpoch==b.RenderEpoch&&a.Tick>=b.Tick&&current.Camera.Orthographic==previous!.Camera.Orthographic;
        if(count>(1<<BudgetedObjectCountBits))throw new RenderContractException("MOTION_OBJECT_COUNT_FLOAT_PRECISION");
        if(current.DeviceBudget is null&&count>MaximumObjects)throw new RenderContractException("MOTION_OBJECTS");
        current.DeviceBudget?.ValidateInput(checked((long)HeaderFloatCount*4+(long)count*ObjectFloatCount*4+PreviousViewRayTailFloatCount*4));
        var values=new float[tail+(includePreviousViewRay?PreviousViewRayTailFloatCount:0)];WriteMatrix(values,0,view.InverseViewProjection);
        if(includePreviousViewRay){WriteMatrix(values,tail,old?.InverseViewProjection??Matrix4x4.Identity);values[tail+16]=old?.Orthographic==true?1:0;}
        WriteMatrix(values,16,old?.ViewProjection??Matrix4x4.Identity);values[32]=old?.Eye.X??0;values[33]=old?.Eye.Y??0;values[34]=old?.Eye.Z??0;values[35]=valid?1:0;
        values[36]=old?.Forward.X??0;values[37]=old?.Forward.Y??0;values[38]=old?.Forward.Z??0;values[39]=count;values[40]=width;values[41]=height;
        return new(values,view,old,new(),valid,count,width,height);
    }
    private static bool Affine(Matrix4x4 m)=>m.M14==0&&m.M24==0&&m.M34==0&&m.M44==1;

    internal static bool WriteRigidTransform(Span<float> row,Matrix4x4 current,Matrix4x4 previous,out Matrix4x4 transform)
    {
        transform=default;
        if(!Matrix4x4.Invert(current,out var inverse))return false;
        transform=inverse*previous;
        if(!RenderMath.Finite(transform))return false;
        row[1]=1;
        WriteMatrix(row,4,transform);
        return true;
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
