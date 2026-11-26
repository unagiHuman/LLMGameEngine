using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>Owned per-instance geometry and pose. Pose and render edits commit together.</summary>
public sealed class GltfAnimatedInstance : IDisposable
{
    private readonly RenderSceneBuilder builder;
    private readonly string id;
    private readonly Matrix4x4 placement;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly RenderGeometryHandle[] geometries;
    private readonly RenderInstanceHandle[] instances;
    private readonly RenderGpuSkinning?[]? gpuSkinning;
    private readonly RenderGpuMorph?[]? gpuMorph;
    private readonly Dictionary<int, RenderMaterialHandle> materials = [];
    private readonly Dictionary<int, ForwardMaterial> materialValues = [];
    private SceneGraph pose;
    private bool disposed;
    public GltfSceneAsset Asset { get; }
    public string PoseJson => pose.ToJson();
    public SceneGraph CreatePose() => SceneGraph.FromJson(pose.ToJson());
    private GltfAnimatedInstance(GltfSceneAsset asset, RenderSceneBuilder builder, string id, Matrix4x4 placement, bool useGpu)
    { Asset = asset; this.builder = builder; this.id = id; this.placement = placement; pose = asset.CreateHierarchy(); geometries = new RenderGeometryHandle[asset.Placements.Count]; instances = new RenderInstanceHandle[asset.Placements.Count]; gpuSkinning = useGpu ? new RenderGpuSkinning?[geometries.Length] : null;
        gpuMorph = asset.Placements.Any(at => at.MorphWeights.Count != 0) ? new RenderGpuMorph?[geometries.Length] : null;
    }
    public static GltfAnimatedInstance Register(GltfSceneAsset asset, RenderSceneBuilder builder, string instanceId,
        Matrix4x4? placement = null, uint firstObjectId = 1) =>
        Register(asset, builder, instanceId, placement, firstObjectId, materialFactory: null);

    /// <summary>Register skeletal geometry with the default glTF PBR adapter or an explicit material factory.</summary>
    public static GltfAnimatedInstance Register(GltfSceneAsset asset, RenderSceneBuilder builder, string instanceId,
        Matrix4x4? placement, uint firstObjectId, Func<GltfMaterialAsset, string, ForwardMaterial>? materialFactory) =>
        RegisterCore(asset, builder, instanceId, placement, firstObjectId, materialFactory, false);

    /// <summary>Register bind-pose geometry and send only the updated joint palette on subsequent poses.</summary>
    public static GltfAnimatedInstance RegisterGpuSkinned(GltfSceneAsset asset, RenderSceneBuilder builder, string instanceId,
        Matrix4x4? placement = null, uint firstObjectId = 1, Func<GltfMaterialAsset, string, ForwardMaterial>? materialFactory = null) =>
        RegisterCore(asset, builder, instanceId, placement, firstObjectId, materialFactory, true);

