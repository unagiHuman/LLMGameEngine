using System.Numerics;

namespace Engine.Rendering;

/// <summary>Object-level back-to-front order for default HDR alpha materials. Opaque and legacy
/// authored batches retain their order. Intersecting meshes and self overlap require split geometry.</summary>
public static class RenderSceneTransparency
{
    public static bool IsSorted(ForwardMaterialBlend blend) => blend is ForwardMaterialBlend.AlphaBlend or ForwardMaterialBlend.AlphaAdditive;

    /// <summary>Return the mixed alpha/additive queue. Depth is the transformed local AABB center
    /// along the actual raster projection (clip W for perspective; clip Z for orthographic).
    /// Ascending RenderOrder takes precedence. Equal depths use ascending stable ObjectId. No input array is modified.</summary>
    public static ForwardInstance[] Sort(ForwardScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        scene.Validate();
        return SortValidated(scene, scene.Instances);
    }

    internal static ForwardInstance[] SortValidated(ForwardScene scene, IEnumerable<ForwardInstance> instances, bool transmission = false)
    {
        var rows=instances.Where(i => transmission ? scene.Materials[i.MaterialIndex].PbrMaps?.UsesTransmission == true : IsSorted(scene.Materials[i.MaterialIndex].Blend)).Select(i=>(Instance:i,Depth:Depth(scene,i))).ToArray();
        Array.Sort(rows, (a, b) =>
        {
            int order = a.Instance.RenderOrder.CompareTo(b.Instance.RenderOrder);
            if (order != 0) return order;
            int depth = b.Depth.CompareTo(a.Depth);
            return depth != 0 ? depth : a.Instance.ObjectId.CompareTo(b.Instance.ObjectId);
        });
        return rows.Select(r=>r.Instance).ToArray();
    }
    internal static double Depth(ForwardScene scene,ForwardInstance instance)
    {
        var vertices=scene.Meshes[instance.MeshIndex].Vertices;
        var min=vertices[0].Position;var max=min;
        foreach(var v in vertices){min=Vector3.Min(min,v.Position);max=Vector3.Max(max,v.Position);}
        // Double intermediates avoid overflow when valid float bounds have opposite signs.
        double x=((double)min.X+max.X)*.5,y=((double)min.Y+max.Y)*.5,z=((double)min.Z+max.Z)*.5;
        var w=instance.World;double wx=x*w.M11+y*w.M21+z*w.M31+w.M41,wy=x*w.M12+y*w.M22+z*w.M32+w.M42,wz=x*w.M13+y*w.M23+z*w.M33+w.M43;
        var p=scene.Camera.ViewProjection;
        return scene.Camera.Orthographic?wx*p.M13+wy*p.M23+wz*p.M33+p.M43:wx*p.M14+wy*p.M24+wz*p.M34+p.M44;
    }
}
