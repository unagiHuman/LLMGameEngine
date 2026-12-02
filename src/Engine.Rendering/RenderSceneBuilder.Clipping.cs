using System.Numerics;

namespace Engine.Rendering;

public sealed partial class RenderSceneBuilder
{
    private ForwardClippingPlanes? sceneClippingPlanes;
    private bool sceneClipShadows;
    // Instance id -> last cut. A frame whose mesh, transform and planes are unchanged reuses the same private
    // mesh reference, so its validation receipts and GPU buffer are reused too.
    private Dictionary<string, ClipReceipt> clipReceipts = new(StringComparer.Ordinal);
    private sealed record ClipReceipt(ForwardMesh Source, Matrix4x4 World, ForwardMeshClipping.Rule Rule, ForwardMesh? Result);

    /// <summary>World-space planes that cut every mesh of the scene (Three.js <c>renderer.clippingPlanes</c>). A point is
    /// kept where <c>Vector3.Dot(plane.Normal, p) + plane.D &gt;= 0</c> for every plane; null or empty removes them. The
    /// planes stay until they are set again, also across <see cref="Declare"/>. The cut is made on the CPU when a frame is
    /// built, so it also cuts shadows: Three.js leaves shadow maps uncut by renderer planes, so with shadow-casting
    /// instances pass <paramref name="clipShadows"/> true to accept that, or SCENE_CLIPPING_SHADOW rejects the frame.
    /// Particles, lines, text and UI are not cut.</summary>
    public RenderSceneBuilder SetClippingPlanes(IReadOnlyList<Plane>? planes, bool clipShadows = false)
    {
        if (ValidatesRetainedCandidate)
            return ApplyRetainedEdit(candidate => candidate.SetClippingPlanes(planes, clipShadows));
        BeginEdit(null, "clippingPlanes");
        var set = ForwardClippingPlanes.From(planes, "The scene");
        bool shadows = set is not null && clipShadows;
        if (Equals(set, sceneClippingPlanes) && shadows == sceneClipShadows) return this;
        sceneClippingPlanes = set; sceneClipShadows = shadows;
        Changed(RenderSceneChangeImpact.Values);
        return this;
    }

    /// <summary>The scene-wide clipping planes set by <see cref="SetClippingPlanes"/>, or null.</summary>
    public IReadOnlyList<Plane>? ClippingPlanes => sceneClippingPlanes;

    private void CopyClipping(RenderSceneBuilder from)
    { sceneClippingPlanes = from.sceneClippingPlanes; sceneClipShadows = from.sceneClipShadows; }

    // Replaces each clipped instance's mesh with a private cut copy and marks the frame's materials. Returns the
    // inputs unchanged when no plane applies, so frames without clipping keep every array and byte as before.
    private (ForwardMesh[] Meshes, ForwardMaterial[] Materials, ForwardInstance[] Instances) ApplyClipping(
        ForwardMesh[] meshArray, ForwardMaterial[] materialArray, ForwardInstance[] instanceArray)
    {
        bool any = sceneClippingPlanes is not null || materialArray.Any(m => m.ClippingPlanes is not null);
        if (!any) { clipReceipts.Clear(); return (meshArray, materialArray, instanceArray); }
        using var diagnostic = RenderCpuPreparationDiagnostics.Measure(RenderCpuPreparationPhase.BuilderFrame);
        var meshes = meshArray.ToList();
        var instances = new List<ForwardInstance>(instanceArray.Length);
        var nextReceipts = new Dictionary<string, ClipReceipt>(StringComparer.Ordinal);
        foreach (var instance in instanceArray)
        {
            var material = materialArray[instance.MaterialIndex];
            var rule = new ForwardMeshClipping.Rule(sceneClippingPlanes, (ForwardClippingPlanes?)material.ClippingPlanes, material.ClipIntersection);
            if (rule.Union is null && rule.Material is null) { instances.Add(instance); continue; }
            var mesh = meshArray[instance.MeshIndex];
            string id = instance.SourceEntityId;
            if (mesh.UsesGpuDeformation)
                throw new RenderContractException("MATERIAL_CLIPPING_DEFORMATION",
                    $"Instance '{id}' uses mesh '{mesh.Id}' with GPU skinning or morph targets, and clipping planes cut the declared CPU mesh. Remove the clipping planes from material '{material.Id}', or discard in a GLSL fragment: if (dot(vWorldPosition, plane.xyz) + plane.w < 0.0) discard;");
            if (instance.CastShadow && rule.Material is not null && !material.ClipShadows)
                throw new RenderContractException("MATERIAL_CLIPPING_SHADOW",
                    $"Instance '{id}' casts a shadow and material '{material.Id}' has clipping planes with ClipShadows = false. The cut is made on the mesh, so it also cuts the shadow. Set ClipShadows = true (Three.js material.clipShadows), or castShadow: false.");
            if (instance.CastShadow && rule.Union is not null && !sceneClipShadows)
                throw new RenderContractException("SCENE_CLIPPING_SHADOW",
                    $"Instance '{id}' casts a shadow and scene clipping planes are set. Three.js does not cut shadow maps with renderer.clippingPlanes, but this cut is made on the mesh and cuts the shadow too. Pass clipShadows: true to SetClippingPlanes to accept that, or castShadow: false.");
            ForwardMesh? result;
            if (clipReceipts.TryGetValue(id, out var prior) && ReferenceEquals(prior.Source, mesh) && prior.World == instance.World && prior.Rule == rule)
                result = prior.Result;
            else
            {
                result = ForwardMeshClipping.Clip(mesh, instance.World, rule, mesh.Id + "|clip|" + id);
                if (result is not null && !ReferenceEquals(result, mesh))
                {
                    result.Validate(deviceBudget);
                    ConservativeMeshProof.Attach(result, deviceBudget);
                }
            }
            nextReceipts[id] = new(mesh, instance.World, rule, result);
            if (result is null) continue; // Every triangle is outside: the instance draws nothing.
            if (ReferenceEquals(result, mesh)) { instances.Add(instance); continue; }
            meshes.Add(result);
            instances.Add(instance with { MeshIndex = meshes.Count - 1, RetainedGeometry = null });
        }
        if (deviceBudget is null && meshes.Count > 128)
            throw new RenderContractException("MATERIAL_CLIPPING_CAPACITY",
                $"Clipping made {meshes.Count - meshArray.Length} cut meshes, and with {meshArray.Length} registered meshes the frame exceeds the compatibility limit of 128. Each clipped instance owns its cut copy. Clip fewer instances, or construct RenderSceneBuilder(new RenderBudgetPolicy(...)).");
        clipReceipts = nextReceipts;
        var materials = materialArray.Select(m => sceneClippingPlanes is null && m.ClippingPlanes is null ? m
            : m with { ClippingPlanes = null, ClipIntersection = false, ClipShadows = false, ClippedGeometry = true }).ToArray();
        return (meshes.ToArray(), materials, instances.ToArray());
    }
}
