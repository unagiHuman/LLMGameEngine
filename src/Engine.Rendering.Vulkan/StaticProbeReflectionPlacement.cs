using System.Diagnostics;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One explicit author-important receiver and view. Normal and toward-eye direction are normalized during inspection.</summary>
public sealed record StaticProbeReflectionPlacementQuery(string Id, Vector3 ReceiverPosition, Vector3 WorldNormal, Vector3 TowardEyeDirection)
{
    public double MaximumReflectionDistance { get; init; } = 100;
}

/// <summary>First intersection with the caller's opaque affine Source. IDs refer only to that provided Source.</summary>
public sealed record StaticProbeReflectionPlacementHit(uint ObjectId, string SourceEntityId, string MeshId,
    int InstanceIndex, int TriangleIndex, StaticProbeAssetVector3 Position, double Distance);

/// <summary>Candidate-to-receiver and candidate-to-actual-hit are separate segments. Capture range and sphere influence are separate gates.
/// Segments at most 1e-7 world units are coincident; longer segments exclude that fixed world distance at their origin and allow 1e-5 relative endpoint roundoff.</summary>
public sealed record StaticProbeReflectionPlacementDonor(string ProbeId, bool ReceiverVisibleFromProbe, bool ReceiverWithinCaptureRange,
    bool ReceiverWithinInfluence, bool? ReflectionHitVisibleFromProbe, bool? ReflectionHitWithinCaptureRange,
    double? BoxDirectionErrorDegrees, bool BoxProjectionApplied, StaticProbeAssetVector3 SampleDirection,
    StaticProbeReflectionPlacementHit? ReceiverBlocker, StaticProbeReflectionPlacementHit? ReflectionHitBlocker);

public sealed record StaticProbeReflectionPlacementResult(string QueryId, StaticProbeAssetVector3 ReceiverPosition,
    StaticProbeAssetVector3 ReflectionDirection, StaticProbeReflectionPlacementHit? ReflectionHit,
    IReadOnlyList<StaticProbeReflectionPlacementDonor> Donors);

public sealed record StaticProbeReflectionPlacementCandidate(string ProbeId, StaticProbePlacementInspection Placement,
    StaticProbePairBakeEstimate PairEstimate, int ReflectionHitsHiddenFromProbe, int ReceiversHiddenFromProbe,
    int ReceiverAndHitVisibleQueries, double? MeanBoxDirectionErrorDegrees, double? MaximumBoxDirectionErrorDegrees);

/// <summary>GPU-free author observations; inspecting up to eight candidates does not change the live one/two-donor capacity.</summary>
public sealed record StaticProbeReflectionPlacementInspection(long TriangleCount, long DegenerateTriangleCount, long TriangleTests,
    int QueryCount, int ReflectionHitCount, int ReflectionMissCount, int QueriesWithSomeUsableCandidate,
    IReadOnlyList<StaticProbeReflectionPlacementCandidate> Candidates, IReadOnlyList<StaticProbeReflectionPlacementResult> Queries,
    double ElapsedMilliseconds, string Scope);

/// <summary>Explicit development diagnostics from real opaque two-sided triangles, without a GPU, Bake, automatic selection or Simulation feedback.
/// Double intersection uses finite tolerances: absolute determinant below 1e-12 skips very small or nearly parallel intersections; segment endpoint tolerance is relative 1e-5.</summary>
public static class StaticProbeReflectionPlacement
{
    public const int MaximumQueries = 256;
    public const int MaximumCandidates = 8;

