using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Focused checks of the real game-authored closed mesh; use --inspect-source.</summary>
public sealed class TidalCoveFoamShapeChecksModule : IRenderLiveModule, IRenderLiveSourceInspection
{
    private readonly string identity;
    public TidalCoveFoamShapeChecksModule(string identity) => this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
    public string SceneId => "world";
    public RenderSceneFrame Frame(float elapsed) => throw new NotSupportedException("CPU Inspect only.");
    public RenderColor Compose(RenderAuthoringComposer composer) => throw new NotSupportedException("CPU Inspect only.");
    public RenderLiveSourceInspection InspectSource()
    {
        var scene = new TidalCoveScene(identity, view: TidalCoveView.CoastSun);
        var ground = scene.Ground;
        ForwardMesh LegacyMesh(float time) => ShoreFoamClumpRecipe.CreateMesh(time, ground, ShoreFoamClumpRecipe.Lifecycle.Legacy);
        var first = LegacyMesh(0);
        int checks = 0;
        void Require(bool value, string contract)
        { checks++; if (!value) throw new InvalidOperationException("FOAM_SHAPE_CHECK: " + contract); }
        var edges = new Dictionary<(uint, uint), (int Count, int Direction)>();
        for (int i = 0; i < first.Indices.Length; i += 3)
            for (int j = 0; j < 3; j++)
            {
                uint a = first.Indices[i + j], b = first.Indices[i + (j + 1) % 3];
                var key = (Math.Min(a, b), Math.Max(a, b));
                edges.TryGetValue(key, out var edge);
                edges[key] = (edge.Count + 1, edge.Direction + (a < b ? 1 : -1));
            }
        Require(edges.Values.All(e => e.Count == 2 && e.Direction == 0), "closed opposite-winding edges");
        Require(first.Vertices.Length == ShoreFoamClumpRecipe.VertexCount && first.Indices.Length == ShoreFoamClumpRecipe.IndexCount,
            "declared mesh counts");
        // These are the real author REST map/inverse at retained grid UVs, not
        // folded world-XZ inversion or certification of the generated GPU evaluator.
        var grid = ContinuousCrestRecipe.Grid;
        Require(grid.VertexCount == 32617 && 6L * (grid.Width - 1) * (grid.Height - 1) == 193536
            && grid.VertexCount <= 65536 && 6L * (grid.Width - 1) * (grid.Height - 1) <= 196608,
            "unchanged retained water grid and mesh limits");
        double maxGridUvError = 0, maxGridWorldError = 0, maxNearCellError = 0;
        bool gridFinite = true, gridMonotone = true;
        for (int z = 0; z < grid.Height; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                var uv = new Vector2((float)x / (grid.Width - 1), (float)z / (grid.Height - 1));
                var rest = ContinuousCrestRecipe.Rest(uv);
                var inverse = ContinuousCrestRecipe.Parameter(rest);
                var restored = ContinuousCrestRecipe.Rest(inverse);
                gridFinite &= float.IsFinite(rest.X) && float.IsFinite(rest.Z)
                    && float.IsFinite(inverse.X) && float.IsFinite(inverse.Y);
                maxGridUvError = Math.Max(maxGridUvError, Math.Max(Math.Abs(inverse.X - uv.X), Math.Abs(inverse.Y - uv.Y)));
                maxGridWorldError = Math.Max(maxGridWorldError,
                    Math.Max(Math.Abs(restored.X - rest.X), Math.Abs(restored.Z - rest.Z)));
                if (x > 0)
                {
                    float before = ContinuousCrestRecipe.Rest(new((float)(x - 1) / (grid.Width - 1), uv.Y)).X;
                    gridMonotone &= rest.X > before;
                    if (x is > 28 and <= 140) maxNearCellError = Math.Max(maxNearCellError,
                        Math.Abs(rest.X - before - ContinuousCrestRecipe.NearCell.X));
                }
                if (z > 0)
                {
                    float before = ContinuousCrestRecipe.Rest(new(uv.X, (float)(z - 1) / (grid.Height - 1))).Z;
                    gridMonotone &= rest.Z > before;
                    if (z is > 32 and <= 160) maxNearCellError = Math.Max(maxNearCellError,
                        Math.Abs(rest.Z - before - ContinuousCrestRecipe.NearCell.Y));
                }
            }
        Require(gridFinite && gridMonotone, "finite strictly monotone REST map at all grid vertices");
        Require(maxGridUvError <= 2e-5 && maxGridWorldError <= 2e-5, "REST/Parameter selected grid inverse tolerance");
        Require(maxNearCellError <= 2e-5
            && Math.Abs(ContinuousCrestRecipe.NearCell.X - 18f / 112) <= 2e-5
            && Math.Abs(ContinuousCrestRecipe.NearCell.Y - 13f / 128) <= 2e-5,
            "near REST cell budget and knot-aligned spacing");
        Require(Vector3.Distance(ContinuousCrestRecipe.Rest(Vector2.Zero), new(-32, 0, -40)) <= 2e-5
            && Vector3.Distance(ContinuousCrestRecipe.Rest(Vector2.One), new(32, 0, 16)) <= 2e-5
            && Vector3.Distance(ContinuousCrestRecipe.Rest(new(1f / 6, 1f / 6)), new(-12, 0, -8)) <= 2e-5
            && Vector3.Distance(ContinuousCrestRecipe.Rest(new(5f / 6, 5f / 6)), new(6, 0, 5)) <= 2e-5,
            "REST endpoints and central knots");
        double maxHeight = double.NegativeInfinity, maxNormalError = 0, maxStep = 0, maxGround = double.NegativeInfinity;
        double maximumVisibleLobeSpan = 0, maximumVisibleLobeBodyThickness = 0;
        int visiblePeak = 0, lobeVisiblePeak = 0, strandVisiblePeak = 0, branchVisiblePeak = 0;
        double developedProjectedArea = 0, developedOverlapArea = 0, developedMeanClusterDepth = 0;
        double developedPeakHeightStdDev = 0, developedPeakHeightRange = 0;
        int developedContactPairs = 0, developedCrossClusterPairs = 0, developedMultiDepthClusters = 0;
        var generationMs = new List<double>();
        float[] times = [0, 3.5f, 3.9f, 4.3f, 4.8f, 5.4f, 6, 6.5f, 7, 7.3f, 7.499f, 7.5f, 7.501f, 12.9f];
        foreach (float time in times)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var mesh = LegacyMesh(time); timer.Stop(); generationMs.Add(timer.Elapsed.TotalMilliseconds);
            mesh.Validate();
            Require(mesh.Indices.SequenceEqual(first.Indices), "stable topology at " + time);
            Require(mesh.AssetSha256 == LegacyMesh(time).AssetSha256, "same-clock hash at " + time);
            var bounds = ShoreFoamClumpRecipe.Bounds; bool inside = true, uvStable = true; int visible = 0, strandVisible = 0;
            var visibleStrands = new HashSet<int>();
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i]; var p = v.Position;
                inside &= p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
                    && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z;
                uvStable &= v.Uv == first.Vertices[i].Uv;
                float height = p.Y - ground.Sample(p);
                maxHeight = Math.Max(maxHeight, height); maxNormalError = Math.Max(maxNormalError, Math.Abs(v.Normal.LengthSquared() - 1));
                if (height > .003f)
                {
                    visible++; maxGround = Math.Max(maxGround, ground.Sample(p));
                    int strandVertex = i - ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount;
                    if (strandVertex >= 0) { strandVisible++; visibleStrands.Add(strandVertex / ShoreFoamClumpRecipe.StrandVertexCount); }
                }
            }
            int visibleLobes = 0;
            var developedTopHeights = time == 5.4f ? new List<double>() : null;
            for (int lobe = 0; lobe < ShoreFoamClumpRecipe.LobeCount; lobe++)
            {
                float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
                float minHeight = float.PositiveInfinity, topHeight = float.NegativeInfinity; bool exposed = false;
                for (int j = 0; j < ShoreFoamClumpRecipe.LobeVertexCount; j++)
                {
                    var p = mesh.Vertices[lobe * ShoreFoamClumpRecipe.LobeVertexCount + j].Position;
                    minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                    minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
                    float localHeight = p.Y - ground.Sample(p);
                    minHeight = Math.Min(minHeight, localHeight); topHeight = Math.Max(topHeight, localHeight);
                    exposed |= localHeight > .003f;
                }
                if (exposed)
                {
                    visibleLobes++;
                    maximumVisibleLobeSpan = Math.Max(maximumVisibleLobeSpan, Math.Max(maxX - minX, maxZ - minZ));
                    maximumVisibleLobeBodyThickness = Math.Max(maximumVisibleLobeBodyThickness, topHeight - minHeight);
                    developedTopHeights?.Add(topHeight);
                }
            }
            visiblePeak = Math.Max(visiblePeak, visible); lobeVisiblePeak = Math.Max(lobeVisiblePeak, visibleLobes);
            strandVisiblePeak = Math.Max(strandVisiblePeak, strandVisible);
            branchVisiblePeak = Math.Max(branchVisiblePeak, visibleStrands.Count(s => s % 3 != 0));
            Require(inside, "lifecycle bounds at " + time);
            Require(uvStable, "attached local UV at " + time);
            if (time == 5.4f)
            {
                var footprint = VisibleShellFootprint(mesh, ground);
                developedProjectedArea = footprint.Area;
                developedOverlapArea = footprint.OverlapArea;
                developedContactPairs = footprint.ContactPairs;
                developedCrossClusterPairs = footprint.CrossClusterContactPairs;
                developedMultiDepthClusters = footprint.MultiDepthClusters;
                developedMeanClusterDepth = footprint.MeanClusterDepth;
                var topHeights = developedTopHeights!;
                double mean = topHeights.Average();
                developedPeakHeightStdDev = Math.Sqrt(topHeights.Sum(h => (h - mean) * (h - mean)) / topHeights.Count);
                developedPeakHeightRange = topHeights.Max() - topHeights.Min();
                Require(developedProjectedArea > .60 && developedOverlapArea > .025,
                    "developed visible shell has area and overlapping neighbours");
                Require(developedContactPairs >= ShoreFoamClumpRecipe.ClusterCount
                    && developedMultiDepthClusters >= ShoreFoamClumpRecipe.ClusterCount * 3 / 4,
                    "dense contact graph and several visible depths per cluster");
                Require(developedCrossClusterPairs >= ShoreFoamClumpRecipe.ClusterCount / 4,
                    "neighbouring groups have projected shell contact");
                Require(developedPeakHeightStdDev >= .010 && developedPeakHeightRange >= .040,
                    "developed group crowns have unequal visible heights");
            }
            if (time is > 3.5f and < 7.3f)
            {
                var next = LegacyMesh(time + .001f);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                    maxStep = Math.Max(maxStep, Vector3.Distance(mesh.Vertices[i].Position, next.Vertices[i].Position));
            }
            if (time is 0 or 7.499f or 7.5f or 7.501f) Require(visible == 0, "hidden phase wrap at " + time);
        }
        Require(visiblePeak > 0, "developed visible body");
        Require(strandVisiblePeak > 0 && branchVisiblePeak > 0, "rear strands and side branches emerge above ground");
        Require(maxHeight <= .14 && maximumVisibleLobeSpan <= .30 && maximumVisibleLobeBodyThickness <= .145,
            "bounded authored wash seat, small closed bubble thickness and outline span");
        Require(maxNormalError < 2e-5, "unit geometry normals");
        Require(maxStep < .025, "no visible lifecycle step away from hidden phase wrap");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, -1f })
        {
            bool rejected = false;
            try { LegacyMesh(invalid); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected, "invalid clock rejection");
        }
        // Keep the historical 79 checks/14 clocks in Legacy. New retained-age
        // checks are counted separately and do not relax its hidden phase seam.
        int cohortChecks = 0, cohortWrapVisibleLobes = 0, cohortWrapVisibleStrands = 0;
        double cohortMaxHeight = double.NegativeInfinity, cohortMaxNormalError = 0, cohortWrapStep = 0;
        float[] cohortTimes = [0, 5.4f, 7.499f, 7.501f, 9.2f];
        ForwardMesh? cohortBeforeWrap = null;
        bool RetainedVertex(int vertex) => vertex >= ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount
            || vertex / ShoreFoamClumpRecipe.LobeVertexCount % ShoreFoamClumpRecipe.LobesPerCluster >= ShoreFoamClumpRecipe.LobesPerCluster / 2;
        void RequireCohort(bool value, string contract)
        { cohortChecks++; if (!value) throw new InvalidOperationException("FOAM_COHORT_CHECK: " + contract); }
        foreach (float time in cohortTimes)
        {
            var mesh = ShoreFoamClumpRecipe.CreateMesh(time, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
            mesh.Validate();
            bool finiteBounds = true, uvStable = true;
            int visible = 0, retainedLobesVisible = 0, retainedStrandsVisible = 0, freshVisible = 0;
            var bounds = ShoreFoamClumpRecipe.Bounds;
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i]; var p = v.Position;
                finiteBounds &= float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
                    && float.IsFinite(v.Normal.X) && float.IsFinite(v.Normal.Y) && float.IsFinite(v.Normal.Z)
                    && p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
                    && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z;
                uvStable &= v.Uv == first.Vertices[i].Uv;
                float height = p.Y - ground.Sample(p);
                cohortMaxHeight = Math.Max(cohortMaxHeight, height);
                cohortMaxNormalError = Math.Max(cohortMaxNormalError, Math.Abs(v.Normal.LengthSquared() - 1));
                if (height <= .003f) continue;
                visible++;
                if (!RetainedVertex(i)) freshVisible++;
                else if (i < ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount) retainedLobesVisible++;
                else retainedStrandsVisible++;
            }
            RequireCohort(finiteBounds, "finite unchanged bounds at " + time);
            RequireCohort(uvStable && mesh.Indices.SequenceEqual(first.Indices), "fixed UV/topology at " + time);
            if (time == 0) RequireCohort(visible == 0, "initial clock has no earlier cohort");
            if (time == 7.499f)
            {
                cohortBeforeWrap = mesh;
                RequireCohort(freshVisible == 0 && retainedLobesVisible > 0 && retainedStrandsVisible > 0,
                    "only retained lobes/strands remain at the phase seam");
            }
            if (time == 7.501f)
            {
                var before = cohortBeforeWrap ?? throw new InvalidOperationException("FOAM_COHORT_CHECK: missing preceding seam sample");
                for (int i = 0; i < mesh.Vertices.Length; i++)
                    if (RetainedVertex(i)) cohortWrapStep = Math.Max(cohortWrapStep,
                        Vector3.Distance(before.Vertices[i].Position, mesh.Vertices[i].Position));
                cohortWrapVisibleLobes = retainedLobesVisible;
                cohortWrapVisibleStrands = retainedStrandsVisible;
                RequireCohort(freshVisible == 0 && retainedLobesVisible > 0 && retainedStrandsVisible > 0 && cohortWrapStep < .025,
                    "retained geometry continues across 7.499-7.501 while the unchanged fresh front is hidden");
            }
            if (time == 9.2f) RequireCohort(retainedLobesVisible == 0 && retainedStrandsVisible == 0,
                "old remnants have disappeared before any next generation reuses their vertices");
        }
        RequireCohort(cohortMaxHeight <= .14 && cohortMaxNormalError < 2e-5,
            "unchanged maximum height and unit-normal limits");
        RequireCohort(ShoreFoamClumpRecipe.CohortMaximumAgeSeconds < SurfPacketRecipe.PeriodSeconds,
            "one fixed generation expires before its next birth");
        // Preserve v13's five clocks/sixteen checks above. Inspect real retained
        // birth identities at recycle, rather than requiring already reborn foam
        // to stay hidden across the entire 12.55-12.69s birth window.
        int cohortExtendedChecks = 0, cohortSecondWrapVisibleLobes = 0, cohortSecondWrapVisibleStrands = 0;
        double cohortExtendedMaxHeight = double.NegativeInfinity, cohortExtendedMaxNormalError = 0;
        double cohortSecondWrapStep = 0, cohortReuseMaxHeight = double.NegativeInfinity;
        float[] cohortExtendedTimes = [12.549f, 12.551f, 12.60f, 12.69f, 12.691f, 12.70f, 14.999f, 15.001f];
        ForwardMesh? cohortBeforeSecondWrap = null;
        void RequireExtended(bool value, string contract)
        { cohortExtendedChecks++; if (!value) throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: " + contract); }
        bool FiniteBounds(ForwardVertex vertex)
        {
            var p = vertex.Position; var n = vertex.Normal; var bounds = ShoreFoamClumpRecipe.Bounds;
            return float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
                && float.IsFinite(n.X) && float.IsFinite(n.Y) && float.IsFinite(n.Z)
                && p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
                && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z;
        }
        foreach (float time in cohortExtendedTimes)
        {
            var mesh = ShoreFoamClumpRecipe.CreateMesh(time, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
            mesh.Validate();
            bool valid = true, uvStable = true;
            int freshVisible = 0, retainedLobesVisible = 0, retainedStrandsVisible = 0;
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i];
                double height = v.Position.Y - ground.Sample(v.Position);
                double normalError = Math.Abs(v.Normal.LengthSquared() - 1);
                cohortExtendedMaxHeight = Math.Max(cohortExtendedMaxHeight, height);
                cohortExtendedMaxNormalError = Math.Max(cohortExtendedMaxNormalError, normalError);
                valid &= FiniteBounds(v) && height <= .14 && normalError < 2e-5;
                uvStable &= v.Uv == first.Vertices[i].Uv;
                if (height <= .003f) continue;
                if (!RetainedVertex(i)) freshVisible++;
                else if (i < ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount) retainedLobesVisible++;
                else retainedStrandsVisible++;
            }
            RequireExtended(valid, "finite original Bounds/height/normal limits at " + time);
            RequireExtended(uvStable && mesh.Indices.SequenceEqual(first.Indices), "fixed UV/topology at " + time);
            if (time == 14.999f)
            {
                cohortBeforeSecondWrap = mesh;
                RequireExtended(freshVisible == 0 && retainedLobesVisible > 0 && retainedStrandsVisible > 0,
                    "second generation survives before the second global phase seam");
            }
            if (time == 15.001f)
            {
                var before = cohortBeforeSecondWrap ?? throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: missing second seam sample");
                for (int i = 0; i < mesh.Vertices.Length; i++)
                    if (RetainedVertex(i)) cohortSecondWrapStep = Math.Max(cohortSecondWrapStep,
                        Vector3.Distance(before.Vertices[i].Position, mesh.Vertices[i].Position));
                cohortSecondWrapVisibleLobes = retainedLobesVisible;
                cohortSecondWrapVisibleStrands = retainedStrandsVisible;
                RequireExtended(freshVisible == 0 && retainedLobesVisible > 0 && retainedStrandsVisible > 0 && cohortSecondWrapStep < .025,
                    "second retained generation continues across 14.999-15.001 with the fresh front hidden");
            }
        }
        var cohortRanges = ActualCohortRanges();
        RequireExtended(cohortRanges.Count == ShoreFoamClumpRecipe.LobeCount / 2 + ShoreFoamClumpRecipe.StrandCount
            && cohortRanges.All(r => float.IsFinite(r.Epoch) && r.Epoch > 0 && r.Epoch < SurfPacketRecipe.PeriodSeconds
                && float.IsFinite(r.Born) && r.Born >= r.Epoch && r.Born < SurfPacketRecipe.PeriodSeconds
                && RetainedVertex(r.Start) && RetainedVertex(r.Start + r.Count - 1)),
            "actual generation epoch and branch birth cover every retained lobe and strand identity");
        var cohortEpochGroups = cohortRanges.GroupBy(r => r.Epoch).OrderBy(g => g.Key).ToArray();
        int cohortReuseSampledClocks = 0;
        foreach (var group in cohortEpochGroups)
        {
            float nextBirth = group.Key + SurfPacketRecipe.PeriodSeconds;
            var before = ShoreFoamClumpRecipe.CreateMesh(nextBirth - .001f, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
            var after = ShoreFoamClumpRecipe.CreateMesh(nextBirth + .001f, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
            before.Validate(); after.Validate(); cohortReuseSampledClocks += 2;
            bool hidden = true, stable = true;
            foreach (var range in group)
                for (int i = range.Start; i < range.Start + range.Count; i++)
                {
                    var a = before.Vertices[i]; var b = after.Vertices[i];
                    double heightA = a.Position.Y - ground.Sample(a.Position), heightB = b.Position.Y - ground.Sample(b.Position);
                    cohortReuseMaxHeight = Math.Max(cohortReuseMaxHeight, Math.Max(heightA, heightB));
                    hidden &= FiniteBounds(a) && FiniteBounds(b) && heightA <= 0 && heightB <= 0
                        && Math.Abs(a.Normal.LengthSquared() - 1) < 2e-5 && Math.Abs(b.Normal.LengthSquared() - 1) < 2e-5;
                    stable &= a.Uv == first.Vertices[i].Uv && b.Uv == first.Vertices[i].Uv;
                }
            RequireExtended(hidden, "actual target IDs are underground before/after their reuse at " + nextBirth);
            RequireExtended(stable && before.Indices.SequenceEqual(first.Indices) && after.Indices.SequenceEqual(first.Indices),
                "retirement/reuse preserves the target vertex UV and full topology at " + nextBirth);
        }
        generationMs.Sort();
        return new("FoamShapeChecks", new Dictionary<string, double>
        {
            ["checks"] = checks, ["sampledClocks"] = times.Length,
            ["cohortChecks"] = cohortChecks, ["cohortSampledClocks"] = cohortTimes.Length,
            ["cohortMaximumAgeSeconds"] = ShoreFoamClumpRecipe.CohortMaximumAgeSeconds,
            ["cohortMaximumHeightAboveGroundMetres"] = cohortMaxHeight,
            ["cohortMaximumNormalLengthSquaredError"] = cohortMaxNormalError,
            ["cohortPhaseSeamVertexStepMetres"] = cohortWrapStep,
            ["cohortPhaseSeamVisibleLobeVertices"] = cohortWrapVisibleLobes,
            ["cohortPhaseSeamVisibleStrandVertices"] = cohortWrapVisibleStrands,
            ["cohortExtendedChecks"] = cohortExtendedChecks,
            ["cohortExtendedSampledClocks"] = cohortExtendedTimes.Length,
            ["cohortTotalChecks"] = cohortChecks + cohortExtendedChecks,
            ["cohortExtendedMaximumHeightAboveGroundMetres"] = cohortExtendedMaxHeight,
            ["cohortExtendedMaximumNormalLengthSquaredError"] = cohortExtendedMaxNormalError,
            ["cohortSecondPhaseSeamVertexStepMetres"] = cohortSecondWrapStep,
            ["cohortSecondPhaseSeamVisibleLobeVertices"] = cohortSecondWrapVisibleLobes,
            ["cohortSecondPhaseSeamVisibleStrandVertices"] = cohortSecondWrapVisibleStrands,
            ["cohortReuseSampledClocks"] = cohortReuseSampledClocks,
            ["cohortReuseDistinctEpochGroups"] = cohortEpochGroups.Length,
            ["cohortReuseTargetElements"] = cohortRanges.Count,
            ["cohortReuseMaximumHeightAboveGroundMetres"] = cohortReuseMaxHeight,
            ["cohortReuseFirstEpochSeconds"] = cohortEpochGroups[0].Key + SurfPacketRecipe.PeriodSeconds,
            ["cohortReuseLastEpochSeconds"] = cohortEpochGroups[^1].Key + SurfPacketRecipe.PeriodSeconds,
            ["cohortNextLobeFirstBirthSeconds"] = cohortRanges.Where(r => r.Start < ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount).Min(r => r.Born) + SurfPacketRecipe.PeriodSeconds,
            ["cohortNextLobeLastBirthSeconds"] = cohortRanges.Where(r => r.Start < ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount).Max(r => r.Born) + SurfPacketRecipe.PeriodSeconds,
            ["cohortNextStrandFirstBirthSeconds"] = cohortRanges.Where(r => r.Start >= ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount).Min(r => r.Born) + SurfPacketRecipe.PeriodSeconds,
            ["cohortNextStrandLastBirthSeconds"] = cohortRanges.Where(r => r.Start >= ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount).Max(r => r.Born) + SurfPacketRecipe.PeriodSeconds,
            ["cohortMaximumBranchBirthDelaySeconds"] = cohortRanges.Max(r => r.Born - r.Epoch),
            ["vertices"] = first.Vertices.Length, ["indices"] = first.Indices.Length,
            ["lobes"] = ShoreFoamClumpRecipe.LobeCount, ["strands"] = ShoreFoamClumpRecipe.StrandCount,
            ["peakVisibleLobes"] = lobeVisiblePeak, ["maximumVisibleLobeSpanMetres"] = maximumVisibleLobeSpan,
            ["maximumVisibleLobeBodyThicknessMetres"] = maximumVisibleLobeBodyThickness,
            ["waterGridVertices"] = grid.VertexCount, ["waterGridIndices"] = 6L * (grid.Width - 1) * (grid.Height - 1),
            ["maximumGridUvInverseError"] = maxGridUvError, ["maximumGridWorldInverseErrorMetres"] = maxGridWorldError,
            ["maximumNearCellErrorMetres"] = maxNearCellError,
            ["payloadBytes"] = first.Vertices.Length * 32 + first.Indices.Length * 4,
            ["maximumHeightAboveGroundMetres"] = maxHeight, ["maximumVisibleGroundMetres"] = maxGround,
            ["maximumNormalLengthSquaredError"] = maxNormalError, ["maximum1msVertexStepMetres"] = maxStep,
            ["peakVisibleVertices"] = visiblePeak, ["meshGenerationMedianMilliseconds"] = generationMs[generationMs.Count / 2],
            ["peakVisibleStrandVertices"] = strandVisiblePeak, ["peakVisibleSideBranches"] = branchVisiblePeak,
            ["qualityWindowWidthMetres"] = ShoreFoamClumpRecipe.QualityWidth,
            ["developedProjectedShellAreaSquareMetres"] = developedProjectedArea,
            ["developedProjectedOverlapAreaSquareMetres"] = developedOverlapArea,
            ["developedProjectedContactPairs"] = developedContactPairs,
            ["developedCrossClusterContactPairs"] = developedCrossClusterPairs,
            ["developedPeakHeightStdDevMetres"] = developedPeakHeightStdDev,
            ["developedPeakHeightRangeMetres"] = developedPeakHeightRange,
            ["developedMultiDepthClusters"] = developedMultiDepthClusters,
            ["developedMeanClusterDepthMetres"] = developedMeanClusterDepth
        }, new Dictionary<string, string>
        {
            ["scope"] = "Actual C# mesh/ground. Historical Legacy lifecycle keeps its 79 checks/14 clocks, hidden phase seam and original numeric limits. V13's Cohort 16 checks/5 clocks remain separate. Additional clocks cover the ID reuse window and second global phase seam. The CPU-only fixture reflects actual immutable lobe/pocket Birth identities: a strand ID's recycle epoch is its pocket Birth, while the branch's born clock includes its actual private Random-derived delay. Each distinct epoch+period +/-1ms checks only that group's retired/reused IDs underground; early reborn foam may grow while later groups await reuse. Fixed UV/topology/Bounds/height/normal limits remain. Fresh hidden vertices keep the Legacy phase path. Real projected triangles at 25mm raster pitch measure Legacy visible shell area, overlapping lobes and cluster depth. These are projected shell contacts, not exact solid intersections or GPU water contact. Actual author REST map/inverse at all retained grid UVs; finite 3cm author-wash seat is an estimate. CPU only, not GPU/Shader evaluator, transported material alignment, optical or all-frame quality proof.",
            ["motion"] = "Authored same-packet closed geometry; Deformation uses the previous successful fixed-topology vertex stream. Legacy explicitly rejects appearance History for the foam identity. This CPU check does not certify GPU Motion or water contact."
        });
    }

    private readonly record struct CohortRange(float Epoch, float Born, int Start, int Count);
    private static List<CohortRange> ActualCohortRanges()
    {
        // Fixture-only reflection reads the actual author schedule. It does not
        // mirror Random/phase math or add an engine/shipping introspection path.
        const System.Reflection.BindingFlags fieldFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        const System.Reflection.BindingFlags propertyFlags = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        Array ReadArray(string name) => typeof(ShoreFoamClumpRecipe).GetField(name, fieldFlags)?.GetValue(null) as Array
            ?? throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: missing actual " + name + " schedule");
        T ReadProperty<T>(object value, string name) => value.GetType().GetProperty(name, propertyFlags)?.GetValue(value) is T result
            ? result : throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: missing actual " + name + " identity");
        var actualRandom = typeof(ShoreFoamClumpRecipe).GetMethod("Random", fieldFlags, [typeof(int), typeof(int)])
            ?? throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: missing actual branch Random");
        var lobes = ReadArray("Lobes"); var pockets = ReadArray("StrandPockets");
        if (lobes.Length != ShoreFoamClumpRecipe.LobeCount || pockets.Length * 3 != ShoreFoamClumpRecipe.StrandCount)
            throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: actual schedule counts differ");
        var result = new List<CohortRange>();
        for (int i = 0; i < lobes.Length; i++)
        {
            var lobe = lobes.GetValue(i) ?? throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: null lobe");
            if (ReadProperty<bool>(lobe, "Residue"))
            {
                float birth = ReadProperty<float>(lobe, "Birth");
                result.Add(new(birth, birth, i * ShoreFoamClumpRecipe.LobeVertexCount, ShoreFoamClumpRecipe.LobeVertexCount));
            }
        }
        for (int strand = 0; strand < ShoreFoamClumpRecipe.StrandCount; strand++)
        {
            var pocket = pockets.GetValue(strand / 3) ?? throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: null pocket");
            float epoch = ReadProperty<float>(pocket, "Birth");
            float seed = actualRandom.Invoke(null, [strand, 51]) is float value ? value
                : throw new InvalidOperationException("FOAM_COHORT_EXTENDED_CHECK: invalid actual branch Random");
            float birth = epoch + (strand % 3 == 0 ? 0 : .12f + .15f * seed);
            result.Add(new(epoch, birth, ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount
                + strand * ShoreFoamClumpRecipe.StrandVertexCount, ShoreFoamClumpRecipe.StrandVertexCount));
        }
        return result;
    }

    private readonly record struct Footprint(double Area, double OverlapArea, int ContactPairs, int CrossClusterContactPairs,
        int MultiDepthClusters, double MeanClusterDepth);
    private static Footprint VisibleShellFootprint(ForwardMesh mesh, WorldTerrainHeight ground)
    {
        // Rasterize actual upper shell triangles; a bounding box alone would count
        // the empty corners between staggered bubbles as a solid white plate.
        const float pitch = .025f, heightThreshold = .015f;
        int count = ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount;
        var heights = new float[count];
        for (int i = 0; i < count; i++)
            heights[i] = mesh.Vertices[i].Position.Y - ground.Sample(mesh.Vertices[i].Position);
        var cells = new Dictionary<(int X, int Z), HashSet<int>>();
        int indexCount = ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeIndexCount;
        for (int i = 0; i < indexCount; i += 3)
        {
            int ia = (int)mesh.Indices[i], ib = (int)mesh.Indices[i + 1], ic = (int)mesh.Indices[i + 2];
            if (MathF.Max(heights[ia], MathF.Max(heights[ib], heights[ic])) <= heightThreshold) continue;
            var a = mesh.Vertices[ia].Position; var b = mesh.Vertices[ib].Position; var c = mesh.Vertices[ic].Position;
            float determinant = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (MathF.Abs(determinant) < 1e-12f) continue;
            int x0 = (int)MathF.Ceiling(MathF.Min(a.X, MathF.Min(b.X, c.X)) / pitch - .5f);
            int x1 = (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) / pitch - .5f);
            int z0 = (int)MathF.Ceiling(MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) / pitch - .5f);
            int z1 = (int)MathF.Floor(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) / pitch - .5f);
            int lobe = ia / ShoreFoamClumpRecipe.LobeVertexCount;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = (x + .5f) * pitch, pz = (z + .5f) * pitch;
                    float wa = ((b.Z - c.Z) * (px - c.X) + (c.X - b.X) * (pz - c.Z)) / determinant;
                    float wb = ((c.Z - a.Z) * (px - c.X) + (a.X - c.X) * (pz - c.Z)) / determinant;
                    float wc = 1 - wa - wb;
                    if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f
                        || wa * heights[ia] + wb * heights[ib] + wc * heights[ic] <= heightThreshold) continue;
                    if (!cells.TryGetValue((x, z), out var occupants)) cells.Add((x, z), occupants = []);
                    occupants.Add(lobe);
                }
        }
        var contacts = new HashSet<(int A, int B)>();
        var depthMin = Enumerable.Repeat(float.PositiveInfinity, ShoreFoamClumpRecipe.ClusterCount).ToArray();
        var depthMax = Enumerable.Repeat(float.NegativeInfinity, ShoreFoamClumpRecipe.ClusterCount).ToArray();
        var members = Enumerable.Range(0, ShoreFoamClumpRecipe.ClusterCount).Select(_ => new HashSet<int>()).ToArray();
        int overlapCells = 0;
        foreach (var (coordinate, occupants) in cells)
        {
            if (occupants.Count > 1) overlapCells++;
            foreach (int lobe in occupants)
            {
                int cluster = lobe / ShoreFoamClumpRecipe.LobesPerCluster;
                depthMin[cluster] = MathF.Min(depthMin[cluster], coordinate.Z * pitch);
                depthMax[cluster] = MathF.Max(depthMax[cluster], (coordinate.Z + 1) * pitch);
                members[cluster].Add(lobe);
                foreach (int other in occupants)
                    if (lobe < other) contacts.Add((lobe, other));
            }
        }
        int multiDepth = 0, visibleClusters = 0; double depthSum = 0;
        for (int i = 0; i < members.Length; i++)
        {
            if (members[i].Count == 0) continue;
            visibleClusters++; float depth = depthMax[i] - depthMin[i]; depthSum += depth;
            if (members[i].Count >= 4 && depth >= .20f) multiDepth++;
        }
        int crossClusterContacts = contacts.Count(pair => pair.A / ShoreFoamClumpRecipe.LobesPerCluster
            != pair.B / ShoreFoamClumpRecipe.LobesPerCluster);
        return new(cells.Count * pitch * pitch, overlapCells * pitch * pitch, contacts.Count, crossClusterContacts,
            multiDepth, visibleClusters == 0 ? 0 : depthSum / visibleClusters);
    }
}

