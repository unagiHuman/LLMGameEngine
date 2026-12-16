using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

public sealed class PreparedRenderWorld
{
    private ForwardInstance?[] visible;
    private readonly ConditionalWeakTable<RetainedInstanceSet.GeometryReceipt, RetainedVisibility> retainedVisibility = new();
    private static readonly IComparer<ForwardInstance?> DrawOrder = Comparer<ForwardInstance?>.Create((left, right) => Compare(left!, right!));
    public int VisibleCount{get;private set;}public int CulledCount{get;private set;}
    public PreparedRenderWorld(int capacity){if(capacity is <1 or >4096)throw new RenderContractException("EXTRACTION_CAPACITY");visible=new ForwardInstance[capacity];}
    public ForwardInstance At(int index)=>visible[index]??throw new RenderContractException("EXTRACTION_INDEX");
    internal void ClearSelection()
    {
        Array.Clear(visible, 0, VisibleCount);
        VisibleCount = CulledCount = 0;
    }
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
        int previousCount = VisibleCount;
        if(scene.Instances.Length>visible.Length){if(scene.DeviceBudget is null)throw new RenderContractException("EXTRACTION_CAPACITY");scene.DeviceBudget.ValidateInput(checked((long)scene.Instances.Length*256));Array.Resize(ref visible,scene.Instances.Length);}VisibleCount=0;CulledCount=0;
        RetainedInstanceSet.GeometryReceipt? previousGeometry = null;
        VisibilityProjection? previousProjection = null;
        var mainLayers = scene.Views is { MainLayers: not null } views ? views : null;
        foreach(var instance in scene.Instances)
        {
            if (mainLayers is not null && !mainLayers.IncludesMain(instance))
            {
                CulledCount++;
                continue;
            }
            float displacement=displacementBounds.IsEmpty?0:displacementBounds[instance.MaterialIndex];
            bool isVisible;
            if (meshBounds is not null && instance.LodCrossfade is null && !instance.GpuGrassWind &&
                instance.RetainedGeometry is { Bounds: not null } receipt)
            {
                if (!ReferenceEquals(receipt, previousGeometry) || previousProjection!.Displacement != displacement)
                {
                    previousGeometry = receipt;
                    previousProjection = retainedVisibility.GetValue(receipt, static key => new(key))
                        .For(scene.Camera.ViewProjection, displacement, validatedFrame);
                }
                var projection = previousProjection!;
                if (projection.Inside || instance.DisableFrustumCulling) isVisible = true;
                else if (projection.Outside) isVisible = false;
                else
                {
                    int row = receipt.IndexOf(instance.ObjectId);
                    byte saved = projection.Rows[row];
                    isVisible = saved != 0 ? saved == 1 : IsVisible(scene, instance, 0, displacement, validatedFrame, meshBounds);
                    if (saved == 0) projection.Rows[row] = isVisible ? (byte)1 : (byte)2;
                }
            }
            else isVisible = IsVisible(scene,instance,0,displacement,validatedFrame,meshBounds);
            if(!isVisible){CulledCount++;continue;}
            int insert=VisibleCount++;
            if (meshBounds is null)
                while(insert>0&&Compare(visible[insert-1]!,instance)>0){visible[insert]=visible[insert-1];insert--;}
            visible[insert]=instance;
        }
        // Renderer inputs have unique ObjectIds. Retain stable ordering for the
        // public extraction entry point, which also accepts unvalidated scenes.
        if (meshBounds is not null) visible.AsSpan(0, VisibleCount).Sort(static (a, b) => Compare(a!, b!));
        if (VisibleCount < previousCount) Array.Clear(visible, VisibleCount, previousCount - VisibleCount);
    }

    internal List<(int Index, ForwardInstance Row)>? PrepareMovedRows(ForwardScene previous, ForwardScene next,
        List<(int Index, ForwardInstance Row)> updates,
        ReadOnlySpan<float> displacement, Func<ForwardMesh, ForwardClipBounds?> bounds)
    {
        if (next.RetainedVersion is not { Previous: not null } delta ||
            !ReferenceEquals(previous.RetainedVersion?.Identity, delta.Previous) ||
            !ReferenceEquals(next.Instances, delta.LayoutRows) || !ReferenceEquals(previous.Meshes, next.Meshes) ||
            !SameProjection(previous.Camera.ViewProjection, next.Camera.ViewProjection)) return null;
        updates.Clear();
        foreach (int index in delta.RowChanges)
        {
            var before = previous.Instances[index];
            var after = next.Instances[index];
            if (before.RetainedGeometry is not null || Compare(before, after) != 0) return null;
            if (next.Views?.IncludesMain(after) == false) continue;
            int visibleIndex = Array.BinarySearch(visible, 0, VisibleCount, before, DrawOrder);
            float radius = displacement.IsEmpty ? 0 : displacement[after.MaterialIndex];
            bool isVisible = IsVisible(next, after, 0, radius, true, bounds);
            if (isVisible != (visibleIndex >= 0)) return null;
            if (isVisible) updates.Add((visibleIndex, after));
        }
        return updates;
    }

    internal void ApplyMovedRows(List<(int Index, ForwardInstance Row)> updates)
    {
        foreach (var (index, row) in updates) visible[index] = row;
    }

    // The single-view pipeline already has every row in draw order, including the
    // culled suffix. Prove the prefix is unchanged before updating either list.
    internal bool TryMoveInPlace(ForwardScene scene, ReadOnlySpan<int> changes, int[] slots,
        List<ForwardInstance> ordered, ReadOnlySpan<float> displacement, Func<ForwardMesh, ForwardClipBounds?> bounds)
    {
        foreach (int index in changes)
        {
            var row = scene.Instances[index];
            float radius = displacement.IsEmpty ? 0 : displacement[row.MaterialIndex];
            bool selected = scene.Views?.IncludesMain(row) != false && IsVisible(scene, row, 0, radius, true, bounds);
            if (selected != (slots[index] < VisibleCount)) return false;
        }
        foreach (int index in changes)
        {
            int slot = slots[index];
            var row = ordered[slot] = scene.Instances[index];
            if (slot < VisibleCount) visible[slot] = row;
        }
        return true;
    }

    // The caller has already proved ordered row identity, layer selection and displacement.
    // Unchanged meshes keep the original decision. Recheck changed ordinary geometry in the
    // exact classifier and keep the order only if it gives the same answer.
    internal static bool ReusesSelection(ForwardScene previous, ForwardScene next, ReadOnlySpan<float> displacement,
        bool validatedFrame, Func<ForwardMesh, ForwardClipBounds?> bounds)
    {
        if (!SameProjection(previous.Camera.ViewProjection, next.Camera.ViewProjection) ||
            previous.Meshes.Length != next.Meshes.Length) return false;
        if (ReferenceEquals(previous.Meshes, next.Meshes)) return true;
        if (ReferenceEquals(previous.Instances, next.Instances) && next.RetainedVersion is { } delta &&
            ReferenceEquals(previous.RetainedVersion?.Identity, delta.Previous) && delta.Previous is not null &&
            ReferenceEquals(next.Instances, delta.LayoutRows))
        {
            foreach (int mesh in delta.MeshChanges)
                foreach (int row in delta.Layout.MeshUsers[mesh])
                    if (!SameVisibility(next.Instances[row], displacement)) return false;
            return true;
        }
        if (SameMeshSources()) return true;
        foreach (var instance in next.Instances)
        {
            if (!SameVisibility(instance, displacement)) return false;
        }
        return true;

        bool SameVisibility(ForwardInstance instance, ReadOnlySpan<float> radii)
        {
            if (ReferenceEquals(previous.Meshes[instance.MeshIndex], next.Meshes[instance.MeshIndex]) ||
                next.Views?.IncludesMain(instance) == false) return true;
            if (instance.RetainedGeometry is not null) return false;
            float radius = radii.IsEmpty ? 0 : radii[instance.MaterialIndex];
            return IsVisible(previous, instance, 0, radius, validatedFrame, bounds) ==
                IsVisible(next, instance, 0, radius, validatedFrame, bounds);
        }

        bool SameMeshSources()
        {
            for (int i = 0; i < previous.Meshes.Length; i++)
                if (!ReferenceEquals(previous.Meshes[i], next.Meshes[i])) return false;
            return true;
        }
    }

    internal static bool SameProjection(Matrix4x4 previous, Matrix4x4 next) =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref previous, 1))
            .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref next, 1)));

    private sealed record VisibilityProjection(Matrix4x4 Projection, float Displacement, bool ValidatedFrame,
        bool Inside, bool Outside, byte[] Rows);

    private sealed class RetainedVisibility(RetainedInstanceSet.GeometryReceipt geometry)
    {
        // The primary and reflection extractors can revisit the same two projections in turn.
        private readonly VisibilityProjection?[] projections = new VisibilityProjection?[2];
        private int next;

        internal VisibilityProjection For(Matrix4x4 projection, float displacement, bool validatedFrame)
        {
            foreach (var candidate in projections)
                if (candidate is not null && candidate.Projection == projection &&
                    candidate.Displacement == displacement && candidate.ValidatedFrame == validatedFrame) return candidate;

            bool inside = false, outside = false;
            if (displacement == 0 && geometry.Bounds!.Value.TryProject(projection, out var clip))
            {
                inside = clip.Inside;
                outside = clip.Outside;
            }
            // Reuse the bounded scratch storage when a moving camera visits a third projection.
            byte[] rows = inside || outside ? [] : projections[next]?.Rows ?? [];
            if (!inside && !outside && rows.Length != geometry.Count) rows = new byte[geometry.Count];
            else Array.Clear(rows);
            var result = new VisibilityProjection(projection, displacement, validatedFrame, inside, outside, rows);
            projections[next] = result;
            next = (next + 1) % projections.Length;
            return result;
        }
    }
    private static int Compare(ForwardInstance left,ForwardInstance right)
    {int c=left.MaterialIndex.CompareTo(right.MaterialIndex);if(c==0)c=left.MeshIndex.CompareTo(right.MeshIndex);return c==0?left.ObjectId.CompareTo(right.ObjectId):c;}
}
