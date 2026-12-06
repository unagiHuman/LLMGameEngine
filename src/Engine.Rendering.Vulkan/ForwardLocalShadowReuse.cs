using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

// Cascade maps with RenderShadowCascade.Update = WhenChanged or Manual keep the previous frame's depth when that is proven
// to be the same picture. Each frame slot owns its own shadow array, so each slot records what its layers contain. A layer
// state is committed only after the frame that drew it was submitted; a frame that fails before submission leaves the
// previous state, which still describes the image. Frames that reuse a layer declare the array as imported in the
// sampled-read layout, so the graph keeps its contents instead of discarding them.
public sealed unsafe partial class ForwardRenderer
{
    private readonly record struct LocalShadowCaster(uint ObjectId, string MeshId, string MeshHash, Matrix4x4 World, ForwardRasterState Raster);

    private sealed class LocalShadowLayerState
    {
        public required Matrix4x4 Projection;
        public required int Size;
        public required RenderShadowMapUpdate Update;
        public required long Revision;
        public required uint Layers;
        public required string InstanceLayersKey;
        /// <summary>Exact caster list for WhenChanged; null for Manual, which does not watch casters.</summary>
        public LocalShadowCaster[]? Casters;

        public bool SameMap(LocalShadowLayerState other) =>
            Projection == other.Projection && Size == other.Size && Update == other.Update && Revision == other.Revision &&
            Layers == other.Layers && string.Equals(InstanceLayersKey, other.InstanceLayersKey, StringComparison.Ordinal) &&
            (Casters is null ? other.Casters is null : other.Casters is not null && Casters.AsSpan().SequenceEqual(other.Casters));
    }

    /// <summary>Per frame: which layers are drawn, and the reason for cascades that opted in to reuse.</summary>
    private sealed class LocalShadowDrawPlan
    {
        public required LocalShadowTarget Target;
        public required bool[] Reuse;
        public required string?[] Reason;
        public required LocalShadowLayerState?[] Drawn;
    }

    private LocalShadowDrawPlan? _localShadowPlan;
    private string?[] _lastLocalShadowUpdates = [];

    /// <summary>For each Forward light shadow layer of the last recorded frame, in light and cascade order: null for maps
    /// drawn every frame, "reused" when the previous map was kept, or why a WhenChanged or Manual map was drawn:
    /// no-previous-map, projection, revision, declaration, casters, animated-caster, material-caster, vertex-program,
    /// generated-geometry or post-shadows.</summary>
    public string?[] InspectLocalShadowUpdates()
    {
        Own();
        return (string?[])_lastLocalShadowUpdates.Clone();
    }
    private (LocalShadowTarget Target, LocalShadowLayerState?[] Drawn, bool[] Redrawn)? _localShadowCommit;

    /// <summary>Decide, before the frame graph is compiled, which local shadow layers keep the previous map.</summary>
    private void PlanLocalShadowDraws(ForwardFrameInput input, List<ForwardInstance> instances)
    {
        _localShadowPlan = null;
        if (_activeLocalShadows is null) _lastLocalShadowUpdates = [];
        _localShadowCommit = null; // an earlier frame that was never submitted leaves the committed states as they were
        if (_activeLocalShadows is not { } target || input.Scene.Lighting is not { } lighting) return;
        int count = target.Layers.Length;
        target.States ??= new LocalShadowLayerState?[count];
        var plan = new LocalShadowDrawPlan { Target = target, Reuse = new bool[count], Reason = new string?[count], Drawn = new LocalShadowLayerState?[count] };
        int layer = 0;
        foreach (var light in lighting.DirectLights.Lights)
        {
            if (!lighting.LocalShadows.TryGetValue(light.Id, out var shadow)) continue;
            int faces = LocalShadowLayerCount(light, shadow);
            var maps = shadow.ExplicitCascades;
            var cascades = maps?.Cascades;
            for (int face = 0; face < faces; face++, layer++)
            {
                if (maps is null || cascades![face] is not { Update: not RenderShadowMapUpdate.EveryFrame } cascade) continue;
                if (UsesForwardPostShadows) { plan.Reason[layer] = "post-shadows"; continue; }
                LocalShadowCaster[]? casters = null;
                if (cascade.Update == RenderShadowMapUpdate.WhenChanged)
                {
                    casters = ProvableShadowCasters(input.Scene, instances, maps, cascade, out string? unprovable);
                    if (casters is null) { plan.Reason[layer] = unprovable; continue; }
                }
                var state = new LocalShadowLayerState
                {
                    Projection = cascade.ViewProjection, Size = cascade.Size, Update = cascade.Update, Revision = cascade.Revision,
                    Layers = cascade.Layers, InstanceLayersKey = maps.InstanceLayersKey, Casters = casters
                };
                plan.Drawn[layer] = state;
                var previous = target.States[layer];
                if (previous is not null && previous.SameMap(state)) { plan.Reuse[layer] = true; plan.Reason[layer] = "reused"; continue; }
                plan.Reason[layer] = previous is null ? "no-previous-map"
                    : previous.Projection != state.Projection || previous.Size != state.Size ? "projection"
                    : previous.Update != state.Update || previous.Layers != state.Layers || !string.Equals(previous.InstanceLayersKey, state.InstanceLayersKey, StringComparison.Ordinal) ? "declaration"
                    : previous.Revision != state.Revision ? "revision"
                    : "casters";
            }
        }
        _localShadowPlan = plan;
    }

