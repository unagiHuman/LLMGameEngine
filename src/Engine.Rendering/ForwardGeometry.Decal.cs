using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Engine.Rendering;

public static partial class ForwardGeometry
{
    /// <summary>Build a decal mesh like Three.js <c>new DecalGeometry(mesh, position, orientation, size)</c>: the triangles of
    /// <paramref name="target"/> (placed by <paramref name="targetWorld"/>) that fall inside a box at
    /// <paramref name="position"/> with <paramref name="orientation"/> and <paramref name="size"/>, cut at the box faces.
    /// The result is in world space, so draw it with <c>Matrix4x4.Identity</c>. UV is the projection onto the box's X/Y
    /// face: (0.5 + x / size.X, 0.5 + y / size.Y) in box coordinates; the box looks along its local -Z, as in Three.js.
    /// Normals follow the target's surface. Like Three.js, faces pointing away from the projector inside the box are kept.
    /// Use a normal Forward material with an alpha cutout or blend, and <c>ForwardRasterState.PolygonOffset</c>
    /// (for example <c>new(-1, -4)</c>, Three.js <c>polygonOffset</c> with <c>polygonOffsetFactor = -4</c>) against z-fighting.
    /// Returns null when no triangle of the target is inside the box.</summary>
    public static ForwardMesh? Decal(string id, ForwardMesh target, Matrix4x4 targetWorld, Vector3 position, Quaternion orientation, Vector3 size)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(id)) throw new RenderContractException("DECAL_GEOMETRY", "A decal mesh needs an id.");
        if (!RenderMath.Finite(position) || !RenderMath.Finite(size) || size.X <= 0 || size.Y <= 0 || size.Z <= 0 ||
            !float.IsFinite(orientation.X) || !float.IsFinite(orientation.Y) || !float.IsFinite(orientation.Z) || !float.IsFinite(orientation.W) ||
            !(orientation.LengthSquared() > 1e-12f))
            throw new RenderContractException("DECAL_GEOMETRY", $"Decal '{id}' needs a finite position, a nonzero orientation and a positive size; got position {position}, orientation {orientation}, size {size}.");
        if (target.UsesGpuDeformation)
            throw new RenderContractException("DECAL_GEOMETRY", $"Decal '{id}' targets mesh '{target.Id}', which is moved on the GPU (skinning or morph). Project onto its CPU vertices in another mesh.");
        if (!Matrix4x4.Invert(targetWorld, out var _) || !RenderMath.Finite(targetWorld))
            throw new RenderContractException("DECAL_GEOMETRY", $"Decal '{id}' needs an invertible target world matrix.");
        target.Validate();
        var projector = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(orientation)) * Matrix4x4.CreateTranslation(position);
        Matrix4x4.Invert(projector, out var toBox);
        var objectToBox = targetWorld * toBox;
        var half = size / 2;
        var box = ForwardClippingPlanes.From([
            new Plane(Vector3.UnitX, half.X), new Plane(-Vector3.UnitX, half.X),
            new Plane(Vector3.UnitY, half.Y), new Plane(-Vector3.UnitY, half.Y),
            new Plane(Vector3.UnitZ, half.Z), new Plane(-Vector3.UnitZ, half.Z)], $"Decal '{id}'");
        // Cut in box coordinates; the cut mesh keeps the target's object-space vertices and attributes.
        var cut = ForwardMeshClipping.Clip(target with { }, objectToBox, new(null, box, false), id);
        if (cut is null) return null;
        Matrix4x4.Invert(targetWorld, out var inverse);
        var normalMatrix = Matrix4x4.Transpose(inverse);
        var vertices = new List<ForwardVertex>(cut.Vertices.Length);
        foreach (var v in cut.Vertices)
        {
            var inBox = Vector3.Transform(v.Position, objectToBox);
            var normal = Vector3.TransformNormal(v.Normal, normalMatrix);
            normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitZ;
            vertices.Add(new(Vector3.Transform(v.Position, targetWorld), normal, new(.5f + inBox.X / size.X, .5f + inBox.Y / size.Y)));
        }
        var indices = cut.Indices.ToArray();
        // A target entirely outside the box leaves only the clipper's zero-area placeholder.
        bool empty = true;
        for (int i = 0; i + 2 < indices.Length && empty; i += 3)
            empty = Vector3.Cross(vertices[(int)indices[i + 1]].Position - vertices[(int)indices[i]].Position,
                vertices[(int)indices[i + 2]].Position - vertices[(int)indices[i]].Position).LengthSquared() == 0;
        if (empty) return null;
        var array = vertices.ToArray();
        byte[] content = [.. MemoryMarshal.AsBytes(array.AsSpan()), .. MemoryMarshal.AsBytes(indices.AsSpan())];
        return new ForwardMesh(id, array, indices, Convert.ToHexStringLower(SHA256.HashData(content)), "ForwardGeometry.Decal");
    }
}
