using System.Numerics;

namespace Engine.Rendering;

public readonly record struct RenderPickIdentity(uint ObjectId, string Incarnation);
public readonly record struct RenderPickHit(RenderPickIdentity Identity, string SourceEntityId, int TriangleIndex,
    Vector3 Position, Vector3 Normal, Vector2 Uv, Vector3 Barycentric, float Distance);

/// <summary>Immutable CPU-mesh picking of one owned authoring frame, before GPU vertex deformation,
/// material coverage or UI composition. No image readback; instance registration incarnations survive in the result.</summary>
public sealed class RenderScenePicker
{
    private readonly ForwardScene scene;
    private readonly Dictionary<RenderPickIdentity, int> identities = [];
    private readonly Matrix4x4[] inverse;
    private readonly (Vector3 Min, Vector3 Max)[] bounds;
    public ForwardCamera Camera => scene.Camera;
    public long AuthoringRevision { get; }
    internal RenderScenePicker(ForwardScene ownedScene, long revision)
    {
        scene = ownedScene; AuthoringRevision = revision;
        inverse = new Matrix4x4[scene.Instances.Length]; bounds = new (Vector3, Vector3)[scene.Meshes.Length];
        for (int i = 0; i < bounds.Length; i++)
        {
            var vertices = scene.Meshes[i].Vertices; Vector3 min = vertices[0].Position, max = min;
            foreach (var vertex in vertices) { min = Vector3.Min(min, vertex.Position); max = Vector3.Max(max, vertex.Position); }
            bounds[i] = (min, max);
        }
        for (int i = 0; i < inverse.Length; i++)
        {
            var instance = scene.Instances[i];
            if (string.IsNullOrEmpty(instance.MotionIdentity) || !Matrix4x4.Invert(instance.World, out inverse[i])) throw new RenderContractException("PICK_INSTANCE_IDENTITY");
            identities.Add(new(instance.ObjectId, instance.MotionIdentity), i);
        }
    }
    public bool Contains(RenderPickIdentity identity) => identity.Incarnation is not null && identities.ContainsKey(identity);
    public bool TryPick(Vector2 pixel, ScreenViewport viewport, out RenderPickHit hit, Predicate<RenderPickIdentity>? filter = null)
    {
        hit = default;
        if (!ScreenRay.TryCreate(Camera, pixel, viewport, out var ray)) return false;
        double nearest = ray.MaximumDistance; bool found = false;
        for (int i = 0; i < scene.Instances.Length; i++)
        {
            var instance = scene.Instances[i]; var identity = new RenderPickIdentity(instance.ObjectId, instance.MotionIdentity!);
            if (filter is not null && !filter(identity)) continue;
            var origin = Vector3.Transform(ray.Origin, inverse[i]); var direction = Vector3.TransformNormal(ray.Direction, inverse[i]);
            var box = bounds[instance.MeshIndex]; if (!Box(origin, direction, box.Min, box.Max, nearest)) continue;
            var mesh = scene.Meshes[instance.MeshIndex];
            for (int triangle = 0; triangle < mesh.Indices.Length / 3; triangle++)
            {
                var a = mesh.Vertices[mesh.Indices[triangle * 3]]; var b = mesh.Vertices[mesh.Indices[triangle * 3 + 1]]; var c = mesh.Vertices[mesh.Indices[triangle * 3 + 2]];
                if (!Triangle(origin, direction, a.Position, b.Position, c.Position, out double distance, out double u, out double v) || distance > nearest) continue;
                if (found && distance == nearest && (identity.ObjectId > hit.Identity.ObjectId || identity.ObjectId == hit.Identity.ObjectId && triangle >= hit.TriangleIndex)) continue;
                Vector3 wa = Vector3.Transform(a.Position, instance.World), wb = Vector3.Transform(b.Position, instance.World), wc = Vector3.Transform(c.Position, instance.World);
                var normal = Normal(wa, wb, wc); if (normal == default) continue;
                nearest = distance; found = true; var bary = new Vector3((float)(1 - u - v), (float)u, (float)v);
                hit = new(identity, instance.SourceEntityId, triangle, ray.Origin + ray.Direction * (float)distance, normal,
                    a.Uv * bary.X + b.Uv * bary.Y + c.Uv * bary.Z, bary, (float)distance);
            }
        }
        return found;
    }
    private static bool Box(Vector3 o, Vector3 d, Vector3 min, Vector3 max, double limit)
    {
        double enter = 0, exit = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            double origin = axis == 0 ? o.X : axis == 1 ? o.Y : o.Z, direction = axis == 0 ? d.X : axis == 1 ? d.Y : d.Z;
            double lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z, hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
            if (direction == 0) { if (origin < lo || origin > hi) return false; continue; }
            double a = (lo - origin) / direction, b = (hi - origin) / direction;
            enter = Math.Max(enter, Math.Min(a, b)); exit = Math.Min(exit, Math.Max(a, b)); if (exit < enter) return false;
        }
        return true;
    }
    private static bool Triangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out double distance, out double u, out double v)
    {
        double ex = (double)b.X-a.X, ey=(double)b.Y-a.Y, ez=(double)b.Z-a.Z, fx=(double)c.X-a.X, fy=(double)c.Y-a.Y, fz=(double)c.Z-a.Z;
        double px=direction.Y*fz-direction.Z*fy, py=direction.Z*fx-direction.X*fz, pz=direction.X*fy-direction.Y*fx;
        double det=ex*px+ey*py+ez*pz; distance=u=v=0;
        double scale=Math.Sqrt((ex*ex+ey*ey+ez*ez)*(px*px+py*py+pz*pz));
        if (scale==0 || Math.Abs(det)<=scale*1e-12) return false;
        double tx=(double)origin.X-a.X, ty=(double)origin.Y-a.Y, tz=(double)origin.Z-a.Z;
        u=(tx*px+ty*py+tz*pz)/det; if(u < -1e-9 || u > 1+1e-9) return false;
        double qx=ty*ez-tz*ey, qy=tz*ex-tx*ez, qz=tx*ey-ty*ex;
        v=(direction.X*qx+direction.Y*qy+direction.Z*qz)/det; if(v < -1e-9 || u+v > 1+1e-9) return false;
        distance=(fx*qx+fy*qy+fz*qz)/det; return distance >= 0 && double.IsFinite(distance);
    }
    private static Vector3 Normal(Vector3 a, Vector3 b, Vector3 c)
    {
        double ex=(double)b.X-a.X, ey=(double)b.Y-a.Y, ez=(double)b.Z-a.Z, fx=(double)c.X-a.X, fy=(double)c.Y-a.Y, fz=(double)c.Z-a.Z;
        double x=ey*fz-ez*fy,y=ez*fx-ex*fz,z=ex*fy-ey*fx,length=Math.Sqrt(x*x+y*y+z*z);
        return length==0 ? default : new((float)(x/length),(float)(y/length),(float)(z/length));
    }
}

public sealed partial class RenderSceneBuilder
{
    public RenderPickIdentity GetPickIdentity(RenderInstanceHandle instance)
    {
        ValidateHandle(instance); var value = Find(instances, instance.Id, "instance");
        return new(value.ObjectId, owner.MotionId + ":" + Generation(RenderSceneElementKind.Instance, instance.Id).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