/// <summary>V19's authored network only. Historical Legacy/Cohort receipts are not counted here.</summary>
/// <summary>New carrier drainage checks; does not rerun or add the historical suites.</summary>
public sealed class TidalCoveFoamCarrierChecksModule : IRenderLiveModule, IRenderLiveSourceInspection
{
    private readonly string identity;
    public TidalCoveFoamCarrierChecksModule(string identity) => this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
    public string SceneId => "world";
    public RenderSceneFrame Frame(float elapsed) => throw new NotSupportedException("CPU Inspect only.");
    public RenderColor Compose(RenderAuthoringComposer composer) => throw new NotSupportedException("CPU Inspect only.");
    public RenderLiveSourceInspection InspectSource()
    {
        var ground = new TidalCoveScene(identity, view: TidalCoveView.CoastSun).Ground;
        ForwardMesh Mesh(float clock) => ShoreFoamClumpRecipe.CreateMesh(clock, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
        var first = Mesh(0); int checks = 0;
        void Require(bool condition, string description)
        { checks++; if (!condition) throw new InvalidOperationException("FOAM_CARRIER_CHECK: " + description); }
        Require(first.Vertices.Length == 19424 && first.Indices.Length == 113040 && first.FixedTopologyMotion,
            "original fixed payload and deformation correspondence");
        var formerAtlas = CoastalFoamDetail.Create(128, 731).Texture;
        var atlas = CoastalFoamDetail.Create(128, 731, irregular:true).Texture;
        bool grainUnchanged = true, drainageChanged = false;
        for (int level = 0; level < atlas.MipCount; level++)
        {
            var before = formerAtlas.CopyMip(level); var after = atlas.CopyMip(level);
            for (int i = 0; i < after.Length; i += 4)
            {
                grainUnchanged &= before[i + 1] == after[i + 1] && before[i + 3] == after[i + 3];
                drainageChanged |= before[i] != after[i] || before[i + 2] != after[i + 2];
            }
        }
        Require(atlas.LogicalBytes == formerAtlas.LogicalBytes && atlas.MipCount == formerAtlas.MipCount,
            "original owned atlas capacity and mip layout");
        Require(grainUnchanged, "fine G grain and A porous cap unchanged in every actual area mip");
        Require(drainageChanged, "actual R drainage and B opening payload changed");
        Require(atlas.ContentSha256 == CoastalFoamDetail.Create(128, 731, irregular:true).Texture.ContentSha256,
            "same static opening identities reproduce the complete mip payload");
        var holeMip = atlas.CopyMip(4); var bridgeMip = atlas.CopyMip(6);
        double Range(byte[] pixels, int channel)
        {
            var values = Enumerable.Range(0, pixels.Length / 4).Select(i => pixels[4 * i + channel]);
            return (values.Max() - values.Min()) / 255.0;
        }
        double holeRange = Range(holeMip, 2), bridgeRange = Range(bridgeMip, 0);
        Require(holeRange > .1 && bridgeRange > .03,
            "openings and drainage retain contrast at the actual fixed Geometry mips");
        int mapped = 0; bool mapValid = true;
        for (int lobe = 0; lobe < ShoreFoamClumpRecipe.LobeCount; lobe++)
        {
            if (lobe % ShoreFoamClumpRecipe.LobesPerCluster < 4) continue;
            var carrier = ShoreFoamClumpRecipe.CohortNetworkPadCarrier(lobe); mapped++;
            mapValid &= carrier.Strand >= 0 && carrier.Strand < 36 && carrier.U > 0 && carrier.U < 1;
        }
        Require(mapped == 128 && mapValid, "all retained identities have a fixed existing carrier");
        float[] clocks = [0, 6.6f, 7.8f, 15.3f, 9.2f];
        double maximumHeight = double.NegativeInfinity, normalError = 0, maximumAboveCarrier = double.NegativeInfinity;
        int supportedMarkers = 0, developedMarkers = 0, drainageMarkers = 0, secondDrainageMarkers = 0;
        int developedVisibleBranches = 0, developedDegreeKinds = 0;
        double developedLengthRatio = 0, developedWidthRatio = 0, developedRingSpacingRatio = 0;
        var meshTimes = new List<double>();
        foreach (float clock in clocks)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew(); var mesh = Mesh(clock); timer.Stop(); meshTimes.Add(timer.Elapsed.TotalMilliseconds);
            mesh.Validate(); bool finite = true, stable = mesh.Indices.SequenceEqual(first.Indices);
            int visible = 0, retainedVisible = 0;
            for (int vertex = 0; vertex < mesh.Vertices.Length; vertex++)
            {
                var v = mesh.Vertices[vertex]; var p = v.Position; var bounds = ShoreFoamClumpRecipe.Bounds;
                double height = p.Y - ground.Sample(p), error = Math.Abs(v.Normal.LengthSquared() - 1);
                maximumHeight = Math.Max(maximumHeight, height); normalError = Math.Max(normalError, error);
                finite &= float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
                    && float.IsFinite(v.Normal.X) && float.IsFinite(v.Normal.Y) && float.IsFinite(v.Normal.Z)
                    && p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
                    && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z
                    && height <= .14 && error < 2e-5;
                stable &= v.Uv == first.Vertices[vertex].Uv;
                if (height <= .003) continue;
                visible++;
                if (vertex >= ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount
                    || vertex / ShoreFoamClumpRecipe.LobeVertexCount % ShoreFoamClumpRecipe.LobesPerCluster >= 4) retainedVisible++;
            }
            Require(finite, "finite original Bounds/height/normal limits at " + clock);
            Require(stable && mesh.FixedTopologyMotion, "time-fixed new local UV and existing topology/Motion at " + clock);
            if (clock == 0) Require(visible == 0, "initial clock has no pre-existing geometry");
            if (clock == 9.2f) Require(retainedVisible == 0, "carrier and retained identities retire before reuse");
            if (clock is not (6.6f or 7.8f or 15.3f)) continue;
            bool supported = true; int markerCount = 0, unsupportedMarkers = 0, missingProjections = 0;
            double clockMaximumGap = double.NegativeInfinity;
            var firstUnsupported = new List<string>();
            // Only the cap and two longitudinal upper-shoulder markers are
            // checked. Real triangles bound the parent height; an AABB is not a
            // solid. Thin lateral fringe vertices are not claimed to be welded.
            int[] markerOffsets = [0, 1, 1 + ShoreFoamClumpRecipe.LobeSides / 2];
            for (int lobe = 0; lobe < ShoreFoamClumpRecipe.LobeCount; lobe++)
            {
                if (lobe % ShoreFoamClumpRecipe.LobesPerCluster < 4) continue;
                var carrier = ShoreFoamClumpRecipe.CohortNetworkPadCarrier(lobe);
                foreach (int offset in markerOffsets)
                {
                    var p = mesh.Vertices[lobe * ShoreFoamClumpRecipe.LobeVertexCount + offset].Position;
                    if (p.Y - ground.Sample(p) <= .003) continue;
                    markerCount++; var projection = CarrierProjection(mesh, carrier.Strand, p);
                    double difference = p.Y - projection.Upper;
                    maximumAboveCarrier = Math.Max(maximumAboveCarrier, difference);
                    clockMaximumGap = Math.Max(clockMaximumGap, difference);
                    bool markerSupported = projection.Triangles > 0 && double.IsFinite(projection.Upper)
                        && difference <= .002 && projection.Upper - ground.Sample(p) > .003;
                    supported &= markerSupported;
                    if (!markerSupported)
                    {
                        unsupportedMarkers++; if (projection.Triangles == 0) missingProjections++;
                        if (firstUnsupported.Count < 8) firstUnsupported.Add("lobe=" + lobe + ",offset=" + offset
                            + ",strand=" + carrier.Strand + ",u=" + carrier.U.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                            + ",gap=" + difference.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                            + ",triangles=" + projection.Triangles);
                    }
                }
            }
            Require(supported, "visible retained cap/shoulders stay below actual projected carrier upper triangles at " + clock
                + "; visible=" + markerCount + "; unsupported=" + unsupportedMarkers + "; missingProjection=" + missingProjections
                + "; maximumGap=" + clockMaximumGap.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "; first=[" + string.Join("; ", firstUnsupported) + "]");
            if (clock == 6.6f)
            {
                developedMarkers = markerCount; Require(markerCount > 0, "developed carrier fixture is not vacuous");
                // Read the produced mesh, not its authoring grammar/seed values.
                // These gates distinguish a fixed payload with different arm
                // counts, extents and sample spacing from twelve copies of a Y;
                // they do not measure realism or visible screen-space quality.
                var degrees = new int[ShoreFoamClumpRecipe.StrandCount / 3];
                var lengths = new List<double>(); var widths = new List<double>();
                double shortestStep = double.PositiveInfinity, longestStep = 0;
                int strandFirst = ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount;
                for (int strand = 0; strand < ShoreFoamClumpRecipe.StrandCount; strand++)
                {
                    int start = strandFirst + strand * ShoreFoamClumpRecipe.StrandVertexCount;
                    bool exposed = false; double widest = 0;
                    double shortestArmStep = double.PositiveInfinity, longestArmStep = 0;
                    Vector2 previous = default;
                    for (int ring = 0; ring < ShoreFoamClumpRecipe.StrandRings; ring++)
                    {
                        int ringStart = start + 1 + ring * ShoreFoamClumpRecipe.StrandSides;
                        var a = mesh.Vertices[ringStart].Position;
                        var b = mesh.Vertices[ringStart + ShoreFoamClumpRecipe.StrandSides / 2].Position;
                        var center = new Vector2((a.X + b.X) * .5f, (a.Z + b.Z) * .5f);
                        widest = Math.Max(widest, Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z)));
                        for (int side = 0; side < ShoreFoamClumpRecipe.StrandSides; side++)
                        {
                            var p = mesh.Vertices[ringStart + side].Position;
                            exposed |= p.Y - ground.Sample(p) > .003f;
                        }
                        if (ring > 0)
                        {
                            double step = Vector2.Distance(center, previous);
                            if (step > 1e-6) { shortestArmStep = Math.Min(shortestArmStep, step); longestArmStep = Math.Max(longestArmStep, step); }
                        }
                        previous = center;
                    }
                    if (!exposed) continue;
                    degrees[strand / 3]++; developedVisibleBranches++;
                    shortestStep = Math.Min(shortestStep, shortestArmStep); longestStep = Math.Max(longestStep, longestArmStep);
                    var begin = mesh.Vertices[start].Position;
                    var end = mesh.Vertices[start + ShoreFoamClumpRecipe.StrandVertexCount - 1].Position;
                    lengths.Add(Vector2.Distance(new(begin.X, begin.Z), new(end.X, end.Z)));
                    widths.Add(widest);
                }
                developedDegreeKinds = degrees.Where(d => d > 0).Distinct().Count();
                developedLengthRatio = lengths.Count > 0 ? lengths.Max() / lengths.Min() : 0;
                developedWidthRatio = widths.Count > 0 ? widths.Max() / widths.Min() : 0;
                developedRingSpacingRatio = longestStep / shortestStep;
                Require(developedDegreeKinds >= 2 && developedVisibleBranches > 0,
                    "developed mesh contains different visible arm counts per original pocket");
                Require(double.IsFinite(developedLengthRatio) && developedLengthRatio > 1.5,
                    "actual developed arms have unequal extents");
                Require(double.IsFinite(developedWidthRatio) && developedWidthRatio > 1.5,
                    "actual developed arms have unequal local widths");
                Require(double.IsFinite(developedRingSpacingRatio) && developedRingSpacingRatio > 1.35,
                    "fixed carrier rings are not all evenly spaced in produced geometry");
            }
            else if (clock == 7.8f) drainageMarkers = markerCount;
            else secondDrainageMarkers = markerCount;
            supportedMarkers += markerCount;
        }
        meshTimes.Sort();
        return new("FoamCarrierChecks", new Dictionary<string, double>
        {
            ["checks"] = checks, ["sampledClocks"] = clocks.Length, ["mappedRetainedShells"] = mapped,
            ["vertices"] = first.Vertices.Length, ["indices"] = first.Indices.Length,
            ["payloadBytes"] = first.Vertices.Length * 32 + first.Indices.Length * 4,
            ["maximumHeightAboveGroundMetres"] = maximumHeight, ["maximumNormalLengthSquaredError"] = normalError,
            ["verifiedVisibleCarrierMarkers"] = supportedMarkers, ["developedCarrierMarkers"] = developedMarkers,
            ["drainageCarrierMarkers"] = drainageMarkers, ["secondDrainageCarrierMarkers"] = secondDrainageMarkers,
            ["maximumMarkerHeightAboveCarrierMetres"] = maximumAboveCarrier,
            ["developedVisibleBranches"] = developedVisibleBranches, ["developedVisibleArmCountKinds"] = developedDegreeKinds,
            ["developedArmExtentRatio"] = developedLengthRatio, ["developedArmWidthRatio"] = developedWidthRatio,
            ["developedCarrierRingSpacingRatio"] = developedRingSpacingRatio,
            ["atlasLogicalBytes"] = atlas.LogicalBytes, ["atlasMipCount"] = atlas.MipCount,
            ["geometryHoleMipRange"] = holeRange, ["geometryDrainageMipRange"] = bridgeRange,
            ["markerProjectionBarycentricTolerance"] = 1e-5, ["markerUpperHeightToleranceMetres"] = .002,
            ["meshGenerationMedianMilliseconds"] = meshTimes[meshTimes.Count / 2]
        }, new Dictionary<string, string>
        {
            ["atlasSha256"] = atlas.ContentSha256,
            ["formerGeometryHoleMipRgbaBase64"] = Convert.ToBase64String(formerAtlas.CopyMip(4)),
            ["geometryHoleMipRgbaBase64"] = Convert.ToBase64String(holeMip),
            ["formerGeometryDrainageMipRgbaBase64"] = Convert.ToBase64String(formerAtlas.CopyMip(6)),
            ["geometryDrainageMipRgbaBase64"] = Convert.ToBase64String(bridgeMip),
            ["scope"] = "New retained carrier geometry only; historical Legacy79/Cohort99 and V19 Network34 are not rerun or added. Five clocks check original payload/Bounds/height/normal limits, time-fixed newly selected UVs, initial empty and retirement. Three clocks inspect only visible cap/two longitudinal upper-shoulder markers of all 128 retained shells: their XZ points must lie in actual carrier triangle projections and no more than 2mm above projected upper height. A live cap has at most 1mm relief; original own birth/retirement lowers it, separate from width drain. Four added developed-mesh checks distinguish unequal visible arm counts, extents, local widths and fixed ring spacing; these are allocation/diversity checks, not similarity metrics for real foam. Cohort-only topology slots and original pocket recycle epochs remain; branch delay is bounded by .40s and maximum age by 3.6s. Legacy arithmetic remains separate. This is a finite marker support contract, not a solid union, complete lateral-fringe weld, optical coverage, GPU water contact or reference-quality certification. The 3cm author-wash seat and actual Raster partial submersion remain."
        });
    }
    private static (double Upper, int Triangles) CarrierProjection(ForwardMesh mesh, int strand, Vector3 point)
    {
        double upper = double.NegativeInfinity; int triangles = 0;
        int first = ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeIndexCount
            + strand * ShoreFoamClumpRecipe.StrandIndexCount;
        int end = first + ShoreFoamClumpRecipe.StrandIndexCount;
        for (int index = first; index < end; index += 3)
        {
            var a = mesh.Vertices[(int)mesh.Indices[index]].Position;
            var b = mesh.Vertices[(int)mesh.Indices[index + 1]].Position;
            var c = mesh.Vertices[(int)mesh.Indices[index + 2]].Position;
            double determinant = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Math.Abs(determinant) < 1e-12) continue;
            double wa = ((b.Z - c.Z) * (point.X - c.X) + (c.X - b.X) * (point.Z - c.Z)) / determinant;
            double wb = ((c.Z - a.Z) * (point.X - c.X) + (a.X - c.X) * (point.Z - c.Z)) / determinant;
            double wc = 1 - wa - wb;
            if (wa < -1e-5 || wb < -1e-5 || wc < -1e-5) continue;
            triangles++; upper = Math.Max(upper, wa * a.Y + wb * b.Y + wc * c.Y);
        }
        return (upper, triangles);
    }
}

