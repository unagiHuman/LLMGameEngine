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
        double maxHeight = double.NegativeInfinity, maxNormalError = 0, maxStep = 0, maxGround = double.NegativeInfinity;
        int visiblePeak = 0, strandVisiblePeak = 0, branchVisiblePeak = 0; var generationMs = new List<double>();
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
            visiblePeak = Math.Max(visiblePeak, visible);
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
        Require(maxHeight <= .34, "foam height remains bounded");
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
            ["payloadBytes"] = first.Vertices.Length * 32 + first.Indices.Length * 4,
            ["maximumHeightAboveGroundMetres"] = maxHeight, ["maximumVisibleGroundMetres"] = maxGround,
            ["maximumNormalLengthSquaredError"] = maxNormalError, ["maximum1msVertexStepMetres"] = maxStep,
            ["peakVisibleVertices"] = visiblePeak, ["meshGenerationMedianMilliseconds"] = generationMs[generationMs.Count / 2],
            ["peakVisibleStrandVertices"] = strandVisiblePeak, ["peakVisibleSideBranches"] = branchVisiblePeak
        }, new Dictionary<string, string>
        {
            ["scope"] = "Actual C# mesh/ground, selected lifecycle clocks, closed topology and attached UV; CPU only, not GPU contact, transported material alignment, optical or all-frame quality proof.",
            ["motion"] = "Authored same-packet closed geometry; Deformation uses the previous successful fixed-topology vertex stream. Legacy explicitly rejects appearance History for the foam identity. This CPU check does not certify GPU Motion or water contact."
        });
    }
}
