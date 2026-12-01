using System.Numerics;

namespace Engine.Rendering;

public sealed class PreparedRenderWorld
{
    private ForwardInstance?[] visible;
    private static readonly IComparer<ForwardInstance?> DrawOrder = Comparer<ForwardInstance?>.Create((left, right) => Compare(left!, right!));
    public int VisibleCount{get;private set;}public int CulledCount{get;private set;}
    public PreparedRenderWorld(int capacity){if(capacity is <1 or >4096)throw new RenderContractException("EXTRACTION_CAPACITY");visible=new ForwardInstance[capacity];}
    public ForwardInstance At(int index)=>visible[index]??throw new RenderContractException("EXTRACTION_INDEX");
    /// <summary>Conservative clip-plane test for identity-position vertex programs. A margin retains boundary geometry.</summary>
    public static bool IsVisible(ForwardScene scene,ForwardInstance instance,float margin=0)
        =>IsVisible(scene,instance,margin,0);
    internal static bool IsVisible(ForwardScene scene,ForwardInstance instance,float margin,float displacementBound)
        =>IsVisible(scene,instance,margin,displacementBound,false,null);
    // stopWhenVisible: an instance is visible once no clip plane has all vertices outside it. The
    // flags only clear, so stopping when all six are clear gives the full scan's result; the
    // remaining vertices are then not checked for a non-finite clip position (validated frames only).
    private static bool IsVisible(ForwardScene scene,ForwardInstance instance,float margin,float displacementBound,
        bool stopWhenVisible,Func<ForwardMesh,ForwardClipBounds?>? meshBounds)
    {
        if(!float.IsFinite(margin)||margin<0)throw new RenderContractException("EXTRACTION_MARGIN");
        Matrix4x4 transform=instance.World*scene.Camera.ViewProjection;
        if(!RenderMath.Finite(transform))throw new RenderContractException("EXTRACTION_NONFINITE");
        var mesh = scene.Meshes[instance.MeshIndex];
        if(mesh.UsesGpuDeformation)return true;
        var vertices=mesh.Vertices;
        if (margin == 0 && displacementBound == 0 && meshBounds?.Invoke(mesh) is { } bounds
            && bounds.TryProject(transform, out var projected))
        {
            if (instance.DisableFrustumCulling || projected.Inside) return true;
            if (projected.Outside) return false;
            // Even when a box straddles the clip boundary, it proves that every
            // vertex in this view has finite clip coordinates.
            stopWhenVisible = true;
        }
        if(displacementBound>0)return instance.DisableFrustumCulling || IsDisplacedVisible(vertices,transform,margin,displacementBound);
        Span<bool> outside=stackalloc bool[6];outside.Fill(true);
        foreach(var vertex in vertices)
        {
            var p=Vector4.Transform(new Vector4(vertex.Position,1),transform);
            if(!RenderMath.Finite(p))throw new RenderContractException("EXTRACTION_NONFINITE");
            float epsilon=margin==0?0:margin*MathF.Max(1,MathF.Abs(p.W));
            outside[0]&=p.X< -p.W-epsilon;outside[1]&=p.X>p.W+epsilon;
            outside[2]&=p.Y< -p.W-epsilon;outside[3]&=p.Y>p.W+epsilon;
            outside[4]&=p.Z< -epsilon;outside[5]&=p.Z>p.W+epsilon;
            if(stopWhenVisible&&!outside[0]&&!outside[1]&&!outside[2]&&!outside[3]&&!outside[4]&&!outside[5])return true;
        }
        return instance.DisableFrustumCulling || !outside.Contains(true);
    }
    private static bool IsDisplacedVisible(ForwardVertex[] vertices,Matrix4x4 transform,float margin,float bound)
    {
        var x=new Vector4(transform.M11,transform.M21,transform.M31,transform.M41);
        var y=new Vector4(transform.M12,transform.M22,transform.M32,transform.M42);
        var z=new Vector4(transform.M13,transform.M23,transform.M33,transform.M43);
        var w=new Vector4(transform.M14,transform.M24,transform.M34,transform.M44);
        return !Outside(w,x,1)&&!Outside(w,x,-1)&&!Outside(w,y,1)&&!Outside(w,y,-1)
            &&!Outside(Vector4.Zero,z,1)&&!Outside(w,z,-1);

        bool Outside(Vector4 a,Vector4 b,int sign)
        {
            // Pull the clip plane back to local coordinates; the support of a radius-bound sphere
            // along that plane is its local normal length times the radius.
            double nx=a.X+sign*(double)b.X,ny=a.Y+sign*(double)b.Y,nz=a.Z+sign*(double)b.Z;
            double d=a.W+sign*(double)b.W;
            double padding=bound*Math.Sqrt(nx*nx+ny*ny+nz*nz);
            foreach(var vertex in vertices)
            {
                var p=vertex.Position;
                double epsilon=margin==0?0:margin*Math.Max(1,Math.Abs(p.X*(double)w.X+p.Y*(double)w.Y+p.Z*(double)w.Z+w.W));
                if(p.X*nx+p.Y*ny+p.Z*nz+d>=-padding-epsilon)return false;
            }
            return true;
        }
    }
    public void Extract(ForwardScene scene)=>Extract(scene,[],false);
    // The renderer extracts only frames whose clip-space vertices the frame validation has already
    // proven finite, so its scan can stop at the first vertex set that settles visibility.
    internal void Extract(ForwardScene scene,ReadOnlySpan<float> displacementBounds)=>Extract(scene,displacementBounds,true);
    internal void Extract(ForwardScene scene,ReadOnlySpan<float> displacementBounds,bool validatedFrame,
        Func<ForwardMesh,ForwardClipBounds?>? meshBounds = null)
    {
        if(scene.Instances.Length>visible.Length){if(scene.DeviceBudget is null)throw new RenderContractException("EXTRACTION_CAPACITY");scene.DeviceBudget.ValidateInput(checked((long)scene.Instances.Length*256));Array.Resize(ref visible,scene.Instances.Length);}VisibleCount=0;CulledCount=0;
        Dictionary<RetainedInstanceSet.GeometryReceipt, (bool Inside, bool Outside)>? retained = null;
        foreach(var instance in scene.Instances)
        {
            float displacement=displacementBounds.IsEmpty?0:displacementBounds[instance.MaterialIndex];
            bool inside = false;
            if (displacement == 0 && instance.LodCrossfade is null && !instance.GpuGrassWind &&
                instance.RetainedGeometry is { Bounds: { } bounds } receipt)
            {
                retained ??= new(ReferenceEqualityComparer.Instance);
                if (!retained.TryGetValue(receipt, out var visibility))
                {
                    if (bounds.TryProject(scene.Camera.ViewProjection, out var clip))
                        visibility = (clip.Inside, clip.Outside);
                    retained.Add(receipt, visibility);
                }
                if (visibility.Outside && !instance.DisableFrustumCulling) { CulledCount++; continue; }
                inside = visibility.Inside;
            }
            if(!inside && !IsVisible(scene,instance,0,displacement,validatedFrame,meshBounds)){CulledCount++;continue;}
            int insert=VisibleCount++;
            if (meshBounds is null)
                while(insert>0&&Compare(visible[insert-1]!,instance)>0){visible[insert]=visible[insert-1];insert--;}
            visible[insert]=instance;
        }
        // Renderer inputs have unique ObjectIds. Retain stable ordering for the
        // public extraction entry point, which also accepts unvalidated scenes.
        if (meshBounds is not null) Array.Sort(visible, 0, VisibleCount, DrawOrder);
    }
    private static int Compare(ForwardInstance left,ForwardInstance right)
    {int c=left.MaterialIndex.CompareTo(right.MaterialIndex);if(c==0)c=left.MeshIndex.CompareTo(right.MeshIndex);return c==0?left.ObjectId.CompareTo(right.ObjectId):c;}
}
