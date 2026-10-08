using System.Diagnostics;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One nearest nondegenerate transformed triangle and its closest world point. IDs identify the caller's provided Scene only.</summary>
public sealed record StaticProbePlacementSurface(uint ObjectId, string SourceEntityId, string MeshId,
    int InstanceIndex, int TriangleIndex, StaticProbeAssetVector3 WorldPoint);

/// <summary>CPU geometric clearance diagnostics. These do not classify solid interiors, certify a GPU capture or find an optimal placement.</summary>
public sealed record StaticProbePlacementInspection(string ProbeId, StaticProbeAssetVector3 Position, float InfluenceRadius,
    int CaptureSize, float NearPlane, float FarPlane, long TriangleCount, long DegenerateTriangleCount,
    double? NearestSurfaceDistance, StaticProbePlacementSurface? NearestSurface, bool NearClipRisk,
    IReadOnlyList<string> DiagnosticCodes, double ElapsedMilliseconds, string Scope)
{
    public long TriangleTests => TriangleCount - DegenerateTriangleCount;
}

/// <summary>Optional GPU-free scan over the provided opaque, two-sided triangle geometry. No automatic Bake or placement is performed.</summary>
public static class StaticProbePlacement
{
    public static StaticProbePlacementInspection Inspect(ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate(); return InspectCore(source, options);
    }

    public static StaticProbePlacementInspection Inspect(ForwardFrameInput source, StaticSpecularProbeCaptureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options); return InspectCore(source, options.CaptureOptions());
    }

    private static StaticProbePlacementInspection InspectCore(ForwardFrameInput source, StaticDiffuseProbeCaptureOptions options)
    {
        long started = Stopwatch.GetTimestamp(); ForwardFrameValidation.Validate(source);
        var owned = StaticDiffuseProbeBakeJob.CopySource(source); ForwardFrameValidation.Validate(owned);
        long triangles = 0, degenerate = 0; double nearestSquared = double.PositiveInfinity;
        StaticProbePlacementSurface? nearest = null; var point = new Point(options.Position);
        for (int instanceIndex = 0; instanceIndex < owned.Scene.Instances.Length; instanceIndex++)
        {
            var instance = owned.Scene.Instances[instanceIndex]; var world = instance.World;
            // Projective instance matrices cannot be interpreted as the affine world triangle geometry diagnosed here.
            if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1)
                throw new RenderContractException("PROBE_PLACEMENT_TRANSFORM_UNSUPPORTED");
            var mesh = owned.Scene.Meshes[instance.MeshIndex];
            for (int index = 0; index < mesh.Indices.Length; index += 3)
            {
                triangles++;
                var a = Transformed(mesh.Vertices[mesh.Indices[index]].Position, world);
                var b = Transformed(mesh.Vertices[mesh.Indices[index + 1]].Position, world);
                var c = Transformed(mesh.Vertices[mesh.Indices[index + 2]].Position, world);
                var normal = (b - a).Cross(c - a); double areaSquared = normal.Dot(normal);
                if (areaSquared == 0) { degenerate++; continue; }
                if (!double.IsFinite(areaSquared)) throw new RenderContractException("PROBE_PLACEMENT_DISTANCE_NONFINITE");
                var closest = Closest(point, a, b, c, normal, areaSquared); var delta = point - closest; double squared = delta.Dot(delta);
                if (!double.IsFinite(squared) || squared < 0) throw new RenderContractException("PROBE_PLACEMENT_DISTANCE_NONFINITE");
                if (squared >= nearestSquared) continue;
                nearestSquared = squared;
                nearest = new(instance.ObjectId, instance.SourceEntityId, mesh.Id, instanceIndex, index / 3, closest.Inspect());
            }
        }
        double? distance = nearest is null ? null : Math.Sqrt(nearestSquared);
        // The six face-axis near planes leave a cube-shaped hole. Its circumscribed sphere gives a conservative
        // possible-risk warning; a smaller Euclidean-distance test alone would miss diagonal clipping risks.
        bool nearRisk = distance is { } d && d <= Math.Sqrt(3) * options.NearPlane;
        var diagnostics = new List<string>();
        if (degenerate != 0) diagnostics.Add("PROBE_PLACEMENT_DEGENERATE_TRIANGLES");
        if (nearest is null) diagnostics.Add("PROBE_PLACEMENT_NO_SURFACE");
        if (nearRisk) diagnostics.Add("PROBE_PLACEMENT_NEAR_CLIP_POSSIBLE");
        return new(options.Id, new(options.Position.X, options.Position.Y, options.Position.Z), options.InfluenceRadius,
            options.CaptureSize, options.NearPlane, options.FarPlane, triangles, degenerate, distance, nearest, nearRisk,
            Array.AsReadOnly(diagnostics.ToArray()), Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            "Provided opaque two-sided affine triangle geometry; nondegenerate point-to-surface distance only. Near clip is a conservative possible-risk warning. No inside-solid, GPU visibility/current-source or optimal-placement proof; run explicitly when needed.");
    }

    private static Point Transformed(Vector3 position, Matrix4x4 world)
    {
        var transformed = Vector3.Transform(position, world);
        if (!StaticDiffuseProbe.Finite(transformed)) throw new RenderContractException("PROBE_PLACEMENT_TRANSFORM_NONFINITE");
        return new(transformed);
    }

    private static Point Closest(Point point, Point a, Point b, Point c, Point normal, double areaSquared)
    {
        var projected = point - normal * ((point - a).Dot(normal) / areaSquared);
        if ((b - a).Cross(projected - a).Dot(normal) >= 0
            && (c - b).Cross(projected - b).Dot(normal) >= 0
            && (a - c).Cross(projected - c).Dot(normal) >= 0) return projected;
        var ab = ClosestSegment(point, a, b); var bc = ClosestSegment(point, b, c); var ca = ClosestSegment(point, c, a);
        double abSquared = (point - ab).Dot(point - ab), bcSquared = (point - bc).Dot(point - bc), caSquared = (point - ca).Dot(point - ca);
        return abSquared <= bcSquared && abSquared <= caSquared ? ab : bcSquared <= caSquared ? bc : ca;
    }

    private static Point ClosestSegment(Point point, Point a, Point b)
    {
        var edge = b - a; double squared = edge.Dot(edge);
        return squared == 0 ? a : a + edge * Math.Clamp((point - a).Dot(edge) / squared, 0, 1);
    }

    private readonly record struct Point(double X, double Y, double Z)
    {
        public Point(Vector3 value) : this(value.X, value.Y, value.Z) { }
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point operator *(Point a, double scale) => new(a.X * scale, a.Y * scale, a.Z * scale);
        public double Dot(Point other) => X * other.X + Y * other.Y + Z * other.Z;
        public Point Cross(Point other) => new(Y * other.Z - Z * other.Y, Z * other.X - X * other.Z, X * other.Y - Y * other.X);
        public StaticProbeAssetVector3 Inspect()
        {
            var value = new Vector3((float)X, (float)Y, (float)Z);
            if (!StaticDiffuseProbe.Finite(value)) throw new RenderContractException("PROBE_PLACEMENT_DISTANCE_NONFINITE");
            return new(value.X, value.Y, value.Z);
        }
    }
}