    public static StaticProbeReflectionPlacementInspection Inspect(ForwardFrameInput source,
        IEnumerable<StaticProbeReflectionPlacementQuery> queries, IEnumerable<StaticSpecularProbeCaptureOptions> candidates)
    {
        long started = Stopwatch.GetTimestamp();
        ArgumentNullException.ThrowIfNull(queries); ArgumentNullException.ThrowIfNull(candidates);
        var ownedQueries = queries.Take(MaximumQueries + 1).ToArray();
        var ownedCandidates = candidates.Take(MaximumCandidates + 1).ToArray();
        if (ownedQueries.Length is < 1 or > MaximumQueries) throw new RenderContractException("PROBE_REFLECTION_QUERY_CAPACITY");
        if (ownedCandidates.Length is < 1 or > MaximumCandidates) throw new RenderContractException("PROBE_REFLECTION_CANDIDATE_CAPACITY");
        var queryIds = new HashSet<string>(StringComparer.Ordinal); var candidateIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var query in ownedQueries)
        {
            if (query is null || query.Id is not { Length: > 0 and <= 128 } || !queryIds.Add(query.Id)
                || !Finite(query.ReceiverPosition) || !Finite(query.WorldNormal) || !Finite(query.TowardEyeDirection)
                || new Point(query.WorldNormal).Length <= .0001 || new Point(query.TowardEyeDirection).Length <= .0001
                || !double.IsFinite(query.MaximumReflectionDistance) || query.MaximumReflectionDistance < .0001 || query.MaximumReflectionDistance > 1_000_000)
                throw new RenderContractException("PROBE_REFLECTION_QUERY");
        }
        foreach (var candidate in ownedCandidates)
        {
            if (candidate is null) throw new RenderContractException("PROBE_REFLECTION_CANDIDATE");
            candidate.CaptureOptions();
            if (!candidateIds.Add(candidate.Id)) throw new RenderContractException("PROBE_REFLECTION_CANDIDATE");
        }
        ForwardFrameValidation.Validate(source);
        var owned = StaticDiffuseProbeBakeJob.CopySource(source); ForwardFrameValidation.Validate(owned);
        var geometry = Geometry(owned.Scene, out long degenerate); long tests = 0;
        var results = new List<StaticProbeReflectionPlacementResult>(); int hits = 0, usableQueries = 0;
        foreach (var query in ownedQueries)
        {
            var origin = new Point(query.ReceiverPosition); var normal = new Point(query.WorldNormal).Normalized;
            var view = new Point(query.TowardEyeDirection).Normalized;
            var reflection = (normal * (2 * normal.Dot(view)) - view).Normalized;
            var hit = First(geometry, origin, reflection, 1e-7, query.MaximumReflectionDistance, ref tests);
            if (hit is not null) hits++;
            var hitPoint = hit is null ? (Point?)null : origin + reflection * hit.Value.Distance;
            var donors = new List<StaticProbeReflectionPlacementDonor>(); bool usable = false;
            foreach (var candidate in ownedCandidates)
            {
                var capture = new Point(candidate.Position);
                var receiverBlocked = Blocker(geometry, capture, origin, ref tests);
                var hitBlocked = hitPoint is { } target ? Blocker(geometry, capture, target, ref tests) : null;
                bool receiverRange = WithinCapture(origin - capture, candidate);
                bool? hitRange = hitPoint is { } targetRange ? WithinCapture(targetRange - capture, candidate) : null;
                bool influence = (origin - capture).Length < candidate.InfluenceRadius;
                bool projected = candidate.ParallaxBox is { } box && Inside(origin, box);
                var sampleDirection = projected ? (BoxExit(origin, reflection, candidate.ParallaxBox!) - capture).Normalized : reflection;
                double? error = hitPoint is { } actualPoint && (actualPoint - capture).Length != 0 ? Angle(sampleDirection, actualPoint - capture) : null;
                bool? hitVisible = hitPoint is null ? null : hitBlocked is null;
                donors.Add(new(candidate.Id, receiverBlocked is null, receiverRange, influence, hitVisible, hitRange, error, projected,
                    sampleDirection.Inspect(), InspectHit(receiverBlocked, capture), InspectHit(hitBlocked, capture)));
                usable |= receiverBlocked is null && receiverRange && influence && hitVisible == true && hitRange == true;
            }
            if (usable) usableQueries++;
            results.Add(new(query.Id, origin.Inspect(), reflection.Inspect(), InspectHit(hit, origin), Array.AsReadOnly(donors.ToArray())));
        }
        var summaries = new List<StaticProbeReflectionPlacementCandidate>();
        foreach (var candidate in ownedCandidates)
        {
            var donors = results.Select(r => r.Donors.First(d => StringComparer.Ordinal.Equals(d.ProbeId, candidate.Id))).ToArray();
            var angles = donors.Where(d => d.BoxDirectionErrorDegrees is not null).Select(d => d.BoxDirectionErrorDegrees!.Value).ToArray();
            summaries.Add(new(candidate.Id, StaticProbePlacement.Inspect(owned, candidate), StaticProbePairBakePlanning.Estimate(candidate),
                donors.Count(d => d.ReflectionHitVisibleFromProbe == false), donors.Count(d => !d.ReceiverVisibleFromProbe),
                donors.Count(d => d.ReceiverVisibleFromProbe && d.ReceiverWithinCaptureRange && d.ReceiverWithinInfluence
                    && d.ReflectionHitVisibleFromProbe == true && d.ReflectionHitWithinCaptureRange == true),
                angles.Length == 0 ? null : angles.Average(), angles.Length == 0 ? null : angles.Max()));
        }
        return new(geometry.Count + degenerate, degenerate, tests, results.Count, hits, results.Count - hits, usableQueries,
            Array.AsReadOnly(summaries.ToArray()), Array.AsReadOnly(results.ToArray()), Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            "Explicit author-important receiver/view queries against the provided opaque two-sided affine Source, with double triangle first-hit and separate Probe-to-receiver/actual-reflection-hit segments. Intersection tolerances skip absolute determinant below 1e-12 (small or nearly parallel triangles), exclude 1e-7 world units at segment origins, treat segments at most 1e-7 world units as coincident and allow relative endpoint tolerance1e-5. Candidate union is an upper bound, not automatic runtime donor selection. Box direction is approximate; no GPU Capture/currentness, colour/path tracing, inside-solid, dynamic GI or Simulation authority proof.");
    }

    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    private static bool WithinCapture(Point delta, StaticSpecularProbeCaptureOptions candidate)
    { double axis = Math.Max(Math.Abs(delta.X), Math.Max(Math.Abs(delta.Y), Math.Abs(delta.Z))); return axis >= candidate.NearPlane && axis < candidate.FarPlane; }
    private static bool Inside(Point point, StaticProbeParallaxBox box) => point.X >= box.Minimum.X && point.X <= box.Maximum.X
        && point.Y >= box.Minimum.Y && point.Y <= box.Maximum.Y && point.Z >= box.Minimum.Z && point.Z <= box.Maximum.Z;
    private static Point BoxExit(Point point, Point ray, StaticProbeParallaxBox box)
    {
        double Axis(double p, double r, double lower, double upper) => Math.Abs(r) > 1e-8 ? (r > 0 ? upper - p : p - lower) / Math.Abs(r) : 1e30;
        double distance = Math.Min(Axis(point.X, ray.X, box.Minimum.X, box.Maximum.X),
            Math.Min(Axis(point.Y, ray.Y, box.Minimum.Y, box.Maximum.Y), Axis(point.Z, ray.Z, box.Minimum.Z, box.Maximum.Z)));
        return point + ray * distance;
    }
    private static double Angle(Point a, Point b) => Math.Acos(Math.Clamp(a.Dot(b) / (a.Length * b.Length), -1, 1)) * 180 / Math.PI;
    private static Intersection? Blocker(List<Triangle> triangles, Point origin, Point endpoint, ref long tests)
    {
        var delta = endpoint - origin;
        double length = delta.Length;
        if (length <= 1e-7) return null;
        var hit = First(triangles, origin, delta, 1e-7 / length, 1.0001, ref tests);
        // A source surface at the intended endpoint is visible; this allows only endpoint arithmetic roundoff.
        return hit is { } value && value.Distance < 1 - 1e-5 ? hit : null;
    }
    private static StaticProbeReflectionPlacementHit? InspectHit(Intersection? hit, Point origin)
        => hit is { } value ? new(value.Triangle.ObjectId, value.Triangle.SourceEntityId, value.Triangle.MeshId,
            value.Triangle.InstanceIndex, value.Triangle.TriangleIndex, value.Position.Inspect(), (value.Position - origin).Length) : null;
    private static Intersection? First(List<Triangle> triangles, Point origin, Point ray, double near, double far, ref long tests)
    {
        Intersection? first = null;
        foreach (var triangle in triangles)
        {
            tests++;
            var edge1 = triangle.B - triangle.A; var edge2 = triangle.C - triangle.A;
            var p = ray.Cross(edge2); double determinant = edge1.Dot(p);
            if (Math.Abs(determinant) < 1e-12) continue;
            double inverse = 1 / determinant; var relative = origin - triangle.A; double u = relative.Dot(p) * inverse;
            if (u < -1e-10 || u > 1 + 1e-10) continue;
            var q = relative.Cross(edge1); double v = ray.Dot(q) * inverse;
            if (v < -1e-10 || u + v > 1 + 1e-10) continue;
            double distance = edge2.Dot(q) * inverse;
            if (distance < near || distance >= far || first is { } old && distance >= old.Distance) continue;
            first = new(triangle, distance, origin + ray * distance);
        }
        return first;
    }
    private static List<Triangle> Geometry(ForwardScene scene, out long degenerate)
    {
        var triangles = new List<Triangle>(); degenerate = 0;
        for (int instanceIndex = 0; instanceIndex < scene.Instances.Length; instanceIndex++)
        {
            var instance = scene.Instances[instanceIndex]; var m = instance.World;
            if (m.M14 != 0 || m.M24 != 0 || m.M34 != 0 || m.M44 != 1)
                throw new RenderContractException("PROBE_PLACEMENT_TRANSFORM_UNSUPPORTED");
            Point Transform(Vector3 p) => new(p.X * (double)m.M11 + p.Y * (double)m.M21 + p.Z * (double)m.M31 + m.M41,
                p.X * (double)m.M12 + p.Y * (double)m.M22 + p.Z * (double)m.M32 + m.M42,
                p.X * (double)m.M13 + p.Y * (double)m.M23 + p.Z * (double)m.M33 + m.M43);
            var mesh = scene.Meshes[instance.MeshIndex];
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                var a = Transform(mesh.Vertices[mesh.Indices[i]].Position); var b = Transform(mesh.Vertices[mesh.Indices[i + 1]].Position); var c = Transform(mesh.Vertices[mesh.Indices[i + 2]].Position);
                double area = (b - a).Cross(c - a).Length;
                if (!double.IsFinite(area)) throw new RenderContractException("PROBE_PLACEMENT_TRANSFORM_NONFINITE");
                if (area == 0) { degenerate++; continue; }
                triangles.Add(new(a, b, c, instance.ObjectId, instance.SourceEntityId, mesh.Id, instanceIndex, i / 3));
            }
        }
        return triangles;
    }
    private sealed record Triangle(Point A, Point B, Point C, uint ObjectId, string SourceEntityId, string MeshId, int InstanceIndex, int TriangleIndex);
    private readonly record struct Intersection(Triangle Triangle, double Distance, Point Position);
    private readonly record struct Point(double X, double Y, double Z)
    {
        public Point(Vector3 value) : this(value.X, value.Y, value.Z) { }
        public static Point operator +(Point a, Point b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Point operator *(Point a, double value) => new(a.X * value, a.Y * value, a.Z * value);
        public double Dot(Point other) => X * other.X + Y * other.Y + Z * other.Z;
        public Point Cross(Point other) => new(Y * other.Z - Z * other.Y, Z * other.X - X * other.Z, X * other.Y - Y * other.X);
        public double Length => Math.Sqrt(Dot(this));
        public Point Normalized => Length == 0 ? throw new RenderContractException("PROBE_REFLECTION_DIRECTION") : this * (1 / Length);
        public StaticProbeAssetVector3 Inspect()
        {
            var value = new Vector3((float)X, (float)Y, (float)Z);
            if (!Finite(value)) throw new RenderContractException("PROBE_REFLECTION_NONFINITE");
            return new(value.X, value.Y, value.Z);
        }
    }
}