public sealed class TidalCoveFoamNetworkChecksModule : IRenderLiveModule, IRenderLiveSourceInspection
{
    private static readonly (int X, int Z)[] Neighbours = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private readonly string identity;
    public TidalCoveFoamNetworkChecksModule(string identity) => this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
    public string SceneId => "world";
    public RenderSceneFrame Frame(float elapsed) => throw new NotSupportedException("CPU Inspect only.");
    public RenderColor Compose(RenderAuthoringComposer composer) => throw new NotSupportedException("CPU Inspect only.");
    public RenderLiveSourceInspection InspectSource()
    {
        var ground = new TidalCoveScene(identity, view: TidalCoveView.CoastSun).Ground;
        ForwardMesh Mesh(float time) => ShoreFoamClumpRecipe.CreateMesh(time, ground, ShoreFoamClumpRecipe.Lifecycle.Cohort);
        var first = Mesh(0); int checks = 0;
        void Require(bool value, string contract)
        { checks++; if (!value) throw new InvalidOperationException("FOAM_NETWORK_CHECK: " + contract); }
        bool Retained(int vertex) => vertex >= ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount
            || vertex / ShoreFoamClumpRecipe.LobeVertexCount % ShoreFoamClumpRecipe.LobesPerCluster >= 4;
        Require(first.Vertices.Length == 19424 && first.Indices.Length == 113040 && first.FixedTopologyMotion,
            "fixed existing mesh capacity and deformation correspondence");
        var edges = new Dictionary<(uint, uint), (int Count, int Direction)>();
        for (int i = 0; i < first.Indices.Length; i += 3)
            for (int j = 0; j < 3; j++)
            {
                uint a = first.Indices[i + j], b = first.Indices[i + (j + 1) % 3];
                var key = (Math.Min(a, b), Math.Max(a, b)); edges.TryGetValue(key, out var edge);
                edges[key] = (edge.Count + 1, edge.Direction + (a < b ? 1 : -1));
            }
        Require(edges.Values.All(e => e.Count == 2 && e.Direction == 0), "same closed opposite-winding topology");
        float[] clocks = [0, 6, 6.6f, 7.499f, 7.501f, 9.2f, 14.999f, 15.001f];
        double maxHeight = double.NegativeInfinity, normalError = 0, seamStep = 0;
        double developedArea = 0, developedDepth = 0, developedOverlap = 0, remainingArea = 0;
        int developedBodyStrandContacts = 0, developedStrandContacts = 0, developedHoles = 0;
        int seamLobes = 0, seamStrands = 0;
        ForwardMesh? beforeSeam = null, beforeSecondSeam = null;
        var generation = new List<double>();
        foreach (float time in clocks)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew(); var mesh = Mesh(time); timer.Stop(); generation.Add(timer.Elapsed.TotalMilliseconds);
            mesh.Validate(); bool valid = true, stable = mesh.Indices.SequenceEqual(first.Indices);
            int visible = 0, freshVisible = 0, retainedLobes = 0, retainedStrands = 0;
            var bounds = ShoreFoamClumpRecipe.Bounds;
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i]; var p = v.Position;
                double height = p.Y - ground.Sample(p), error = Math.Abs(v.Normal.LengthSquared() - 1);
                maxHeight = Math.Max(maxHeight, height); normalError = Math.Max(normalError, error);
                valid &= float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)
                    && float.IsFinite(v.Normal.X) && float.IsFinite(v.Normal.Y) && float.IsFinite(v.Normal.Z)
                    && p.X >= bounds.Minimum.X && p.Y >= bounds.Minimum.Y && p.Z >= bounds.Minimum.Z
                    && p.X <= bounds.Maximum.X && p.Y <= bounds.Maximum.Y && p.Z <= bounds.Maximum.Z
                    && height <= .14 && error < 2e-5;
                stable &= v.Uv == first.Vertices[i].Uv;
                if (height <= .003) continue;
                visible++;
                if (!Retained(i)) freshVisible++;
                else if (i < ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount) retainedLobes++;
                else retainedStrands++;
            }
            Require(valid, "finite original Bounds/height/normal limits at " + time);
            Require(stable, "static local material UV and indices at " + time);
            if (time == 0) Require(visible == 0, "no pre-existing initial foam");
            if (time == 6)
            {
                Require(mesh.AssetSha256 == Mesh(time).AssetSha256, "deterministic actual same-clock mesh");
                var footprint = Footprint(mesh, ground);
                developedArea = footprint.Area; developedDepth = footprint.Depth; developedOverlap = footprint.Overlap;
                developedBodyStrandContacts = footprint.BodyStrandContacts; developedStrandContacts = footprint.StrandContacts;
                developedHoles = footprint.Holes;
                Require(developedArea > 1 && developedDepth > .80, "developed actual upper triangles occupy area across body and rear depth");
                Require(developedBodyStrandContacts >= 6 && developedStrandContacts >= 6 && developedOverlap > .025,
                    "actual projected body-to-branch and branch junction contacts");
                Require(developedHoles >= 3, "several real empty projected gaps enclosed by the authored network");
            }
            if (time == 6.6f)
            {
                remainingArea = Footprint(mesh, ground).Area;
                Require(retainedLobes > 0 && retainedStrands > 0 && remainingArea > .10 * developedArea,
                    "low retained pads and branches remain during age drainage");
            }
            if (time is 7.499f or 14.999f)
            {
                if (time == 7.499f) beforeSeam = mesh; else beforeSecondSeam = mesh;
                Require(freshVisible == 0 && retainedLobes > 0 && retainedStrands > 0, "retained network before global seam at " + time);
            }
            if (time is 7.501f or 15.001f)
            {
                var before = (time == 7.501f ? beforeSeam : beforeSecondSeam)
                    ?? throw new InvalidOperationException("FOAM_NETWORK_CHECK: missing seam predecessor");
                for (int i = 0; i < mesh.Vertices.Length; i++) if (Retained(i))
                    seamStep = Math.Max(seamStep, Vector3.Distance(before.Vertices[i].Position, mesh.Vertices[i].Position));
                seamLobes = Math.Max(seamLobes, retainedLobes); seamStrands = Math.Max(seamStrands, retainedStrands);
                Require(freshVisible == 0 && retainedLobes > 0 && retainedStrands > 0 && seamStep < .025,
                    "live retained IDs continue across global seam at " + time);
            }
            if (time == 9.2f) Require(retainedLobes == 0 && retainedStrands == 0, "old network disappears before any ID reuse");
        }
        // Read the actual unchanged author schedule rather than duplicate its PRNG.
        const System.Reflection.BindingFlags staticFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        const System.Reflection.BindingFlags instanceFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        Array ReadArray(string name) => typeof(ShoreFoamClumpRecipe).GetField(name, staticFlags)?.GetValue(null) as Array
            ?? throw new InvalidOperationException("FOAM_NETWORK_CHECK: missing " + name);
        T Property<T>(object record, string name) => record.GetType().GetProperty(name, instanceFlags)?.GetValue(record) is T value
            ? value : throw new InvalidOperationException("FOAM_NETWORK_CHECK: missing actual " + name);
        var legacyLobes = ReadArray("Lobes"); var networkLobes = ReadArray("CohortLobes"); var pockets = ReadArray("StrandPockets");
        bool sameSchedule = legacyLobes.Length == networkLobes.Length;
        for (int i = 0; i < legacyLobes.Length; i++)
        {
            var a = legacyLobes.GetValue(i)!; var b = networkLobes.GetValue(i)!;
            sameSchedule &= Property<float>(a, "Birth") == Property<float>(b, "Birth")
                && Property<bool>(a, "Residue") == Property<bool>(b, "Residue") && Property<float>(a, "Seed") == Property<float>(b, "Seed");
        }
        Require(sameSchedule && pockets.Length == 12, "birth/retained identity/seed schedule and 12 original pocket epochs unchanged");
        double reuseHeight = double.NegativeInfinity; int reuseClocks = 0;
        foreach (int pocket in new[] { 0, pockets.Length - 1 })
        {
            float birth = Property<float>(pockets.GetValue(pocket)!, "Birth");
            foreach (float offset in new[] { -.001f, .001f })
            {
                var mesh = Mesh(birth + SurfPacketRecipe.PeriodSeconds + offset); mesh.Validate(); reuseClocks++;
                bool hidden = true, stable = true;
                for (int lobe = 0; lobe < networkLobes.Length; lobe++)
                {
                    var record = networkLobes.GetValue(lobe)!;
                    if (!Property<bool>(record, "Residue") || Property<float>(record, "Birth") != birth) continue;
                    CheckRange(lobe * ShoreFoamClumpRecipe.LobeVertexCount, ShoreFoamClumpRecipe.LobeVertexCount);
                }
                for (int branch = 0; branch < 3; branch++) CheckRange(ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount
                    + (pocket * 3 + branch) * ShoreFoamClumpRecipe.StrandVertexCount, ShoreFoamClumpRecipe.StrandVertexCount);
                void CheckRange(int start, int count)
                {
                    for (int i = start; i < start + count; i++)
                    {
                        var v = mesh.Vertices[i]; double height = v.Position.Y - ground.Sample(v.Position);
                        reuseHeight = Math.Max(reuseHeight, height); hidden &= height <= 0 && float.IsFinite(v.Position.Y);
                        stable &= v.Uv == first.Vertices[i].Uv;
                    }
                }
                Require(hidden && stable && mesh.Indices.SequenceEqual(first.Indices), "selected actual IDs recycle underground at " + (birth + SurfPacketRecipe.PeriodSeconds + offset));
            }
        }
        generation.Sort();
        return new("FoamNetworkChecks", new Dictionary<string, double>
        {
            ["checks"] = checks, ["sampledClocks"] = clocks.Length, ["retirementSampledClocks"] = reuseClocks,
            ["vertices"] = first.Vertices.Length, ["indices"] = first.Indices.Length,
            ["payloadBytes"] = first.Vertices.Length * 32 + first.Indices.Length * 4,
            ["maximumHeightAboveGroundMetres"] = maxHeight, ["maximumNormalLengthSquaredError"] = normalError,
            ["maximumRetainedPhaseSeamVertexStepMetres"] = seamStep,
            ["phaseSeamVisibleLobeVertices"] = seamLobes, ["phaseSeamVisibleStrandVertices"] = seamStrands,
            ["developedProjectedAreaSquareMetres"] = developedArea, ["developedProjectedDepthMetres"] = developedDepth,
            ["developedProjectedOverlapSquareMetres"] = developedOverlap,
            ["developedBodyStrandContactPairs"] = developedBodyStrandContacts, ["developedStrandContactPairs"] = developedStrandContacts,
            ["developedEnclosedProjectedGaps"] = developedHoles, ["drainingProjectedAreaSquareMetres"] = remainingArea,
            ["selectedReuseMaximumHeightAboveGroundMetres"] = reuseHeight,
            ["meshGenerationMedianMilliseconds"] = generation[generation.Count / 2]
        }, new Dictionary<string, string>
        {
            ["scope"] = "V19 Cohort network only; no inherited Legacy79/Cohort99 are added. Actual triangles above immutable ground are projected at 25mm pitch with 15mm height threshold. Contact pairs and enclosed empty cells describe projected shell layout, not full solid intersections, GPU water contact, final white coverage or optical acceptance. Enclosed gaps have at least four cells; small raster slivers are not counted. Birth/retained identity/seed match the unchanged Legacy author schedule. Selected first/last pocket IDs check underground recycle +/-1ms, separate from the eight ordinary clocks. Static local UVs may differ from the historical layout; indices/Motion/Bounds remain. The 3cm supported author-wash seat is an estimate; the real Raster partial-submersion path remains necessary. Reference quality and 60FPS are unproved."
        });
    }
    private readonly record struct NetworkFootprint(double Area, double Depth, double Overlap, int BodyStrandContacts, int StrandContacts, int Holes);
    private static NetworkFootprint Footprint(ForwardMesh mesh, WorldTerrainHeight ground)
    {
        const double pitch = .025, threshold = .015;
        int lobeVertices = ShoreFoamClumpRecipe.LobeCount * ShoreFoamClumpRecipe.LobeVertexCount;
        var cells = new Dictionary<(int X, int Z), HashSet<int>>();
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            int ia = (int)mesh.Indices[i], ib = (int)mesh.Indices[i + 1], ic = (int)mesh.Indices[i + 2];
            var a = mesh.Vertices[ia].Position; var b = mesh.Vertices[ib].Position; var c = mesh.Vertices[ic].Position;
            double ha = a.Y - ground.Sample(a), hb = b.Y - ground.Sample(b), hc = c.Y - ground.Sample(c);
            if (Math.Max(ha, Math.Max(hb, hc)) <= threshold) continue;
            double determinant = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            if (Math.Abs(determinant) < 1e-12) continue;
            int x0 = (int)Math.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X)) / pitch - .5);
            int x1 = (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) / pitch - .5);
            int z0 = (int)Math.Ceiling(Math.Min(a.Z, Math.Min(b.Z, c.Z)) / pitch - .5);
            int z1 = (int)Math.Floor(Math.Max(a.Z, Math.Max(b.Z, c.Z)) / pitch - .5);
            int component = ia < lobeVertices ? ia / ShoreFoamClumpRecipe.LobeVertexCount
                : ShoreFoamClumpRecipe.LobeCount + (ia - lobeVertices) / ShoreFoamClumpRecipe.StrandVertexCount;
            for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++)
            {
                double px = (x + .5) * pitch, pz = (z + .5) * pitch;
                double wa = ((b.Z - c.Z) * (px - c.X) + (c.X - b.X) * (pz - c.Z)) / determinant;
                double wb = ((c.Z - a.Z) * (px - c.X) + (a.X - c.X) * (pz - c.Z)) / determinant;
                double wc = 1 - wa - wb;
                if (wa < -1e-5 || wb < -1e-5 || wc < -1e-5 || wa * ha + wb * hb + wc * hc <= threshold) continue;
                if (!cells.TryGetValue((x, z), out var occupants)) cells.Add((x, z), occupants = []);
                occupants.Add(component);
            }
        }
        if (cells.Count == 0) return default;
        var contacts = new HashSet<(int A, int B)>(); int overlap = 0;
        foreach (var occupants in cells.Values)
        {
            if (occupants.Count > 1) overlap++;
            foreach (int a in occupants) foreach (int b in occupants) if (a < b) contacts.Add((a, b));
        }
        int minX = cells.Keys.Min(p => p.X) - 1, maxX = cells.Keys.Max(p => p.X) + 1;
        int minZ = cells.Keys.Min(p => p.Z) - 1, maxZ = cells.Keys.Max(p => p.Z) + 1;
        var visited = new HashSet<(int X, int Z)>(); int holes = 0;
        for (int z = minZ; z <= maxZ; z++) for (int x = minX; x <= maxX; x++)
        {
            if (cells.ContainsKey((x, z)) || !visited.Add((x, z))) continue;
            int count = 0; bool boundary = false; var pending = new Queue<(int X, int Z)>(); pending.Enqueue((x, z));
            while (pending.TryDequeue(out var p))
            {
                count++; boundary |= p.X == minX || p.X == maxX || p.Z == minZ || p.Z == maxZ;
                foreach (var d in Neighbours)
                {
                    var n = (X: p.X + d.X, Z: p.Z + d.Z);
                    if (n.X < minX || n.X > maxX || n.Z < minZ || n.Z > maxZ || cells.ContainsKey(n) || !visited.Add(n)) continue;
                    pending.Enqueue(n);
                }
            }
            if (!boundary && count >= 4) holes++;
        }
        return new(cells.Count * pitch * pitch, (maxZ - minZ - 1) * pitch, overlap * pitch * pitch,
            contacts.Count(p => p.A < ShoreFoamClumpRecipe.LobeCount && p.B >= ShoreFoamClumpRecipe.LobeCount),
            contacts.Count(p => p.A >= ShoreFoamClumpRecipe.LobeCount), holes);
    }
}