    /// <summary>The casters RecordShadow would draw into this cascade, or null when the picture cannot be proven equal
    /// from CPU data (vertex animation, GPU deformation, generated geometry, authored or masked materials).</summary>
    private LocalShadowCaster[]? ProvableShadowCasters(ForwardScene scene, List<ForwardInstance> instances, RenderDirectionalShadow maps,
        RenderShadowCascade cascade, out string? unprovable)
    {
        unprovable = null;
        if (HasGeneratedGeometry) { unprovable = "generated-geometry"; return null; }
        var casters = new List<LocalShadowCaster>();
        foreach (var instance in instances)
        {
            var material = scene.Materials[instance.MaterialIndex];
            if (!instance.CastShadow || material.PbrMaps?.UsesTransmission == true) continue;
            if ((maps.ShadowLayersOf(instance) & cascade.Layers) == 0) continue;
            if (OutsideShadowMap(scene, instance, cascade.ViewProjection)) continue;
            if (instance.RetainedShadow is not null) { unprovable = "material-caster"; return null; }
            var mesh = scene.Meshes[instance.MeshIndex];
            if (mesh.UsesGpuDeformation || instance.GpuGrassWind) { unprovable = "animated-caster"; return null; }
            if (material.AlphaCutoff is not null || _materials[material.Id].Program is not null || _materialProgramLibrary is not null)
            { unprovable = "material-caster"; return null; }
            var vertex = _defaultMaterialPackage?.Vertex;
            if (vertex is not null && !RenderGrassPopulation.IsIdentityVertex(vertex)) { unprovable = "vertex-program"; return null; }
            casters.Add(new(instance.ObjectId, mesh.Id, _meshes[mesh.Id].Hash, instance.World, material.RasterState));
        }
        return casters.ToArray();
    }

    /// <summary>True when this frame keeps at least one previous layer, so the graph must preserve the array.</summary>
    private bool PreservesLocalShadows => _localShadowPlan is { } plan && ReferenceEquals(plan.Target, _activeLocalShadows) && plan.Reuse.Any(reuse => reuse);

    private bool ReusesLocalShadowLayer(int layer) =>
        _localShadowPlan is { } plan && ReferenceEquals(plan.Target, _activeLocalShadows) && plan.Reuse[layer];

    private string? LocalShadowUpdateReason(int layer) =>
        _localShadowPlan is { } plan && ReferenceEquals(plan.Target, _activeLocalShadows) ? plan.Reason[layer] : null;

    /// <summary>Called when recording finishes: the drawn layers become the committed state once the frame is submitted.</summary>
    private void PrepareLocalShadowCommit()
    {
        if (_localShadowPlan is not { } plan || !ReferenceEquals(plan.Target, _activeLocalShadows)) return;
        _lastLocalShadowUpdates = (string?[])plan.Reason.Clone();
        var redrawn = new bool[plan.Reuse.Length];
        for (int i = 0; i < redrawn.Length; i++) redrawn[i] = !plan.Reuse[i];
        _localShadowCommit = (plan.Target, plan.Drawn, redrawn);
        _localShadowPlan = null;
    }

    /// <summary>After a successful QueueSubmit: record what each redrawn layer now contains.</summary>
    private void CommitLocalShadowDraws()
    {
        if (_localShadowCommit is not { } commit) return;
        _localShadowCommit = null;
        var states = commit.Target.States ??= new LocalShadowLayerState?[commit.Drawn.Length];
        for (int i = 0; i < states.Length; i++)
            if (commit.Redrawn[i]) states[i] = commit.Drawn[i];
    }
}
