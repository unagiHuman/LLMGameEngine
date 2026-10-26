using System.Numerics;

namespace Engine.Rendering;

public sealed class PreparedRenderWorld
{
    private ForwardInstance?[] visible;
    public int VisibleCount{get;private set;}public int CulledCount{get;private set;}
    public PreparedRenderWorld(int capacity){if(capacity is <1 or >4096)throw new RenderContractException("EXTRACTION_CAPACITY");visible=new ForwardInstance[capacity];}
    public ForwardInstance At(int index)=>visible[index]??throw new RenderContractException("EXTRACTION_INDEX");
    /// <summary>Conservative clip-plane test for identity-position vertex programs. A margin retains boundary geometry.</summary>
    public static bool IsVisible(ForwardScene scene,ForwardInstance instance,float margin=0)
    {
        if(!float.IsFinite(margin)||margin<0)throw new RenderContractException("EXTRACTION_MARGIN");
        Matrix4x4 transform=instance.World*scene.Camera.ViewProjection;
        if(!RenderMath.Finite(transform))throw new RenderContractException("EXTRACTION_NONFINITE");
        Span<bool> outside=stackalloc bool[6];outside.Fill(true);
        foreach(var vertex in scene.Meshes[instance.MeshIndex].Vertices)
        {
            var p=Vector4.Transform(new Vector4(vertex.Position,1),transform);
            if(!RenderMath.Finite(p))throw new RenderContractException("EXTRACTION_NONFINITE");
            float epsilon=margin*MathF.Max(1,MathF.Abs(p.W));
            outside[0]&=p.X< -p.W-epsilon;outside[1]&=p.X>p.W+epsilon;
            outside[2]&=p.Y< -p.W-epsilon;outside[3]&=p.Y>p.W+epsilon;
            outside[4]&=p.Z< -epsilon;outside[5]&=p.Z>p.W+epsilon;
        }
        return !outside.Contains(true);
    }
    public void Extract(ForwardScene scene)
    {
        if(scene.Instances.Length>visible.Length){if(scene.DeviceBudget is null)throw new RenderContractException("EXTRACTION_CAPACITY");scene.DeviceBudget.ValidateInput(checked((long)scene.Instances.Length*256));Array.Resize(ref visible,scene.Instances.Length);}VisibleCount=0;CulledCount=0;
        Span<bool> outside=stackalloc bool[6];
        foreach(var instance in scene.Instances)
        {
            bool any=false;Matrix4x4 transform=instance.World*scene.Camera.ViewProjection;if(!RenderMath.Finite(transform))throw new RenderContractException("EXTRACTION_NONFINITE");var vertices=scene.Meshes[instance.MeshIndex].Vertices;
            // Conservative six-plane rejection over all transformed mesh vertices, not a center-only test.
            outside.Fill(true);
            foreach(var vertex in vertices)
            {
                Vector4 p=Vector4.Transform(new Vector4(vertex.Position,1),transform);
                if(!RenderMath.Finite(p))throw new RenderContractException("EXTRACTION_NONFINITE");
                outside[0]&=p.X< -p.W;outside[1]&=p.X>p.W;outside[2]&=p.Y< -p.W;outside[3]&=p.Y>p.W;outside[4]&=p.Z<0;outside[5]&=p.Z>p.W;
            }
            for(int plane=0;plane<6;plane++)any|=outside[plane];if(any){CulledCount++;continue;}
            int insert=VisibleCount++;while(insert>0&&Compare(visible[insert-1]!,instance)>0){visible[insert]=visible[insert-1];insert--;}visible[insert]=instance;
        }
    }
    private static int Compare(ForwardInstance left,ForwardInstance right)
    {int c=left.MaterialIndex.CompareTo(right.MaterialIndex);if(c==0)c=left.MeshIndex.CompareTo(right.MeshIndex);return c==0?left.ObjectId.CompareTo(right.ObjectId):c;}
}
