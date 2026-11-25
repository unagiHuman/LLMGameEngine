using System.Numerics;

namespace Engine.Rendering;

/// <summary>A plane in world space and the scene object carrying its reflective surface.</summary>
public sealed record RenderPlanarReflection(uint ObjectId, Vector3 WorldPoint, Vector3 WorldNormal, float ClipBias = 0)
{
    internal Plane Plane()
    {
        float lengthSquared = WorldNormal.LengthSquared();
        if (ObjectId == 0 || !RenderMath.Finite(WorldPoint) || !float.IsFinite(lengthSquared)
            || lengthSquared < 1e-8f || !float.IsFinite(ClipBias) || MathF.Abs(ClipBias) > .1f)
            throw new RenderContractException("RENDER_REFLECTOR_PLANE");
        var normal = Vector3.Normalize(WorldNormal);
        float constant = -Vector3.Dot(normal, WorldPoint);
        if (!float.IsFinite(constant)) throw new RenderContractException("RENDER_REFLECTOR_PLANE");
        return new(normal, constant);
    }
}

/// <summary>Planar reflection as an additional view of the current scene.</summary>
public static class RenderPlanarReflector
{
    /// <summary>Draw the main camera reflected across a plane. The plane object and other readers of this view are excluded.</summary>
    public static RenderView2D View(string id, RenderPlanarReflection plane, RenderViewExtent extent)
    {
        ArgumentNullException.ThrowIfNull(plane);
        _ = plane.Plane();
        return new RenderView2D(id, ForwardCamera.Patch, extent, ExcludeReaders: true) { Reflection = plane };
    }

    /// <summary>World-to-target homogeneous UV matrix. Apply to (worldPosition, 1) and divide XY by W.</summary>
    public static Matrix4x4 TextureProjection(ForwardCamera camera, RenderPlanarReflection plane)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(plane);
        camera.Validate();
        var reflection = Matrix4x4.CreateReflection(plane.Plane());
        var bias = new Matrix4x4(.5f, 0, 0, 0, 0, .5f, 0, 0, 0, 0, 1, 0, .5f, .5f, 0, 1);
        return reflection * camera.ViewProjection * bias;
    }

    internal static ForwardCamera Camera(ForwardCamera source, RenderPlanarReflection reflection)
    {
        var plane = reflection.Plane();
        var mirror = Matrix4x4.CreateReflection(plane);
        var projection = mirror * source.ViewProjection;
        if (!Matrix4x4.Invert(projection, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("RENDER_REFLECTOR_PROJECTION");

        // The reflected camera uses zero-to-one clip depth. Replace the Z column so
        // the plane maps to Z=0 and the opposite far corner stays at Z=W.
        var coefficients = new Vector4(plane.Normal, plane.D);
        var clip = Vector4.Transform(coefficients, Matrix4x4.Transpose(inverse));
        var farCorner = Vector4.Transform(new Vector4(MathF.Sign(clip.X), MathF.Sign(clip.Y), 1, 1), inverse);
        float denominator = Vector4.Dot(coefficients, farCorner);
        if (!float.IsFinite(denominator) || denominator <= 1e-6f)
            throw new RenderContractException("RENDER_REFLECTOR_PROJECTION");
        var eye = Vector3.Transform(source.Eye, mirror);
        var direction = Vector3.Normalize(Vector3.TransformNormal(source.ViewDirection, mirror));
        var viewZ = new Vector4(direction, -Vector3.Dot(direction, eye));
        var oblique = coefficients / denominator - viewZ * (.5f * reflection.ClipBias);
        projection.M13 = oblique.X;
        projection.M23 = oblique.Y;
        projection.M33 = oblique.Z;
        projection.M43 = oblique.W;
        var camera = source with { ViewProjection = projection, Eye = eye, ViewDirection = direction };
        camera.Validate();
        return camera;
    }
}