    private static GltfAnimatedInstance RegisterCore(GltfSceneAsset asset, RenderSceneBuilder builder, string instanceId,
        Matrix4x4? placement, uint firstObjectId, Func<GltfMaterialAsset, string, ForwardMaterial>? materialFactory, bool useGpu)
    {
        ArgumentNullException.ThrowIfNull(asset); ArgumentNullException.ThrowIfNull(builder);
        if (string.IsNullOrWhiteSpace(instanceId) || asset.Placements.Count == 0) throw new AssetImportException("GLTF_ANIMATED_INSTANCE", "id/placements");
        if (!useGpu && asset.Placements.Any(p => p.SkinIndex is not null && p.MorphWeights.Count != 0))
            throw new AssetImportException("GLTF_MORPH_CPU_SKINNING_UNSUPPORTED", "meshes", "Use RegisterGpuSkinned.");
        var owner = new GltfAnimatedInstance(asset, builder, instanceId, placement ?? Matrix4x4.Identity, useGpu);
        var candidatePose = owner.WithPlacement(asset.CreateHierarchy());
        int[] used = asset.Placements.Select(p => asset.Primitives[p.PrimitiveIndex].MaterialIndex).Distinct().ToArray();
        foreach (int i in used)
        {
            string materialId = instanceId + "/material/" + i;
            var value = materialFactory is null ? GltfRenderBinding.DefaultMaterial(asset, i, materialId) : materialFactory(asset.Materials[i], materialId);
            if (value is null || value.Id != materialId)
                throw new AssetImportException("GLTF_BINDING_MATERIAL_ID", "materialFactory");
            value.Validate();
            owner.materialValues.Add(i, value with { BaseColorSrgbRgba = value.BaseColorSrgbRgba.ToArray() });
        }
        var meshes = owner.Meshes(candidatePose);
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            foreach (int m in used) owner.materials.Add(m, candidate.CreateMaterial(owner.materialValues[m]));
            for (int i = 0; i < meshes.Length; i++)
            {
                owner.geometries[i] = candidate.CreateGeometry(meshes[i]); var at = asset.Placements[i];
                int materialIndex = asset.Primitives[at.PrimitiveIndex].MaterialIndex;
                owner.instances[i] = candidate.CreateInstance(instanceId + "/draw/" + i, owner.geometries[i], owner.materials[materialIndex],
                    at.SkinIndex is null ? candidatePose.Get(at.NodeId).WorldTransform : Matrix4x4.Identity, checked(firstObjectId + (uint)i),
                    owner.materialValues[materialIndex].Blend == ForwardMaterialBlend.Opaque);
            }
        }));
        owner.pose = candidatePose; return owner;
    }
    /// <summary>Replace a used glTF material index for this instance, updating its draws and shadow participation atomically.</summary>
    public void SetMaterial(int materialIndex, ForwardMaterial material)
    {
        Outside();
        ArgumentNullException.ThrowIfNull(material);
        if (!materials.TryGetValue(materialIndex, out var handle))
            throw new AssetImportException("GLTF_ANIMATION_MATERIAL_INDEX", "materials", $"Material {materialIndex} is not used by this instance.");
        var replacement = material with { Id = handle.Id, BaseColorSrgbRgba = material.BaseColorSrgbRgba?.ToArray()! };
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            candidate.SetMaterial(handle, replacement);
            for (int i = 0; i < instances.Length; i++)
                if (Asset.Primitives[Asset.Placements[i].PrimitiveIndex].MaterialIndex == materialIndex)
                    candidate.SetCastShadow(instances[i], replacement.Blend == ForwardMaterialBlend.Opaque);
        }));
        materialValues[materialIndex] = replacement;
    }

    /// <summary>Names from glTF mesh.extras.targetNames or numeric names in target order.</summary>
    public IReadOnlyDictionary<string, int> GetMorphTargetDictionary(string nodeId)
    {
        Outside();
        return Asset.Primitives[Asset.MorphPlacement(nodeId).PrimitiveIndex].MorphTargets!.Dictionary;
    }

    public IReadOnlyList<float> GetMorphTargetInfluences(string nodeId)
    {
        Outside();
        var at = Asset.MorphPlacement(nodeId);
        return GltfMorphPose.Read(pose.Get(nodeId), at.MorphWeights);
    }

    public void SetMorphWeight(string nodeId, string targetName, float weight)
    {
        var dictionary = GetMorphTargetDictionary(nodeId);
        if (string.IsNullOrEmpty(targetName) || !dictionary.TryGetValue(targetName, out int index))
            throw new AssetImportException("GLTF_MORPH_TARGET_NAME", nodeId, targetName);
        var values = GetMorphTargetInfluences(nodeId).ToArray();
        values[index] = weight;
        SetMorphWeights(nodeId, values);
    }

    /// <summary>Set the target weights of every primitive on this node in one edit.</summary>
    public void SetMorphWeights(string nodeId, ReadOnlySpan<float> weights)
    {
        Outside();
        if (weights.Length != Asset.MorphPlacement(nodeId).MorphWeights.Count)
            throw new AssetImportException("GLTF_MORPH_WEIGHTS", nodeId);
        var candidate = CreatePose();
        candidate.SetComponent(nodeId, GltfMorphPose.Component(weights, nodeId));
        ApplyPose(candidate);
    }

    public void ApplyClip(int clipIndex, double seconds) => ApplyPose(Asset.SampleAnimation(clipIndex, seconds));
    /// <summary>Apply the current weights and times of up to eight ordinary glTF actions.</summary>
    public void ApplyAnimations(ReadOnlySpan<GltfAnimationAction> actions) => ApplyPose(Asset.BlendWeightedAnimations(actions));
    /// <summary>Apply a weighted pose with optional joint masks and additive reference times.</summary>
    public void ApplyAnimationLayers(ReadOnlySpan<GltfAnimationLayer> layers)
    {
        Outside();
        ApplyPose(Asset.BlendAnimationLayers(layers));
    }
    public void ApplyPose(SceneGraph value)
    {
        Outside(); ArgumentNullException.ThrowIfNull(value);
        var candidatePose = WithPlacement(SceneGraph.FromJson(value.ToJson()));
        if (gpuSkinning is not null || gpuMorph is not null)
        {
            var palettes = new RenderGpuSkinning?[geometries.Length];
            var morphs = new RenderGpuMorph?[geometries.Length];
            var cpuMeshes = new ForwardMesh?[geometries.Length];
            for (int i = 0; i < palettes.Length; i++)
            {
                var at = Asset.Placements[i];
                if (at.SkinIndex is { } skinIndex)
                {
                    var skin = Asset.Skins[skinIndex];
                    if (gpuSkinning?[i] is { } current) palettes[i] = current.WithPose(JointPose(skin, candidatePose));
                    else cpuMeshes[i] = Asset.SkinMesh(Asset.Primitives[at.PrimitiveIndex], skin, candidatePose)
                        with { Id = geometries[i].Id };
                }
                if (gpuMorph?[i] is { } morph)
                    morphs[i] = morph.WithWeights(GltfMorphPose.Read(candidatePose.Get(at.NodeId), at.MorphWeights).ToArray());
            }
            Require(builder.TryEdit(builder.Revision, candidate =>
            {
                for (int i = 0; i < palettes.Length; i++)
                {
                    if (palettes[i] is { } palette) candidate.SetGpuSkinningPose(geometries[i], palette);
                    else if (cpuMeshes[i] is { } cpuMesh) candidate.SetGeometry(geometries[i], cpuMesh);
                    else candidate.SetTransform(instances[i], candidatePose.Get(Asset.Placements[i].NodeId).WorldTransform);
                    if (morphs[i] is { } morph && !ReferenceEquals(morph, gpuMorph![i]))
                        candidate.SetGpuMorphWeights(geometries[i], morph);
                }
            }));
            if (gpuSkinning is not null) palettes.CopyTo(gpuSkinning, 0);
            if (gpuMorph is not null) morphs.CopyTo(gpuMorph, 0);
            pose = candidatePose;
            return;
        }
        var meshes = Meshes(candidatePose);
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            for (int i = 0; i < meshes.Length; i++)
            {
                candidate.SetGeometry(geometries[i], meshes[i]); var at = Asset.Placements[i];
                candidate.SetTransform(instances[i], at.SkinIndex is null ? candidatePose.Get(at.NodeId).WorldTransform : Matrix4x4.Identity);
            }
        }));
        pose = candidatePose;
    }
    private SceneGraph WithPlacement(SceneGraph value) { value.SetLocalTransform("root", placement); return value; }
    private ForwardMesh[] Meshes(SceneGraph graph)
    {
        var result = new ForwardMesh[Asset.Placements.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var at = Asset.Placements[i]; var primitive = Asset.Primitives[at.PrimitiveIndex]; var mesh = primitive.Mesh with { Id = id + "/mesh/" + i };
            if (at.SkinIndex is { } index)
            {
                var skin = Asset.Skins[index];
                if (gpuSkinning is null) mesh = Asset.SkinMesh(primitive, skin, graph) with { Id = mesh.Id };
                else
                {
                    gpuSkinning[i] = Asset.CreateGpuSkinning(primitive, skin, JointPose(skin, graph));
                    mesh = mesh with { GpuSkinning = gpuSkinning[i] };
                }
            }
            if (primitive.MorphTargets is { } targets)
            {
                gpuMorph![i] = targets.Binding.WithWeights(at.MorphWeights.ToArray());
                mesh = mesh with { GpuMorph = gpuMorph[i] };
            }
            var material = materialValues[primitive.MaterialIndex];
            try { new ForwardScene([mesh], [material], [new(1,0,0, at.SkinIndex is null ? graph.Get(at.NodeId).WorldTransform : Matrix4x4.Identity, material.Blend == ForwardMaterialBlend.Opaque, id)], ForwardCamera.Game) { DeviceBudget = mesh.GpuMorph is null ? null : Asset.MorphDeviceBudget }.Validate(); }
            catch (RenderContractException error) { throw new AssetImportException("GLTF_ANIMATION_RENDER_REJECTED", "pose", error.Code); }
            result[i] = mesh;
        }
        return result;
    }
    private static Matrix4x4[] JointPose(GltfSkinAsset skin, SceneGraph graph) =>
        skin.Joints.Select(joint => graph.Get(joint).WorldTransform).ToArray();
    public void Dispose()
    {
        if (disposed) return; Outside();
        Require(builder.TryEdit(builder.Revision, candidate => { foreach (var item in instances) candidate.Remove(item); foreach (var item in geometries) candidate.Remove(item); foreach (var item in materials.Values) candidate.Remove(item); }));
        disposed = true;
    }
    private void Outside() { if (Environment.CurrentManagedThreadId != thread) throw new AssetImportException("GLTF_ANIMATION_THREAD", "instance"); ObjectDisposedException.ThrowIf(disposed, this); }
    private static void Require(RenderSceneEditResult result) { if (!result.Applied) throw new AssetImportException("GLTF_ANIMATION_RENDER_REJECTED", "Scene", string.Join(", ", result.Diagnostics.Select(d => d.Code + ": " + d.Message))); }
}
