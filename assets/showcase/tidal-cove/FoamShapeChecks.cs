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
        var first = ShoreFoamClumpRecipe.CreateMesh(0, ground);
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
        var generationMs = new List<double>();
        float[] times = [0, 3.5f, 3.9f, 4.3f, 4.8f, 5.4f, 6, 6.5f, 7, 7.3f, 7.499f, 7.5f, 7.501f, 12.9f];
        foreach (float time in times)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var mesh = ShoreFoamClumpRecipe.CreateMesh(time, ground); timer.Stop(); generationMs.Add(timer.Elapsed.TotalMilliseconds);
            mesh.Validate();
            Require(mesh.Indices.SequenceEqual(first.Indices), "stable topology at " + time);
            Require(mesh.AssetSha256 == ShoreFoamClumpRecipe.CreateMesh(time, ground).AssetSha256, "same-clock hash at " + time);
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
                }
            }
            visiblePeak = Math.Max(visiblePeak, visible); lobeVisiblePeak = Math.Max(lobeVisiblePeak, visibleLobes);
            strandVisiblePeak = Math.Max(strandVisiblePeak, strandVisible);
            branchVisiblePeak = Math.Max(branchVisiblePeak, visibleStrands.Count(s => s % 3 != 0));
            Require(inside, "lifecycle bounds at " + time);
            Require(uvStable, "attached local UV at " + time);
            if (time is > 3.5f and < 7.3f)
            {
                var next = ShoreFoamClumpRecipe.CreateMesh(time + .001f, ground);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                    maxStep = Math.Max(maxStep, Vector3.Distance(mesh.Vertices[i].Position, next.Vertices[i].Position));
            }
            if (time is 0 or 7.499f or 7.5f or 7.501f) Require(visible == 0, "hidden phase wrap at " + time);
        }
        Require(visiblePeak > 0, "developed visible body");
        Require(strandVisiblePeak > 0 && branchVisiblePeak > 0, "rear strands and side branches emerge above ground");
        Require(maxHeight <= .10 && maximumVisibleLobeSpan <= .30 && maximumVisibleLobeBodyThickness <= .105,
            "bounded authored wash seat, small closed bubble thickness and outline span");
        Require(maxNormalError < 2e-5, "unit geometry normals");
        Require(maxStep < .025, "no visible lifecycle step away from hidden phase wrap");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, -1f })
        {
            bool rejected = false;
            try { ShoreFoamClumpRecipe.CreateMesh(invalid, ground); } catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected, "invalid clock rejection");
        }
        generationMs.Sort();
        return new("FoamShapeChecks", new Dictionary<string, double>
        {
            ["checks"] = checks, ["sampledClocks"] = times.Length,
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
            ["peakVisibleStrandVertices"] = strandVisiblePeak, ["peakVisibleSideBranches"] = branchVisiblePeak
        }, new Dictionary<string, string>
        {
            ["scope"] = "Actual C# mesh/ground, selected lifecycle clocks, closed topology and attached UV; actual author REST map/inverse at all retained grid UVs. The finite 3cm author-wash seat is an estimate. CPU only, not GPU/Shader evaluator, exact water contact, transported material alignment, optical or all-frame quality proof.",
            ["motion"] = "Authored same-packet closed geometry; Deformation uses the previous successful fixed-topology vertex stream. Legacy explicitly rejects appearance History for the foam identity. This CPU check does not certify GPU Motion or water contact."
        });
    }
}
